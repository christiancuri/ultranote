namespace UltraNote.Agents.Tests.Support;

/// <summary>Recorded Claude Code turns as rules of a fake CLI.</summary>
internal static class ClaudeFake
{
    public const string FollowUpAnswer = "Uma redação de 800 palavras sobre a história do café no Brasil.";
    public const string InitializeRequest = "\"subtype\":\"initialize\"";
    public const string InterruptRequest = "\"subtype\":\"interrupt\"";
    public const string UserTurn = "\"type\":\"user\"";
    public static readonly AskConfiguration Haiku = new("haiku", AskEffort.Low);

    public static string[] FollowUp => Fixture.Lines("claude_followup.jsonl");

    /// <summary>The <c>initialize</c> control response, answered for any request id.</summary>
    public static string[] Initialize => [.. Fixture.Lines("claude_initialize.jsonl").Select(line => WithAnyId(line, "c1"))];

    public static FakeCli Create()
    {
        var fake = new FakeCli();
        fake.Rule(InitializeRequest, Initialize);
        return fake;
    }

    public static string[] ControlSuccess(string response = "{}") =>
        [$$$"""{"type":"control_response","response":{"subtype":"success","request_id":"__ID__","response":{{{response}}}}}"""];

    /// <summary>The interrupted recording: what streams before the interrupt, and what the CLI prints after it.</summary>
    public static (string[] Before, string[] After) Interrupted()
    {
        var lines = Fixture.Lines("claude_interrupted.jsonl");
        var split = Array.FindIndex(lines, line => line.Contains("\"type\": \"control_response\"", StringComparison.Ordinal));
        return (lines[..split], [.. lines[split..].Select(line => WithAnyId(line, "c2"))]);
    }

    public static ClaudeProvider Provider(FakeCli fake, TestClock? clock = null, TimeSpan? firstTokenTimeout = null)
    {
        clock ??= new TestClock();
        var options = new AskProviderOptions { Workspace = fake.Workspace, Now = () => clock.Now };
        return new ClaudeProvider(fake.Locator(), options with { FirstTokenTimeout = firstTokenTimeout ?? options.FirstTokenTimeout });
    }

    public static int UserTurns(this FakeCli fake) => fake.Stdin.Count(line => line["type"]?.StringValue == "user");

    public static bool WasInterrupted(this FakeCli fake) => fake.Stdin.Any(line => line["request"]?["subtype"]?.StringValue == "interrupt");

    private static string WithAnyId(string line, string id) =>
        line.Replace($"\"request_id\": \"{id}\"", "\"request_id\": \"__ID__\"", StringComparison.Ordinal);
}
