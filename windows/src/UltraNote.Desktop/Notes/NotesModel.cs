using UltraNote.Core;
using UltraNote.Desktop.Editing;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Storage;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Notes;

/// <summary>A note or folder that moved or was renamed; everything inside it moved with it (see <see cref="NoteTree.Remap"/>).</summary>
public sealed class ItemMovedEventArgs(string oldPath, string newPath) : EventArgs
{
    public string OldPath { get; } = oldPath;

    public string NewPath { get; } = newPath;
}

/// <summary>
/// The notes folder and the note open in the editor.
/// <para><b>Threading.</b> Used from the UI thread only. Disk work runs in the background and is awaited. Every operation that
/// touches the store or the editor goes through one queue and runs alone, so saves, switches and external reloads never
/// interleave. While an operation waits its turn the user can go on: it holds paths as they were when it was asked for, and
/// follows the renames that happened since (<see cref="Current"/>).</para>
/// <para><b>Nothing typed is lost.</b> The open note is saved before anything takes it out of the editor; when that fails the
/// operation stops, the text stays on screen and <see cref="SaveError"/> says why.</para>
/// <para>The editor knows each opened note by a fresh token, not by its path: the file is renamed when the title changes, and a
/// late edit of a note that is no longer open (switched away, trashed) is recognized by its token and dropped.</para>
/// </summary>
public sealed partial class NotesModel : ObservableObject, IDisposable
{
    private readonly INoteEditor _editor;
    private readonly SettingsStore _settings;
    private readonly Strings _strings;
    private readonly TimeProvider _time;
    private readonly SynchronizationContext _uiThread;
    private readonly UiQueue _queue;

    /// <summary>Every move so far, oldest first: how a waiting operation finds an item that was renamed meanwhile.</summary>
    private readonly List<(string Old, string New)> _moves = [];

    private NoteStore? _store;
    private int _selection;
    private IReadOnlyList<Note> _notes = [];
    private IReadOnlyList<string> _folders = [];
    private string? _selectedId;
    private string? _message;
    private string? _loadError;
    private bool _isLoaded;

    /// <param name="watchesFolder">False only in tests that call <see cref="RefreshAsync"/> themselves.</param>
    public NotesModel(INoteEditor editor, SettingsStore settings, Strings strings, TimeProvider? time = null, bool watchesFolder = true)
    {
        _isWatching = watchesFolder;
        _editor = editor;
        _settings = settings;
        _strings = strings;
        _time = time ?? TimeProvider.System;
        _uiThread = SynchronizationContext.Current ?? throw new InvalidOperationException("Create the models on the UI thread.");
        _queue = new UiQueue(OnError);
        _editor.IsEditable = false;
        _editor.Edited += OnEdited;
    }

    /// <summary><see cref="Notes"/> or <see cref="Folders"/> changed. Raised once for both.</summary>
    public event EventHandler? ListChanged;

    /// <summary>Raised before the list that shows the new path.</summary>
    public event EventHandler<ItemMovedEventArgs>? ItemMoved;

    /// <summary>Another note was opened: <see cref="SelectedId"/>.</summary>
    public event EventHandler? NoteOpened;

    /// <summary>
    /// <see cref="Folder"/> changed; no note of it is open yet. The view serves the page's <c>attachments/</c> from
    /// the new folder.
    /// </summary>
    public event EventHandler? FolderChanged;

    /// <summary>The full path of the notes folder; <c>null</c> before the first one opened.</summary>
    public string? Folder => _store?.Folder;

    /// <summary>Every note, most recently modified first.</summary>
    public IReadOnlyList<Note> Notes => _notes;

    /// <summary>Every folder's relative path.</summary>
    public IReadOnlyList<string> Folders => _folders;

    /// <summary>The list was read at least once.</summary>
    public bool IsLoaded
    {
        get => _isLoaded;
        private set => Set(ref _isLoaded, value);
    }

