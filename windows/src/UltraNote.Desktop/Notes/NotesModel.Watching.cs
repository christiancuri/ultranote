using UltraNote.Core;

namespace UltraNote.Desktop.Notes;

/// <summary>Changes made outside the app: another editor, File Explorer, a sync tool.</summary>
public sealed partial class NotesModel
{
    private FolderWatcher? _watcher;
    private bool _isRefreshQueued;

    /// <summary>False in tests that call <see cref="RefreshAsync"/> themselves.</summary>
    private readonly bool _isWatching;

    /// <summary>
    /// Reads the folder again. The open note is loaded again when it has no unsaved edits; with unsaved edits they go to a
    /// conflict copy and the file on disk stays.
    /// </summary>
    public Task RefreshAsync()
    {
        if (_isRefreshQueued)
        {
            return _queue.Run(() => Task.CompletedTask); // One that has not started sees this change too.
        }
        _isRefreshQueued = true;
        return Enqueue(async () =>
        {
            _isRefreshQueued = false;
            if (_store is { } store)
            {
                await ReloadListAsync(store);
                await FollowOpenFileAsync(store);
            }
        });
    }

    private void StartWatching(string folder)
    {
        if (!_isWatching)
        {
            return;
        }
        _watcher = new FolderWatcher(folder);
        _watcher.Changed += OnFolderChanged;
        _watcher.Start(); // False: not there now, it waits for it.
    }

    private void StopWatching()
    {
        if (_watcher is { } watcher)
        {
            watcher.Changed -= OnFolderChanged;
            watcher.Dispose();
            _watcher = null;
        }
    }

    /// <summary>On a thread pool thread.</summary>
    private void OnFolderChanged(object? sender, EventArgs e) => _uiThread.Post(
        _ =>
        {
            if (ReferenceEquals(sender, _watcher))
            {
                _ = RefreshAsync();
            }
        },
        null);

    private async Task FollowOpenFileAsync(NoteStore store)
    {
        if (_session is not { } session)
        {
            return;
        }
        switch (await store.GetDiskStateAsync(session.NoteId))
        {
            case DiskMissing:
                // Deleted or moved away. Unsaved edits write it again with the next save.
                if (await ReadEditorAsync(holds: true) == session.Baseline)
                {
                    _session = null;
                    await store.CloseAsync(session.NoteId);
                    await OpenOrClearAsync(_notes.Count > 0 ? _notes[0].Id : null);
                }
                break;
            case DiskChanged changed:
                await LoadAgainAsync(store, session, changed.Note.Body);
                break;
        }
    }

    private async Task LoadAgainAsync(NoteStore store, Session session, string body)
    {
        var id = session.NoteId;
        // The text did not change (tags, line endings, a sync tool): the cursor stays where it is.
        if (body != session.Body)
        {
            var markdown = await ReadEditorAsync(holds: true);
            if (markdown != session.Baseline)
            {
                await SaveAsync(markdown); // The store sees that the file changed and writes a conflict copy.
                return;
            }
            await ShowAsync(id, body);
        }
        // From here on a save is compared with this version. The file can have changed once more in between.
        var note = await store.OpenAsync(id);
        if (note.Body == body || _session is not { } current)
        {
            return;
        }
        var typed = await ReadEditorAsync(holds: true);
        if (typed != current.Baseline)
        {
            current.NeedsCopy = true;
            await KeepAsNewNoteAsync(store, typed);
        }
        else
        {
            await ShowAsync(id, note.Body);
        }
    }
}
