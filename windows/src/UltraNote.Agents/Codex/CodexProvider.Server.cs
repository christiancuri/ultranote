using System.Diagnostics;

namespace UltraNote.Agents;

public sealed partial class CodexProvider
{
    public Task<AskProviderStatus> GetStatusAsync() => _actor.RunAsync(async () =>
    {
        var found = await _locator.LocateAsync(Id);
        if (found.Binary is not { } binary)
        {
            return AskProviderStatus.NotInstalled with { InstallationIncomplete = found.IsIncomplete };
        }
        PrepareWorkspace();
        var version = await ChildProcess.RunAsync(binary.Launch(["--version"], _options.Workspace), TimeSpan.FromSeconds(10));
        var login = await ChildProcess.RunAsync(binary.Launch(["login", "status"], _options.Workspace), TimeSpan.FromSeconds(10));
        bool? loggedIn = login.TimedOut ? null : LoggedIn(login.Status, login.Stdout + "\n" + login.Stderr);
        AgentLog.Info($"codex status: version read {version.Succeeded}, loggedIn {loggedIn?.ToString() ?? "unknown"}");
        return new AskProviderStatus(true, binary.FoundAt, version.Succeeded ? Version(version.Stdout) : null, loggedIn);
    });

    public Task<IReadOnlyList<AskModel>> GetModelsAsync() => _actor.RunAsync(async () =>
    {
        try
        {
            return await ModelsAsync();
        }
        catch (Exception error) when (error is not AskException && IsExpected(error))
        {
            throw new AskException(ToAskError(error));
        }
    });

    /// <summary><c>codex-cli 0.166.0</c> gives <c>0.166.0</c>.</summary>
    internal static string? Version(string output) =>
        TextRules.Lines(output).FirstOrDefault()?.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();

    /// <summary>
    /// <c>codex login status</c>: exit 0 with "Logged in ..." means logged in. Only that phrase is read; the rest of the output
    /// (which may name the account) is ignored.
    /// </summary>
    internal static bool LoggedIn(int status, string output) => status == 0
        && output.Contains("logged in", StringComparison.OrdinalIgnoreCase)
        && !output.Contains("not logged in", StringComparison.OrdinalIgnoreCase);

    /// <summary>The running app-server, spawned and initialized when needed. Concurrent callers share one start.</summary>
    private async Task<ChildProcess> EnsureServerAsync()
    {
        while (_preparingServer is { } pending)
        {
            await SerialActor.SettledAsync(pending);
            if (_preparingServer == pending)
            {
                _preparingServer = null;
            }
        }
        if (_child is { IsRunning: true } running)
        {
            return running;
        }
        var task = SpawnServerAsync();
        _preparingServer = task;
        try
        {
            return await task;
        }
        finally
        {
            if (_preparingServer == task)
            {
                _preparingServer = null;
            }
        }
    }

    private async Task<ChildProcess> SpawnServerAsync()
    {
        var generation = _generation;
        var found = await _locator.LocateAsync(Id);
        var binary = found.Binary ?? throw new AskException(found.Problem);
        if (generation != _generation)
        {
            throw new OperationCanceledException();
        }
        PrepareWorkspace();
        _mcpServers ??= _mcpServerNames();
        var clock = Stopwatch.StartNew();
        var child = ChildProcess.Start(binary.Launch(CodexWire.Arguments(_mcpServers), _options.Workspace));
        _child = child;
        _threadId = null;
        _window.Reset();
        _actor.Post(async () =>
        {
            await foreach (var item in child.Events.ReadAllAsync())
            {
                Handle(item, child);
            }
        });
        try
        {
            await RequestAsync(child, id => CodexWire.Initialize(id, _clientVersion), TimeSpan.FromSeconds(20));
            await child.SendAsync(CodexWire.Initialized.Encode());
        }
        catch (Exception error) when (IsExpected(error))
        {
            await StopServerAsync("initialize failed");
            throw;
        }
        AgentLog.Info($"codex app-server pid {child.Pid} initialized in {clock.Elapsed.TotalSeconds:F2} s ({_mcpServers.Count} MCP servers disabled)");
        return child;
    }

    private async Task StopServerAsync(string reason)
    {
        if (_child is not { } child)
        {
            return;
        }
        _child = null;
        ServerGone();
        if (_turn is { WasSent: true } turn)
        {
            FinishTurn(turn, new AskEvent.Failed(AskError.ProcessExited));
        }
        AgentLog.Info($"codex stopping app-server pid {child.Pid}: {reason}");
        await child.TerminateAsync();
    }

    private void ServerGone()
    {
        _threadId = null;
        foreach (var pending in _pendingRequests.Values)
        {
            pending.TrySetException(new AskException(AskError.ProcessExited));
        }
        _pendingRequests.Clear();
        EndDrain();
    }

    private void Handle(ChildEvent item, ChildProcess source)
    {
        if (source != _child)
        {
            return;
        }
        if (item is ChildEvent.Line line)
        {
            Handle(CodexParser.Parse(line.Utf8));
        }
        else if (item is ChildEvent.Exited exited)
        {
            AgentLog.Error($"codex app-server exited with status {exited.Status} (stderr {source.StderrBytes} bytes)");
            _child = null;
            _window.Reset();
            ServerGone();
            if (_turn is { } turn)
            {
                FinishTurn(turn, new AskEvent.Failed(AskError.ProcessExited));
            }
        }
    }

