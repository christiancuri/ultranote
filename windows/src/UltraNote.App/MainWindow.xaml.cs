using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using UltraNote.App.Commands;
using UltraNote.App.Editing;
using UltraNote.App.Settings;
using UltraNote.App.Shell;
using UltraNote.App.Sidebar;
using UltraNote.App.Trash;
using UltraNote.Bridge;
using UltraNote.Core;
using UltraNote.Desktop;
using UltraNote.Desktop.AI;
using UltraNote.Desktop.Commands;
using UltraNote.Desktop.Editing;
using UltraNote.Desktop.Launch;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Notes;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Trash;
using UltraNote.Updates;

namespace UltraNote.App;

/// <summary>
/// The one window: title bar, sidebar, and the note with what can cover it (Trash, Settings). Everything it shows and does is in
/// <see cref="AppModel"/>; this connects it to controls.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "A window is closed, not disposed: ReleaseAndClose releases them.")]
public sealed partial class MainWindow : Window
{
    /// <summary>The page's key for <see cref="SwitchPane"/>; not a command of the menu.</summary>
    private const string SwitchPaneId = "SwitchPane";

    private readonly App _app;
    private readonly LaunchOptions _options;
    private readonly AppModel _model;
    private readonly EditorController _editor;
    private readonly NoteExporter _exporter;
    private readonly DialogHost _dialogs;
    private readonly IUpdateService _updates;
    private readonly SidebarPane _sidebar;
    private readonly DispatcherQueueTimer _clock;
    private TrashPane? _trash;
    private SettingsPane? _settings;
    private bool _wasEditorLost;

