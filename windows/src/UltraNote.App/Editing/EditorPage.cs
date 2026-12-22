using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using UltraNote.Bridge;
using Windows.Foundation;

namespace UltraNote.App.Editing;

/// <summary>
/// The editor bundle loaded in one WebView2, whatever hosts it (the visible editor or the hidden export view): hardened
/// settings, the bundle and the attachments served by the app, the bridge in both directions. It lives as long as its
/// browser process; after a crash the owner makes a new one. UI thread only.
/// </summary>
internal sealed class EditorPage : IDisposable
{
    private readonly CoreWebView2 _core;
    private readonly CoreWebView2Environment _environment;
    private readonly EditorMode _mode;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _gone = new();

    public EditorPage(CoreWebView2 core, CoreWebView2Environment environment, EditorMode mode, EditorResourceResolver resources)
    {
        _core = core;
        _environment = environment;
        _mode = mode;
        Resources = resources;
    }

    /// <summary>Where the page's files come from now. May change while the page is loaded (another notes folder).</summary>
    public EditorResourceResolver Resources { get; set; }

    /// <summary>Handles a message; the result resolves the page's promise, an exception rejects it.</summary>
    public Func<EditorMessage, Task<string?>>? MessageReceived { get; set; }

    /// <summary>A message that breaks the contract, with its type when that could be read.</summary>
    public Action<string?>? UnreadableMessage { get; set; }

    public Action<string>? ShortcutPressed { get; set; }

    /// <summary>A link the user activated that leaves the app.</summary>
    public Action<Uri>? OpenLink { get; set; }

    public Action<string>? Diagnostic { get; set; }

    /// <summary>The page's process is gone and this object with it. True when the whole browser process went.</summary>
    public Action<bool>? Crashed { get; set; }

    public CoreWebView2 Core => _core;

    public bool IsGone => _gone.IsCancellationRequested;

    /// <summary>Loads the page and returns once it has posted <c>ready</c>.</summary>
    public async Task LoadAsync(IEnumerable<AppShortcut> shortcuts, TimeSpan timeout)
    {
        Harden(_core.Settings, isEditable: _mode == EditorMode.Edit);
        _core.NavigationStarting += OnNavigationStarting;
        _core.FrameNavigationStarting += OnFrameNavigationStarting;
        _core.NavigationCompleted += OnNavigationCompleted;
        _core.NewWindowRequested += OnNewWindowRequested;
        _core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        _core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        _core.DownloadStarting += (_, e) => e.Cancel = true;
        _core.ProcessFailed += OnProcessFailed;
        _core.WebMessageReceived += OnWebMessageReceived;
        _core.AddWebResourceRequestedFilter(BridgeContract.Origin + "*", CoreWebView2WebResourceContext.All);
        _core.WebResourceRequested += OnWebResourceRequested;
        await _core.AddScriptToExecuteOnDocumentCreatedAsync(PageScript.Build(shortcuts));
        _core.Navigate(BridgeContract.EntryUrl(_mode));
        try
        {
            await _ready.Task.WaitAsync(timeout, _gone.Token);
        }
        catch (TimeoutException)
        {
            throw new EditorException(EditorError.ReadyTimedOut, $"The editor did not become ready within {timeout.TotalSeconds} seconds.");
        }
        catch (OperationCanceledException)
        {
            throw Gone();
        }
    }

    /// <summary>Ends every pending call. The owner closes the control or the controller.</summary>
    public void Dispose() => _gone.Cancel();

    /// <summary>Calls one function of <c>window.ultranote</c>.</summary>
    public async Task<JsonNode?> CallAsync(EditorCall call, TimeSpan timeout)
    {
        try
        {
            return await EvaluateAsync(call.Expression, timeout);
        }
        catch (ScriptException exception)
        {
            throw new EditorException(EditorError.ScriptFailed, $"The editor failed in {call.Function}: {exception.Message}", exception);
        }
        catch (TimeoutException)
        {
            throw new EditorException(
                EditorError.CallTimedOut, $"The editor did not answer {call.Function} within {timeout.TotalSeconds} seconds.");
        }
    }

    /// <summary>Evaluates JavaScript, awaiting its promise. Throws <see cref="ScriptException"/> or <see cref="TimeoutException"/>.</summary>
    public async Task<JsonNode?> EvaluateAsync(string expression, TimeSpan timeout) =>
        ScriptResult.Parse(await DevToolsAsync("Runtime.evaluate", ScriptResult.Request(expression), timeout));

    public async Task<string> DevToolsAsync(string method, string parameters, TimeSpan timeout) =>
        await RunAsync(() => _core.CallDevToolsProtocolMethodAsync(method, parameters), timeout);

    /// <summary>Awaits a WebView2 operation, which never ends on its own when its process dies.</summary>
    public async Task<T> RunAsync<T>(Func<IAsyncOperation<T>> operation, TimeSpan timeout)
    {
        if (IsGone)
        {
            throw Gone();
        }

        try
        {
            return await operation().AsTask().WaitAsync(timeout, _gone.Token);
        }
        catch (OperationCanceledException)
        {
            throw Gone();
        }
        catch (Exception exception) when (IsGone || exception is ObjectDisposedException or InvalidOperationException)
        {
            throw new EditorException(EditorError.ProcessTerminated, "The editor's web process terminated.", exception);
        }
    }

    private static EditorException Gone() => new(EditorError.ProcessTerminated, "The editor's web process terminated.");

