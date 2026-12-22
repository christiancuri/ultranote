namespace UltraNote.Agents;

/// <summary>
/// Answers with the user's Codex CLI: one long-lived <c>codex app-server</c> child (JSON-RPC over stdio) and one ephemeral,
/// read-only thread per conversation. <see cref="WarmUpAsync"/> starts the thread so its server-side warm-up overlaps with
/// the user typing. Model, effort and fast tier are per turn.
/// </summary>
public sealed partial class CodexProvider : IAskProvider
{
    /// <summary>Longest wait for an interrupted turn to complete.</summary>
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(3);

    // Everything below is touched only on the actor.
    private readonly SerialActor _actor = new();
    private readonly BinaryLocator _locator;
    private readonly AskProviderOptions _options;
    private readonly ConversationWindow _window;
    private readonly string _clientVersion;
    private readonly Func<IReadOnlyList<string>> _mcpServerNames;
    private readonly Dictionary<long, TaskCompletionSource<JsonValue>> _pendingRequests = [];
    private readonly List<TaskCompletionSource> _drainWaiters = [];

    /// <summary>The last turns the app-server reported complete, so a late interrupt for one is skipped.</summary>
    private readonly Queue<string> _completedTurnIds = new();

    private ChildProcess? _child;
    private Task<ChildProcess>? _preparingServer;
    private long _nextRequestId;
    private IReadOnlyList<string>? _mcpServers;
    private IReadOnlyList<AskModel>? _cachedModels;
    private CodexRateLimits? _lastRateLimits;

    private string? _threadId;
    private Task<string>? _preparingThread;

    private TurnTracker? _turn;
    private int _turnCounter;
    private string? _turnThreadId;

    /// <summary>The app-server's id of the running turn, once <c>turn/start</c> answered.</summary>
    private string? _codexTurnId;
    private string? _finalAnswer;
    private CodexTurnError? _turnError;

    /// <summary>An interrupted turn whose <c>turn/completed</c> has not arrived yet; no new turn starts before it.</summary>
    private string? _drainingTurnId;

    /// <summary>A turn stopped while its <c>turn/start</c> was in flight: the next turn waits for it too.</summary>
    private TurnTracker? _pendingStop;

    /// <summary>Bumped by shutdown and reset, so a spawn suspended across them doesn't install a server.</summary>
    private int _generation;

    public CodexProvider(BinaryLocator locator, AskProviderOptions? options = null, string clientVersion = "1.0")
        : this(locator, options, clientVersion, CodexConfig.McpServerNames)
    {
    }

    /// <param name="mcpServerNames">Lists the MCP servers to disable at spawn.</param>
    internal CodexProvider(BinaryLocator locator, AskProviderOptions? options, string clientVersion, Func<IReadOnlyList<string>> mcpServerNames)
    {
        _locator = locator;
        _options = options ?? new AskProviderOptions();
        _window = new ConversationWindow(_options.ConversationWindow);
        _clientVersion = clientVersion;
        _mcpServerNames = mcpServerNames;
    }

    public AskProviderId Id => AskProviderId.Codex;

    private bool IsDraining => _drainingTurnId is not null || _pendingStop is not null;

