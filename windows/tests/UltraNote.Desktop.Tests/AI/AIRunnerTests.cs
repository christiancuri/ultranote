using UltraNote.Agents;
using UltraNote.Bridge;
using UltraNote.Desktop.AI;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests.AI;

public sealed class AIRunnerTests
{
    [Fact]
    public void An_answer_reaches_the_page_in_order() => AIApp.Run(async app =>
    {
        await app.AskAsync("a");
        Assert.Equal(["status", "ask"], app.Claude.Calls);
        app.Claude.Say(new AskEvent.Thinking());
        app.Claude.Say("One");
        await app.EventsAsync(2);
        app.Claude.Say(new AskEvent.Thinking());
        app.Claude.Say(" two");
        app.Claude.Say(new AskEvent.Completed("One two."));
        await app.EventsAsync(5);
        Assert.Equal(["Thinking", "Delta:One", "Thinking", "Delta: two", "Completed:One two."], app.Page.Of("a"));
        Assert.False(app.Model.Runner.IsAnswering);
    });

    [Fact]
    public void Fast_text_is_joined() => AIApp.Run(async app =>
    {
        await app.AskAsync("a");
        app.Claude.Say("0");
        await app.EventsAsync(1); // The first text does not wait.
        for (var index = 1; index <= 500; index++)
        {
            app.Claude.Say($",{index}");
        }
        await AIApp.SettleAsync();
        Assert.Single(app.Page.Events);
        app.Interval();
        await app.EventsAsync(2);
        app.Claude.Say("!");
        app.Claude.Say(new AskEvent.Completed("done")); // Nor does the end.
        await app.EventsAsync(4);
        Assert.Equal(string.Join(',', Enumerable.Range(0, 501)) + "!", string.Concat(app.Page.Events.Take(3).Select(item => item.Text)));
        Assert.Equal(AIEventType.Completed, app.Page.Events[^1].Type);
    });

    [Fact]
    public void A_slow_page_gets_one_event_at_a_time() => AIApp.Run(async app =>
    {
        var page = new TaskCompletionSource();
        app.Page.Work = () => page.Task;
        await app.AskAsync("a");
        app.Claude.Say("1");
        await app.EventsAsync(1);
        app.Claude.Say("2");
        app.Claude.Say("3");
        app.Claude.Say(new AskEvent.Failed(AskError.TimedOut));
        app.Interval();
        await app.EventsAsync(1);
        page.SetResult();
        await app.EventsAsync(3);
        Assert.Equal(["Delta:1", "Delta:23", "Failed:timedOut"], app.Page.Of("a"));
    });

    [Fact]
    public void A_page_that_refuses_an_event_still_gets_the_next() => AIApp.Run(async app =>
    {
        app.Page.Work = () => throw new InvalidOperationException("no page");
        await app.AskAsync("a");
        app.Claude.Say("1");
        app.Claude.Say(new AskEvent.Completed("1"));
        await app.EventsAsync(2);
    });

    [Fact]
    public void A_cancel_ends_the_answer_at_once_and_nothing_follows() => AIApp.Run(async app =>
    {
        app.Claude.EndsWhenCancelled = false;
        await app.AskAsync("a");
        app.Claude.Say("Half");
        await app.EventsAsync(1);
        app.Claude.Say(" an");
        await AIApp.SettleAsync();
        app.Model.Runner.Cancel("another");
        Assert.True(app.Model.Runner.IsAnswering);
        app.Model.Runner.Cancel("a");
        Assert.False(app.Model.Runner.IsAnswering);
        Assert.True(app.Claude.IsCancelled);
        app.Claude.Say(" answer");
        app.Claude.Say(new AskEvent.Completed("Half an answer"));
        app.Interval();
        await app.EventsAsync(2);
        Assert.Equal(["Delta:Half", "Cancelled:Half an"], app.Page.Of("a"));
    });

