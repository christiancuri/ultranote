using UltraNote.Agents.Tests.Support;

namespace UltraNote.Agents.Tests;

/// <summary>Interleavings found in review of the Mac app, reproduced with the fake CLI's delayed replies.</summary>
public sealed class ProviderRaceTests : IDisposable
{
    private readonly FakeCli _claude = ClaudeFake.Create();

    public void Dispose() => _claude.Dispose();

    /// <summary>Output the CLI still streams for a cancelled turn must not reach the next one.</summary>
    [Fact]
    public async Task Claude_drained_output_does_not_leak_into_the_next_turn()
    {
        var (before, after) = ClaudeFake.Interrupted();
        const string Leak = """{"type":"stream_event","event":{"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"LEAKED"}}}""";
        const string Thinking = """{"type":"system","subtype":"thinking_tokens","estimated_tokens":5}""";
        _claude.Rule(ClaudeFake.InterruptRequest, FakeCli.Delayed(0.6, [Thinking, Leak, Leak, .. after]));
        _claude.Rule(ClaudeFake.UserTurn, before, ClaudeFake.FollowUp);
        var provider = ClaudeFake.Provider(_claude);
        await CancelAtFirstTextAsync(provider, ClaudeFake.Haiku);
        // Asked at once: it waits for the drain while the leaked lines arrive.
        var next = await provider.Ask(new AskRequest("O que eu pedi?", ClaudeFake.Haiku)).CollectAsync();
        Assert.Equal(new AskEvent.Completed(ClaudeFake.FollowUpAnswer), next.Terminal());
        Assert.Equal(ClaudeFake.FollowUpAnswer, next.StreamedText());
        Assert.DoesNotContain(new AskEvent.Thinking(), next);
        await provider.ShutdownAsync();
    }

    [Fact]
    public async Task Claude_respawns_when_an_interrupted_turn_never_ends()
    {
        _claude.Rule(ClaudeFake.InterruptRequest, []);
        _claude.Rule(ClaudeFake.UserTurn, ClaudeFake.Interrupted().Before, ClaudeFake.FollowUp);
        var provider = ClaudeFake.Provider(_claude);
        await CancelAtFirstTextAsync(provider, ClaudeFake.Haiku);
        var next = await provider.Ask(new AskRequest("Again", ClaudeFake.Haiku)).CollectAsync();
        Assert.Equal(new AskEvent.Completed(ClaudeFake.FollowUpAnswer), next.Terminal());
        Assert.Equal(2, _claude.SpawnCount);
        await provider.ShutdownAsync();
    }

    /// <summary>A shutdown while a turn waits for a drain must not spawn a child for that dead turn.</summary>
    [Fact]
    public async Task Claude_shutdown_while_waiting_for_a_drain_spawns_nothing()
    {
        _claude.Rule(ClaudeFake.InterruptRequest, []); // Never ends the old turn.
        _claude.Rule(ClaudeFake.UserTurn, ClaudeFake.Interrupted().Before);
        var provider = ClaudeFake.Provider(_claude);
        await CancelAtFirstTextAsync(provider, ClaudeFake.Haiku);
        var waiting = provider.Ask(new AskRequest("Again", ClaudeFake.Haiku));
        await Task.Delay(100);
        await provider.ShutdownAsync();
        Assert.Equal(new AskEvent.Cancelled(""), (await waiting.CollectAsync()).Terminal());
        await Task.Delay(500);
        Assert.Equal((1, 1), (_claude.SpawnCount, _claude.UserTurns()));
    }

    /// <summary>A warm-up arriving mid-answer (here with another effort) must not replace the child.</summary>
    [Fact]
    public async Task Claude_warm_up_during_a_turn_leaves_it_alone()
    {
        _claude.Rule(ClaudeFake.UserTurn, FakeCli.Delayed(0.5, ClaudeFake.FollowUp));
        var provider = ClaudeFake.Provider(_claude);
        var stream = provider.Ask(new AskRequest("Q", ClaudeFake.Haiku));
        await Eventually.HoldsAsync(() => _claude.UserTurns() == 1);
        await provider.WarmUpAsync(new AskConfiguration("haiku", AskEffort.Medium));
        Assert.Equal(new AskEvent.Completed(ClaudeFake.FollowUpAnswer), (await stream.CollectAsync()).Terminal());
        Assert.Equal(1, _claude.SpawnCount);
        await provider.ShutdownAsync();
    }

    /// <summary>A child stopped under a sent turn ends it as an exit, not a timeout.</summary>
    [Fact]
    public async Task Claude_stopping_the_child_ends_a_sent_turn()
    {
        _claude.Rule(ClaudeFake.UserTurn, []);
        var provider = ClaudeFake.Provider(_claude);
        var stream = provider.Ask(new AskRequest("Q", ClaudeFake.Haiku));
        await Eventually.HoldsAsync(() => _claude.UserTurns() == 1);
        await provider.StopChildForTestsAsync();
        Answers.AssertFailed(AskError.ProcessExited, (await stream.CollectAsync()).Terminal());
    }

