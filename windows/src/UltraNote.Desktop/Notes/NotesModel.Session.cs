using UltraNote.Core;
using UltraNote.Desktop.Editing;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Settings;

namespace UltraNote.Desktop.Notes;

/// <summary>The note in the editor: opening, saving, emptying. Everything here runs inside the queue.</summary>
public sealed partial class NotesModel
{
    private Session? _session;
    private string? _saveError;

    private enum SaveResult
    {
        Nothing,
        Saved,

        /// <summary>The file changed elsewhere: the text on screen now belongs to a copy.</summary>
        Conflict,
    }

    /// <summary>
    /// The open note has changes that could not be written, and why. Stays until a save works; the view offers
    /// <see cref="RetrySaveAsync"/> and <see cref="SaveAsNewNoteAsync"/>. Typing also tries again, and so does the model by
    /// itself (NotesModel.Retrying.cs).
    /// </summary>
    public string? SaveError
    {
        get => _saveError;
        private set
        {
            if (Set(ref _saveError, value))
            {
                StartOrStopRetrying();
            }
        }
    }

    public Task RetrySaveAsync() => Run(_ => SaveOpenNoteAsync());

    /// <summary>The way out when the file can never be written (read-only, held for good): the text goes to a new note.</summary>
    public Task SaveAsNewNoteAsync() => Run(async store =>
    {
        if (_session is not null)
        {
            await KeepAsNewNoteAsync(store, await ReadEditorAsync());
        }
    });

    private void OnEdited(object? sender, NoteEditedEventArgs edit) => Run(async _ =>
    {
        if (_session is not { } session || session.Token != edit.NoteId)
        {
            return; // Of a note that is no longer open. It was saved, or trashed, when it left.
        }
        var markdown = edit.Markdown;
        try
        {
            markdown = await ReadEditorAsync(); // Newer, when the edit had to wait for its turn.
        }
#pragma warning disable CA1031 // Whatever is wrong with the editor, the text it already sent can be saved.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
        if (markdown is null)
        {
            SaveError = _strings.Format(StringKey.SaveFailed, _strings[StringKey.ErrorEditorText]);
            return; // Tried again like any failed save.
        }
        // Not compared with the baseline: a key pressed while the note was opening is in the baseline and not on disk.
        if (markdown != session.Saved)
        {
            await SaveAsync(markdown);
        }
    });

    /// <summary>Opens another note, after saving the one on screen.</summary>
    private async Task OpenAsync(string id)
    {
        if (_store is not { } store)
        {
            return;
        }
        var selection = _selection;
        var since = _moves.Count;
        await SaveOpenNoteAsync();
        var note = await store.OpenAsync(Current(id, since));
        await SaveOpenNoteAsync(holds: true); // What was typed while the file was read. The last look at this note.
        id = Current(id, since); // Renaming a parent note renames the path of its subnotes.
        var previous = _session?.NoteId;
        await ShowAsync(id, note.Body);
        if (selection == _selection)
        {
            SelectedId = id;
        }
        RememberOpenNote();
        NoteOpened?.Invoke(this, EventArgs.Empty);
        if (previous is not null && !SamePath(previous, id))
        {
            await store.CloseAsync(previous);
        }
    }

    /// <summary>Puts a text in the editor under a new token.</summary>
    private async Task ShowAsync(string id, string body)
    {
        var token = Guid.NewGuid().ToString();
        _session = null;
        try
        {
            await LoadEditorAsync(token, body);
            // The editor may write the same text differently: only a change from here on is an edit.
            _session = new Session(token, id, body, await ReadEditorAsync());
            SaveError = null;
            _editor.IsEditable = true;
        }
        catch
        {
            _editor.IsEditable = false; // Its content is unknown: nothing typed there could be saved.
            SelectedId = null;
            throw;
        }
    }

    /// <summary>
    /// Saves the open note when its text changed. Throws <see cref="UnsavedChangesException"/> when it could not: the caller
    /// must then leave the editor alone.
    /// </summary>
    /// <param name="holds">Another text comes next: from here on the page refuses edits (NotesModel.Holding.cs).</param>
    private async Task<SaveResult> SaveOpenNoteAsync(bool holds = false)
    {
        var result = SaveResult.Nothing;
        while (_session is { } session)
        {
            var started = _time.GetTimestamp();
            var markdown = await ReadEditorAsync(holds);
            if (markdown == session.Baseline)
            {
                SaveError = null; // Also when the change that failed was undone.
            }
            else if (await SaveAsync(markdown) is var saved && result != SaveResult.Conflict)
            {
                result = saved;
            }
            if (!holds || _time.GetElapsedTime(started) < HoldRenewal)
            {
                break;
            }
        }
        return result;
    }