    public Task WarmUpAsync(AskConfiguration configuration) => _actor.RunAsync(async () =>
    {
        if (_turn is not null)
        {
            return;
        }
        try
        {
            await EnsureThreadAsync(await ResolveAsync(configuration), forTurn: false);
        }
        catch (Exception error) when (IsExpected(error))
        {
            AgentLog.Error($"codex warm-up failed: {AgentLog.Label(error)}");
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
        DiscardThread("conversation reset");
    });

    public Task ShutdownAsync() => _actor.RunAsync(async () =>
    {
        _generation++;
        await CancelTurnAsync();
        await StopServerAsync("shutdown");
    });

    public Task<DateTimeOffset?> GetConversationExpiresAtAsync() => _actor.RunAsync(() => Task.FromResult(_window.ExpiresAt));

    public Task SetConversationWindowAsync(TimeSpan window) => _actor.RunAsync(() =>
    {
        _window.Duration = window;
        return Task.CompletedTask;
    });

    /// <summary>What a spawn, a request or a turn may throw; anything else is a bug and is not swallowed.</summary>
    private static bool IsExpected(Exception error) => error is AskException or CodexRpcException or ChildProcessException
        or OperationCanceledException or IOException or UnauthorizedAccessException;

    private static AskError ToAskError(Exception error) => error switch
    {
        AskException ask => ask.Error,
        ChildProcessException => AskError.ProcessExited,
        CodexRpcException rpc => CodexParser.ToAskError(new CodexTurnError(rpc.Message), null),
        _ => AskError.Other("Codex could not start."),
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
            var configuration = await ResolveAsync(request.Configuration);
            var threadId = await EnsureThreadAsync(configuration, forTurn: true);
            await ValidateAsync(configuration.Model);
            if (!IsWaiting(turn))
            {
                return;
            }
            var child = _child ?? throw new AskException(AskError.ProcessExited);
            _turnThreadId = threadId;
            _codexTurnId = null;
            _finalAnswer = null;
            _turnError = null;
            _window.RecordQuestion(_options.Now());
            turn.Sent(_options, kind => _actor.Post(() => TimeoutFiredAsync(turn, kind)));
            AgentLog.Info($"codex turn {turn.Id} sent (model {configuration.Model}, fast {configuration.Fast})");
            var result = await RequestAsync(child, id => CodexWire.TurnStart(id, threadId, request.Prompt, configuration), TimeSpan.FromSeconds(30));
            TurnStarted(turn, threadId, result["turn"]?["id"]?.StringValue);
        }
        catch (Exception error)
        {
            // Whatever happened, the stream must end and the next turn must not wait.
            FinishTurn(turn, new AskEvent.Failed(ToAskError(error)));
            if (_pendingStop == turn)
            {
                EndDrain();
            }
            if (!IsExpected(error))
            {
                throw;
            }
        }
    }

    private void TurnStarted(TurnTracker turn, string threadId, string? startedId)
    {
        if (_turn == turn)
        {
            _codexTurnId = startedId;
        }
        else if (_pendingStop == turn)
        {
            // Stopped while turn/start was in flight: interrupt it now (the drain moves to its id).
            _pendingStop = null;
            if (startedId is null || !Interrupt(threadId, startedId))
            {
                EndDrain();
            }
        }
    }