    /// <summary>The note open in the editor, or on its way there.</summary>
    public string? SelectedId
    {
        get => _selectedId;
        private set
        {
            if (Set(ref _selectedId, value))
            {
                Raise(nameof(SelectedNote));
            }
        }
    }

    public Note? SelectedNote => Find(_selectedId);

    /// <summary>Something the user has to read once (an error, a conflict copy). The view shows it and sets it to <c>null</c>.</summary>
    public string? Message
    {
        get => _message;
        set => Set(ref _message, value);
    }

    /// <summary>Why no notes folder is open: it could not be read at launch. Settings can choose another one.</summary>
    public string? LoadError
    {
        get => _loadError;
        private set => Set(ref _loadError, value);
    }

    public Note? Find(string? id) => id is null ? null : _notes.FirstOrDefault(note => SamePath(note.Id, id));

    // Lifecycle

    /// <summary>
    /// Opens a notes folder (created when missing) and the last open note, or the most recent one. When another folder is open,
    /// saves its note first. Returns <c>false</c>, with everything as it was, when the folder cannot be read or the open note
    /// cannot be saved.
    /// </summary>
    public async Task<bool> OpenFolderAsync(string folder)
    {
        var isOpen = false;
        await Enqueue(holdsNow: _session is not null, operation: async () =>
        {
            NoteStore store;
            IReadOnlyList<Note> notes;
            IReadOnlyList<string> folders;
            try
            {
                store = new NoteStore(folder);
                if (Folder is { } current && SamePath(current, store.Folder))
                {
                    isOpen = true;
                    return;
                }
                await store.PrepareAsync();
                notes = await store.ListAsync();
                folders = await store.FoldersAsync();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                var text = _strings.Format(StringKey.FolderCouldNotOpen, ErrorText.For(error, _strings));
                if (_store is null)
                {
                    LoadError = text;
                }
                else
                {
                    Message = text;
                }
                return;
            }
            await SaveOpenNoteAsync(holds: true);
            if (_store is not null) // At launch there is nothing to empty, and the page may still be loading.
            {
                await ClearEditorAsync();
            }
            StopWatching();
            _store = store;
            isOpen = true;
            LoadError = null;
            TrashedNotes = [];
            Raise(nameof(Folder));
            FolderChanged?.Invoke(this, EventArgs.Empty);
            SetList(notes, folders);
            IsLoaded = true;
            StartWatching(store.Folder);
            await ReloadTrashAsync();
            StartTrashPurging();
            await OpenLastNoteAsync();
        });
        return isOpen;
    }

    /// <summary>No folder can be opened yet, for a reason outside this model: it shows where the notes would be.</summary>
    internal void CannotOpen(string reason) => LoadError = _store is null ? reason : null;

    /// <summary>
    /// The editor works again after it had failed for good. When that took the open note with it, opens the last one again.
    /// </summary>
    public Task ReopenAsync() => Run(_ => _session is null ? OpenLastNoteAsync() : Task.CompletedTask);

    /// <summary>The note open the last time, else the most recent one.</summary>
    private async Task OpenLastNoteAsync()
    {
        var last = _settings.GetString(SettingKeys.LastOpenNote);
        if ((_notes.FirstOrDefault(note => last is not null && SamePath(note.Path, last)) ?? (_notes.Count > 0 ? _notes[0] : null)) is { } note)
        {
            await OpenAsync(note.Id);
        }
    }

    /// <summary>
    /// Saves what was typed. Returns whether everything is on disk: <c>false</c> means that closing now would lose text.
    /// </summary>
    /// <param name="isFinal">
    /// The window closes next: when it worked, the page goes on refusing edits, or <see cref="ReleaseHoldAsync"/> ends that.
    /// </param>
    public async Task<bool> FlushAsync(bool isFinal = false)
    {
        var isSaved = false;
        await Enqueue(async () =>
        {
            await SaveOpenNoteAsync(holds: isFinal);
            isSaved = true;
            _isHeld = false; // Nothing to release at the end.
        });
        return isSaved;
    }