    [Fact]
    public void A_cancel_after_the_end_says_nothing_more() => AIApp.Run(async app =>
    {
        await app.AskAsync("a");
        app.Claude.Say(new AskEvent.Completed("Yes"));
        await app.EventsAsync(1);
        app.Model.Runner.Cancel("a");
        app.Model.Runner.Reset();
        await app.EventsAsync(1);
    });

    [Fact]
    public void A_cancel_before_the_cli_was_asked_asks_nothing() => AIApp.Run(async app =>
    {
        var status = new TaskCompletionSource<AskProviderStatus>();
        app.Claude.Status = () => status.Task;
        app.Model.Runner.Ask(AIApp.Question("a"));
        app.Model.Runner.Cancel("a");
        status.SetResult(FakeProvider.LoggedIn);
        await app.EventsAsync(1);
        Assert.Equal(["Cancelled"], app.Page.Of("a"));
        Assert.Empty(app.Claude.Requests);
    });

    [Fact]
    public void A_second_question_is_refused_while_the_first_goes_on() => AIApp.Run(async app =>
    {
        await app.AskAsync("a");
        app.Model.Runner.Ask(AIApp.Question("b"));
        app.Claude.Say(new AskEvent.Completed("A"));
        await app.EventsAsync(2);
        Assert.Equal(["Failed:busy"], app.Page.Of("b"));
        Assert.Equal(["Completed:A"], app.Page.Of("a"));
        Assert.Single(app.Claude.Requests);
    });

    [Fact]
    public void A_question_right_after_a_cancel_waits_for_the_cli() => AIApp.Run(async app =>
    {
        app.Claude.EndsWhenCancelled = false;
        await app.AskAsync("a");
        app.Model.Runner.Cancel("a");
        app.Model.Runner.Ask(AIApp.Question("b"));
        await AIApp.SettleAsync();
        Assert.Single(app.Claude.Requests);
        app.Claude.Say(new AskEvent.Cancelled(""));
        await UiThread.Until(() => app.Claude.Requests.Count == 2);
        app.Claude.Say(new AskEvent.Completed("B"));
        await app.EventsAsync(2);
        Assert.Equal(["Completed:B"], app.Page.Of("b"));
    });

    [Fact]
    public void A_cancelled_answer_that_never_ends_does_not_block_for_ever() => AIApp.Run(async app =>
    {
        app.Claude.EndsWhenCancelled = false;
        await app.AskAsync("a");
        app.Model.Runner.Cancel("a");
        app.Model.Runner.Ask(AIApp.Question("b"));
        app.Time.Advance(AIRunner.HandoverTimeout);
        await app.EventsAsync(2);
        Assert.Equal(["Failed:busy"], app.Page.Of("b"));
    });

    [Fact]
    public void With_nobody_logged_in_the_question_fails_without_being_asked() => AIApp.Run(async app =>
    {
        app.Codex.Status = () => Task.FromResult(FakeProvider.LoggedIn with { LoggedIn = false });
        app.Model.Runner.Ask(AIApp.Question("a"));
        await app.EventsAsync(1);
        var error = app.Page.Events[0].Error!;
        Assert.Equal(new AIEventError("notLoggedIn", "You are not logged in to Codex. Log in, then try again.", true), error);
        Assert.Empty(app.Codex.Requests);

        app.Codex.Status = () => Task.FromResult(FakeProvider.LoggedIn); // The user logged in.
        await app.AskAsync("b", provider: app.Codex);
        app.Codex.Say(new AskEvent.Completed("B"));
        await app.EventsAsync(2);
        await app.AskAsync("c", provider: app.Codex);
        Assert.Equal(2, app.Codex.Calls.Count(call => call == "status")); // Known to be fine: not asked again.
    }, """{"provider": "codex"}""");

