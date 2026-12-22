using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using UltraNote.Bridge;
using UltraNote.Desktop.AI;
using UltraNote.Desktop.Localization;

namespace UltraNote.App.Editing;

public enum EditorState
{
    /// <summary><see cref="EditorController.LoadAsync"/> was not called yet.</summary>
    Idle,
    Loading,

    /// <summary>The web process died; the page is coming back with its last note.</summary>
    Recovering,
    Ready,

    /// <summary>Loading failed, or the web process kept dying. The view offers "Try again".</summary>
    Failed,

    /// <summary>WebView2 is not installed. The view says so and links to the installer.</summary>
    RuntimeMissing,
}

/// <summary>
/// The editor as an async C# API over the bridge contract. Put <see cref="View"/> in a window, then:
/// <code>
/// var editor = new EditorController(new() { Environment = webViews, Resources = new(bundle, attachments) });
/// await Task.WhenAll(editor.LoadAsync(), editor.SetNoteAsync("a.md", "# Hello"));
/// </code>
/// Started together, the note is there from the first frame, and it comes back when a failed load is tried again.
/// UI thread only. Operations called while the page loads or recovers wait for it. If the web process dies, the editor comes
/// back by itself with the last Markdown it had (at most the last 300 ms of typing are lost, and the undo history).
/// </summary>
public sealed partial class EditorController : IAIPage, IDisposable
{
    public sealed record Configuration
    {
        public required WebViewEnvironment Environment { get; init; }

        /// <summary>The editor bundle and the attachments folder.</summary>
        public required EditorResourceResolver Resources { get; init; }

        public EditorAppearance Appearance { get; init; } = new(EditorTheme.System);

        /// <summary>The app's texts, for the context menu and the messages without a page.</summary>
        public required Strings Strings { get; init; }

        /// <summary>The keys the page hands over; see <see cref="ShortcutPressed"/>.</summary>
        public IReadOnlyList<AppShortcut> Shortcuts { get; init; } = [];

        public TimeSpan ReadyTimeout { get; init; } = TimeSpan.FromSeconds(15);

        public TimeSpan CallTimeout { get; init; } = TimeSpan.FromSeconds(30);
    }

    private readonly Configuration _configuration;
    private EditorResourceResolver _resources;
    private EditorAppearance _appearance;
    private AIState? _aiState;
    private EditorPage? _page;
    private Task? _loading;
    private bool _isDisposed;

    public EditorController(Configuration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
        _resources = configuration.Resources;
        _appearance = configuration.Appearance;
        View = new EditorView(configuration.Strings) { RetryRequested = () => _ = RetryAsync(), ImagesDropped = OnImagesDropped };
        View.Apply(_appearance);
    }

    /// <summary>The element to show. Its size is the editor's.</summary>
    public EditorView View { get; }

    public EditorState State { get; private set; }

    public bool IsReady => State == EditorState.Ready;

    /// <summary>The note's text as the page last sent it; null before the first note. What is left when the page is gone.</summary>
    public string? LastMarkdown => _note?.Markdown;

    /// <summary>Where the page's files come from. Set it when the notes folder changes.</summary>
    public EditorResourceResolver Resources
    {
        get => _resources;
        set
        {
            _resources = value;
            if (_page is { } page)
            {
                page.Resources = value;
            }
        }
    }

