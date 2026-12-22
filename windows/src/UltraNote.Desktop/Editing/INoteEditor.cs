namespace UltraNote.Desktop.Editing;

/// <summary>An edit, reported by the page 300 ms after the last keystroke.</summary>
/// <param name="noteId">The token given to <see cref="INoteEditor.SetNoteAsync"/> for the text it belongs to.</param>
/// <param name="markdown"><c>null</c>: there was an edit, but its text cannot be used.</param>
public sealed class NoteEditedEventArgs(string noteId, string? markdown) : EventArgs
{
    public string NoteId { get; } = noteId;

    public string? Markdown { get; } = markdown;
}

/// <summary>A point in the editor view, in effective pixels from its top left corner.</summary>
public readonly record struct EditorPosition(double X, double Y);

/// <summary>
/// The editor cannot be used now (its process keeps dying, WebView2 is missing), and its own view already says so.
/// </summary>
public sealed class EditorUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The editor answered with something that is not a text. The document in it may hold unsaved changes.</summary>
public sealed class EditorTextException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The editor as the models see it: the operations of the Mac's <c>EditorController</c>. The view implements it over the web
/// view. Everything is called, and every event raised, on the UI thread. A call that cannot be done throws,
/// <see cref="EditorUnavailableException"/> when the view already tells the user.
/// </summary>
public interface INoteEditor
{
    /// <summary>The page's <c>contentChanged</c>.</summary>
    event EventHandler<NoteEditedEventArgs>? Edited;

    /// <summary>
    /// Whether there is a note to type in. While <c>false</c> the view hides the page and gives it no input. The model sets it.
    /// </summary>
    bool IsEditable { get; set; }

    /// <summary>
    /// Replaces the document and its undo history, without raising <see cref="Edited"/>. Also how the editor is emptied: a new
    /// token and no text. Ends a hold.
    /// </summary>
    Task SetNoteAsync(string noteId, string markdown);

    /// <summary>
    /// The current document, the last keystrokes included. With <paramref name="holds"/> the editor refuses every edit from that
    /// very moment until <see cref="SetNoteAsync"/>, <see cref="ReleaseHoldAsync"/> or 10 s later; holding again starts the 10 s
    /// again. Throws <see cref="EditorTextException"/> when the answer cannot be used.
    /// </summary>
    Task<string> GetMarkdownAsync(bool holds = false);

    /// <summary>Lets the user edit again. Harmless without a hold.</summary>
    Task ReleaseHoldAsync();

    Task FocusAsync();

    /// <summary>Runs an editor command by its bridge name (<c>bold</c>). Returns whether it applied.</summary>
    Task<bool> RunCommandAsync(string name);

    /// <summary>Inserts an <c>attachments/&lt;file&gt;</c> image at the selection, or under a point. Returns whether it did.</summary>
    Task<bool> InsertImageAsync(string path, EditorPosition? at = null);

    /// <summary>Selects and marks the next match, wrapping around. Returns whether there is one. An empty text removes the mark.</summary>
    Task<bool> FindAsync(string text, bool backwards = false);
}
