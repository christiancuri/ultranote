using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using UltraNote.Bridge;
using UltraNote.Desktop.Localization;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.UI;

namespace UltraNote.App.Editing;

/// <summary>
/// What the main window places on screen for the editor: the web view on the page's background color, or a message when
/// there is none (WebView2 missing, or stopped for good). Made and driven by <see cref="EditorController"/>.
/// </summary>
public sealed partial class EditorView : Grid
{
    private const string RuntimeDownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    private readonly SolidColorBrush _background = new(EditorColors.Light);
    private EditorTheme _theme = EditorTheme.System;
    private readonly Strings _strings;
    private StackPanel? _message;
    private Action? _showMessage;
    private bool _isPageVisible;

    internal EditorView(Strings strings)
    {
        _strings = strings;
        _strings.Changed += (_, _) =>
        {
            NameWebView();
            _showMessage?.Invoke();
        };
        Background = _background;
        // Not on the web view: it would draw the dragged icon itself and, never told of the drop, leave it on the page.
        AllowDrop = true;
        DragOver += OnDragOver;
        Drop += OnDrop;
        ActualThemeChanged += (_, _) => PaintBackground();
        Loaded += (_, _) => PaintBackground();
    }

    internal WebView2? WebView { get; private set; }

    /// <summary>Image files dropped on the view, with the point in CSS pixels.</summary>
    internal Action<IReadOnlyList<string>, EditorPoint>? ImagesDropped { get; set; }

    /// <summary>Windows uses a contrast theme.</summary>
    internal bool IsHighContrast
    {
        get;
        set
        {
            field = value;
            PaintBackground();
        }
    }

    /// <summary>The user pressed "Try again".</summary>
    internal Action? RetryRequested { get; set; }

    /// <summary>A message is shown in the place of the page.</summary>
    internal bool HasMessage => _message is not null;

    /// <summary>
    /// Whether the page is shown and takes input. Without a note it is not: there would be nowhere to save what is typed.
    /// </summary>
    internal bool IsPageVisible
    {
        get => _isPageVisible;
        set
        {
            _isPageVisible = value;
            ShowPage();
        }
    }

    /// <summary>The page has its note and may be seen.</summary>
    internal bool IsPageReady
    {
        get;
        set
        {
            field = value;
            ShowPage();
        }
    }

    internal void Apply(EditorAppearance appearance)
    {
        _theme = appearance.Theme;
        PaintBackground();
    }

    /// <summary>
    /// Replaces the web view with a new one; a control cannot come back from the death of its process. It is transparent until
    /// the page has its note, so that a recovery does not flash an empty one.
    /// </summary>
    internal WebView2 CreateWebView()
    {
        RemoveWebView();
        HideMessage();
        var view = new WebView2 { DefaultBackgroundColor = _background.Color };
        AutomationProperties.SetAutomationId(view, "Editor");
        WebView = view;
        IsPageReady = false;
        NameWebView();
        Children.Add(view);
        return view;
    }

    internal void RemoveWebView()
    {
        if (WebView is not { } view)
        {
            return;
        }

        WebView = null;
        Children.Remove(view);
        view.Close();
    }

    internal void ShowRuntimeMissing()
    {
        _showMessage = ShowRuntimeMissing;
        var download = new HyperlinkButton { Content = _strings[StringKey.RuntimeDownload], NavigateUri = new Uri(RuntimeDownloadUrl) };
        ShowMessage(StringKey.RuntimeTitle, StringKey.RuntimeText, download);
    }

    internal void ShowFailure()
    {
        _showMessage = ShowFailure;
        ShowMessage(StringKey.EditorStoppedTitle, StringKey.EditorStoppedText);
    }

    private void ShowPage()
    {
        if (WebView is { } view)
        {
            var isShown = _isPageVisible && IsPageReady;
            view.Opacity = isShown ? 1 : 0;
            view.IsHitTestVisible = view.IsTabStop = isShown;
        }
    }

    private void NameWebView()
    {
        if (WebView is { } view)
        {
            AutomationProperties.SetName(view, _strings[StringKey.NoteText]);
        }
    }

    private void ShowMessage(StringKey title, StringKey text, params UIElement[] actions)
    {
        RemoveWebView();
        RemoveMessage();
        var retry = new Button { Content = _strings[StringKey.TryAgain] };
        AutomationProperties.SetAutomationId(retry, "EditorRetry");
        retry.Click += (_, _) => RetryRequested?.Invoke();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        buttons.Children.Add(retry);
        foreach (var action in actions)
        {
            buttons.Children.Add(action);
        }

        _message = new StackPanel
        {
            Spacing = 12,
            MaxWidth = 440,
            Padding = new Thickness(24),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = _strings[title], FontSize = 20, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                },
                new TextBlock { Text = _strings[text], TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Opacity = 0.75 },
                buttons,
            },
        };
        Children.Add(_message);
    }

    private void HideMessage()
    {
        _showMessage = null;
        RemoveMessage();
    }

    private void RemoveMessage()
    {
        if (_message is not null)
        {
            Children.Remove(_message);
            _message = null;
        }
    }

    private void PaintBackground()
    {
        // With a contrast theme the page uses the system's colors.
        _background.Color = IsHighContrast ? (Color)Application.Current.Resources["SystemColorWindowColor"]
            : EditorColors.IsDark(_theme, this) ? EditorColors.Dark
            : EditorColors.Light;
        if (WebView is { } view)
        {
            view.DefaultBackgroundColor = _background.Color;
        }
    }

    // Drops: WebView2 does not hand files from Explorer to the page, so XAML takes them.

    private void OnDragOver(object sender, DragEventArgs e) => Guarded.Run(() => DragOverAsync(e));

    private void OnDrop(object sender, DragEventArgs e) => Guarded.Run(() => DropAsync((UIElement)sender, e));

    private async Task DragOverAsync(DragEventArgs e)
    {
        e.Handled = true;
        e.AcceptedOperation = DataPackageOperation.None;
        if (ImagesDropped is null || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var deferral = e.GetDeferral();
        try
        {
            if ((await ImageFilesAsync(e.DataView)).Count > 0)
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
            }
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async Task DropAsync(UIElement target, DragEventArgs e)
    {
        e.Handled = true;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        // XAML units are CSS pixels: the page is never zoomed.
        var point = e.GetPosition(target);
        var deferral = e.GetDeferral();
        try
        {
            var files = await ImageFilesAsync(e.DataView);
            if (files.Count > 0)
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                ImagesDropped?.Invoke(files, new EditorPoint(point.X, point.Y));
            }
        }
        finally
        {
            deferral.Complete();
        }
    }

    private static async Task<IReadOnlyList<string>> ImageFilesAsync(DataPackageView data)
    {
        try
        {
            var items = await data.GetStorageItemsAsync();
            return [.. items.OfType<StorageFile>().Select(file => file.Path)
                .Where(path => MimeTypes.IsImage(MimeTypes.ForExtension(Path.GetExtension(path))))];
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return []; // The source took its files back.
        }
#pragma warning disable CA1031 // The source is another program and can fail in any way: then it offers no files.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Program.ReportCrash(exception);
            return [];
        }
    }
}