    /// <summary>
    /// The conversation's thread, started when there is none, the window expired or the server is gone. A warm-up never
    /// replaces the thread while a question is being answered.
    /// </summary>
    private async Task<string> EnsureThreadAsync(AskConfiguration configuration, bool forTurn)
    {
        if (!forTurn && _turn is not null)
        {
            return _threadId ?? throw new AskException(AskError.Busy);
        }
        if (_window.NeedsFreshConversation(_options.Now()))
        {
            _window.Reset();
            DiscardThread("conversation window expired");
        }
        while (_preparingThread is { } pending)
        {
            await SerialActor.SettledAsync(pending);
            if (_preparingThread == pending)
            {
                _preparingThread = null;
            }
        }
        if (!forTurn && _turn is not null)
        {
            return _threadId ?? throw new AskException(AskError.Busy);
        }
        if (_threadId is { } threadId)
        {
            if (_child is { IsRunning: true })
            {
                return threadId;
            }
            DiscardThread("server not running");
        }
        var task = StartThreadAsync(configuration);
        _preparingThread = task;
        try
        {
            return await task;
        }
        finally
        {
            if (_preparingThread == task)
            {
                _preparingThread = null;
            }
        }
    }

    private async Task<string> StartThreadAsync(AskConfiguration configuration)
    {
        var child = await EnsureServerAsync();
        await ValidateAsync(configuration.Model);
        var clock = Stopwatch.StartNew();
        var result = await RequestAsync(
            child,
            id => CodexWire.ThreadStart(id, configuration.Model, configuration.Effort, _options.Workspace.Directory, SystemPrompt.Text),
            TimeSpan.FromSeconds(20));
        var threadId = result["thread"]?["id"]?.StringValue ?? throw new AskException(AskError.Other("Codex did not start a conversation."));
        _threadId = threadId;
        _window.Reset();
        AgentLog.Info($"codex thread started in {clock.Elapsed.TotalSeconds:F2} s");
        return threadId;
    }

    /// <summary>Forgets the current thread and tells the app-server to unload it.</summary>
    private void DiscardThread(string reason)
    {
        if (_threadId is not { } threadId)
        {
            return;
        }
        _threadId = null;
        AgentLog.Info($"codex thread discarded: {reason}");
        if (_child is { IsRunning: true } child)
        {
            _actor.Post(() => TryRequestAsync(child, id => CodexWire.ThreadUnsubscribe(id, threadId)));
        }
    }

    /// <summary>Sends a JSON-RPC request and waits for its response's <c>result</c>.</summary>
    private async Task<JsonValue> RequestAsync(ChildProcess child, Func<long, JsonValue> build, TimeSpan timeout)
    {
        var id = ++_nextRequestId;
        var pending = new TaskCompletionSource<JsonValue>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRequests[id] = pending;
        _actor.Post(async () =>
        {
            try
            {
                await child.SendAsync(build(id).Encode());
            }
            catch (ChildProcessException)
            {
                pending.TrySetException(new AskException(AskError.ProcessExited));
            }
        });
        try
        {
            return await pending.Task.WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            throw new AskException(AskError.TimedOut);
        }
        finally
        {
            _pendingRequests.Remove(id);
            pending.TrySetCanceled(); // A late failure of the write has nobody left to observe it.
        }
    }

    /// <summary>A request whose answer changes nothing (interrupt, unsubscribe).</summary>
    private async Task TryRequestAsync(ChildProcess child, Func<long, JsonValue> build)
    {
        try
        {
            await RequestAsync(child, build, TimeSpan.FromSeconds(5));
        }
        catch (Exception error) when (IsExpected(error))
        {
            AgentLog.Info($"codex request without an answer: {AgentLog.Label(error)}");
        }
    }

    private void ResolveRequest(CodexMessage.Response response)
    {
        if (!_pendingRequests.Remove(response.Id, out var pending))
        {
            return;
        }
        if (response.Error is { } error)
        {
            pending.TrySetException(new CodexRpcException(error));
        }
        else
        {
            pending.TrySetResult(response.Result ?? JsonValue.Null);
        }
    }

    /// <summary>
    /// <paramref name="configuration"/> with an empty model replaced by the CLI's default (<c>isDefault</c> in
    /// <c>model/list</c>, else the first model).
    /// </summary>
    private async Task<AskConfiguration> ResolveAsync(AskConfiguration configuration)
    {
        if (TextRules.TrimSpaces(configuration.Model).Length > 0)
        {
            return configuration;
        }
        var models = await ModelsAsync();
        var model = models.FirstOrDefault(candidate => candidate.IsDefault) ?? (models.Count > 0 ? models[0] : null);
        return model is null ? throw new AskException(AskError.ModelUnavailable) : configuration with { Model = model.Id };
    }

    /// <summary>
    /// Fails for a model <c>model/list</c> does not offer (an unknown one would fail every later turn of the thread). Skipped
    /// when the list can't be read.
    /// </summary>
    private async Task ValidateAsync(string model)
    {
        IReadOnlyList<AskModel> models;
        try
        {
            models = await ModelsAsync();
        }
        catch (Exception error) when (IsExpected(error))
        {
            return;
        }
        if (models.Count > 0 && models.All(candidate => candidate.Id != model))
        {
            throw new AskException(AskError.ModelUnavailable);
        }
    }

    private async Task<IReadOnlyList<AskModel>> ModelsAsync()
    {
        if (_cachedModels is { } cached)
        {
            return cached;
        }
        var child = await EnsureServerAsync();
        var models = new List<AskModel>();
        string? cursor = null;
        for (var page = 0; page < 10; page++)
        {
            var after = cursor;
            var (found, next) = CodexParser.Models(await RequestAsync(child, id => CodexWire.ModelList(id, after), TimeSpan.FromSeconds(15)));
            models.AddRange(found);
            cursor = next;
            if (cursor is null)
            {
                break;
            }
        }
        _cachedModels = models;
        return models;
    }

    /// <summary>The working directory must exist or the spawn fails.</summary>
    private void PrepareWorkspace() => _options.Workspace.Prepare();
}
