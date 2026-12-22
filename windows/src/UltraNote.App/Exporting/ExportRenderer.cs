using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using UltraNote.App.Editing;
using UltraNote.Bridge;
using UltraNote.Bridge.Export;
using Windows.Foundation;

namespace UltraNote.App.Exporting;

/// <summary>
/// Renders a note for export in a web view the user never sees: the same editor bundle in export mode, in a window that is
/// never shown.
/// <code>
/// using var renderer = new ExportRenderer(new() { Environment = webViews, Resources = resources });
/// await renderer.RenderAsync(markdown);
/// byte[] pdf = await renderer.DataAsync(ExportFormat.PaginatedPdf);
/// </code>
/// One renderer can serve many exports; call <see cref="RenderAsync"/> again for other content. UI thread only. Throws
/// <see cref="ExportException"/> or <see cref="EditorException"/>.
/// </summary>
public sealed partial class ExportRenderer : IDisposable
{
    public sealed record Configuration
    {
        public required WebViewEnvironment Environment { get; init; }

        /// <summary>The editor bundle and the attachments folder.</summary>
        public required EditorResourceResolver Resources { get; init; }

        /// <summary>Layout width in CSS pixels of the continuous PDF and of the image.</summary>
        public double ContentWidth { get; init; } = 800;

        /// <summary>Paper of the paginated PDF; by default the one of the user's region.</summary>
        public PaperSize Paper { get; init; } = PaperSize.ForRegion(RegionInfo.CurrentRegion.TwoLetterISORegionName);

        /// <summary>Page margin of the paginated PDF in points (51 pt = 18 mm).</summary>
        public double PageMargin { get; init; } = 51;

        public double PngScale { get; init; } = ImageLimits.DefaultScale;

        public int MaxPngPixelHeight { get; init; } = ImageLimits.MaxPixelHeight;

        /// <summary>Time the page gets to finish rendering (fonts, images, Mermaid).</summary>
        public TimeSpan RenderTimeout { get; init; } = TimeSpan.FromSeconds(60);
    }

    private const double PointsPerInch = 72;
    private const int DefaultViewHeight = 600;
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(60);

    private readonly Configuration _configuration;
    private nint _window;
    private CoreWebView2Controller? _controller;
    private CoreWebView2Environment? _environment;
    private EditorPage? _page;
    private bool _isBusy;
    private string? _markdown;

    public ExportRenderer(Configuration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
    }

    /// <summary>Page-side log lines of the export view.</summary>
    public event Action<LogMessage>? PageLog;

    /// <summary>Host-side problems of the export view.</summary>
    public event Action<string>? Diagnostic;

    /// <summary>
    /// Loads the export view on first use (and after its process died), then has the page render the note. Returns when fonts,
    /// images and Mermaid diagrams are final.
    /// </summary>
    public Task RenderAsync(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        return ExclusivelyAsync(async () =>
        {
            _markdown = null;
            var page = await PageAsync();
            await page.CallAsync(EditorCall.RenderExport(markdown), _configuration.RenderTimeout);
            _markdown = markdown;
            return true;
        });
    }

    public async Task<byte[]> DataAsync(ExportFormat format) => format switch
    {
        ExportFormat.PaginatedPdf => await PaginatedPdfAsync(),
        ExportFormat.ContinuousPdf => await ContinuousPdfAsync(),
        ExportFormat.Png => await PngAsync(),
        ExportFormat.Text => Encoding.UTF8.GetBytes(await TextAsync()),
        _ => Encoding.UTF8.GetBytes(Markdown()),
    };

    /// <summary>The Markdown that was rendered, unchanged.</summary>
    public string Markdown() => _markdown ?? throw new ExportException(ExportError.NothingRendered, "Nothing was rendered for export yet.");

    /// <summary>Plain text of the rendered note, from the page's <c>getText()</c>.</summary>
    public async Task<string> TextAsync() =>
        await Rendered().CallAsync(EditorCall.GetText, StepTimeout) is JsonValue value && value.TryGetValue(out string? text)
            ? text
            : throw new EditorException(EditorError.UnexpectedResult, "The editor returned an unexpected value from getText (expected string).");

    /// <summary>The page's <c>debugInfo()</c> for what is rendered now.</summary>
    public Task<JsonNode?> DebugInfoAsync() => Rendered().CallAsync(EditorCall.DebugInfo, StepTimeout);

    /// <summary>Pages of <see cref="Configuration.Paper"/>, laid out by the page's print styles.</summary>
    public Task<byte[]> PaginatedPdfAsync() => ExclusivelyAsync(async () =>
    {
        var page = Rendered();
        return await PdfAsync(page, PaperSettings());
    });

    /// <summary>
    /// The whole note on one tall page, <see cref="Configuration.ContentWidth"/> points wide and as tall as the content (a short
    /// note is not padded), looking as it does on screen.
    /// </summary>
    public Task<byte[]> ContinuousPdfAsync() => ExclusivelyAsync(async () =>
    {
        var page = Rendered();
        await using var layout = await FixedLayout.StartAsync(page, _configuration.ContentWidth, scale: 1, StepTimeout);
        await layout.PrintAsOnScreenAsync();
        var height = await layout.FitHeightAsync();
        var settings = _environment!.CreatePrintSettings();
        settings.ShouldPrintBackgrounds = true;
        settings.ShouldPrintHeaderAndFooter = false;
        settings.MarginTop = settings.MarginBottom = settings.MarginLeft = settings.MarginRight = 0;
        // One CSS pixel is one point, as on macOS: print lays out at 96 per inch.
        settings.ScaleFactor = 96 / PointsPerInch;
        settings.PageWidth = _configuration.ContentWidth / PointsPerInch;
        // Print rounds the page size down; without the spare point the last block can start a second page.
        settings.PageHeight = (height + 1) / PointsPerInch;
        return await PdfAsync(page, settings);
    });