    internal MainWindow(App app, LaunchOptions options)
    {
        _app = app;
        _options = options;
        InitializeComponent();
        var strings = app.Strings;
        _editor = new EditorController(new EditorController.Configuration
        {
            Environment = app.WebViews,
            Resources = new EditorResourceResolver(App.EditorBundle),
            Strings = strings,
            Shortcuts = [.. ShortcutTable.ForPage, new AppShortcut(SwitchPaneId, "F6")],
        });
        _exporter = new NoteExporter(app.WebViews, _editor);
        _updates = MakeUpdates();
        var noteEditor = new NoteEditor(_editor);
        _model = new AppModel(new AppServices(
            noteEditor, _exporter, new DesktopShell(AppWindow.Id), app.Settings, strings,
            new SettingsOverrides(options.NotesDirectory, options.Theme, options.Language),
            Updates: _updates, Version: App.Version, AI: MakeAI()));
        _dialogs = new DialogHost(Root);
        _dialogs.Follow(_model.Sidebar, nameof(_model.Sidebar.Dialog), () => _model.Sidebar.Dialog, () => _model.Sidebar.Dialog = null);
        _dialogs.Follow(_model.Trash, nameof(TrashModel.Dialog), () => _model.Trash.Dialog, () => _model.Trash.Dialog = null);
        _dialogs.Accepted += _ =>
        {
            if (_model.Page == AppPage.Note)
            {
                _sidebar!.FocusList(); // The keyboard goes on with the folder made or renamed, or the row after the one trashed.
            }
        };
        ConnectEditor(noteEditor);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "UltraNote.ico"));
        _sidebar = new SidebarPane(_model);
        _sidebar.NoteOpened += (_, _) => HideOverlaySidebar();
        SidebarHost.Child = _sidebar;
        EditorHost.Child = _editor.View;
        FindHost.Child = new FindBar(_model.Find, strings);
        ExportButton.Flyout = LazyMenu(() => CommandMenus.Export(_model));
        MoreButton.Flyout = LazyMenu(() => CommandMenus.ForApp(_model, () => _model.ShowSettings(SettingsTab.About), () => _ = CloseAsync()));
        UpdateButton.Command = _model.Updates.RestartCommand;
        AddAccelerators();
        FollowModels();
        PrepareWindow();

        _clock = DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromMinutes(1);
        _clock.Tick += (_, _) => _model.Sidebar.RefreshDates();
        _clock.Start();
        AppTitleBar.Loaded += (_, _) => ShowTexts(); // Its own buttons exist only now.
        ShowTexts();
        ShowPage();
        ShowMessages();
        ApplyAppearance();
    }

    internal AppModel Model => _model;

    internal EditorController Editor => _editor;

    internal DialogHost Dialogs => _dialogs;

    private Strings T => _model.Strings;

    /// <summary>
    /// The editor and the notes start together: the list is there at once, and the note is sent as soon as the page is ready.
    /// Loading is called first, so that the model's calls have a page to wait for.
    /// </summary>
    public async Task StartAsync()
    {
        if (_options.SelfTestDirectory is { } directory)
        {
            await RunSelfTestAsync(directory);
            return;
        }

        try
        {
            await Task.WhenAll(LoadEditorAsync(), _model.StartAsync());
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Program.ReportCrash(exception);
            throw;
        }

        if (_options.DataDirectory is null && _options.NotesDirectory is null)
        {
            _updates.Start();
        }

        async Task LoadEditorAsync()
        {
            try
            {
                await _editor.LoadAsync();
            }
            catch (EditorException)
            {
                // The editor's view says it, with a button to try again.
            }
        }
    }

    // The editor's messages

    private void ConnectEditor(NoteEditor noteEditor)
    {
        _editor.SaveAttachment = image => _model.Images.SaveAsync(image.Name, image.Mime, image.Base64);
        _editor.PickImage = _model.Images.PickAsync;
        _editor.ImageFilesDropped += (files, point) => _ = _model.Images.InsertAsync(files, new EditorPosition(point.X, point.Y));
        _editor.ShortcutPressed += OnPageShortcut;
        _editor.StateChanged += OnEditorStateChanged;
        _model.Notes.FolderChanged += (_, _) => _editor.Resources = _model.Notes.Folder is { } folder
            ? new EditorResourceResolver(App.EditorBundle, new AttachmentStore(folder).Directory)
            : new EditorResourceResolver(App.EditorBundle);
        if (_model.AI is { } ai)
        {
            noteEditor.DocumentReplaced += ai.Runner.DocumentReplaced;
            _editor.AIAsk += ai.Runner.Ask;
            _editor.AICancel += ai.Runner.Cancel;
            _editor.AIReset += ai.Runner.Reset;
            _editor.AIOpenSettings += () => _model.ShowSettings(SettingsTab.AI);
        }
    }

    private void OnEditorStateChanged(EditorState state)
    {
        _model.AI?.PageChanged(state == EditorState.Ready);
        if (state is EditorState.Failed or EditorState.RuntimeMissing)
        {
            _wasEditorLost = true;
        }
        else if (state == EditorState.Ready && _wasEditorLost)
        {
            _wasEditorLost = false;
            _ = _model.Notes.ReopenAsync();
        }

        ShowPlaceholder();
    }

    private AIServices? MakeAI()
    {
#if DEBUG
        if (_options.SimulatedAI is { } how)
        {
            return new AIServices(_editor, new SelfTest.SimulatedProviders(how));
        }
#endif
        return new AIServices(_editor, new CliProviders(App.Version));
    }

    // What the models say

    private void FollowModels()
    {
        _model.PropertyChanged += OnModelPropertyChanged;
        _model.Notes.PropertyChanged += OnNotesPropertyChanged;
        _model.Export.PropertyChanged += (_, _) => ShowMessages();
        _model.Settings.PropertyChanged += OnSettingsPropertyChanged;
        _model.Settings.AppearanceChanged += (_, _) => ApplyAppearance();
        _model.Find.PropertyChanged += (_, _) => ShowFindBar();
        _model.Updates.PropertyChanged += (_, _) => ShowUpdate();
        _model.Strings.Changed += (_, _) => ShowTexts();
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppModel.Page):
                ShowPage();
                break;
            case nameof(AppModel.WindowTitle):
                ShowTitle();
                break;
            case nameof(AppModel.PlaceholderTitle) or nameof(AppModel.PlaceholderText):
                ShowPlaceholder();
                break;
        }
    }

    private void OnNotesPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(NotesModel.SaveError) or nameof(NotesModel.Message):
                ShowMessages();
                break;
            case nameof(NotesModel.LoadError):
                ShowPlaceholder();
                break;
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsModel.SaveError))
        {
            ShowMessages();
        }
    }

    private void ShowTexts()
    {
        AutomationProperties.SetName(Splitter, T[StringKey.ResizeSidebar]);
        Name(ExportButton, T[StringKey.ExportOrPrint]);
        Name(MoreButton, T[StringKey.More]);
        foreach (var (part, text) in new[] { ("PART_PaneToggleButton", StringKey.ShowSidebar), ("PART_BackButton", StringKey.Back) })
        {
            if (Find(AppTitleBar, part) is { } button) // WinUI names them in the language of Windows.
            {
                Name(button, T[text]);
            }
        }

        RetryButton.Content = T[StringKey.TryAgain];
        SaveAsNewButton.Content = T[StringKey.SaveAsNewNote];
        ShowTitle();
        ShowPlaceholder();
        ShowMessages();
        ShowUpdate();

        static Button? Find(DependencyObject parent, string name)
        {
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if (child is Button button && button.Name == name)
                {
                    return button;
                }

                if (Find(child, name) is { } found)
                {
                    return found;
                }
            }

            return null;
        }

        static void Name(Button button, string text)
        {
            AutomationProperties.SetName(button, text);
            ToolTipService.SetToolTip(button, text);
        }
    }

    private void ShowTitle()
    {
        var note = _model.Notes.SelectedNote?.Title;
        _subtitle = _model.Page switch
        {
            AppPage.Settings => T[StringKey.Settings],
            AppPage.Trash => T[StringKey.Trash],
            _ => note ?? "",
        };
        FitSubtitle();
        Title = note is null ? "UltraNote" : $"{note} - UltraNote";
    }

    private void ShowPage()
    {
        var page = _model.Page;
        if (page == AppPage.Trash)
        {
            PageHost.Child = _trash ??= new TrashPane(_model.Trash, T);
        }
        else if (page == AppPage.Settings)
        {
            PageHost.Child = _settings ??= new SettingsPane(_model);
        }

        if (_settings is not null)
        {
            _settings.IsShown = page == AppPage.Settings;
        }

        PageHost.Visibility = ShownIf(page != AppPage.Note);
        EditorHost.Visibility = ShownIf(page == AppPage.Note);
        AppTitleBar.IsBackButtonVisible = page != AppPage.Note;
        if (page == AppPage.Settings)
        {
            DispatcherQueue.TryEnqueue(() => _settings!.FocusTabs());
        }

        ShowTitle();
        ShowFindBar();
        ShowPlaceholder();
    }

    private void ShowFindBar() => FindHost.Visibility = ShownIf(_model.Find.IsVisible && _model.Page == AppPage.Note);

    private void ShowPlaceholder()
    {
        var error = _model.Notes.LoadError;
        var title = error is null ? _model.PlaceholderTitle : "UltraNote";
        // A message of the editor (WebView2 is missing) already takes the place.
        Placeholder.Visibility = ShownIf(title is not null && _model.Page == AppPage.Note && !_editor.View.HasMessage);
        PlaceholderTitle.Text = title ?? "";
        PlaceholderText.Text = error ?? _model.PlaceholderText ?? "";
        PlaceholderButton.Content = T[error is null ? StringKey.NewNote : StringKey.Choose];
        PlaceholderButton.Command = error is null ? _model.NewNoteCommand : _model.Settings.ChooseFolderCommand;
    }

    private void ShowMessages()
    {
        Show(SaveErrorBar, _model.Notes.SaveError);
        Show(MessageBar, _model.Notes.Message);
        Show(ExportErrorBar, _model.Export.Error);
        Show(SettingsErrorBar, _model.Settings.SaveError);
        var isExporting = _model.Export.ShowsProgress;
        ProgressCard.Visibility = ShownIf(isExporting);
        ProgressRing.IsActive = isExporting;
        if (isExporting && ProgressText.Text != _model.Export.ProgressText)
        {
            ProgressText.Text = _model.Export.ProgressText;
            FrameworkElementAutomationPeer.FromElement(ProgressText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        static void Show(InfoBar bar, string? text)
        {
            bar.Message = text ?? bar.Message; // Kept while the bar closes.
            bar.IsOpen = text is not null;
        }
    }

    private void OnMessageClosed(InfoBar sender, object args) => _model.Notes.Message = null;

    private void OnExportErrorClosed(InfoBar sender, object args) => _model.Export.Error = null;

    private void OnSettingsErrorClosed(InfoBar sender, object args) => _model.Settings.SaveError = null;

    private void OnRetrySave(object sender, RoutedEventArgs e) => _ = _model.Notes.RetrySaveAsync();

    private void OnSaveAsNew(object sender, RoutedEventArgs e) => _ = _model.Notes.SaveAsNewNoteAsync();

    /// <summary>The hint in the title bar shows only when a restart is all that is left to do.</summary>
    private void ShowUpdate()
    {
        // A narrow title bar has no room for the text: it would push the menu under the window's own buttons.
        var isNarrow = Split.DisplayMode == SplitViewDisplayMode.Overlay;
        UpdateButton.Content = isNarrow ? new FontIcon { FontSize = 16, Glyph = "\uE895" } : T[StringKey.RestartToUpdate];
        AutomationProperties.SetName(UpdateButton, T[StringKey.RestartToUpdate]);
        UpdateButton.Visibility = ShownIf(_model.Updates.IsReady);
        ToolTipService.SetToolTip(UpdateButton, _model.Updates.StatusText);
        if (_model.Updates.IsReady)
        {
            // "Restart to update" can fail; why is in Settings.
            AutomationProperties.SetHelpText(UpdateButton, _model.Updates.StatusText);
        }
    }

    private static Visibility ShownIf(bool isShown) => isShown ? Visibility.Visible : Visibility.Collapsed;
}
