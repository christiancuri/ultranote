using UltraNote.Desktop.Editing;
using UltraNote.Desktop.Localization;

namespace UltraNote.Desktop.Notes;

/// <summary>
/// The edit hold. Between the last read of the open note and the arrival of the next text, a key would change a text that
/// nobody reads again. So that last read also makes the page refuse edits, until another text is loaded or the hold is released.
/// A key is then either saved in its note or visibly refused.
/// <para>Commands after which the user expects to type somewhere else (new note, Trash, another folder) hold from the moment they
/// are asked for, not from their turn in the queue.</para>
/// </summary>
public sealed partial class NotesModel
{
    /// <summary>The page ends a hold by itself after 10 s. Work that took longer than this holds, and reads, again.</summary>
    private static readonly TimeSpan HoldRenewal = TimeSpan.FromSeconds(5);

    private bool _isHeld;

    /// <summary>Commands that asked for a hold and still wait for their turn.</summary>
    private int _waitingHolds;
    private int _editorCalls;

    /// <summary>The operation that is running waits for the page, not for the disk.</summary>
    public bool IsWaitingForEditor => _editorCalls > 0;

    /// <summary>Nothing is running or waiting.</summary>
    public bool IsIdle => _queue.IsIdle;

    /// <summary>For an exit that was given up after <see cref="FlushAsync"/> left the page held.</summary>
    public Task ReleaseHoldAsync() => Enqueue(() =>
    {
        _isHeld = true;
        return Task.CompletedTask; // The end of every operation releases it.
    });

    /// <summary>Queues an operation. A hold it leaves behind, on any path, is released at its end.</summary>
    private Task Enqueue(Func<Task> operation, bool holdsNow = false)
    {
        _queue.VerifyThread();
        if (holdsNow)
        {
            _waitingHolds++;
            _ = TryHoldAsync();
        }
        return _queue.Run(async () =>
        {
            if (holdsNow)
            {
                _waitingHolds--;
            }
            try
            {
                await operation();
            }
            finally
            {
                await SettleHoldAsync();
            }
        });
    }

    /// <summary>The text of the editor. With <paramref name="holds"/>, the last one it gives before another text is loaded.</summary>
    private async Task<string> ReadEditorAsync(bool holds = false)
    {
        _isHeld |= holds;
        _editorCalls++;
        try
        {
            return await _editor.GetMarkdownAsync(holds);
        }
        catch (EditorTextException error) when (_session is not null)
        {
            SaveError = _strings.Format(StringKey.SaveFailed, _strings[StringKey.ErrorEditorText]);
            throw new UnsavedChangesException(error);
        }
        finally
        {
            _editorCalls--;
        }
    }

    /// <summary>Loads a text, which ends a hold.</summary>
    private async Task LoadEditorAsync(string token, string markdown)
    {
        _editorCalls++;
        try
        {
            await _editor.SetNoteAsync(token, markdown);
            _isHeld = false;
        }
        finally
        {
            _editorCalls--;
        }
    }

    private async Task SettleHoldAsync()
    {
        if (_waitingHolds > 0)
        {
            if (!_isHeld && _session is not null)
            {
                await TryHoldAsync(); // This operation loaded another text; the next command is not about that one either.
            }
            return;
        }
        if (_isHeld)
        {
            _isHeld = false;
            await TryAsync(_editor.ReleaseHoldAsync);
        }
    }

    private Task TryHoldAsync()
    {
        _isHeld = true;
        return TryAsync(() => _editor.GetMarkdownAsync(holds: true));
    }

    /// <summary>A page that does not answer holds nothing, and ends a hold by itself.</summary>
    private static async Task TryAsync(Func<Task> call)
    {
        try
        {
            await call();
        }
#pragma warning disable CA1031 // The operation itself talks to the page too, and reports what is wrong with it.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }
}
