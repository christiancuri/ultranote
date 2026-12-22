using UltraNote.Agents.Tests.Support;

namespace UltraNote.Agents.Tests;

/// <summary>CodexProvider end to end against a fake app-server replaying recorded JSON-RPC logs.</summary>
public sealed class CodexProviderTests : IDisposable
{
    private static readonly AskConfiguration Luna = CodexFake.Luna;
    private readonly FakeCli _fake = CodexFake.Create();

    public void Dispose() => _fake.Dispose();

    [Fact]
    public async Task Completes_with_the_verified_thread_and_turn_parameters()
    {
        _fake.Rule(CodexFake.TurnStartRequest, CodexFake.Turn("codex_completed.jsonl"));
        var provider = CodexFake.Provider(_fake);
        await provider.WarmUpAsync(Luna);
        var events = await provider.Ask(new AskRequest("Say OK", Luna)).CollectAsync();
        Assert.Equal(new AskEvent.Completed("OK"), events.Terminal());
        Assert.Equal("OK", events.StreamedText());

        Assert.Equal(["initialize", "initialized"], _fake.Stdin.Take(2).Select(line => line["method"]!.StringValue));
        var start = Assert.Single(_fake.Requests("thread/start"));
        Assert.Equal(CodexWire.ThreadStart(start["id"]!.IntValue!.Value, "gpt-6-luna", AskEffort.Low, _fake.Workspace.Directory, SystemPrompt.Text), start);
        Assert.True(start["params"]!["ephemeral"]!.BoolValue);
        Assert.Equal("read-only", start["params"]!["sandbox"]!.StringValue);
        Assert.Null(start["params"]!["config"]!["features"]); // It would discard the spawn flags.
        var turn = Assert.Single(_fake.Requests("turn/start"));
        Assert.Equal(CodexWire.TurnStart(turn["id"]!.IntValue!.Value, CodexFake.ThreadId, "Say OK", Luna), turn);
        Assert.Equal(CodexWire.Arguments(["alpha", "my server"]), _fake.ArgumentsOfSpawn(1));
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task Cancel_mid_answer_then_the_thread_answers_again()
    {
        var (streaming, completed) = CodexFake.Interrupted();
        var oldTurn = CodexFake.TurnId("codex_interrupted.jsonl");
        _fake.Rule(CodexFake.TurnStartRequest, [CodexFake.TurnStarted(oldTurn), .. streaming], CodexFake.Turn("codex_completed.jsonl"));
        _fake.Rule(CodexFake.TurnInterruptRequest, [CodexFake.EmptyResult, completed]);
        var provider = CodexFake.Provider(_fake);

        var events = new List<AskEvent>();
        await foreach (var item in provider.Ask(new AskRequest("Write 500 words about tides", Luna)))
        {
            events.Add(item);
            if (item is AskEvent.TextDelta && events.Count > 3)
            {
                await provider.CancelAsync();
            }
        }
        Assert.StartsWith("Ocean tides", Assert.IsType<AskEvent.Cancelled>(events.Terminal()).PartialText, StringComparison.Ordinal);

        var next = await provider.Ask(new AskRequest("Say OK", Luna)).CollectAsync();
        Assert.Equal(new AskEvent.Completed("OK"), next.Terminal());
        Assert.Equal("OK", next.StreamedText());
        Assert.Equal(oldTurn, _fake.Requests("turn/interrupt")[0]["params"]!["turnId"]!.StringValue);
        Assert.Single(_fake.Requests("thread/start")); // The same thread keeps the context.
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task A_model_not_found_turn_fails()
    {
        _fake.Rule(CodexFake.TurnStartRequest, CodexFake.Turn("codex_model_not_found.jsonl"));
        var provider = CodexFake.Provider(_fake);
        var events = await provider.Ask(new AskRequest("Say hi", Luna)).CollectAsync();
        Answers.AssertFailed(AskError.ModelUnavailable, events.Terminal());
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task An_unknown_model_is_rejected_before_any_thread()
    {
        var provider = CodexFake.Provider(_fake);
        var events = await provider.Ask(new AskRequest("Say hi", new AskConfiguration("gpt-9-does-not-exist", AskEffort.Low))).CollectAsync();
        Assert.Equal([new AskEvent.Failed(AskError.ModelUnavailable)], events);
        Assert.Empty(_fake.Requests("thread/start"));
        Assert.Empty(_fake.Requests("turn/start"));
        var models = await provider.GetModelsAsync();
        Assert.Equal(10, models.Count);
        Assert.True(models.First(model => model.Id == "gpt-6-luna").SupportsFast);
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task Fast_uses_the_priority_tier()
    {
        _fake.Rule(CodexFake.TurnStartRequest, CodexFake.Turn("codex_completed.jsonl"));
        var provider = CodexFake.Provider(_fake);
        await provider.Ask(new AskRequest("Q", new AskConfiguration("gpt-6-luna", AskEffort.Medium, Fast: true))).CollectAsync();
        var turn = _fake.Requests("turn/start")[0]["params"]!;
        Assert.Equal(("priority", "medium"), (turn["serviceTierForTurn"]!.StringValue, turn["effort"]!.StringValue));
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task An_empty_model_resolves_to_the_listed_default()
    {
        _fake.Rule(CodexFake.TurnStartRequest, CodexFake.Turn("codex_completed.jsonl"));
        var provider = CodexFake.Provider(_fake);
        var configuration = new AskConfiguration("", AskEffort.Low);
        await provider.WarmUpAsync(configuration);
        var events = await provider.Ask(new AskRequest("Q", configuration)).CollectAsync();
        Assert.Equal(new AskEvent.Completed("OK"), events.Terminal());
        Assert.Equal("gpt-6.2-sol", Assert.Single(_fake.Requests("thread/start"))["params"]!["model"]!.StringValue);
        Assert.Equal("gpt-6.2-sol", _fake.Requests("turn/start")[0]["params"]!["model"]!.StringValue);
        Assert.Single(_fake.Requests("model/list")); // The list is cached.
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task Completed_without_text_is_an_empty_answer()
    {
        _fake.Rule(CodexFake.TurnStartRequest,
        [
            CodexFake.TurnStarted("T1"),
            """{"id":99,"method":"item/commandExecution/requestApproval","params":{"threadId":"THREAD","turnId":"T1"}}""",
            """{"method":"item/started","params":{"threadId":"THREAD","turnId":"T1","item":{"type":"reasoning","id":"r1"}}}""",
            """{"method":"turn/completed","params":{"threadId":"THREAD","turn":{"id":"T1","status":"completed","error":null,"items":[]}}}""",
        ]);
        var provider = CodexFake.Provider(_fake);
        var events = await provider.Ask(new AskRequest("Q", Luna)).CollectAsync();
        Assert.Equal([new AskEvent.Thinking(), new AskEvent.Failed(AskError.EmptyAnswer)], events);
        await Eventually.HoldsAsync(() => _fake.Stdin.Contains(CodexWire.DeclineServerRequest(99))); // Server requests are declined.
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task A_usage_limit_carries_the_reset_time()
    {
        const string Error = """{"message":"You've hit your usage limit.","codexErrorInfo":"usageLimitExceeded"}""";
        _fake.Rule(CodexFake.TurnStartRequest,
        [
            CodexFake.TurnStarted("T1"),
            """{"method":"account/rateLimits/updated","params":{"rateLimits":{"primary":{"usedPercent":100,"resetsAt":1795574707},"secondary":{"usedPercent":40,"resetsAt":1795999999}}}}""",
            """{"method":"error","params":{"threadId":"THREAD","turnId":"T1","willRetry":false,"error":ERROR}}""".Replace("ERROR", Error, StringComparison.Ordinal),
            """{"method":"turn/completed","params":{"threadId":"THREAD","turn":{"id":"T1","status":"failed","error":ERROR}}}""".Replace("ERROR", Error, StringComparison.Ordinal),
        ]);
        var provider = CodexFake.Provider(_fake);
        var events = await provider.Ask(new AskRequest("Q", Luna)).CollectAsync();
        Answers.AssertFailed(AskError.UsageLimit(DateTimeOffset.FromUnixTimeSeconds(1_795_574_707)), events.Terminal());
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task A_process_exit_fails_the_turn_and_respawns_next_time()
    {
        _fake.Rule(CodexFake.TurnStartRequest, [FakeCli.Exit], CodexFake.Turn("codex_completed.jsonl"));
        var provider = CodexFake.Provider(_fake);
        Answers.AssertFailed(AskError.ProcessExited, (await provider.Ask(new AskRequest("Q", Luna)).CollectAsync()).Terminal());
        Assert.Equal(new AskEvent.Completed("OK"), (await provider.Ask(new AskRequest("Q", Luna)).CollectAsync()).Terminal());
        Assert.Equal(2, _fake.SpawnCount);
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task The_conversation_window_reuses_or_replaces_the_thread()
    {
        var clock = new TestClock();
        _fake.Rule(CodexFake.TurnStartRequest, CodexFake.Turn("codex_completed.jsonl"));
        var provider = CodexFake.Provider(_fake, clock);
        await provider.SetConversationWindowAsync(TimeSpan.FromSeconds(60));
        await provider.Ask(new AskRequest("One", Luna)).CollectAsync();
        clock.Advance(59);
        await provider.WarmUpAsync(Luna);
        Assert.Single(_fake.Requests("thread/start"));
        clock.Advance(61);
        await provider.WarmUpAsync(Luna);
        Assert.Equal(2, _fake.Requests("thread/start").Length);
        Assert.Single(_fake.Requests("thread/unsubscribe"));
        Assert.Equal(1, _fake.SpawnCount);
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task Status_reads_the_login_from_stderr()
    {
        _fake.Command("--version", stdout: "codex-cli 0.166.0\n");
        _fake.Command("login", stderr: "Logged in using ChatGPT\n");
        var provider = CodexFake.Provider(_fake);
        Assert.Equal(new AskProviderStatus(true, _fake.Binary.FoundAt, "0.166.0", true), await provider.GetStatusAsync());
        _fake.Command("login", stderr: "Not logged in\n", status: 1);
        Assert.False((await provider.GetStatusAsync()).LoggedIn);
    }
}
