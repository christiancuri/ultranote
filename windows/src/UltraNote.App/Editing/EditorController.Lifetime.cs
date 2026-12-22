using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UltraNote.Bridge;

namespace UltraNote.App.Editing;

// Loading, and coming back after the web process died.
public sealed partial class EditorController
{
    private const int MaxCrashes = 3;
    private static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(1);

    private readonly Queue<DateTimeOffset> _crashes = new();
    private int _generation;

    /// <summary>The note in the page and its last known text: what comes back after a crash.</summary>
    private (string Id, string Markdown)? _note;

    /// <summary><see cref="State"/> changed.</summary>
    public event Action<EditorState>? StateChanged;

    /// <summary>
    /// The page came back after a crash with this note and text. The text may be newer than the last
    /// <see cref="ContentChanged"/> only if the app put it there itself, so there is nothing to save again.
    /// </summary>
    public event Action<string, string>? Recovered;

    private void SetState(EditorState state)
    {
        if (State != state)
        {
            State = state;
            StateChanged?.Invoke(state);
        }
    }

    /// <summary>Starts a load that every waiter can await; a later one replaces it.</summary>
    private Task Open(EditorState during)
    {
        var completion = new TaskCompletionSource();
        _loading = completion.Task;
        _ = RunAsync();
        return completion.Task;

        async Task RunAsync()
        {
            try
            {
                await OpenAsync(during);
                completion.SetResult();
            }
            catch (EditorException exception)
            {
                completion.SetException(exception);
                _ = completion.Task.Exception; // Observed: the state says it too, so nobody has to await.
            }
        }
    }

    private async Task OpenAsync(EditorState during)
    {
        var generation = ++_generation;
        ClosePage();
        SetState(during);
        try
        {
            try
            {
                await TryOpenPageAsync();
            }
            catch (EditorException exception) when (exception.Error == EditorError.ProcessTerminated && generation == _generation)
            {
                // Right after a crash the old browser process can still hold the data folder: once more, a moment later.
                Diagnose("the editor did not start; trying again");
                await Task.Delay(500);
                await TryOpenPageAsync();
            }
        }
        catch (EditorException exception)
        {
            if (generation == _generation && !_isDisposed)
            {
                Diagnose(exception.Message);
                Fail(exception.Error == EditorError.RuntimeMissing);
            }

            throw;
        }

        if (generation == _generation && !_isDisposed)
        {
            SetState(EditorState.Ready);
        }

        async Task TryOpenPageAsync()
        {
            try
            {
                await OpenPageAsync();
            }
            catch (Exception exception) when (EditorPage.IsHostFailure(exception) || exception is IOException or UnauthorizedAccessException)
            {
                throw new EditorException(EditorError.ProcessTerminated, $"WebView2 did not start: {exception.Message}", exception);
            }
        }

        async Task OpenPageAsync()
        {
            var environment = await _configuration.Environment.GetAsync();
            if (generation != _generation || _isDisposed)
            {
                throw new EditorException(EditorError.ProcessTerminated, "The editor was loaded again or closed.");
            }

            var view = View.CreateWebView();
            var page = await CreatePageAsync(view, environment);
            if (generation != _generation || _isDisposed)
            {
                page.Dispose();
                throw new EditorException(EditorError.ProcessTerminated, "The editor was loaded again or closed.");
            }

            _page = page;
            await page.LoadAsync(_configuration.Shortcuts, _configuration.ReadyTimeout);
            await RestoreAsync(page);
            View.IsPageReady = true;
        }
    }

    private async Task<EditorPage> CreatePageAsync(WebView2 view, Microsoft.Web.WebView2.Core.CoreWebView2Environment environment)
    {
        try
        {
            await view.EnsureCoreWebView2Async(environment);
        }
        catch
        {
            _configuration.Environment.Discard(environment);
            throw;
        }

        ApplyColorScheme(view.CoreWebView2);
        var page = new EditorPage(view.CoreWebView2, environment, EditorMode.Edit, _resources)
        {
            MessageReceived = ReceiveAsync,
            UnreadableMessage = OnUnreadable,
            ShortcutPressed = OnShortcut,
            OpenLink = url => OpenLink(url),
            Diagnostic = Diagnose,
        };
        page.Crashed = isBrowserGone =>
        {
            if (isBrowserGone)
            {
                _configuration.Environment.Discard(environment);
            }

            OnCrashed(page);
        };
        var menu = new EditorContextMenu(view, _configuration.Strings, text => TryEvaluateAsync(
            page, $"void document.execCommand('insertText', false, {JsonValue.Create(text).ToJsonString()})"), MenuLog);
        view.CoreWebView2.ContextMenuRequested += (_, e) => menu.Show(e);
        return page;
    }

    /// <summary>Everything the page had been told, in the order that avoids a wrong first frame.</summary>
    private async Task RestoreAsync(EditorPage page)
    {
        _revisionOffset = _lastRevision;
        await page.CallAsync(EditorCall.SetAppearance(_appearance), _configuration.CallTimeout);
        if (_aiState is { } state)
        {
            await page.CallAsync(EditorCall.SetAIState(state), _configuration.CallTimeout);
        }

        if (_note is { } note)
        {
            await page.CallAsync(EditorCall.SetNote(note.Id, note.Markdown), _configuration.CallTimeout);
        }
    }

    private void OnCrashed(EditorPage page)
    {
        if (!ReferenceEquals(page, _page) || _isDisposed || State is not EditorState.Ready)
        {
            return; // A crash while loading fails that load instead.
        }

        var now = DateTimeOffset.UtcNow;
        _crashes.Enqueue(now);
        while (now - _crashes.Peek() > CrashWindow)
        {
            _crashes.Dequeue();
        }

        if (_crashes.Count > MaxCrashes)
        {
            Diagnose("the web process keeps dying; giving up until the user tries again");
            _generation++;
            _loading = Task.FromException(new EditorException(EditorError.ProcessTerminated, "The editor's web process keeps terminating."));
            _ = _loading.Exception; // Observed: it is only for later callers.
            ClosePage();
            Fail(isRuntimeMissing: false);
            return;
        }

        _ = RecoverAsync();
    }

    private async Task RecoverAsync()
    {
        var hadFocus = HasKeyboardFocus;
        var loading = Open(EditorState.Recovering);
        try
        {
            await loading;
        }
        catch (EditorException)
        {
            return; // The state and the view already say so.
        }

        if (hadFocus)
        {
            // Only the control, so that shortcuts keep working: the caret's old place is lost, and what is typed must not land
            // in the title.
            View.WebView?.Focus(FocusState.Programmatic);
        }

        if (_note is { } note)
        {
            Recovered?.Invoke(note.Id, note.Markdown);
        }
    }

    private async Task RetryAsync()
    {
        _crashes.Clear();
        try
        {
            await LoadAsync();
            await FocusAsync();
        }
        catch (EditorException)
        {
            // The state and the view already say so.
        }
    }

    private void Fail(bool isRuntimeMissing)
    {
        if (isRuntimeMissing)
        {
            View.ShowRuntimeMissing();
        }
        else
        {
            View.ShowFailure();
        }

        SetState(isRuntimeMissing ? EditorState.RuntimeMissing : EditorState.Failed);
    }

    private void ClosePage()
    {
        _page?.Dispose();
        _page = null;
        View.RemoveWebView();
    }
}
