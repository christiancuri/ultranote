using UltraNote.App.Editing;
using UltraNote.App.Exporting;
using UltraNote.Bridge.Export;
using UltraNote.Desktop.Exporting;

namespace UltraNote.App.Shell;

/// <summary>
/// The export renderer as the models see it. Its hidden web view takes more than 100 MB, so it goes away after an export; after
/// a print it stays, because the print dialog still reads the page.
/// </summary>
internal sealed class NoteExporter(WebViewEnvironment webViews, EditorController editor) : INoteExporter, IDisposable
{
    private ExportRenderer? _printing;

    public async Task<byte[]> RenderAsync(ExportKind kind, string markdown)
    {
        using var renderer = NewRenderer();
        return await CallAsync(async () =>
        {
            await renderer.RenderAsync(markdown);
            return await renderer.DataAsync(kind switch
            {
                ExportKind.PaginatedPdf => ExportFormat.PaginatedPdf,
                ExportKind.ContinuousPdf => ExportFormat.ContinuousPdf,
                ExportKind.Png => ExportFormat.Png,
                ExportKind.Text => ExportFormat.Text,
                _ => ExportFormat.Markdown,
            });
        });
    }

    public async Task PrintAsync(string markdown)
    {
        Dispose();
        var renderer = _printing = NewRenderer();
        await CallAsync(async () =>
        {
            await renderer.RenderAsync(markdown);
            await renderer.PrintAsync();
            return true;
        });
    }

    public void Dispose()
    {
        _printing?.Dispose();
        _printing = null;
    }

    private ExportRenderer NewRenderer() => new(new ExportRenderer.Configuration { Environment = webViews, Resources = editor.Resources });

    private static async Task<T> CallAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (ExportException exception)
        {
            throw new ExportFailedException(
                exception.Error switch
                {
                    ExportError.Busy => ExportFailure.Busy,
                    ExportError.PrintFailed => ExportFailure.Pdf,
                    ExportError.ImageTooTall => ExportFailure.ImageTooTall,
                    ExportError.ImageTooLarge => ExportFailure.ImageTooLarge,
                    ExportError.RasterizationFailed => ExportFailure.Image,
                    _ => ExportFailure.Unknown,
                },
                exception.Message,
                exception);
        }
        catch (EditorException exception)
        {
            throw new ExportFailedException(ExportFailure.Unknown, exception.Message, exception);
        }
    }
}
