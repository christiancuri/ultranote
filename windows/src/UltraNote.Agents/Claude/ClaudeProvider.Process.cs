using System.Diagnostics;

namespace UltraNote.Agents;

public sealed partial class ClaudeProvider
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
        var auth = await ChildProcess.RunAsync(binary.Launch(["auth", "status", "--json"], _options.Workspace), TimeSpan.FromSeconds(10));
        var loggedIn = auth.TimedOut ? null : LoggedIn(auth.Stdout);
        AgentLog.Info($"claude status: version read {version.Succeeded}, loggedIn {loggedIn?.ToString() ?? "unknown"}");
        return new AskProviderStatus(true, binary.FoundAt, version.Succeeded ? Version(version.Stdout) : null, loggedIn);
    });

    public Task<IReadOnlyList<AskModel>> GetModelsAsync() => _actor.RunAsync(async () =>
    {
        if (_cachedModels is { } cached)
        {
            return cached;
        }
        try
        {
            return _cachedModels = await ProbeModelsAsync();
        }
        catch (Exception error) when (error is not AskException && IsExpected(error))
        {
            throw new AskException(ToAskError(error));
        }
    });

    /// <summary><c>2.1.327 (Claude Code)</c> gives <c>2.1.327</c>.</summary>
    internal static string? Version(string output) =>
        output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

    /// <summary>
    /// Reads only <c>loggedIn</c> from <c>claude auth status --json</c>; every other field (account email, organisation, ...)
    /// is ignored.
    /// </summary>
    internal static bool? LoggedIn(string output)
    {
        var start = output.IndexOf('{', StringComparison.Ordinal);
        return start < 0 ? null : JsonValue.Parse(output[start..])?["loggedIn"]?.BoolValue;
    }

    /// <summary>Ends the current child, and with <see cref="AskError.ProcessExited"/> a turn already sent to it.</summary>
    internal Task StopChildForTestsAsync() => _actor.RunAsync(() => StopChildAsync("test"));

    /// <summary>
    /// The child for <paramref name="configuration"/>, spawning or respawning it when needed. Concurrent callers share one
    /// preparation. A warm-up never replaces the child while a question is being answered.
    /// </summary>
    private async Task<ChildProcess> EnsureChildAsync(AskConfiguration configuration, bool forTurn)
    {
        while (_preparing is { } pending)
        {
            await SerialActor.SettledAsync(pending);
            if (_preparing == pending)
            {
                _preparing = null;
            }
        }
        if (!forTurn && _turn is not null)
        {
            return _child is { IsRunning: true } running ? running : throw new AskException(AskError.Busy);
        }
        var task = PrepareChildAsync(new LaunchKey(configuration.Model, configuration.Effort));
        _preparing = task;
        try
        {
            return await task;
        }
        finally
        {
            if (_preparing == task)
            {
                _preparing = null;
            }
        }
    }

    private async Task<ChildProcess> PrepareChildAsync(LaunchKey wanted)
    {
        if (_window.NeedsFreshConversation(_options.Now()))
        {
            _window.Reset();
            await StopChildAsync("conversation window expired");
        }
        if (_child is { IsRunning: true } child && _childKey is { } key)
        {
            if (key == wanted || await SwitchInProcessAsync(child, key, wanted))
            {
                return child;
            }
            await StopChildAsync("in-process switch failed");
        }
        else if (_child is not null)
        {
            await StopChildAsync("child not running");
        }
        return await SpawnAsync(wanted);
    }

    /// <summary>Applies a model or effort change to the running child. False when the CLI refused.</summary>
    private async Task<bool> SwitchInProcessAsync(ChildProcess child, LaunchKey current, LaunchKey wanted)
    {
        try
        {
            if (current.Model != wanted.Model)
            {
                await ControlAsync(child, id => ClaudeWire.SetModel(id, wanted.Model), TimeSpan.FromSeconds(10));
            }
            if (current.Effort != wanted.Effort && wanted.Effort is { } effort)
            {
                await ControlAsync(child, id => ClaudeWire.SetEffort(id, effort), TimeSpan.FromSeconds(10));
            }
            if (_child != child)
            {
                return false;
            }
            _childKey = wanted;
            AgentLog.Info($"claude switched in-process to {wanted.Model}/{wanted.Effort?.RawValue ?? "default"}");
            return true;
        }
        catch (AskException error)
        {
            AgentLog.Error($"claude in-process switch refused: {AgentLog.Label(error)}");
            return false;
        }
    }

    private async Task<ChildProcess> SpawnAsync(LaunchKey key)
    {
        var generation = _generation;
        var found = await _locator.LocateAsync(Id);
        var binary = found.Binary ?? throw new AskException(found.Problem);
        if (generation != _generation)
        {
            throw new OperationCanceledException();
        }
        PrepareWorkspace();
        var clock = Stopwatch.StartNew();
        var child = ChildProcess.Start(binary.Launch(ClaudeWire.Arguments(key.Model, key.Effort, SystemPrompt.Text), _options.Workspace));
        _child = child;
        _childKey = key;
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
            if (await ControlAsync(child, ClaudeWire.Initialize, TimeSpan.FromSeconds(15)) is { } response
                && ClaudeParser.Models(response) is { Count: > 0 } models)
            {
                _cachedModels = models;
            }
        }
        catch (AskException error)
        {
            // The CLI still answers turns without it; log and go on.
            AgentLog.Error($"claude initialize failed: {AgentLog.Label(error)}");
        }
        AgentLog.Info($"claude spawned pid {child.Pid} ({key.Model}) ready in {clock.Elapsed.TotalSeconds:F2} s");
        return child;
    }

    private async Task StopChildAsync(string reason)
    {
        if (_child is not { } child)
        {
            return;
        }
        _child = null;
        _childKey = null;
        FailPendingControls();
        EndDrain();
        if (_turn is { WasSent: true } turn)
        {
            FinishTurn(turn, new AskEvent.Failed(AskError.ProcessExited));
        }
        AgentLog.Info($"claude stopping pid {child.Pid}: {reason}");
        await child.TerminateAsync();
    }

    /// <summary>Sends a control request and waits for its <c>control_response</c>.</summary>
    private async Task<JsonValue?> ControlAsync(ChildProcess child, Func<string, JsonValue> build, TimeSpan timeout)
    {
        var id = NextRequestId();
        var pending = new TaskCompletionSource<JsonValue?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingControls[id] = pending;
        _actor.Post(async () =>
        {
            try
            {
                await child.SendAsync(build(id).Encode());
            }
            catch (ChildProcessException)
            {
                pending.TrySetException(new AskException(AskError.Other("write failed")));
            }
        });
        try
        {
            return await pending.Task.WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            throw new AskException(AskError.Other("timed out"));
        }
        finally
        {
            _pendingControls.Remove(id);
            pending.TrySetCanceled(); // A late failure of the write has nobody left to observe it.
        }
    }

    private void ResolveControl(ClaudeMessage.ControlResponse response)
    {
        if (!_pendingControls.Remove(response.Id, out var pending))
        {
            return;
        }
        if (response.Success)
        {
            pending.TrySetResult(response.Response);
        }
        else
        {
            pending.TrySetException(new AskException(AskError.Other(response.Error ?? "control request failed")));
        }
    }

    private void FailPendingControls()
    {
        foreach (var pending in _pendingControls.Values)
        {
            pending.TrySetException(new AskException(AskError.ProcessExited));
        }
        _pendingControls.Clear();
    }

    /// <summary>A short-lived child just for <c>initialize</c> (no model call).</summary>
    private async Task<IReadOnlyList<AskModel>> ProbeModelsAsync()
    {
        var found = await _locator.LocateAsync(Id);
        var binary = found.Binary ?? throw new AskException(found.Problem);
        PrepareWorkspace();
        var probe = ChildProcess.Start(binary.Launch(ClaudeWire.Arguments("haiku", null, SystemPrompt.Text), _options.Workspace));
        using var timeout = new CancellationTokenSource(ModelsProbeTimeout);
        try
        {
            const string RequestId = "un-models";
            await probe.SendAsync(ClaudeWire.Initialize(RequestId).Encode());
            await foreach (var item in probe.Events.ReadAllAsync(timeout.Token))
            {
                if (item is ChildEvent.Line line
                    && ClaudeParser.Parse(line.Utf8) is ClaudeMessage.ControlResponse { Id: RequestId, Success: true, Response: { } response })
                {
                    return ClaudeParser.Models(response);
                }
            }
        }
        catch (OperationCanceledException)
        {
            AgentLog.Error($"claude model list timed out");
        }
        finally
        {
            SerialActor.Forget(probe.TerminateAsync());
        }
        throw new AskException(AskError.ProcessExited);
    }

    /// <summary>The working directory must exist or the spawn fails.</summary>
    private void PrepareWorkspace() => _options.Workspace.Prepare();

    private string NextRequestId() => $"un-{++_nextRequestId}";
}