    /// <summary>
    /// Ends the turn locally (cancel, consumer gone, timeout) and interrupts it in the app-server. A null
    /// <paramref name="outcome"/> means the consumer stopped listening.
    /// </summary>
    private Task StopAsync(TurnTracker turn, AskEvent? outcome)
    {
        if (_turn != turn)
        {
            return Task.CompletedTask;
        }
        turn.CancelRequested = true;
        var threadId = _turnThreadId;
        var startedId = _codexTurnId;
        FinishTurn(turn, outcome ?? new AskEvent.Cancelled(turn.Text));
        if (turn.WasSent && threadId is not null)
        {
            if (startedId is not null)
            {
                Interrupt(threadId, startedId);
            }
            else
            {
                _pendingStop = turn;
            }
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Sends <c>turn/interrupt</c>; the next turn waits for that one to complete. False when there is nothing to interrupt.
    /// </summary>
    private bool Interrupt(string threadId, string turnId)
    {
        if (_child is not { } child || _completedTurnIds.Contains(turnId))
        {
            return false;
        }
        _drainingTurnId = turnId;
        _actor.Post(() => TryRequestAsync(child, id => CodexWire.TurnInterrupt(id, threadId, turnId)));
        return true;
    }

    private Task TimeoutFiredAsync(TurnTracker turn, TurnTracker.Timeout kind)
    {
        if (_turn != turn || (kind == TurnTracker.Timeout.FirstToken && turn.SawActivity))
        {
            return Task.CompletedTask;
        }
        AgentLog.Error($"codex turn {turn.Id} timed out ({kind})");
        return StopAsync(turn, new AskEvent.Failed(AskError.TimedOut));
    }

    private void FinishTurn(TurnTracker turn, AskEvent outcome)
    {
        if (_turn != turn)
        {
            return;
        }
        _turn = null;
        _turnThreadId = null;
        _codexTurnId = null;
        turn.Finish(outcome);
        AgentLog.Info($"codex turn {turn.Id} {turn.Summary(outcome)}");
    }

    /// <summary>
    /// Waits for an interrupted turn to complete; otherwise drops its thread, since a <c>turn/start</c> on a busy thread would
    /// steer the old turn.
    /// </summary>
    private async Task WaitForDrainAsync()
    {
        if (!IsDraining)
        {
            return;
        }
        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _drainWaiters.Add(waiter);
        try
        {
            await waiter.Task.WaitAsync(DrainTimeout);
        }
        catch (TimeoutException) when (IsDraining)
        {
            AgentLog.Error($"codex interrupted turn never completed; starting a new thread");
            _window.Reset();
            DiscardThread("drain timeout");
            EndDrain();
        }
        catch (TimeoutException)
        {
            // It completed at the last moment.
        }
    }

    private void EndDrain()
    {
        _drainingTurnId = null;
        _pendingStop = null;
        foreach (var waiter in _drainWaiters)
        {
            waiter.TrySetResult();
        }
        _drainWaiters.Clear();
    }

    private void Handle(CodexMessage message)
    {
        switch (message)
        {
            case CodexMessage.Response response:
                ResolveRequest(response);
                break;
            case CodexMessage.ServerRequest request:
                Decline(request);
                break;
            case CodexMessage.AgentDelta delta when IsCurrent(delta.ThreadId, delta.TurnId):
                _turn?.Append(delta.Delta);
                break;
            case CodexMessage.Activity activity when IsCurrent(activity.ThreadId, activity.TurnId):
                _turn?.Activity();
                break;
            case CodexMessage.AgentMessage answer when IsCurrent(answer.ThreadId, answer.TurnId):
                _finalAnswer = answer.Text;
                break;
            case CodexMessage.ErrorNotice notice:
                AgentLog.Error($"codex error notification {notice.Error.Info ?? "-"} willRetry {notice.WillRetry}");
                if (!notice.WillRetry && IsCurrent(notice.ThreadId, notice.TurnId))
                {
                    _turnError = notice.Error;
                }
                break;
            case CodexMessage.RateLimits limits:
                _lastRateLimits = limits.Limits;
                break;
            case CodexMessage.TurnCompleted completed:
                HandleCompleted(completed);
                break;
        }
    }

    private void HandleCompleted(CodexMessage.TurnCompleted completed)
    {
        if (completed.TurnId is { } turnId)
        {
            _completedTurnIds.Enqueue(turnId);
            if (_completedTurnIds.Count > 8)
            {
                _completedTurnIds.Dequeue();
            }
            if (turnId == _drainingTurnId)
            {
                EndDrain();
                return;
            }
        }
        if (_turn is { } turn && IsCurrent(completed.ThreadId, completed.TurnId))
        {
            CompleteTurn(turn, completed.Status, completed.Error);
        }
    }

    /// <summary>
    /// Declines a server to client request (approvals, elicitations), which never come with <c>approvalPolicy: never</c> and a
    /// read-only sandbox.
    /// </summary>
    private void Decline(CodexMessage.ServerRequest request)
    {
        AgentLog.Error($"codex server request {request.Method} declined");
        if (_child is not { } child)
        {
            return;
        }
        _actor.Post(async () =>
        {
            try
            {
                await child.SendAsync(CodexWire.DeclineServerRequest(request.Id).Encode());
            }
            catch (ChildProcessException)
            {
                // Its exit is reported by the event loop.
            }
        });
    }

    /// <summary>Whether a notification belongs to the running turn.</summary>
    private bool IsCurrent(string? threadId, string? turnId)
    {
        if (_turn is not { WasSent: true } || _turnThreadId is null || threadId != _turnThreadId)
        {
            return false;
        }
        if (turnId is null)
        {
            return true;
        }
        return turnId != _drainingTurnId && (_codexTurnId is null || turnId == _codexTurnId);
    }

    private void CompleteTurn(TurnTracker turn, string status, CodexTurnError? error)
    {
        switch (status)
        {
            case "completed":
                var answer = AnswerCleanup.Clean(_finalAnswer ?? turn.Text);
                if (answer.Length > 0)
                {
                    _window.RecordAnswer(_options.Now());
                    FinishTurn(turn, new AskEvent.Completed(answer));
                }
                else
                {
                    FinishTurn(turn, new AskEvent.Failed(
                        _turnError is { } notice ? CodexParser.ToAskError(notice, _lastRateLimits) : AskError.EmptyAnswer));
                }
                break;
            case "interrupted":
                FinishTurn(turn, new AskEvent.Cancelled(turn.Text));
                break;
            default:
                var failure = CodexParser.ToAskError(error ?? _turnError, _lastRateLimits);
                if (failure.Kind == AskErrorKind.ModelUnavailable)
                {
                    _cachedModels = null;
                }
                FinishTurn(turn, new AskEvent.Failed(failure));
                break;
        }
    }
}