    /// <summary>
    /// The whole note as an image, exactly <see cref="Configuration.ContentWidth"/> x <see cref="Configuration.PngScale"/> pixels
    /// wide whatever the display's scale. Throws <see cref="ExportError.ImageTooTall"/> for a note taller than the cap.
    /// </summary>
    public Task<byte[]> PngAsync() => ExclusivelyAsync(async () =>
    {
        var page = Rendered();
        await using var layout = await FixedLayout.StartAsync(page, _configuration.ContentWidth, _configuration.PngScale, StepTimeout);
        var height = await layout.FitHeightAsync();
        var (width, pixelHeight) = ImageLimits.PixelSize(
            _configuration.ContentWidth, height, _configuration.PngScale, _configuration.MaxPngPixelHeight);
        return await PngComposer.ComposeAsync(width, pixelHeight, _configuration.PngScale, layout.CaptureAsync);
    });

    /// <summary>
    /// Opens the Windows print dialog for the rendered note, with the layout of the paginated PDF. Returns when the dialog is
    /// open; it owns the job from there, so keep the renderer until the next export or the end of the app.
    /// </summary>
    public Task PrintAsync() => ExclusivelyAsync(() =>
    {
        Rendered().Core.ShowPrintUI(CoreWebView2PrintDialogKind.System);
        return Task.FromResult(true);
    });

    public void Dispose()
    {
        _markdown = null;
        _page?.Dispose();
        _page = null;
        _controller?.Close();
        _controller = null;
        _environment = null;
        if (_window != 0)
        {
            Native.DestroyWindow(_window);
            _window = 0;
        }
    }

    private CoreWebView2PrintSettings PaperSettings()
    {
        var settings = _environment!.CreatePrintSettings();
        settings.Orientation = CoreWebView2PrintOrientation.Portrait;
        settings.ShouldPrintBackgrounds = true;
        settings.ShouldPrintHeaderAndFooter = false;
        settings.PageWidth = _configuration.Paper.Width / PointsPerInch;
        settings.PageHeight = _configuration.Paper.Height / PointsPerInch;
        settings.MarginTop = settings.MarginBottom = settings.MarginLeft = settings.MarginRight = _configuration.PageMargin / PointsPerInch;
        return settings;
    }

    private static async Task<byte[]> PdfAsync(EditorPage page, CoreWebView2PrintSettings settings)
    {
        try
        {
            using var stream = await page.RunAsync(() => page.Core.PrintToPdfStreamAsync(settings), StepTimeout);
            using var reader = stream.AsStreamForRead();
            using var buffer = new MemoryStream();
            await reader.CopyToAsync(buffer);
            return buffer.Length > 0 ? buffer.ToArray() : throw new ExportException(ExportError.PrintFailed, "The PDF could not be created.");
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or TimeoutException or IOException or ArgumentException)
        {
            throw new ExportException(ExportError.PrintFailed, "The PDF could not be created.", exception);
        }
    }

    private EditorPage Rendered()
    {
        _ = Markdown();
        return _page is { IsGone: false } page
            ? page
            : throw new EditorException(EditorError.ProcessTerminated, "The export view's web process terminated.");
    }

    private async Task<EditorPage> PageAsync()
    {
        if (_page is { IsGone: false } current)
        {
            return current;
        }

        Dispose();
        try
        {
            var environment = await _configuration.Environment.GetAsync();
            _window = Native.CreateHiddenWindow((int)_configuration.ContentWidth, DefaultViewHeight);
            var controller = await environment.CreateCoreWebView2ControllerAsync(
                CoreWebView2ControllerWindowReference.CreateFromWindowHandle((ulong)_window));
            _controller = controller;
            _environment = environment;
            // The same layout on every display: one CSS pixel is one pixel.
            controller.ShouldDetectMonitorScaleChanges = false;
            controller.RasterizationScale = 1;
            controller.Bounds = new Rect(0, 0, _configuration.ContentWidth, DefaultViewHeight);
            controller.DefaultBackgroundColor = EditorColors.Light;
            // Only a visible controller lays out and paints; its window still never shows.
            controller.IsVisible = true;
            var page = new EditorPage(controller.CoreWebView2, environment, EditorMode.Export, _configuration.Resources)
            {
                MessageReceived = Receive,
                Diagnostic = message => Diagnostic?.Invoke(message),
            };
            page.Crashed = isBrowserGone =>
            {
                if (isBrowserGone)
                {
                    _configuration.Environment.Discard(environment);
                }
            };
            await page.LoadAsync([], ReadyTimeout);
            _page = page;
            return page;
        }
        catch (Exception exception) when (EditorPage.IsHostFailure(exception))
        {
            Dispose();
            throw new EditorException(EditorError.LoadFailed, $"The export view did not start: {exception.Message}", exception);
        }
        catch (EditorException)
        {
            Dispose();
            throw;
        }
    }

    private Task<string?> Receive(EditorMessage message)
    {
        if (message is LogMessage line)
        {
            PageLog?.Invoke(line);
        }

        return Task.FromResult<string?>(null);
    }

    /// <summary>One operation at a time: printing and measuring the same page do not mix.</summary>
    private async Task<T> ExclusivelyAsync<T>(Func<Task<T>> operation)
    {
        if (_isBusy)
        {
            throw new ExportException(ExportError.Busy, "Another export is still running.");
        }

        _isBusy = true;
        try
        {
            return await operation();
        }
        catch (Exception exception) when (exception is ScriptException or TimeoutException)
        {
            throw new EditorException(EditorError.ScriptFailed, $"The export view failed: {exception.Message}", exception);
        }
        finally
        {
            _isBusy = false;
        }
    }
}
