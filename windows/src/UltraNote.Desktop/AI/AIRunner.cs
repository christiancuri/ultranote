using System.Text;
using UltraNote.Agents;
using UltraNote.Bridge;
using UltraNote.Desktop.Localization;

namespace UltraNote.Desktop.AI;

/// <summary>
/// Answers the AI panel: one question at a time, its events streamed to the page. A question asked while another one is being
/// answered fails as busy; one asked right after a cancel waits for that answer to end. Never logs request or answer text.
/// UI thread only.
/// </summary>
public sealed class AIRunner
{
    /// <summary>The longest a question waits to learn whether the CLI can answer; it is then asked anyway.</summary>
    public static readonly TimeSpan PreflightTimeout = TimeSpan.FromSeconds(6);

    /// <summary>The longest a question waits for a cancelled one to end.</summary>
    public static readonly TimeSpan HandoverTimeout = TimeSpan.FromSeconds(5);

    private readonly AIService _service;
    private readonly IAIPage _page;
    private readonly Strings _strings;
    private readonly TimeProvider _time;
    private Run? _current;

    /// <summary>The CLI holding a conversation that a question which is no follow-up must not see.</summary>
    private AskProviderId? _conversation;

    public AIRunner(AIService service, IAIPage page, Strings strings, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(strings);
        _service = service;
        _page = page;
        _strings = strings;
        _time = time ?? TimeProvider.System;
        service.SettingsChanged += (_, e) => OnSettingsChanged(e);
    }

    /// <summary>A question is being answered.</summary>
    public bool IsAnswering => _current is { IsAnswering: true };

    /// <summary>The page's <c>aiAsk</c>.</summary>
    public void Ask(AIAskMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (_service.IsClosed)
        {
            return;
        }
        var settings = _service.Settings;
        var delivery = new AnswerDelivery(message.RequestId, _page.SendAIEventAsync, _time);
        if (!settings.Enabled)
        {
            delivery.Finish(AIEventType.Failed, error: new AIEventError("disabled", _strings[StringKey.AIErrorDisabled], CanOpenSettings: true));
            return;
        }
        if (IsAnswering)
        {
            delivery.Finish(AIEventType.Failed, error: Describe(AskError.Busy, settings.Provider));
            return;
        }
        var previous = _current?.Answered ?? Task.CompletedTask;
        var run = new Run(message, settings, delivery);
        _current = run;
        run.Answered = AnswerAsync(run, previous);
        AILog.Info($"ai request {message.RequestId} sent ({settings.Provider.ToId()})");
    }

    /// <summary>The page's <c>aiCancel</c>. The page gets one <c>cancelled</c> event with the text so far, and nothing after it.</summary>
    public void Cancel(string requestId)
    {
        if (_current is { } run && run.Message.RequestId == requestId)
        {
            Stop(run, tellPage: true);
        }
    }

    /// <summary>The page's <c>aiReset</c>: the panel closed. The next question starts a fresh conversation.</summary>
    public void Reset()
    {
        StopCurrent(tellPage: false);
        ForgetConversation();
    }

    /// <summary>
    /// The page is given another document: the answer is about a text that is gone. A panel still open is told it was cancelled.
    /// </summary>
    public void DocumentReplaced()
    {
        StopCurrent(tellPage: true);
        ForgetConversation();
    }

    /// <summary>The page is gone or loads again: nobody waits for the answer any more.</summary>
    public void PageLost() => Reset();

    /// <summary>
    /// Optional, when the panel is about to open from a menu or a shortcut: checks the CLI and starts it, without a model call,
    /// while the user types.
    /// </summary>
    public async Task WarmUpAsync()
    {
        var settings = _service.Settings;
        if (!settings.Enabled || _service.IsClosed || IsAnswering)
        {
            return;
        }
        try
        {
            await _service.WhenAppliedAsync();
            var status = await _service.PreflightAsync(settings.Provider);
            if (status is { Problem: null } && !_service.IsClosed && !IsAnswering && _service.Settings == settings)
            {
                await _service.ProviderFor(settings.Provider).WarmUpAsync(settings.Configuration);
            }
        }
#pragma warning disable CA1031 // The question will tell.
        catch (Exception error)
#pragma warning restore CA1031
        {
            AILog.Error("ai warm-up", error);
        }
    }

    /// <summary>Ends the answer and the providers, within <see cref="AIService.ShutdownTimeout"/>.</summary>
    public Task ShutdownAsync()
    {
        StopCurrent(tellPage: false);
        return _service.ShutdownAsync();
    }

    private void OnSettingsChanged(AISettingsChangedEventArgs e)
    {
        bool IsStopped(AskProviderId id) =>
            !e.Current.Enabled || e.Current.Provider != id || e.Current.PathOverrideFor(id) != e.Previous.PathOverrideFor(id);

        if (_current is { } run && IsStopped(run.Provider))
        {
            Stop(run, tellPage: true);
        }
        if (_conversation is { } holder && IsStopped(holder))
        {
            _conversation = null; // Its process is being stopped, and the conversation with it.
        }
    }

    private void StopCurrent(bool tellPage)
    {
        if (_current is { } run)
        {
            Stop(run, tellPage);
        }
    }

    private static void Stop(Run run, bool tellPage)
    {
        run.Delivery.Stop(tellPage ? run.Text.ToString() : null);
        if (run.IsAnswering)
        {
            run.IsStopped = true;
            run.Cancellation.Cancel();
        }
    }

    private void ForgetConversation()
    {
        if (_conversation is { } id && !_service.IsClosed)
        {
            _conversation = null;
            _ = ResetAsync(_service.ProviderFor(id));
        }
    }

