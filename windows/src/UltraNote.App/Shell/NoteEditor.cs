using UltraNote.App.Editing;
using UltraNote.Bridge;
using UltraNote.Desktop.Editing;

namespace UltraNote.App.Shell;

/// <summary>The editor controller as the models see it.</summary>
internal sealed class NoteEditor : INoteEditor
{
    private readonly EditorController _controller;

    public NoteEditor(EditorController controller)
    {
        _controller = controller;
        controller.ContentChanged += change => Edited?.Invoke(this, new NoteEditedEventArgs(change.NoteId, change.Markdown));
        controller.UnreadableEdit += noteId => Edited?.Invoke(this, new NoteEditedEventArgs(noteId, null));
    }

    public event EventHandler<NoteEditedEventArgs>? Edited;

    /// <summary>The page is about to get another document.</summary>
    public event Action? DocumentReplaced;

    public bool IsEditable
    {
        get => _controller.View.IsPageVisible;
        set => _controller.View.IsPageVisible = value;
    }

    public Task SetNoteAsync(string noteId, string markdown) => CallAsync(async () =>
    {
        DocumentReplaced?.Invoke();
        await _controller.SetNoteAsync(noteId, markdown);
        return true;
    });

    public Task<string> GetMarkdownAsync(bool holds = false) => CallAsync(async () =>
    {
        try
        {
            return await _controller.GetMarkdownAsync(holds);
        }
        catch (EditorException) when (IsGone && _controller.LastMarkdown is not null)
        {
            // The page is gone for good. What it last sent is all there is: it can still be saved.
            return _controller.LastMarkdown;
        }
        catch (EditorException exception) when (exception.Error == EditorError.UnexpectedResult)
        {
            throw new EditorTextException(exception.Message, exception);
        }
    });

    public Task ReleaseHoldAsync() => CallAsync(async () =>
    {
        await _controller.ReleaseHoldAsync();
        return true;
    });

    public Task FocusAsync() => _controller.FocusAsync();

    public Task<bool> RunCommandAsync(string name) => CallAsync(() => _controller.RunCommandAsync(new EditorCommand(name)));

    public Task<bool> InsertImageAsync(string path, EditorPosition? at = null) =>
        CallAsync(() => _controller.InsertImageAsync(path, at is { } point ? new EditorPoint(point.X, point.Y) : null));

    public Task<bool> FindAsync(string text, bool backwards = false) => _controller.FindAsync(text, backwards);

    private bool IsGone => _controller.State is EditorState.Failed or EditorState.RuntimeMissing;

    private async Task<T> CallAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (EditorException exception) when (exception.Error is not (EditorError.CallTimedOut or EditorError.ScriptFailed or EditorError.UnexpectedResult))
        {
            throw new EditorUnavailableException(exception.Message, exception);
        }
    }
}