    /// <summary>
    /// Loads (or reloads) the page and returns once it is ready, with the appearance, the AI state and the current note
    /// applied. Throws <see cref="EditorException"/>; <see cref="State"/> then says what the view shows.
    /// </summary>
    public Task LoadAsync()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        return Open(EditorState.Loading);
    }

    /// <summary>Returns once the page is ready; throws when it failed or was never loaded.</summary>
    public async Task WaitUntilReadyAsync()
    {
        while (State != EditorState.Ready)
        {
            var loading = _loading ?? throw new EditorException(EditorError.NotLoaded, "The editor was not loaded.");
            try
            {
                await loading;
            }
            catch (EditorException) when (!ReferenceEquals(loading, _loading))
            {
                continue; // Loaded again meanwhile: that load decides.
            }

            if (ReferenceEquals(loading, _loading) && State != EditorState.Ready)
            {
                throw new EditorException(EditorError.ProcessTerminated, "The editor's web process terminated.");
            }
        }
    }

    // App to page

    /// <summary>Replaces the document. The page clears its undo history and raises no <see cref="ContentChanged"/>.</summary>
    public async Task SetNoteAsync(string noteId, string markdown)
    {
        ArgumentNullException.ThrowIfNull(noteId);
        ArgumentNullException.ThrowIfNull(markdown);
        _note = (noteId, markdown);
        await PerformAsync(EditorCall.SetNote(noteId, markdown));
        // An edit of the previous text may have arrived while the call was on its way.
        if (_note?.Id == noteId)
        {
            _note = (noteId, markdown);
        }
    }

    /// <summary>The current document as Markdown. Call it before switching notes or closing: it includes the last keystrokes.</summary>
    /// <param name="holds">From then on the page refuses edits, see <see cref="EditorCall.GetMarkdownAndHold"/>.</param>
    public async Task<string> GetMarkdownAsync(bool holds = false)
    {
        var id = _note?.Id;
        var markdown = await StringAsync(holds ? EditorCall.GetMarkdownAndHold : EditorCall.GetMarkdown);
        if (id is not null && _note?.Id == id)
        {
            _note = (id, markdown);
        }

        return markdown;
    }

    /// <summary>Lets the user edit again after <see cref="GetMarkdownAsync"/> with a hold.</summary>
    public async Task ReleaseHoldAsync() => await PerformAsync(EditorCall.ReleaseHold);

    /// <summary>The current document as plain text, blocks separated by a blank line.</summary>
    public Task<string> GetTextAsync() => StringAsync(EditorCall.GetText);

    /// <summary>Runs an editor command. Returns whether the page applied it.</summary>
    public Task<bool> RunCommandAsync(EditorCommand command) => BooleanAsync(EditorCall.RunCommand(command));

    /// <summary>Theme, accent, font size and language; also the background of the view. Kept and applied when called before loading.</summary>
    public async Task SetAppearanceAsync(EditorAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        _appearance = appearance;
        View.Apply(appearance);
        ApplyColorScheme();
        if (State is not EditorState.Ready)
        {
            return; // Sent when the page is ready.
        }

        await PerformAsync(EditorCall.SetAppearance(appearance));
    }

    /// <summary>Shows or hides the page's AI entry points. Kept and applied when called before loading.</summary>
    public async Task SetAIStateAsync(AIState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _aiState = state;
        if (State is EditorState.Ready)
        {
            await PerformAsync(EditorCall.SetAIState(state));
        }
    }

    /// <summary>Streams one AI panel event to the page.</summary>
    public async Task SendAIEventAsync(AIEvent aiEvent) => await PerformAsync(EditorCall.SendAIEvent(aiEvent));

    /// <summary>
    /// Inserts an <c>attachments/&lt;file&gt;</c> image at the selection, or at the document position under a point of the view.
    /// Returns whether it was inserted.
    /// </summary>
    public Task<bool> InsertImageAsync(string path, EditorPoint? at = null) => BooleanAsync(EditorCall.InsertImage(path, at));

    /// <summary><c>{ mode, mermaidRendered, mermaidFailed, blocks }</c>. The shape is the page's, so it is returned as JSON.</summary>
    public Task<JsonNode?> DebugInfoAsync() => PerformAsync(EditorCall.DebugInfo);

    /// <summary>Whether keyboard focus is in the editor.</summary>
    public bool HasKeyboardFocus =>
        View.WebView is { XamlRoot: { } root } view && ReferenceEquals(FocusManager.GetFocusedElement(root), view);

    /// <summary>Gives the editor keyboard focus: the control, and in the page its editable element, which keeps its selection.</summary>
    public async Task FocusAsync()
    {
        View.WebView?.Focus(FocusState.Programmatic);
        if (_page is { } page && IsReady)
        {
            await TryEvaluateAsync(page, "void document.querySelector('[contenteditable=\"true\"]')?.focus({ preventScroll: true })");
        }
    }

    /// <summary>
    /// Finds text from the selection on, wrapping around, selects the match and marks it (<c>::highlight(find)</c> in the page's
    /// styles). A longer text than the one selected starts at the selection, so that typing it does not jump to the next match.
    /// Returns whether one was found.
    /// </summary>
    public async Task<bool> FindAsync(string text, bool backwards = false)
    {
        if (_page is not { } page || !IsReady)
        {
            return false;
        }

        // window.find(text, caseSensitive, backwards, wraps): the page needs no focus for it.
        var script = $$"""
            ((text, backwards) => {
              const selection = getSelection();
              CSS.highlights?.delete('find');
              if (!text) return false;
              if (selection.rangeCount && selection.toString().toLowerCase() !== text.toLowerCase()) selection.collapseToStart();
              const found = window.find(text, false, backwards, true);
              if (found && window.Highlight) CSS.highlights.set('find', new Highlight(selection.getRangeAt(0).cloneRange()));
              return found;
            })({{JsonValue.Create(text ?? "").ToJsonString()}}, {{(backwards ? "true" : "false")}})
            """;
        return await TryEvaluateAsync(page, script) is JsonValue value && value.TryGetValue(out bool found) && found;
    }

    public void Dispose()
    {
        _isDisposed = true;
        ClosePage();
        State = EditorState.Idle;
    }

    private async Task<string> StringAsync(EditorCall call)
    {
        try
        {
            if (await PerformAsync(call) is JsonValue value && value.TryGetValue(out string? text))
            {
                return text;
            }
        }
        catch (InvalidOperationException)
        {
            // Half of a surrogate pair is not text.
        }

        throw Unexpected(call, "string");
    }

    private async Task<bool> BooleanAsync(EditorCall call) =>
        await PerformAsync(call) is JsonValue value && value.TryGetValue(out bool flag) ? flag : throw Unexpected(call, "boolean");

    private static EditorException Unexpected(EditorCall call, string expected) =>
        new(EditorError.UnexpectedResult, $"The editor returned an unexpected value from {call.Function} (expected {expected}).");

    private async Task<JsonNode?> PerformAsync(EditorCall call)
    {
        await WaitUntilReadyAsync();
        return await _page!.CallAsync(call, _configuration.CallTimeout);
    }

    private static async Task<JsonNode?> TryEvaluateAsync(EditorPage page, string script)
    {
        try
        {
            return await page.EvaluateAsync(script, TimeSpan.FromSeconds(5));
        }
        catch (Exception exception) when (exception is ScriptException or TimeoutException or EditorException)
        {
            return null;
        }
    }

    /// <summary>What <c>prefers-color-scheme</c> answers, so that the page starts in the right theme before it is told.</summary>
    private void ApplyColorScheme()
    {
        if (_page is { IsGone: false } page)
        {
            ApplyColorScheme(page.Core);
        }
    }

    private void ApplyColorScheme(CoreWebView2 core) => core.Profile.PreferredColorScheme = _appearance.Theme switch
    {
        EditorTheme.Light => CoreWebView2PreferredColorScheme.Light,
        EditorTheme.Dark => CoreWebView2PreferredColorScheme.Dark,
        _ => CoreWebView2PreferredColorScheme.Auto,
    };
}