    private static void Harden(CoreWebView2Settings settings, bool isEditable)
    {
        // Ctrl+F, Ctrl+P, F5, Alt+Left… must not act on the page; it still sees the keys.
        settings.AreBrowserAcceleratorKeysEnabled = false;
        // Kept on in the editor only so that ContextMenuRequested is raised; the host shows its own menu.
        settings.AreDefaultContextMenusEnabled = isEditable;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsBuiltInErrorPageEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsZoomControlEnabled = false;
        // The page never leaves its own origin, so there is no URL to check online.
        settings.IsReputationCheckingRequired = false;
#if DEBUG
        settings.AreDevToolsEnabled = true;
#else
        settings.AreDevToolsEnabled = false;
#endif
    }

    // Files

    private void OnWebResourceRequested(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs e) => Guarded.Run(() => AnswerAsync(e));

    private async Task AnswerAsync(CoreWebView2WebResourceRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            var (url, method, resources) = (e.Request.Uri, e.Request.Method, Resources);
            var isDocument = e.ResourceContext == CoreWebView2WebResourceContext.Document;
            var response = await Task.Run(() => EditorResponse.Load(url, method, resources, isDocument));
            if (response.StatusCode != 200)
            {
                Diagnostic?.Invoke($"{response.StatusCode} for {url}");
            }

            var body = new MemoryStream(response.Body.ToArray(), writable: false).AsRandomAccessStream();
            e.Response = _environment.CreateWebResourceResponse(body, response.StatusCode, response.ReasonPhrase, response.HeaderText);
        }
        catch (Exception exception) when (IsHostFailure(exception))
        {
            Diagnostic?.Invoke($"a request was not answered: {exception.Message}");
        }
        finally
        {
            Complete(deferral);
        }
    }

    /// <summary>The page can be closed while a deferral is open.</summary>
    private static void Complete(Deferral deferral)
    {
        try
        {
            deferral.Complete();
        }
        catch (Exception exception) when (IsHostFailure(exception))
        {
            Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>What WebView2 objects throw once their process is gone.</summary>
    internal static bool IsHostFailure(Exception exception) =>
        exception is System.Runtime.InteropServices.COMException or ObjectDisposedException or InvalidOperationException or ArgumentException;

    // Messages

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs e) => Guarded.Run(() => ReceiveAsync(e));

    private async Task ReceiveAsync(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (NavigationPolicy.Decide(e.Source, isLinkActivation: false).Action != NavigationAction.Allow
            || PageMessage.Parse(e.WebMessageAsJson) is not { } message)
        {
            Diagnostic?.Invoke("dropped a message that is not from the editor");
            return;
        }

        if (message.Shortcut is { } shortcut)
        {
            ShortcutPressed?.Invoke(shortcut);
            return;
        }

        string answer;
        try
        {
            answer = PageMessage.Reply(message.Id, await HandleAsync(BridgeCodec.Decode(message.Body!)));
        }
#pragma warning disable CA1031 // Whatever a handler throws becomes a rejected promise in the page, as on macOS.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Diagnostic?.Invoke($"a message failed: {exception.Message}");
            answer = PageMessage.Rejection(message.Id, exception.Message);
            if (exception is BridgeCodecException { Error: BridgeCodecError.Malformed } unreadable)
            {
                UnreadableMessage?.Invoke(unreadable.MessageType);
            }
        }

        if (IsGone)
        {
            return;
        }

        try
        {
            _core.PostWebMessageAsJson(answer);
        }
        catch (Exception exception) when (IsHostFailure(exception))
        {
            Diagnostic?.Invoke($"a reply was not delivered: {exception.Message}");
        }
    }

    private async Task<string?> HandleAsync(EditorMessage message)
    {
        if (message is not ReadyMessage ready)
        {
            return MessageReceived is { } handler ? await handler(message) : null;
        }

        if (ready.Mode == _mode)
        {
            _ready.TrySetResult();
        }
        else
        {
            _ready.TrySetException(new EditorException(
                EditorError.ModeMismatch, $"The editor loaded in {ready.Mode.ToWire()} mode instead of {_mode.ToWire()} mode."));
        }

        return null;
    }

    // Navigation

    private void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs e) =>
        // Even another file of the editor's own origin would replace the note being edited.
        e.Cancel = !Allows(e.Uri, e.IsUserInitiated && !e.IsRedirected) || e.Uri != BridgeContract.EntryUrl(_mode);

    private void OnFrameNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs e) => e.Cancel = true;

    private void OnNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true; // No window of its own, ever; a link the user activated opens outside.
        if (Allows(e.Uri, e.IsUserInitiated))
        {
            Diagnostic?.Invoke("blocked a new window of the editor");
        }
    }

    private bool Allows(string url, bool isLinkActivation)
    {
        var decision = NavigationPolicy.Decide(url, isLinkActivation);
        switch (decision.Action)
        {
            case NavigationAction.Allow:
                return true;
            case NavigationAction.OpenExternally:
                OpenLink?.Invoke(decision.Url!);
                return false;
            default:
                Diagnostic?.Invoke($"blocked navigation to {url}");
                return false;
        }
    }

    private void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        // Only the entry page's own load matters; a navigation the policy cancelled reports here too.
        if (e.IsSuccess || e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled || _ready.Task.IsCompleted)
        {
            return;
        }

        _ready.TrySetException(new EditorException(EditorError.LoadFailed, $"The editor failed to load: {e.WebErrorStatus} {e.HttpStatusCode}"));
    }

    // Processes

    private void OnProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs e)
    {
        Diagnostic?.Invoke($"process failed: {e.ProcessFailedKind}, {e.Reason}, exit code {e.ExitCode}");
        switch (e.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
            case CoreWebView2ProcessFailedKind.RenderProcessExited:
                if (!IsGone)
                {
                    _gone.Cancel();
                    Crashed?.Invoke(e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited);
                }

                break;
            default:
                break; // Helper processes restart on their own; a page that is only slow may come back.
        }
    }
}
