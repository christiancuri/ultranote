namespace UltraNote.Agents;

/// <summary>
/// Answers with the user's Claude Code CLI: one long-lived <c>claude -p</c> stream-json child per conversation (see
/// <see cref="ClaudeWire"/> for the arguments). A new conversation respawns the child; model and effort switch in-process.
/// </summary>
public sealed partial class ClaudeProvider : IAskProvider
{
    /// <summary>Longest wait for the <c>result</c> line of an interrupted turn.</summary>
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(3);

    // Everything below is touched only on the actor.
    private readonly SerialActor _actor = new();
    private readonly BinaryLocator _locator;
    private readonly AskProviderOptions _options;
    private readonly ConversationWindow _window;
    private readonly Dictionary<string, TaskCompletionSource<JsonValue?>> _pendingControls = [];
    private readonly List<TaskCompletionSource> _drainWaiters = [];

    private ChildProcess? _child;

    /// <summary>The model and effort the current child runs with.</summary>
    private LaunchKey? _childKey;
    private Task<ChildProcess>? _preparing;
    private int _nextRequestId;
    private IReadOnlyList<AskModel>? _cachedModels;

    private TurnTracker? _turn;
    private int _turnCounter;

    /// <summary>The CLI still owes a <c>result</c> line for a turn we already ended (cancel, timeout).</summary>
    private bool _draining;
    private string? _assistantError;
    private ClaudeRateLimit? _lastRateLimit;

    /// <summary>Bumped by shutdown and reset, so a spawn suspended across them doesn't install a child.</summary>
    private int _generation;

    public ClaudeProvider(BinaryLocator locator, AskProviderOptions? options = null)
    {
        _locator = locator;
        _options = options ?? new AskProviderOptions();
        _window = new ConversationWindow(_options.ConversationWindow);
    }

    public AskProviderId Id => AskProviderId.Claude;

    /// <summary>Longest wait for the answer of the short-lived child <see cref="GetModelsAsync"/> starts.</summary>
    internal TimeSpan ModelsProbeTimeout { get; set; } = TimeSpan.FromSeconds(15);

    public Task WarmUpAsync(AskConfiguration configuration) => _actor.RunAsync(async () =>
    {
        if (_turn is not null)
        {
            return;
        }
        try
        {
            await EnsureChildAsync(configuration, forTurn: false);
        }
        catch (Exception error) when (IsExpected(error))
        {
            AgentLog.Error($"claude warm-up failed: {AgentLog.Label(error)}");
        }
    });

    public IAsyncEnumerable<AskEvent> Ask(AskRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var stream = new AnswerStream();
        _actor.Post(() =>
        {
            if (_turn is not null)
            {
                stream.Finish(new AskEvent.Failed(AskError.Busy));
                return Task.CompletedTask;
            }
            var turn = new TurnTracker(++_turnCounter, stream);
            _turn = turn;
            stream.Start(() => _actor.Post(() => StopAsync(turn, null)), cancellationToken);
            return RunTurnAsync(request, turn);
        });
        return stream;
    }

    public Task CancelAsync() => _actor.RunAsync(CancelTurnAsync);

    public Task ResetConversationAsync() => _actor.RunAsync(async () =>
    {
        _generation++;
        await CancelTurnAsync();
        _window.Reset();
        await StopChildAsync("conversation reset");
    });

    public Task ShutdownAsync() => _actor.RunAsync(async () =>
    {
        _generation++;
        await CancelTurnAsync();
        await StopChildAsync("shutdown");
    });

    public Task<DateTimeOffset?> GetConversationExpiresAtAsync() => _actor.RunAsync(() => Task.FromResult(_window.ExpiresAt));

    public Task SetConversationWindowAsync(TimeSpan window) => _actor.RunAsync(() =>
    {
        _window.Duration = window;
        return Task.CompletedTask;
    });

    /// <summary>What a spawn or a turn may throw; anything else is a bug and is not swallowed.</summary>
    private static bool IsExpected(Exception error) =>
        error is AskException or ChildProcessException or OperationCanceledException or IOException or UnauthorizedAccessException;

    private static AskError ToAskError(Exception error) => error switch
    {
        AskException ask => ask.Error,
        ChildProcessException => AskError.ProcessExited,
        _ => AskError.Other("Claude Code could not start."),
    };

    private Task CancelTurnAsync() =>
        _turn is { } turn ? StopAsync(turn, new AskEvent.Cancelled(turn.Text)) : Task.CompletedTask;

    private bool IsWaiting(TurnTracker turn) => _turn == turn && !turn.CancelRequested;

