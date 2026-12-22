using System.Diagnostics;
using UltraNote.Agents.Tests.Support;

namespace UltraNote.Agents.Tests;

/// <summary>ClaudeProvider end to end against a fake CLI replaying recorded stream-json logs.</summary>
public sealed class ClaudeProviderTests : IDisposable
{
    private static readonly AskConfiguration Haiku = ClaudeFake.Haiku;
    private readonly FakeCli _fake = ClaudeFake.Create();

    public void Dispose() => _fake.Dispose();

    [Fact]
    public async Task Answers_and_sends_the_prompt_verbatim()
    {
        const string Prompt = "  O que eu pedi?\n\"ação\" 👩🏽‍💻  ";
        _fake.Rule(ClaudeFake.UserTurn, ClaudeFake.FollowUp);
        var provider = ClaudeFake.Provider(_fake);
        await provider.WarmUpAsync(Haiku);

        var events = await provider.Ask(new AskRequest(Prompt, Haiku)).CollectAsync();
        Assert.Equal(new AskEvent.Completed(ClaudeFake.FollowUpAnswer), events.Terminal());
        Assert.Equal(ClaudeFake.FollowUpAnswer, events.StreamedText());
        Assert.Equal(Prompt, _fake.Stdin.First(line => line["type"]?.StringValue == "user")["message"]!["content"]!.StringValue);
        Assert.Contains(await provider.GetModelsAsync(), model => model is { Id: "haiku", DisplayName: "Haiku 5.5" });
        Assert.Equal(1, _fake.SpawnCount); // Models come from the warm child's initialize.
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task Starts_with_the_verified_arguments()
    {
        var provider = ClaudeFake.Provider(_fake);
        await provider.WarmUpAsync(Haiku);
        Assert.Equal(ClaudeWire.Arguments("haiku", AskEffort.Low, SystemPrompt.Text), _fake.ArgumentsOfSpawn(1));
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task Cancel_mid_answer_keeps_the_process_usable()
    {
        var (before, after) = ClaudeFake.Interrupted();
        _fake.Rule(ClaudeFake.InterruptRequest, after);
        _fake.Rule(ClaudeFake.UserTurn, before, ClaudeFake.FollowUp);
        var provider = ClaudeFake.Provider(_fake);

        var events = new List<AskEvent>();
        await foreach (var item in provider.Ask(new AskRequest("Escreva uma redação", Haiku)))
        {
            events.Add(item);
            if (item is AskEvent.TextDelta)
            {
                await provider.CancelAsync();
            }
        }
        Assert.IsType<AskEvent.Thinking>(events[0]);
        Assert.StartsWith("**", Assert.IsType<AskEvent.Cancelled>(events.Terminal()).PartialText, StringComparison.Ordinal);
        await Eventually.HoldsAsync(_fake.WasInterrupted);

        // The aborted result is drained; the next question gets its own answer on the same process.
        var next = await provider.Ask(new AskRequest("O que eu pedi?", Haiku)).CollectAsync();
        Assert.Equal(new AskEvent.Completed(ClaudeFake.FollowUpAnswer), next.Terminal());
        Assert.Equal(ClaudeFake.FollowUpAnswer, next.StreamedText());
        Assert.Equal(1, _fake.SpawnCount);
        await provider.ShutdownAsync();
    }

    [Theory]
    [InlineData("token")]
    [InlineData("enumerator token")]
    [InlineData("break")]
    public async Task A_reader_that_leaves_interrupts_the_answer(string how)
    {
        var (before, after) = ClaudeFake.Interrupted();
        _fake.Rule(ClaudeFake.InterruptRequest, after);
        _fake.Rule(ClaudeFake.UserTurn, before, ClaudeFake.FollowUp);
        var provider = ClaudeFake.Provider(_fake);
        using var source = new CancellationTokenSource();
        var stream = provider.Ask(new AskRequest("Q", Haiku), how == "token" ? source.Token : default);
        var events = new List<AskEvent>();
        await foreach (var item in stream.WithCancellation(how == "enumerator token" ? source.Token : default))
        {
            events.Add(item);
            if (item is not AskEvent.TextDelta)
            {
                continue;
            }
            if (how == "break")
            {
                break;
            }
            await source.CancelAsync();
        }
        if (how != "break")
        {
            Assert.IsType<AskEvent.Cancelled>(events.Terminal()); // No exception: the stream ends as with CancelAsync.
        }
        await Eventually.HoldsAsync(_fake.WasInterrupted);
        var next = await provider.Ask(new AskRequest("Q", Haiku)).CollectAsync();
        Assert.Equal(new AskEvent.Completed(ClaudeFake.FollowUpAnswer), next.Terminal());
        await provider.ShutdownAsync();
    }

    [Theory]
    [InlineData("claude_bad_model.jsonl", AskErrorKind.ModelUnavailable)]
    [InlineData("claude_not_logged_in.jsonl", AskErrorKind.NotLoggedIn)]
    public async Task Maps_error_results(string fixture, AskErrorKind expected)
    {
        _fake.Rule(ClaudeFake.UserTurn, Fixture.Lines(fixture));
        var provider = ClaudeFake.Provider(_fake);
        var events = await provider.Ask(new AskRequest("Hi", Haiku)).CollectAsync();
        Assert.Equal(expected, Assert.IsType<AskEvent.Failed>(events.Terminal()).Error.Kind);
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task A_rejected_rate_limit_without_overage_is_a_usage_limit()
    {
        _fake.Rule(ClaudeFake.UserTurn,
        [
            """{"type":"rate_limit_event","rate_limit_info":{"status":"rejected","resetsAt":1795024200,"isUsingOverage":false}}""",
            """{"type":"assistant","message":{"content":[{"type":"text","text":"You've hit your limit"}]},"error":"rate_limit"}""",
            """{"type":"result","subtype":"success","is_error":true,"result":"You've hit your limit","terminal_reason":"api_error"}""",
        ]);
        var provider = ClaudeFake.Provider(_fake);
        var events = await provider.Ask(new AskRequest("Hi", Haiku)).CollectAsync();
        Answers.AssertFailed(AskError.UsageLimit(DateTimeOffset.FromUnixTimeSeconds(1_795_024_200)), events.Terminal());
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task A_process_exit_fails_the_turn_and_respawns_next_time()
    {
        _fake.Rule(ClaudeFake.UserTurn, [FakeCli.Exit], ClaudeFake.FollowUp);
        var provider = ClaudeFake.Provider(_fake);
        var first = await provider.Ask(new AskRequest("Hi", Haiku)).CollectAsync();
        Answers.AssertFailed(AskError.ProcessExited, first.Terminal());
        var second = await provider.Ask(new AskRequest("Hi", Haiku)).CollectAsync();
        Assert.Equal(new AskEvent.Completed(ClaudeFake.FollowUpAnswer), second.Terminal());
        Assert.Equal(2, _fake.SpawnCount);
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task First_token_timeout()
    {
        _fake.Rule(ClaudeFake.UserTurn, []);
        var provider = ClaudeFake.Provider(_fake, firstTokenTimeout: TimeSpan.FromMilliseconds(300));
        var events = await provider.Ask(new AskRequest("Hi", Haiku)).CollectAsync();
        Answers.AssertFailed(AskError.TimedOut, events.Terminal());
        await Eventually.HoldsAsync(_fake.WasInterrupted);
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task A_second_question_while_answering_is_busy()
    {
        _fake.Rule(ClaudeFake.UserTurn, []);
        var provider = ClaudeFake.Provider(_fake);
        var first = provider.Ask(new AskRequest("Hi", Haiku));
        var second = await provider.Ask(new AskRequest("Again", Haiku)).CollectAsync();
        Assert.Equal([new AskEvent.Failed(AskError.Busy)], second);
        await provider.CancelAsync();
        Assert.Equal(new AskEvent.Cancelled(""), (await first.CollectAsync()).Terminal());
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task Model_and_effort_switch_in_process()
    {
        _fake.Rule("\"subtype\":\"set_model\"", ClaudeFake.ControlSuccess("""{"model":"claude-sonnet-5-5"}"""));
        _fake.Rule("\"subtype\":\"apply_flag_settings\"", ClaudeFake.ControlSuccess());
        var provider = ClaudeFake.Provider(_fake);
        await provider.WarmUpAsync(Haiku);
        await provider.WarmUpAsync(new AskConfiguration("sonnet", AskEffort.High));
        Assert.Equal(1, _fake.SpawnCount);
        var requests = _fake.Stdin.Select(line => line["request"]).ToArray();
        Assert.Contains(requests, request => request?["subtype"]?.StringValue == "set_model" && request["model"]?.StringValue == "sonnet");
        Assert.Contains(requests, request => request?["settings"]?["effortLevel"]?.StringValue == "high");
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task A_refused_model_switch_respawns()
    {
        _fake.Rule("\"subtype\":\"set_model\"",
            ["""{"type":"control_response","response":{"subtype":"error","request_id":"__ID__","error":"Model 'x' not found"}}"""]);
        var provider = ClaudeFake.Provider(_fake);
        await provider.WarmUpAsync(Haiku);
        await provider.WarmUpAsync(new AskConfiguration("x", AskEffort.Low));
        Assert.Equal(2, _fake.SpawnCount);
        Assert.Contains("x", _fake.ArgumentsOfSpawn(2));
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task The_conversation_window_decides_follow_ups()
    {
        var clock = new TestClock();
        _fake.Rule(ClaudeFake.UserTurn, ClaudeFake.FollowUp);
        var provider = ClaudeFake.Provider(_fake, clock);
        Assert.Null(await provider.GetConversationExpiresAtAsync());
        await provider.Ask(new AskRequest("One", Haiku)).CollectAsync();
        Assert.Equal(clock.Now.AddMinutes(30), await provider.GetConversationExpiresAtAsync());

        clock.Advance(1799);
        await provider.WarmUpAsync(Haiku);
        Assert.Equal(1, _fake.SpawnCount); // A follow-up inside the window keeps the process.
        await provider.Ask(new AskRequest("Two", Haiku)).CollectAsync();

        clock.Advance(1801);
        await provider.WarmUpAsync(Haiku);
        Assert.Equal(2, _fake.SpawnCount); // After it, a fresh process is a fresh conversation.
        Assert.Null(await provider.GetConversationExpiresAtAsync());

        await provider.ResetConversationAsync();
        await provider.WarmUpAsync(Haiku);
        Assert.Equal(3, _fake.SpawnCount);
        await provider.ShutdownAsync();
    }

    [Theory]
    [InlineData(false, AskErrorKind.NotInstalled)]
    [InlineData(true, AskErrorKind.InstallationIncomplete)]
    public async Task Without_a_program(bool isIncomplete, AskErrorKind expected)
    {
        var options = new AskProviderOptions { Workspace = _fake.Workspace };
        foreach (var id in Enum.GetValues<AskProviderId>())
        {
            var provider = new AskProviders(options, new BinaryLocator(new FixedSearch(null, isIncomplete))).Provider(id);
            var events = await provider.Ask(new AskRequest("Hi", Haiku)).CollectAsync();
            Assert.Equal(expected, Assert.IsType<AskEvent.Failed>(Assert.Single(events)).Error.Kind);
            Assert.Equal(expected, (await provider.GetStatusAsync()).Problem?.Kind);
            Assert.Equal(expected, (await Assert.ThrowsAsync<AskException>(provider.GetModelsAsync)).Error.Kind);
        }
    }

    [Fact]
    public async Task Status_reads_only_the_login_flag()
    {
        _fake.Command("--version", stdout: "2.1.327 (Claude Code)\n");
        // Claude answers with exit code 1 when logged out, and the JSON still counts.
        _fake.Command("auth", stdout: """{"loggedIn": false, "email": "someone@example.com", "orgName": "Org"}""", status: 1);
        Assert.Equal(new AskProviderStatus(true, _fake.Binary.FoundAt, "2.1.327", false), await ClaudeFake.Provider(_fake).GetStatusAsync());
    }

    [Fact]
    public async Task The_models_probe_times_out()
    {
        using var silent = new FakeCli();
        var provider = ClaudeFake.Provider(silent);
        provider.ModelsProbeTimeout = TimeSpan.FromMilliseconds(300);
        var clock = Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<AskException>(provider.GetModelsAsync);
        Assert.Equal(AskError.ProcessExited, error.Error);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task The_models_probe_needs_no_conversation()
    {
        var provider = ClaudeFake.Provider(_fake);
        Assert.Contains(await provider.GetModelsAsync(), model => model.IsDefault);
        await provider.GetModelsAsync();
        Assert.Equal(1, _fake.SpawnCount);
        Assert.Equal(0, _fake.UserTurns());
    }
}