    private static async Task ResetAsync(IAskProvider provider)
    {
        try
        {
            await provider.ResetConversationAsync();
        }
#pragma warning disable CA1031 // The next question tells whether the CLI still works.
        catch (Exception error)
#pragma warning restore CA1031
        {
            AILog.Error("ai reset", error);
        }
    }

    private async Task AnswerAsync(Run run, Task previous)
    {
        try
        {
            await StreamAsync(run, previous, run.Cancellation.Token);
        }
        catch (OperationCanceledException) when (run.IsStopped)
        {
            // Told where it was stopped.
        }
#pragma warning disable CA1031 // The panel has to stop waiting, whatever happened.
        catch (Exception error)
#pragma warning restore CA1031
        {
            AILog.Error($"ai request {run.Message.RequestId}", error);
            FinishUnreadable(run);
        }
        finally
        {
            run.IsDone = true;
            run.Cancellation.Dispose();
        }
    }

    private async Task StreamAsync(Run run, Task previous, CancellationToken cancelled)
    {
        try
        {
            await previous.WaitAsync(HandoverTimeout, _time, cancelled);
        }
        catch (TimeoutException error)
        {
            AILog.Error("waiting for the cancelled answer", error);
        }
        await _service.WhenAppliedAsync().WaitAsync(cancelled);
        if (await ProblemAsync(run.Provider, cancelled) is { } problem)
        {
            Fail(run, problem);
            return;
        }

        var provider = _service.ProviderFor(run.Provider);
        var isFollowUp = await ContinueConversationAsync(run, provider, cancelled);
        cancelled.ThrowIfCancellationRequested();
        _conversation = run.Provider;
        await foreach (var item in provider.Ask(new AskRequest(Prompt(run, isFollowUp), run.Settings.Configuration), cancelled))
        {
            // A stopped answer is read to its end, so that the next question finds the CLI free. The delivery drops the events.
            Forward(run, item);
            if (item.IsTerminal)
            {
                return;
            }
        }
        FinishUnreadable(run);
    }

    /// <summary>
    /// Why the CLI cannot answer, known in a moment: asking Codex with nobody logged in takes 13 s to fail.
    /// </summary>
    private async Task<AskError?> ProblemAsync(AskProviderId id, CancellationToken cancelled)
    {
        try
        {
            return (await _service.PreflightAsync(id).WaitAsync(PreflightTimeout, _time, cancelled))?.Problem;
        }
        catch (TimeoutException)
        {
            return null; // Slow is no reason to refuse.
        }
    }

    /// <summary>
    /// Whether the CLI still knows the note and what was said. If it does but must not (a new conversation), it forgets it first.
    /// </summary>
    private async Task<bool> ContinueConversationAsync(Run run, IAskProvider provider, CancellationToken cancelled)
    {
        if (_conversation != run.Provider)
        {
            return false;
        }
        if (run.Message.FollowUp)
        {
            return await provider.GetConversationExpiresAtAsync().WaitAsync(cancelled) > _time.GetUtcNow();
        }
        _conversation = null;
        await ResetAsync(provider).WaitAsync(cancelled);
        return false;
    }

    private static string Prompt(Run run, bool isFollowUp)
    {
        var message = run.Message;
        var action = NoteActions.FromId(message.Action);
        // With a preset the editor sends its label as the instruction; the template says it all.
        return new NotePrompt(action is null ? message.Instruction : "")
        {
            Action = action,
            Language = message.Language,
            Selection = message.Selection,
            Note = run.Settings.IncludeNote ? message.Note : null,
            FollowUp = isFollowUp,
        }.Text;
    }

    private void Forward(Run run, AskEvent item)
    {
        switch (item)
        {
            case AskEvent.Thinking:
                run.Delivery.Thinking();
                break;
            case AskEvent.TextDelta delta:
                run.Text.Append(delta.Text);
                run.Delivery.Text(delta.Text);
                break;
            case AskEvent.Completed completed:
                run.Delivery.Finish(AIEventType.Completed, completed.Text);
                break;
            case AskEvent.Cancelled cancelled:
                run.Delivery.Finish(AIEventType.Cancelled, cancelled.PartialText);
                break;
            case AskEvent.Failed failed:
                Fail(run, failed.Error);
                _service.Learn(run.Provider, failed.Error);
                break;
        }
    }

    private void Fail(Run run, AskError error)
    {
        AILog.Info($"ai request {run.Message.RequestId} failed: {error.Code}");
        run.Delivery.Finish(AIEventType.Failed, error: Describe(error, run.Provider));
    }

    private void FinishUnreadable(Run run) => run.Delivery.Finish(
        AIEventType.Failed, error: new AIEventError("other", _strings[StringKey.AIErrorUnreadable], CanOpenSettings: false));

    private AIEventError Describe(AskError error, AskProviderId provider) => new(
        error.Code, AskPresentation.Message(error, provider, _time.GetUtcNow()).ToString(_strings.Culture), error.CanOpenSettings);

    /// <summary>One question.</summary>
    private sealed class Run(AIAskMessage message, AISettings settings, AnswerDelivery delivery)
    {
        public AIAskMessage Message { get; } = message;

        /// <summary>As they were when it was asked.</summary>
        public AISettings Settings { get; } = settings;

        public AskProviderId Provider => Settings.Provider;

        public AnswerDelivery Delivery { get; } = delivery;

        public CancellationTokenSource Cancellation { get; } = new();

        /// <summary>The answer so far.</summary>
        public StringBuilder Text { get; } = new();

        public bool IsStopped { get; set; }

        /// <summary>The CLI has nothing more to say.</summary>
        public bool IsDone { get; set; }

        public bool IsAnswering => !IsStopped && !IsDone;

        /// <summary>Ends when the CLI is free for the next question. Never fails.</summary>
        public Task Answered { get; set; } = Task.CompletedTask;
    }
}