    /// <summary>Waits for every operation asked for so far.</summary>
    public Task WhenIdleAsync() => _queue.Run(() => Task.CompletedTask);

    /// <summary>Stops watching the folder. Call <see cref="FlushAsync"/> first.</summary>
    public void Dispose()
    {
        _editor.Edited -= OnEdited;
        StopWatching();
        StopRetrying();
        _purging?.Cancel();
        _purging?.Dispose();
        _purging = null;
    }

    // Notes

    /// <summary>
    /// Opens a note. Clicks faster than the disk are fine: only the last one opens. <paramref name="focusEditor"/>: false while
    /// the user walks through the list with the arrow keys.
    /// </summary>
    public Task SelectAsync(string id, bool focusEditor = true)
    {
        var request = ++_selection;
        var since = _moves.Count;
        SelectedId = id;
        return Run(async store =>
        {
            if (request != _selection)
            {
                return;
            }
            try
            {
                var target = Current(id, since);
                if (_session is null || !SamePath(_session.NoteId, target))
                {
                    await OpenAsync(target);
                }
                if (focusEditor)
                {
                    await _editor.FocusAsync();
                }
            }
            catch (Exception error)
            {
                if (request == _selection)
                {
                    SelectedId = _session?.NoteId; // What the editor still shows.
                }
                if (error is NoteNotFoundException)
                {
                    await TryReloadListAsync(store);
                }
                throw;
            }
        });
    }

    /// <summary>Creates a note in a folder (<c>""</c> for the top level) and opens it for typing. Returns its id.</summary>
    public Task<string?> NewNoteAsync(string folder = "") =>
        CreateAsync(folder, (store, path) => store.CreateAsync("", path));

    /// <summary>Creates a note under another one and opens it for typing. Returns its id.</summary>
    public Task<string?> NewSubnoteAsync(string noteId) =>
        CreateAsync(noteId, (store, path) => store.CreateChildAsync(path));

    /// <summary>Moves a note, with its subnotes, to the Trash.</summary>
    public Task TrashNoteAsync(string id) => TrashAsync(id, (store, path) => store.TrashAsync(path, _time.GetUtcNow()));

    /// <summary>Replaces a note's tags: only its front matter, the text in the editor is not touched.</summary>
    public Task SetTagsAsync(string id, IReadOnlyList<string> tags)
    {
        var since = _moves.Count;
        return Run(async store =>
        {
            await store.SetTagsAsync(Current(id, since), tags);
            await ReloadListAsync(store);
        });
    }

    private async Task<string?> CreateAsync(string place, Func<NoteStore, string, Task<Note>> create)
    {
        _selection++; // The new note wins over a click still waiting.
        var since = _moves.Count;
        string? id = null;
        await Run(holdsNow: _session is not null, operation: async store =>
        {
            await SaveOpenNoteAsync(holds: true);
            var note = await create(store, Current(place, since));
            await ReloadListAsync(store);
            await OpenAsync(note.Id);
            id = note.Id;
            await _editor.FocusAsync();
        });
        return id;
    }

    /// <summary>
    /// Moves an item to the Trash. When the open note is in it, saves that note first (the Trash gets the last keystrokes) and
    /// then opens a neighbour or empties the editor: no trashed text stays on screen, and its late edits have no session to
    /// save to.
    /// </summary>
    private Task TrashAsync(string item, Func<NoteStore, string, Task> trash)
    {
        var since = _moves.Count;
        return Run(holdsNow: IsOpenInside(item), operation: async store =>
        {
            if (IsOpenInside(Current(item, since)) && await SaveOpenNoteAsync(holds: true) == SaveResult.Conflict)
            {
                return; // The file holds text the user has not seen. The message says so.
            }
            var path = Current(item, since);
            var wasOpen = IsOpenInside(path);
            var next = NeighbourOf(path);
            await trash(store, path);
            if (wasOpen)
            {
                _session = null;
            }
            try
            {
                await ReloadListAsync(store);
                await ReloadTrashAsync();
            }
            finally
            {
                if (wasOpen)
                {
                    await OpenOrClearAsync(next);
                }
            }
        });
    }

