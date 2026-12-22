using Microsoft.UI.System;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using UltraNote.App.Editing;
using UltraNote.Bridge;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Shell;
using Windows.Graphics;

namespace UltraNote.App;

// Size, place, sidebar width and colors.
public sealed partial class MainWindow
{
    private const int DefaultWidth = 1120;
    private const int DefaultHeight = 760;
    private const int MinWidth = 500;
    private const int MinHeight = 400;
    private const double DefaultSidebarWidth = 300;

    /// <summary>Narrower than this, the sidebar covers the note instead of squeezing it.</summary>
    private const double OverlayBelow = 720;

    private string _subtitle = "";

    private ThemeSettings? _contrast;
    private ScreenRect _bounds;
    private bool _isSidebarWanted = true;

    internal nint Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    private double ScreenScale => Native.GetDpiForWindow(Handle) / 96.0;

    private void PrepareWindow()
    {
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        var areas = WorkAreas();
        var stored = WindowPlacement.Load(_app.Settings);
        if (stored is not null)
        {
            // First onto its screen, whose scale the rest needs.
            AppWindow.Move(new PointInt32(stored.Bounds.X, stored.Bounds.Y));
        }

        var scale = ScreenScale;
        var size = _options.WindowSize ?? ((int)(DefaultWidth * scale), (int)(DefaultHeight * scale));
        var wanted = stored?.Bounds ?? new ScreenRect(int.MinValue / 2, 0, size.Item1, size.Item2); // On no screen: in the middle of the main one.
        if (_options.WindowSize is not null)
        {
            wanted = wanted with { Width = size.Item1, Height = size.Item2 };
        }

        _bounds = WindowPlacement.Fit(wanted, areas);
        AppWindow.MoveAndResize(new RectInt32(_bounds.X, _bounds.Y, _bounds.Width, _bounds.Height));
        SetMinimumSize(presenter);
        if (stored?.IsMaximized == true && _options.WindowSize is null)
        {
            presenter.Maximize();
        }

        AppWindow.Changed += (_, e) =>
        {
            if ((e.DidSizeChange || e.DidPositionChange) && AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
            {
                _bounds = new ScreenRect(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
            }
        };
        AppWindow.Closing += OnClosing;
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated)
            {
                _model.Sidebar.RefreshDates();
                _ = _model.Notes.RetryFailedSaveAsync();
            }
        };
        Root.Loaded += (_, _) => Root.XamlRoot.Changed += (_, _) => SetMinimumSize(presenter); // Another scale.
        Root.SizeChanged += (_, _) =>
        {
            ArrangeSidebar();
            FitSubtitle();
        };
        TitleBarButtons.SizeChanged += (_, _) => FitSubtitle();
        _isSidebarWanted = !(_app.Settings.GetFlag(SettingKeys.SidebarHidden) ?? false);
        Splitter.Value = _app.Settings.GetNumber(SettingKeys.SidebarWidth) ?? DefaultSidebarWidth;
        Split.OpenPaneLength = Splitter.Value;
        Split.IsPaneOpen = _isSidebarWanted && AppWindow.Size.Width / ScreenScale >= OverlayBelow;
        InstallSessionEndHandler();

        _contrast = ThemeSettings.CreateForWindowId(AppWindow.Id);
        _contrast.Changed += (_, _) => _editor.View.IsHighContrast = _contrast.HighContrast;
        _editor.View.IsHighContrast = _contrast.HighContrast;
    }

    private void SetMinimumSize(OverlappedPresenter presenter)
    {
        presenter.PreferredMinimumWidth = (int)(MinWidth * ScreenScale);
        presenter.PreferredMinimumHeight = (int)(MinHeight * ScreenScale);
    }

    /// <summary>The main screen first.</summary>
    private static List<ScreenRect> WorkAreas()
    {
        var areas = new List<ScreenRect>();
        var displays = DisplayArea.FindAll();
        for (var index = 0; index < displays.Count; index++) // By index: enumerating this list throws.
        {
            var area = displays[index].WorkArea;
            areas.Insert(displays[index].IsPrimary ? 0 : areas.Count, new ScreenRect(area.X, area.Y, area.Width, area.Height));
        }

        return areas;
    }