    private async Task<SaveResult> SaveAsync(string markdown)
    {
        if (_store is not { } store || _session is not { } session)
        {
            return SaveResult.Nothing;
        }
        if (session.NeedsCopy)
        {
            await KeepAsNewNoteAsync(store, markdown);
            return SaveResult.Conflict;
        }
        var id = session.NoteId;
        SaveOutcome outcome;
        try
        {
            outcome = await WriteAsync(store, id, markdown);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NoteStoreException)
        {
            if (markdown == session.Baseline)
            {
                session.Baseline = session.Body; // A key pressed while the note was opening: not on disk, so still to be saved.
            }
            SaveError = _strings.Format(StringKey.SaveFailed, ErrorText.For(error, _strings));
            throw new UnsavedChangesException(error);
        }
        SaveError = null;
        session.Baseline = session.Saved = session.Body = markdown;
        var result = SaveResult.Saved;
        switch (outcome)
        {
            case NoteSaved saved:
                FollowMove(id, saved.Note.Id);
                break;
            case NoteConflict conflict:
                await store.CloseAsync(id);
                Adopt(conflict.Copy);
                Message = _strings.Format(StringKey.ConflictSavedAs, conflict.Original.Title, conflict.Copy.Id);
                result = SaveResult.Conflict;
                break;
        }
        await TryReloadListAsync(store);
        return result;
    }

    /// <summary>
    /// A note deleted elsewhere while it was being edited is written again, and so is its folder when that is gone too.
    /// </summary>
    private static async Task<SaveOutcome> WriteAsync(NoteStore store, string id, string markdown)
    {
        try
        {
            return await store.SaveAsync(id, markdown);
        }
        catch (DirectoryNotFoundException)
        {
            await Task.Run(() => Directory.CreateDirectory(Path.Combine(store.Folder, NotePath.Parent(id))));
            return await store.SaveAsync(id, markdown);
        }
    }

    /// <summary>Writes the text on screen to a new note next to the open one, which keeps what is on disk.</summary>
    private async Task KeepAsNewNoteAsync(NoteStore store, string markdown)
    {
        if (_session is not { } session)
        {
            return;
        }
        var original = Find(session.NoteId);
        var header = original is { } note ? FrontMatter.Split(note.Markdown).Header : "";
        try
        {
            var copy = await store.CreateAsync(header + markdown, NotePath.Parent(session.NoteId));
            await store.CloseAsync(session.NoteId);
            session.Baseline = session.Saved = session.Body = markdown;
            Adopt(copy);
            SaveError = null;
            if (session.NeedsCopy)
            {
                session.NeedsCopy = false;
                Message = _strings.Format(StringKey.ConflictSavedAs, original?.Title ?? copy.Title, copy.Id);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NoteStoreException)
        {
            SaveError = _strings.Format(StringKey.SaveFailed, ErrorText.For(error, _strings));
            throw new UnsavedChangesException(error);
        }
        await TryReloadListAsync(store);
    }

    /// <summary>The text on screen belongs to another file from now on.</summary>
    private void Adopt(Note copy)
    {
        if (_session is not { } session)
        {
            return;
        }
        if (_selectedId is { } selected && SamePath(selected, session.NoteId))
        {
            SelectedId = copy.Id; // Not when the user already clicked another note.
        }
        session.NoteId = copy.Id;
        RememberOpenNote();
    }

    private async Task OpenOrClearAsync(string? id)
    {
        try
        {
            if (id is not null)
            {
                await OpenAsync(id);
            }
        }
        finally
        {
            if (_session is null)
            {
                await ClearEditorAsync();
            }
        }
    }

    /// <summary>Empties and locks the editor. The new token makes any late edit stale.</summary>
    private async Task ClearEditorAsync()
    {
        var previous = _session?.NoteId;
        _session = null;
        _editor.IsEditable = false;
        SelectedId = null;
        SaveError = null;
        if (previous is not null && _store is { } store)
        {
            await store.CloseAsync(previous);
        }
        try
        {
            await LoadEditorAsync(Guid.NewGuid().ToString(), "");
        }
#pragma warning disable CA1031 // The view hides an editor that is not editable, so nothing stays visible either way.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    private void RememberOpenNote()
    {
        if (_store is { } store && _session is { } session)
        {
            var path = Path.Combine(store.Folder, session.NoteId.Replace('/', Path.DirectorySeparatorChar));
            _settings.Set(SettingKeys.LastOpenNote, path);
        }
    }

    /// <summary>The note in the editor.</summary>
    /// <param name="token">What the editor knows it by.</param>
    /// <param name="body">The text on disk, as this model last read or wrote it.</param>
    /// <param name="baseline">What the editor returned right after the last load or save: anything else is an unsaved edit.</param>
    private sealed class Session(string token, string noteId, string body, string baseline)
    {
        public string Token { get; } = token;

        public string NoteId { get; set; } = noteId;

        public string Body { get; set; } = body;

        public string Baseline { get; set; } = baseline;

        /// <summary>The last text written; <c>null</c> since the note was loaded.</summary>
        public string? Saved { get; set; }

        /// <summary>
        /// The file has text that was never on screen, and the store already took it as the base for conflict checks: what was
        /// typed must go to another file, also when that fails at first.
        /// </summary>
        public bool NeedsCopy { get; set; }
    }

    /// <summary>The open note could not be saved, which stops whatever would have replaced it.</summary>
    private sealed class UnsavedChangesException(Exception inner) : Exception(inner.Message, inner);
}
