using UltraNote.Desktop.Editing;

namespace UltraNote.Desktop.Tests.Support;

/// <summary>
/// An editor that follows the page's rules: an edit is reported 300 ms after the last key, loading a note forgets an edit that
/// was waiting, and calls answer later, never inside the call.
/// </summary>
internal sealed class FakeEditor(TimeProvider time) : INoteEditor
{
    private ITimer? _debounce;

    public event EventHandler<NoteEditedEventArgs>? Edited;

    public bool IsEditable { get; set; }

    public string Token { get; private set; } = "";

    public string Text { get; private set; } = "";

    /// <summary>Everything typed that was not refused.</summary>
    public List<string> Typed { get; } = [];

    /// <summary>The texts loaded, in order.</summary>
    public List<string> Loaded { get; } = [];

    public List<string> Commands { get; } = [];

    public List<(string Path, EditorPosition? At)> Images { get; } = [];

    public List<(string Text, bool Backwards)> Searches { get; } = [];

    public string FindableText { get; set; } = "";

    public int FocusCount { get; private set; }

    /// <summary>Every call fails while set.</summary>
    public bool IsBroken { get; set; }

    /// <summary>Every call fails as when the editor's view shows a message.</summary>
    public bool Unavailable { get; set; }

    /// <summary>The page refuses edits.</summary>
    public bool IsHeld { get; private set; }

    /// <summary>Runs once, as soon as the page is held.</summary>
    public Action? WhenHeld { get; set; }

    /// <summary>What the user tried to type meanwhile. It never showed up.</summary>
    public List<string> Refused { get; } = [];

    /// <summary>The page answers with something that is not a text.</summary>
    public bool HasUnusableText { get; set; }

    /// <summary>Reading waits for it.</summary>
    public Task Answer { get; set; } = Task.CompletedTask;

    /// <summary>Loading waits for it.</summary>
    public Task Ready { get; set; } = Task.CompletedTask;

    /// <summary>Runs once, right after the next <see cref="GetMarkdownAsync"/> took the text.</summary>
    public Action? AfterNextGet { get; set; }

    /// <summary>Runs once, right after the next note was loaded.</summary>
    public Action? AfterNextLoad { get; set; }

    /// <summary>How the page writes a Markdown text itself.</summary>
    public Func<string, string> Normalize { get; set; } = text => text;

    /// <summary>The user types: the whole new text.</summary>
    public void Type(string text)
    {
        Assert.True(IsEditable, "Typing in a locked editor.");
        if (IsHeld)
        {
            Refused.Add(text);
            return;
        }
        Text = text;
        Typed.Add(text);
        _debounce?.Dispose();
        _debounce = time.CreateTimer(_ => Report(), null, TimeSpan.FromMilliseconds(300), Timeout.InfiniteTimeSpan);
    }

    /// <summary>An edit message that was already on its way.</summary>
    public void Send(string token, string? text) => Edited?.Invoke(this, new NoteEditedEventArgs(token, text));

    public async Task SetNoteAsync(string noteId, string markdown)
    {
        await Task.Yield();
        await Ready;
        ThrowIfBroken();
        _debounce?.Dispose();
        _debounce = null;
        IsHeld = false;
        Token = noteId;
        Text = Normalize(markdown);
        Loaded.Add(markdown);
        var after = AfterNextLoad;
        AfterNextLoad = null;
        after?.Invoke();
    }

    public Task ReleaseHoldAsync()
    {
        ThrowIfBroken();
        IsHeld = false;
        return Task.CompletedTask;
    }

    public async Task<string> GetMarkdownAsync(bool holds = false)
    {
        await Task.Yield();
        await Answer;
        ThrowIfBroken();
        IsHeld |= holds;
        if (holds && WhenHeld is { } whenHeld)
        {
            WhenHeld = null;
            whenHeld();
        }
        if (HasUnusableText)
        {
            throw new EditorTextException("Half an emoji.");
        }
        var text = Text;
        var after = AfterNextGet;
        AfterNextGet = null;
        after?.Invoke();
        return text;
    }

    public Task FocusAsync()
    {
        FocusCount++;
        return Task.CompletedTask;
    }

    public Task<bool> RunCommandAsync(string name)
    {
        ThrowIfBroken();
        Commands.Add(name);
        return Task.FromResult(true);
    }

    public Task<bool> InsertImageAsync(string path, EditorPosition? at = null)
    {
        Images.Add((path, at));
        return Task.FromResult(true);
    }

    public Task<bool> FindAsync(string text, bool backwards = false)
    {
        Searches.Add((text, backwards));
        return Task.FromResult(FindableText.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    private void Report()
    {
        _debounce = null;
        Send(Token, Text);
    }

    private void ThrowIfBroken()
    {
        if (Unavailable)
        {
            throw new EditorUnavailableException("The editor stopped.");
        }
        if (IsBroken)
        {
            throw new InvalidOperationException("The editor is gone.");
        }
    }
}