    [Fact]
    public void A_status_that_hangs_or_fails_does_not_stop_the_question() => AIApp.Run(async app =>
    {
        app.Claude.Status = () => new TaskCompletionSource<AskProviderStatus>().Task;
        app.Model.Runner.Ask(AIApp.Question("a"));
        await AIApp.SettleAsync();
        Assert.Empty(app.Claude.Requests);
        app.Time.Advance(AIRunner.PreflightTimeout);
        await UiThread.Until(() => app.Claude.Requests.Count == 1);

        app.Codex.Status = () => throw new IOException("no folder");
        app.Model.Service.Update(settings => settings with { Provider = AskProviderId.Codex });
        await app.AskAsync("b", provider: app.Codex);
    });

    [Fact]
    public void A_login_lost_since_the_check_is_noticed() => AIApp.Run(async app =>
    {
        await app.AskAsync("a");
        app.Claude.Status = () => Task.FromResult(FakeProvider.LoggedIn with { LoggedIn = false });
        app.Claude.Say(new AskEvent.Failed(AskError.NotLoggedIn));
        await UiThread.Until(() => app.Model.Service.StateOf(AskProviderId.Claude).Status is { LoggedIn: false });
        Assert.Equal(["Failed:notLoggedIn"], app.Page.Of("a"));
    });