    /// <summary>The note that takes the place of a removed one in the list: the next, else the previous.</summary>
    private string? NeighbourOf(string path)
    {
        var index = _notes.TakeWhile(note => !IsInside(note.Id, path)).Count();
        var rest = _notes.Where(note => !IsInside(note.Id, path)).ToList();
        return rest.Count == 0 ? null : rest[Math.Min(index, rest.Count - 1)].Id;
    }

    // Queue

    /// <summary>
    /// Queues an operation on the folder open now. It is dropped when another folder is open by the time it runs: its paths
    /// mean nothing there.
    /// </summary>
    /// <param name="holdsNow">The page refuses edits from now on, not from the operation's turn on (NotesModel.Holding.cs).</param>
    private Task Run(Func<NoteStore, Task> operation, bool holdsNow = false)
    {
        _queue.VerifyThread();
        return _store is not { } store
            ? Task.CompletedTask
            : Enqueue(() => ReferenceEquals(store, _store) ? operation(store) : Task.CompletedTask, holdsNow);
    }

    private void OnError(Exception error)
    {
        // SaveError shows the first; the editor's own view says the second.
        if (error is not (UnsavedChangesException or EditorUnavailableException))
        {
            Message = ErrorText.For(error, _strings);
        }
    }

    private async Task ReloadListAsync(NoteStore store)
    {
        var notes = await store.ListAsync();
        SetList(notes, await store.FoldersAsync());
    }

    /// <summary>After a change that worked: a list that cannot be read now is read again on the next change.</summary>
    private async Task TryReloadListAsync(NoteStore store)
    {
        try
        {
            await ReloadListAsync(store);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The list stays as it was.
        }
    }

    private void SetList(IReadOnlyList<Note> notes, IReadOnlyList<string> folders)
    {
        if (_notes.SequenceEqual(notes) && _folders.SequenceEqual(folders))
        {
            return;
        }
        _notes = notes;
        _folders = folders;
        Raise(nameof(Notes));
        Raise(nameof(Folders));
        Raise(nameof(SelectedNote));
        ListChanged?.Invoke(this, EventArgs.Empty);
    }

    // Paths

    /// <summary>Where the item that was at <paramref name="path"/> after <paramref name="since"/> moves is now.</summary>
    private string Current(string path, int since) =>
        _moves.Skip(since).Aggregate(path, (current, move) => NoteTree.Remap(current, move.Old, move.New));

    /// <summary>Follows a move in everything that holds a path.</summary>
    private void FollowMove(string oldPath, string newPath)
    {
        if (oldPath == newPath)
        {
            return;
        }
        _moves.Add((oldPath, newPath));
        if (_session is { } session)
        {
            session.NoteId = NoteTree.Remap(session.NoteId, oldPath, newPath);
            RememberOpenNote();
        }
        if (_selectedId is { } selected)
        {
            SelectedId = NoteTree.Remap(selected, oldPath, newPath);
        }
        ItemMoved?.Invoke(this, new ItemMovedEventArgs(oldPath, newPath));
    }

    private bool IsOpenInside(string path) => _session is { } session && IsInside(session.NoteId, path);

    /// <summary>Whether a note is the item at <paramref name="path"/> (a note or a folder) or inside it.</summary>
    private static bool IsInside(string noteId, string path) => NotePath.IsSameOrInside(NotePath.Stem(noteId), NotePath.Stem(path));

    private static bool SamePath(string left, string right) => NotePath.Comparer.Equals(left, right);
}
