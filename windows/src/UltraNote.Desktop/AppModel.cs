using System.ComponentModel;
using UltraNote.Desktop.AI;
using UltraNote.Desktop.Commands;
using UltraNote.Desktop.Editing;
using UltraNote.Desktop.Exporting;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Notes;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Shell;
using UltraNote.Desktop.Sidebar;
using UltraNote.Desktop.Storage;
using UltraNote.Desktop.Trash;
using UltraNote.Desktop.Updating;
using UltraNote.Desktop.ViewModels;
using UltraNote.Updates;

namespace UltraNote.Desktop;

/// <summary>What Ask AI needs from the view.</summary>
public sealed record AIServices(IAIPage Page, IAIProviders Providers);

/// <summary>What the view gives the models.</summary>
/// <param name="Settings">The settings file, already read.</param>
/// <param name="Strings">The texts, when the view needs them before the models; the chosen language is applied to them.</param>
/// <param name="Overrides">From the command line.</param>
/// <param name="WatchesFolder">False in tests only.</param>
/// <param name="Updates">Default: an app that never updates.</param>
/// <param name="Version">The program's version, shown when the update service knows none.</param>
/// <param name="AI">Default: an app without Ask AI.</param>
public sealed record AppServices(
    INoteEditor Editor,
    INoteExporter Exporter,
    IDesktopShell Shell,
    SettingsStore Settings,
    Strings? Strings = null,
    SettingsOverrides? Overrides = null,
    TimeProvider? Time = null,
    bool WatchesFolder = true,
    IUpdateService? Updates = null,
    string Version = "0.0.0",
    AIServices? AI = null);

public enum AppPage
{
    Note,
    Trash,
    Settings,
}