    [Fact]
    public void Another_provider_ends_the_answer_and_starts_without_the_old_conversation() => AIApp.Run(async app =>
    {
        await app.AskAsync("a");
        app.Claude.Say(new AskEvent.Completed("A"));
        app.Claude.ExpiresAt = app.Time.GetUtcNow().AddMinutes(30);
        await app.EventsAsync(1);
        await app.AskAsync("b", followUp: true);
        app.Claude.Say("Half");
        await app.EventsAsync(2);

        app.Model.Service.Update(settings => settings with { Provider = AskProviderId.Codex });
        await app.EventsAsync(3);
        Assert.Equal(["Delta:Half", "Cancelled:Half"], app.Page.Of("b"));
        Assert.Contains("shutdown", app.Claude.Calls);
        Assert.Equal([new AIState(true, "Claude Code"), new AIState(true, "Codex")], app.Page.States);

        await app.AskAsync("c", followUp: true, provider: app.Codex);
        Assert.Contains("<note>\nthe note\n</note>", app.Codex.Requests[0].Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("reset", app.Codex.Calls);
    });

    [Fact]
    public void Turning_ai_off_ends_the_answer_and_refuses_the_next() => AIApp.Run(async app =>
    {
        await app.AskAsync("a");
        app.Model.Settings.IsEnabled = false;
        app.Model.Runner.Ask(AIApp.Question("b"));
        await app.EventsAsync(2);
        Assert.Equal(["Cancelled"], app.Page.Of("a"));
        Assert.Equal(["Failed:disabled"], app.Page.Of("b"));
        Assert.False(app.Page.States[^1].Enabled);
        Assert.Contains("shutdown", app.Claude.Calls);
    });

    [Fact]
    public void A_settings_change_that_matters_not_leaves_the_answer_alone() => AIApp.Run(async app =>
    {
        await app.AskAsync("a");
        app.Model.Service.Update(settings => settings with { ClaudeModel = "opus", CodexPath = "/x/codex" });
        app.Claude.Say(new AskEvent.Completed("A"));
        await app.EventsAsync(1);
        Assert.Equal(["Completed:A"], app.Page.Of("a"));
        Assert.DoesNotContain("shutdown", app.Claude.Calls);
        Assert.Single(app.Page.States);
        await app.AskAsync("b");
        Assert.Equal(["sonnet", "opus"], app.Claude.Requests.Select(request => request.Configuration.Model));
    });

    [Fact]
    public void A_page_that_loads_again_gets_nothing_of_the_old_answer() => AIApp.Run(async app =>
    {
        app.Claude.EndsWhenCancelled = false;
        await app.AskAsync("a");
        app.Claude.Say("1");
        await app.EventsAsync(1);
        app.Claude.Say("2");
        await AIApp.SettleAsync();
        app.Model.PageChanged(isReady: false);
        app.Claude.Say("3");
        app.Claude.Say(new AskEvent.Completed("123"));
        app.Interval();
        app.Model.PageChanged(isReady: true);
        await app.EventsAsync(1);
        Assert.Equal(2, app.Page.States.Count);
        Assert.Contains("reset", app.Claude.Calls);

        await app.AskAsync("b");
        app.Claude.Say(new AskEvent.Completed("B"));
        await app.EventsAsync(2);
        Assert.Equal(["Completed:B"], app.Page.Of("b"));
    });

    [Fact]
    public void An_event_stuck_in_a_dead_page_does_not_hold_up_the_new_one() => AIApp.Run(async app =>
    {
        app.Page.Work = () => new TaskCompletionSource().Task;
        await app.AskAsync("a");
        app.Claude.Say("1");
        await app.EventsAsync(1);
        app.Model.PageChanged(isReady: false);
        app.Page.Work = () => Task.CompletedTask;
        await app.AskAsync("b");
        app.Claude.Say(new AskEvent.Completed("B"));
        await app.EventsAsync(2);
    });

    [Fact]
    public void Another_document_cancels_the_answer_and_forgets_the_conversation() => AIApp.Run(async app =>
    {
        app.Claude.EndsWhenCancelled = false;
        await app.AskAsync("a");
        app.Model.Runner.DocumentReplaced();
        app.Claude.Say("late");
        app.Claude.Say(new AskEvent.Completed("late"));
        await app.EventsAsync(1);
        Assert.Equal(["Cancelled"], app.Page.Of("a"));
        Assert.Equal("reset", app.Claude.Calls[^1]);
        app.Model.Runner.DocumentReplaced(); // Nothing left to forget.
        Assert.Equal(1, app.Claude.Calls.Count(call => call == "reset"));
    });

    [Fact]
    public void Closing_the_panel_forgets_the_conversation() => AIApp.Run(async app =>
    {
        await app.AskAsync("a");
        app.Model.Runner.Cancel("a"); // What the page sends when the panel closes mid-answer.
        app.Model.Runner.Reset();
        Assert.Equal("reset", app.Claude.Calls[^1]);
        await app.AskAsync("b");
        Assert.Equal(["status", "ask", "reset", "ask"], app.Claude.Calls);
    });

    [Fact]
    public void A_follow_up_repeats_the_note_only_when_the_cli_forgot_it() => AIApp.Run(async app =>
    {
        async Task<string> PromptAsync(string id, bool followUp)
        {
            await app.AskAsync(id, followUp);
            app.Claude.Say(new AskEvent.Completed("ok"));
            await UiThread.Until(() => !app.Model.Runner.IsAnswering);
            app.Claude.ExpiresAt = app.Time.GetUtcNow().AddMinutes(30);
            return app.Claude.Requests[^1].Prompt;
        }

        Assert.Contains("<note>", await PromptAsync("a", false), StringComparison.Ordinal);
        Assert.DoesNotContain("<note>", await PromptAsync("b", true), StringComparison.Ordinal);
        app.Time.Advance(TimeSpan.FromMinutes(31));
        Assert.Contains("<note>", await PromptAsync("c", true), StringComparison.Ordinal);
        Assert.DoesNotContain("reset", app.Claude.Calls);
        Assert.Contains("<note>", await PromptAsync("d", false), StringComparison.Ordinal);
        Assert.Equal(["reset", "ask"], app.Claude.Calls[^2..]);
    });

    [Fact]
    public void The_prompt_follows_the_preset_and_the_settings() => AIApp.Run(async app =>
    {
        app.Model.Runner.Ask(new AIAskMessage("a", "Translate to German") { Action = "translate", Language = "German", Selection = "Oi", Note = "N" });
        await UiThread.Until(() => app.Claude.Requests.Count == 1);
        var prompt = app.Claude.Requests[0].Prompt;
        Assert.Equal(new NotePrompt("") { Action = NoteAction.Translate, Language = "German", Selection = "Oi" }.Text, prompt);
        Assert.Equal(new AskConfiguration("opus", AskEffort.High), app.Claude.Requests[0].Configuration);
    }, """{"includeNote": false, "claudeModel": "opus", "claudeEffort": "high"}""");

    [Fact]
    public void A_broken_answer_ends_with_a_text_in_the_users_language() => AIApp.Run(async app =>
    {
        await app.AskAsync("a");
        app.Claude.Break(new InvalidOperationException("internal"));
        await app.EventsAsync(1);
        Assert.Equal(new AIEventError("other", app.Strings[StringKey.AIErrorUnreadable], false), app.Page.Events[0].Error);
        Assert.Equal("Não foi possível ler a resposta. Tente de novo.", app.Page.Events[0].Error!.Message);
        Assert.False(app.Model.Runner.IsAnswering);
    }, language: LanguageChoice.PortugueseBrazil);

    [Fact]
    public void Warming_up_checks_first_and_starts_only_a_cli_that_works() => AIApp.Run(async app =>
    {
        app.Claude.Status = () => Task.FromResult(AskProviderStatus.NotInstalled);
        await app.Model.Runner.WarmUpAsync();
        Assert.Equal(["status"], app.Claude.Calls);
        app.Claude.Status = () => Task.FromResult(FakeProvider.LoggedIn);
        await app.Model.Runner.WarmUpAsync();
        Assert.Equal(["status", "status", "warm sonnet"], app.Claude.Calls);
        app.Model.Settings.IsEnabled = false;
        await app.Model.Runner.WarmUpAsync();
        Assert.Equal("shutdown", app.Claude.Calls[^1]);
    });

    [Fact]
    public void Closing_the_app_stops_both_and_nothing_starts_again() => AIApp.Run(async app =>
    {
        await app.AskAsync("a");
        app.Claude.Say("1");
        await app.EventsAsync(1);
        await app.Model.ShutdownAsync();
        Assert.True(app.Claude.IsCancelled);
        Assert.Equal(["status", "ask", "shutdown"], app.Claude.Calls);
        Assert.Equal(["shutdown"], app.Codex.Calls);

        app.Model.Runner.Ask(AIApp.Question("b"));
        app.Model.Settings.IsEnabled = false;
        await app.Model.Settings.OpenAsync();
        await app.Model.Runner.WarmUpAsync();
        app.Model.PageChanged(isReady: false);
        await app.Model.ShutdownAsync();
        await app.EventsAsync(1);
        Assert.Equal(3, app.Claude.Calls.Count);
    });

    [Fact]
    public void Closing_during_the_check_never_asks() => AIApp.Run(async app =>
    {
        var status = new TaskCompletionSource<AskProviderStatus>();
        app.Claude.Status = () => status.Task;
        app.Model.Runner.Ask(AIApp.Question("a"));
        await app.Model.ShutdownAsync();
        status.SetResult(FakeProvider.LoggedIn);
        await app.EventsAsync(0);
        Assert.Empty(app.Claude.Requests);
    });

    [Fact]
    public void Closing_never_hangs() => AIApp.Run(async app =>
    {
        app.Claude.Shutdown = () => new TaskCompletionSource().Task;
        app.Codex.Shutdown = () => throw new InvalidOperationException("no");
        await app.AskAsync("a");
        var closing = app.Model.ShutdownAsync();
        await AIApp.SettleAsync();
        Assert.False(closing.IsCompleted);
        app.Time.Advance(AIService.ShutdownTimeout);
        await closing;
    });

    [Fact]
    public void The_real_clis_need_no_process_to_start_and_stop() => UiThread.Run(async () =>
    {
        var model = new AskAIModel(new AskAIServices(
            new FakePage(), new CliProviders("1.0"), new MemoryStore("{\"conversationWindowMinutes\": 5}"), new Strings(), _ => Task.FromResult<string?>(null)));
        Assert.True(model.IsEnabled);
        await model.ShutdownAsync();
    });
}