    /// <summary>The title bar does not shorten its subtitle: a long one would push the buttons under the window's own.</summary>
    private void FitSubtitle()
    {
        // The window's three buttons, then toggle, icon and app name, then the back button.
        var room = Root.ActualWidth - 144 - TitleBarButtons.ActualWidth - 170 - (AppTitleBar.IsBackButtonVisible ? 44 : 0);
        var text = _subtitle;
        var measure = new TextBlock { FontSize = 12 };
        for (var length = _subtitle.Length; length > 0; length--)
        {
            measure.Text = text = length == _subtitle.Length ? _subtitle : _subtitle[..length].TrimEnd() + "…";
            measure.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            if (measure.DesiredSize.Width <= room)
            {
                AppTitleBar.Subtitle = text;
                return;
            }
        }

        AppTitleBar.Subtitle = "";
    }

    private void SavePlacement()
    {
        new WindowPlacement(_bounds, AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized }).Save(_app.Settings);
        _app.Settings.Set(SettingKeys.SidebarWidth, Splitter.Value);
        _app.Settings.Set(SettingKeys.SidebarHidden, !_isSidebarWanted);
    }

    // Sidebar

    private void ArrangeSidebar()
    {
        var isNarrow = Root.ActualWidth < OverlayBelow;
        var mode = isNarrow ? SplitViewDisplayMode.Overlay : SplitViewDisplayMode.Inline;
        if (Split.DisplayMode != mode)
        {
            Split.DisplayMode = mode;
            // An overlay shows nothing behind it; beside the note, the window's Mica.
            OverlayBackground.Visibility = ShownIf(isNarrow);
            Split.IsPaneOpen = !isNarrow && _isSidebarWanted;
            ShowContentCorner();
            ShowUpdate();
        }

        Splitter.Maximum = Math.Max(Splitter.Minimum, Math.Min(480, Root.ActualWidth - (isNarrow ? 48 : 360)));
        Split.OpenPaneLength = Math.Min(Splitter.Value, Splitter.Maximum);
    }

    private void OnPaneToggleRequested(TitleBar sender, object args)
    {
        Split.IsPaneOpen = !Split.IsPaneOpen;
        if (Split.DisplayMode == SplitViewDisplayMode.Inline)
        {
            _isSidebarWanted = Split.IsPaneOpen;
        }

        ShowContentCorner();
    }

    private void OnPaneClosed(SplitView sender, object args) => ShowContentCorner();

    /// <summary>The rounded corner is for the sidebar beside it.</summary>
    private void ShowContentCorner()
    {
        var isBeside = Split.IsPaneOpen && Split.DisplayMode == SplitViewDisplayMode.Inline;
        ContentPane.CornerRadius = new CornerRadius(isBeside ? 8 : 0, 0, 0, 0);
        ContentPane.BorderThickness = new Thickness(isBeside ? 1 : 0, 1, 0, 0);
    }

    private void HideOverlaySidebar()
    {
        if (Split.DisplayMode == SplitViewDisplayMode.Overlay)
        {
            Split.IsPaneOpen = false;
        }
    }

    private void OnSplitterValueChanged(object? sender, EventArgs e) => Split.OpenPaneLength = Splitter.Value;

    private void OnSplitterMoved(object? sender, EventArgs e) => _app.Settings.Set(SettingKeys.SidebarWidth, Splitter.Value);

    // Colors

    private void ApplyAppearance()
    {
        var theme = _model.Settings.Theme;
        Root.RequestedTheme = theme.ToElementTheme();
        AppWindow.TitleBar.PreferredTheme = theme switch
        {
            EditorTheme.Light => TitleBarTheme.Light,
            EditorTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
        _ = SendAppearanceAsync();
    }

    private async Task SendAppearanceAsync()
    {
        try
        {
            await _editor.SetAppearanceAsync(_model.Settings.Appearance);
        }
        catch (EditorException)
        {
            // Kept: the page gets it when it loads again.
        }
    }
}