    /// <summary>
    /// After a drain timeout, late notifications of the interrupted turn arrive while the next turn waits for its new thread;
    /// they must not stream into it or end it.
    /// </summary>
    [Fact]
    public async Task Codex_late_notifications_do_not_end_the_next_turn()
    {
        // The second thread/start answers 1.5 s late, inside the window where the late lines land.
        using var fake = CodexFake.Create([CodexFake.ThreadStarted], FakeCli.Delayed(1.5, [CodexFake.ThreadStarted]));
        var (streaming, completed) = CodexFake.Interrupted();
        var deltas = streaming.Where(line => line.Contains("agentMessage/delta", StringComparison.Ordinal)).ToArray();
        fake.Rule(CodexFake.TurnStartRequest,
            [CodexFake.TurnStarted(CodexFake.TurnId("codex_interrupted.jsonl")), .. deltas[..3]], CodexFake.Turn("codex_completed.jsonl"));
        // The old turn only answers the interrupt (and completes) after the 3 s drain timeout.
        fake.Rule(CodexFake.TurnInterruptRequest, FakeCli.Delayed(3.6, [CodexFake.EmptyResult, .. deltas[3..], completed]));
        var provider = CodexFake.Provider(fake);
        await CancelAtFirstTextAsync(provider, CodexFake.Luna);
        var next = await provider.Ask(new AskRequest("Say OK", CodexFake.Luna)).CollectAsync();
        Assert.Equal(new AskEvent.Completed("OK"), next.Terminal());
        Assert.Equal("OK", next.StreamedText());
        Assert.Equal(2, fake.Requests("thread/start").Length); // The drain timeout dropped the busy thread.
        await provider.ShutdownAsync();
    }

    /// <summary>
    /// Stopped while <c>turn/start</c> is in flight: the next turn waits until the old one is interrupted and completed, so it
    /// never lands on (and steers) an active turn.
    /// </summary>
    [Fact]
    public async Task Codex_stop_during_turn_start_blocks_the_next_turn()
    {
        using var fake = CodexFake.Create();
        var (streaming, completed) = CodexFake.Interrupted();
        var oldTurn = CodexFake.TurnId("codex_interrupted.jsonl");
        fake.Rule(CodexFake.TurnStartRequest,
            FakeCli.Delayed(0.5, [CodexFake.TurnStarted(oldTurn), .. streaming]), CodexFake.Turn("codex_completed.jsonl"));
        fake.Rule(CodexFake.TurnInterruptRequest, [CodexFake.EmptyResult, completed]);
        var provider = CodexFake.Provider(fake);
        var first = provider.Ask(new AskRequest("Tides", CodexFake.Luna));
        await Eventually.HoldsAsync(() => fake.Requests("turn/start").Length == 1);
        await provider.CancelAsync();
        Assert.Equal(new AskEvent.Cancelled(""), (await first.CollectAsync()).Terminal());

        var next = await provider.Ask(new AskRequest("Say OK", CodexFake.Luna)).CollectAsync();
        Assert.Equal(new AskEvent.Completed("OK"), next.Terminal());
        Assert.Equal("OK", next.StreamedText());
        Assert.Equal(
            ["turn/start", "turn/interrupt", "turn/start"],
            fake.Stdin.Select(line => line["method"]?.StringValue).Where(method => method?.StartsWith("turn/", StringComparison.Ordinal) == true));
        Assert.Equal(oldTurn, fake.Requests("turn/interrupt")[0]["params"]!["turnId"]!.StringValue);
        await provider.ShutdownAsync();
    }

    /// <summary>A warm-up arriving mid-answer must not drop the running turn's thread.</summary>
    [Fact]
    public async Task Codex_warm_up_during_a_turn_keeps_the_thread()
    {
        using var fake = CodexFake.Create();
        fake.Rule(CodexFake.TurnStartRequest, FakeCli.Delayed(0.5, CodexFake.Turn("codex_completed.jsonl")));
        var provider = CodexFake.Provider(fake);
        var stream = provider.Ask(new AskRequest("Q", CodexFake.Luna));
        await Eventually.HoldsAsync(() => fake.Requests("turn/start").Length == 1);
        await provider.WarmUpAsync(new AskConfiguration("gpt-6-luna", AskEffort.Medium));
        Assert.Equal(new AskEvent.Completed("OK"), (await stream.CollectAsync()).Terminal());
        Assert.Single(fake.Requests("thread/start"));
        Assert.Empty(fake.Requests("thread/unsubscribe"));
        await provider.ShutdownAsync();
    }

    /// <summary>A shutdown while the spawn is still looking for the program must not leave a child running afterwards.</summary>
    [Theory]
    [InlineData(AskProviderId.Claude)]
    [InlineData(AskProviderId.Codex)]
    public async Task Shutdown_during_a_spawn_leaves_no_child(AskProviderId id)
    {
        var locator = new BinaryLocator(new FixedSearch(_claude.Binary, delay: TimeSpan.FromMilliseconds(400)));
        var provider = new AskProviders(new AskProviderOptions { Workspace = _claude.Workspace }, locator).Provider(id);
        var warm = provider.WarmUpAsync(CodexFake.Luna);
        await Task.Delay(100);
        await provider.ShutdownAsync();
        await warm;
        await Task.Delay(500);
        Assert.Equal(0, _claude.SpawnCount);
    }

    private static async Task CancelAtFirstTextAsync(IAskProvider provider, AskConfiguration configuration)
    {
        await foreach (var item in provider.Ask(new AskRequest("Escreva", configuration)))
        {
            if (item is AskEvent.TextDelta)
            {
                await provider.CancelAsync();
            }
        }
    }
}
