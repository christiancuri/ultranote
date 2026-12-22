using System.Text.RegularExpressions;

namespace UltraNote.Agents.Tests.Support;

/// <summary>Recorded Codex app-server turns as rules of a fake CLI.</summary>
internal static partial class CodexFake
{
    public const string ThreadId = "THREAD";
    public const string TurnStartRequest = "\"method\":\"turn/start\"";
    public const string TurnInterruptRequest = "\"method\":\"turn/interrupt\"";
    public const string EmptyResult = """{"id":__ID__,"result":{}}""";
    public const string ThreadStarted = """{"id":__ID__,"result":{"thread":{"id":"THREAD"}}}""";
    public static readonly AskConfiguration Luna = new("gpt-6-luna", AskEffort.Low);

    /// <summary>A fake that answers everything but <c>turn/start</c>.</summary>
    public static FakeCli Create(params IReadOnlyList<string>[] threadStarts)
    {
        var fake = new FakeCli();
        fake.Rule("\"method\":\"initialize\"", [EmptyResult]);
        fake.Rule("\"method\":\"model/list\"",
            [.. Fixture.Lines("codex_model_list.jsonl").Select(line => line.Replace("{\"id\": 2,", "{\"id\": __ID__,", StringComparison.Ordinal))]);
        fake.Rule("\"method\":\"thread/start\"", threadStarts.Length > 0 ? threadStarts : [[ThreadStarted]]);
        fake.Rule("\"method\":\"thread/unsubscribe\"", [EmptyResult]);
        return fake;
    }

    /// <summary>Notifications of a recorded turn (responses dropped), moved onto our fake thread id.</summary>
    public static string[] Notifications(string fixture) =>
    [
        .. Fixture.Lines(fixture).Where(line => JsonValue.Parse(line)?["method"] is not null)
            .Select(line => ThreadIdMember().Replace(line, $"\"threadId\": \"{ThreadId}\"")),
    ];

    public static string TurnId(string fixture) =>
        Fixture.Lines(fixture).Select(line => JsonValue.Parse(line)?["params"]?["turnId"]?.StringValue).OfType<string>().First();

    public static string TurnStarted(string turnId) => $$$$"""{"id":__ID__,"result":{"turn":{"id":"{{{{turnId}}}}","status":"inProgress"}}}""";

    /// <summary>A full turn: the <c>turn/start</c> response, then the recorded notifications.</summary>
    public static string[] Turn(string fixture) => [TurnStarted(TurnId(fixture)), .. Notifications(fixture)];

    /// <summary>The interrupted recording: what streams, and the line that completes the turn.</summary>
    public static (string[] Streaming, string Completed) Interrupted()
    {
        var lines = Notifications("codex_interrupted.jsonl");
        var completed = lines.Last(line => line.Contains("\"turn/completed\"", StringComparison.Ordinal));
        return ([.. lines.Where(line => line != completed)], completed);
    }

    public static CodexProvider Provider(FakeCli fake, TestClock? clock = null)
    {
        clock ??= new TestClock();
        return new CodexProvider(
            fake.Locator(), new AskProviderOptions { Workspace = fake.Workspace, Now = () => clock.Now }, "test", () => ["alpha", "my server"]);
    }

    public static JsonValue[] Requests(this FakeCli fake, string method) => [.. fake.Stdin.Where(line => line["method"]?.StringValue == method)];

    [GeneratedRegex("""
        "threadId": "[^"]*"
        """)]
    private static partial Regex ThreadIdMember();
}