/// <summary>
/// Every model of the main window. Create it, and use all of it, on the UI thread, whose synchronization context must be set.
/// </summary>
public sealed class AppModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan SettingsRetryDelay = TimeSpan.FromSeconds(2);

    private readonly SettingsStore _store;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _closing = new();
    private bool _isSettingsVisible;
    private SettingsTab _settingsTab;

    public AppModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _store = services.Settings;
        _time = services.Time ?? TimeProvider.System;
        Strings = services.Strings ?? new Strings();
        Notes = new NotesModel(services.Editor, _store, Strings, services.Time, services.WatchesFolder);
        Settings = new SettingsModel(_store, Strings, Notes, services.Shell, services.Overrides);
        Sidebar = new SidebarModel(Notes, _store, Strings, services.Time);
        Trash = new TrashModel(Notes, Sidebar, Strings, services.Time);
        Images = new ImagesModel(Notes, services.Editor, services.Shell, Strings);
        Export = new ExportModel(Notes, services.Editor, services.Exporter, services.Shell, _store, Strings, services.Time);
        Find = new FindModel(services.Editor);
        Updates = new UpdatesModel(services.Updates ?? new NoUpdates(), _store, Strings, services.Version, services.Time);
        if (services.AI is { } ai)
        {
            AI = new AskAIModel(new AskAIServices(
                ai.Page, ai.Providers, new AISettingsStore(_store), Strings,
                request => services.Shell.PickProgramAsync(request.Title, request.Extensions), services.Time));
        }
        Commands = new AppCommands(
            Notes, Sidebar, Trash, Export, Find, services.Editor, Strings, AI, () => ShowSettings(), ShowNote);
        NewNoteCommand = Commands[AppCommand.NewNote];
        Notes.PropertyChanged += OnNotesPropertyChanged;
        Strings.Changed += OnLanguageChanged;
        Sidebar.NoteRequested += OnNoteRequested;
        Trash.PropertyChanged += OnTrashPropertyChanged;
    }

    /// <summary>What is next to the sidebar. The Trash and Settings cover the editor, which keeps its note.</summary>
    public AppPage Page => _isSettingsVisible ? AppPage.Settings : Trash.IsVisible ? AppPage.Trash : AppPage.Note;

    /// <summary>The tab Settings shows.</summary>
    public SettingsTab SettingsTab
    {
        get => _settingsTab;
        set => Set(ref _settingsTab, value);
    }

    public Strings Strings { get; }

    public SettingsModel Settings { get; }

    public NotesModel Notes { get; }

    public SidebarModel Sidebar { get; }

    public TrashModel Trash { get; }

    public ImagesModel Images { get; }

    public ExportModel Export { get; }

    public FindModel Find { get; }

    public UpdatesModel Updates { get; }

    /// <summary>Null in an app without Ask AI.</summary>
    public AskAIModel? AI { get; }

    /// <summary>Whether to show the Ask AI command.</summary>
    public bool IsAIAvailable => AI is { IsEnabled: true };

    public AppCommands Commands { get; }

    public UiCommand NewNoteCommand { get; }

    public string WindowTitle => Notes.SelectedNote?.Title ?? "UltraNote";

    /// <summary>What to show in place of the editor while no note is open; <c>null</c> while one is, or the list is loading.</summary>
    public string? PlaceholderTitle
    {
        get
        {
            if (!Notes.IsLoaded || Notes.SelectedId is not null)
            {
                return null;
            }
            return Strings[Notes.Notes.Count == 0 ? StringKey.NoNotes : StringKey.NoNoteSelected];
        }
    }

    public string? PlaceholderText
    {
        get
        {
            if (PlaceholderTitle is null)
            {
                return null;
            }
            return Notes.Notes.Count == 0
                ? Strings.Format(StringKey.PressToWriteFirstNote, ShortcutTable.KeysOf(AppCommand.NewNote)!)
                : Strings[StringKey.PickOrCreateNote];
        }
    }

    /// <summary>Back to the editor.</summary>
    public void ShowNote()
    {
        Trash.IsVisible = false;
        SetSettingsVisible(false);
    }

    /// <summary>Settings, on a tab; by default the one shown last.</summary>
    public void ShowSettings(SettingsTab? tab = null)
    {
        SettingsTab = tab ?? SettingsTab;
        SetSettingsVisible(true);
        Trash.IsVisible = false; // After: the page never goes through the note.
    }

    /// <summary>
    /// Opens the notes folder and the last open note. The list shows up without waiting for the editor; the note, when the
    /// editor answers.
    /// </summary>
    public async Task StartAsync()
    {
        if (Settings.NotesFolder is { } folder)
        {
            await Notes.OpenFolderAsync(folder);
        }
        else
        {
            Notes.CannotOpen(Settings.UnreadableText!);
        }
        if (_store.State == SettingsFileState.Held)
        {
            _ = WaitForSettingsAsync(_closing.Token);
        }
    }

    /// <summary>
    /// Saves everything before the window closes. <c>false</c>: text would be lost. Then keep the window open and show
    /// <see cref="AskCloseWithoutSaving"/>.
    /// </summary>
    /// <param name="isFinal">See <see cref="NotesModel.FlushAsync"/>.</param>
    public async Task<bool> SaveBeforeClosingAsync(bool isFinal = false)
    {
        var isSaved = await Notes.FlushAsync(isFinal);
        await _store.FlushAsync(); // Losing the last open note or a setting is no reason to stay open.
        return isSaved;
    }

    /// <summary>
    /// At a sign-out or shutdown: whether the process may end, <paramref name="saving"/> having had all the time Windows gives. A
    /// disk that is still busy is a reason to wait; an editor that does not answer is not, because it has nothing newer than what
    /// was saved a moment after the last key.
    /// </summary>
    public bool MayEndSession(Task<bool> saving)
    {
        ArgumentNullException.ThrowIfNull(saving);
        return saving.IsCompleted
            ? saving is { IsCompletedSuccessfully: true, Result: true }
            : Notes.SaveError is null && (Notes.IsIdle || Notes.IsWaitingForEditor);
    }

    /// <summary>Why the app holds up the sign-out.</summary>
    public string SessionEndReason => Notes.SaveError ?? Strings[StringKey.NotesStillSaving];

    /// <summary>
    /// The last step before the process ends, once <see cref="SaveBeforeClosingAsync"/> worked or the user gave up: stores the
    /// settings and stops what Ask AI started. Takes at most <see cref="AIService.ShutdownTimeout"/> and never throws.
    /// </summary>
    public async Task StopAsync()
    {
        AI?.Settings.Close();
        await Task.WhenAll(_store.FlushAsync(), AI?.ShutdownAsync() ?? Task.CompletedTask);
    }

    /// <summary>The question for a window that cannot save what was typed.</summary>
    public ConfirmationModel AskCloseWithoutSaving(Action close) => new(
        Strings[StringKey.CloseWithoutSavingQuestion],
        Notes.SaveError ?? Strings[StringKey.EditorNotResponding],
        Strings[StringKey.CloseWithoutSaving],
        Strings[StringKey.KeepOpen],
        () =>
        {
            close();
            return Task.CompletedTask;
        });

    public void Dispose()
    {
        _closing.Cancel(); // Not disposed: the wait for the settings may still be reading the token.
        Notes.PropertyChanged -= OnNotesPropertyChanged;
        Strings.Changed -= OnLanguageChanged;
        Sidebar.NoteRequested -= OnNoteRequested;
        Trash.PropertyChanged -= OnTrashPropertyChanged;
        Updates.Dispose();
        Export.Dispose();
        Trash.Dispose();
        Sidebar.Dispose();
        Notes.Dispose();
    }

    /// <summary>
    /// Another program held the settings file at launch. As soon as it can be read, the app goes on as if it had been there from
    /// the start.
    /// </summary>
    private async Task WaitForSettingsAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (_store.State == SettingsFileState.Held)
            {
                await Task.Delay(SettingsRetryDelay, _time, cancellationToken);
                await Task.Run(_store.TryRead, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            return; // The app is closing.
        }
        Settings.Reload();
        if (_store.State == SettingsFileState.Damaged)
        {
            if (Notes.Folder is null)
            {
                Notes.CannotOpen(Settings.UnreadableText!);
            }
            return;
        }
        Updates.Reload();
        AI?.Service.Reload();
        if (Notes.Folder is null && Settings.NotesFolder is { } folder)
        {
            await Notes.OpenFolderAsync(folder);
        }
    }

    private void OnNotesPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NotesModel.SelectedNote) or nameof(NotesModel.IsLoaded))
        {
            Raise(nameof(WindowTitle));
            RaisePlaceholder();
        }
    }

    private void OnNoteRequested(object? sender, EventArgs e) => ShowNote();

    private void OnTrashPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TrashModel.IsVisible))
        {
            if (Trash.IsVisible)
            {
                _isSettingsVisible = false;
            }
            Raise(nameof(Page));
        }
    }

    private void SetSettingsVisible(bool isVisible)
    {
        if (_isSettingsVisible != isVisible)
        {
            _isSettingsVisible = isVisible;
            Raise(nameof(Page));
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => RaisePlaceholder();

    private void RaisePlaceholder()
    {
        Raise(nameof(PlaceholderTitle));
        Raise(nameof(PlaceholderText));
    }
}