    private async Task RunTurnAsync(AskRequest request, TurnTracker turn)
    {
        try
        {
            await WaitForDrainAsync();
            if (!IsWaiting(turn))
            {
                return;
            }
            var child = await EnsureChildAsync(request.Configuration, forTurn: true);
            if (!IsWaiting(turn))
            {
                return;
            }
            _assistantError = null;
            _window.RecordQuestion(_options.Now());
            turn.Sent(_options, kind => _actor.Post(() => TimeoutFiredAsync(turn, kind)));
            AgentLog.Info($"claude turn {turn.Id} sent (model {request.Configuration.Model})");
            await child.SendAsync(ClaudeWire.UserTurn(request.Prompt).Encode());
        }
        catch (Exception error)
        {
            // Whatever happened, the stream must end.
            FinishTurn(turn, new AskEvent.Failed(ToAskError(error)));
            if (!IsExpected(error))
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Ends the turn locally (cancel, consumer gone, timeout) and interrupts the CLI. A null <paramref name="outcome"/> means
    /// the consumer stopped listening.
    /// </summary>
    private async Task StopAsync(TurnTracker turn, AskEvent? outcome)
    {
        if (_turn != turn)
        {
            return;
        }
        turn.CancelRequested = true;
        FinishTurn(turn, outcome ?? new AskEvent.Cancelled(turn.Text));
        if (!turn.WasSent || _child is not { IsRunning: true } child)
        {
            return;
        }
        _draining = true;
        try
        {
            await child.SendAsync(ClaudeWire.Interrupt(NextRequestId()).Encode());
        }
        catch (ChildProcessException)
        {
            EndDrain();
        }
    }

    private Task TimeoutFiredAsync(TurnTracker turn, TurnTracker.Timeout kind)
    {
        if (_turn != turn || (kind == TurnTracker.Timeout.FirstToken && turn.SawActivity))
        {
            return Task.CompletedTask;
        }
        AgentLog.Error($"claude turn {turn.Id} timed out ({kind})");
        return StopAsync(turn, new AskEvent.Failed(AskError.TimedOut));
    }

    private void FinishTurn(TurnTracker turn, AskEvent outcome)
    {
        if (_turn != turn)
        {
            return;
        }
        _turn = null;
        turn.Finish(outcome);
        AgentLog.Info($"claude turn {turn.Id} {turn.Summary(outcome)}");
    }

    /// <summary>Waits for the <c>result</c> line of an interrupted turn, so it can't end the next one.</summary>
    private async Task WaitForDrainAsync()
    {
        if (!_draining)
        {
            return;
        }
        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _drainWaiters.Add(waiter);
        try
        {
            await waiter.Task.WaitAsync(DrainTimeout);
        }
        catch (TimeoutException) when (_draining)
        {
            AgentLog.Error($"claude interrupted turn never ended; respawning");
            EndDrain();
            // Not awaited: the old child is already set aside, and its end may take seconds.
            SerialActor.Forget(StopChildAsync("drain timeout"));
        }
        catch (TimeoutException)
        {
            // It ended at the last moment.
        }
    }

    private void EndDrain()
    {
        _draining = false;
        foreach (var waiter in _drainWaiters)
        {
            waiter.TrySetResult();
        }
        _drainWaiters.Clear();
    }

    private void Handle(ChildEvent item, ChildProcess source)
    {
        if (source != _child)
        {
            return;
        }
        if (item is ChildEvent.Line line)
        {
            Handle(ClaudeParser.Parse(line.Utf8));
        }
        else if (item is ChildEvent.Exited exited)
        {
            AgentLog.Error($"claude process exited with status {exited.Status} (stderr {source.StderrBytes} bytes)");
            _child = null;
            _childKey = null;
            FailPendingControls();
            EndDrain();
            _window.Reset();
            if (_turn is { } turn)
            {
                FinishTurn(turn, new AskEvent.Failed(AskError.ProcessExited));
            }
        }
    }

    private void Handle(ClaudeMessage message)
    {
        // While an interrupted turn drains, or before the next question is sent, output belongs to the old turn.
        var owner = !_draining && _turn is { WasSent: true } current ? current : null;
        switch (message)
        {
            case ClaudeMessage.TextDelta delta:
                owner?.Append(delta.Text);
                break;
            case ClaudeMessage.Activity or ClaudeMessage.ToolResult:
                owner?.Activity();
                break;
            case ClaudeMessage.AssistantError error when owner is not null:
                _assistantError = error.Code;
                break;
            case ClaudeMessage.RateLimit limit:
                _lastRateLimit = limit.Limit;
                break;
            case ClaudeMessage.ApiRetry retry:
                AgentLog.Info($"claude API retry {retry.Attempt ?? 0} (status {retry.Status ?? 0})");
                break;
            case ClaudeMessage.Result result:
                HandleResult(result.Value);
                break;
            case ClaudeMessage.ControlResponse response:
                ResolveControl(response);
                break;
        }
    }

    private void HandleResult(ClaudeResult result)
    {
        if (_turn is not { WasSent: true } turn)
        {
            // The result of a turn we already ended locally.
            EndDrain();
            return;
        }
        if (result.WasAborted)
        {
            FinishTurn(turn, new AskEvent.Cancelled(turn.Text));
            return;
        }
        if (result.IsError)
        {
            FinishTurn(turn, new AskEvent.Failed(ClaudeParser.Error(result, _assistantError, _lastRateLimit)));
            return;
        }
        var answer = AnswerCleanup.Clean(result.Text ?? turn.Text);
        if (answer.Length == 0)
        {
            FinishTurn(turn, new AskEvent.Failed(AskError.EmptyAnswer));
            return;
        }
        _window.RecordAnswer(_options.Now());
        FinishTurn(turn, new AskEvent.Completed(answer));
    }

    /// <summary>What fixes a child's arguments (model and effort can also be switched in-process).</summary>
    private sealed record LaunchKey(string Model, AskEffort? Effort);
}
