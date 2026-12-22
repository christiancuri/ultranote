using System.Text;
using UltraNote.Agents.Tests.Support;

namespace UltraNote.Agents.Tests;

/// <summary>The parsers on whole recorded turns. Single lines are covered by the wire vectors.</summary>
public class ParserTests
{
    [Fact]
    public void Json_round_trips_with_sorted_keys()
    {
        var value = JsonValue.Object(
            ("b", JsonValue.Array(1, 2.5, "x/y é", JsonValue.Null, true)), ("a", JsonValue.Object(("nested", false))));
        Assert.Equal("""{"a":{"nested":false},"b":[1,2.5,"x/y é",null,true]}""", value.ToString());
        var parsed = JsonValue.Parse(value.Encode())!;
        Assert.Equal(value, parsed);
        Assert.Equal(1, parsed["b"]![0]!.IntValue);
        Assert.Equal(2.5, parsed["b"]![1]!.DoubleValue);
        Assert.True(parsed["b"]![4]!.BoolValue);
        Assert.Null(parsed["b"]![5]);
        Assert.Null(parsed["a"]![0]);
        Assert.Null(JsonValue.Parse("{oops"));
        Assert.Null(JsonValue.Parse(new byte[] { (byte)'"', 0xFF, (byte)'"' }));
    }

    [Fact]
    public void Claude_follow_up_turn()
    {
        var messages = Claude("claude_followup.jsonl");
        var text = string.Concat(messages.OfType<ClaudeMessage.TextDelta>().Select(delta => delta.Text));
        Assert.Equal("Uma redação de 800 palavras sobre a história do café no Brasil.", text);
        var result = Assert.IsType<ClaudeMessage.Result>(messages[^1]).Value;
        Assert.Equal((false, text, false), (result.IsError, result.Text, result.WasAborted));
        // A rejected five-hour window while overage is in use does not block requests.
        var limit = messages.OfType<ClaudeMessage.RateLimit>().First().Limit;
        Assert.Equal(("rejected", true, false), (limit.Status, limit.UsingOverage, limit.BlocksRequests));
    }

    [Fact]
    public void Claude_interrupted_turn_is_aborted_not_an_error()
    {
        var messages = Claude("claude_interrupted.jsonl");
        Assert.True(messages.Count(message => message is ClaudeMessage.Activity) >= 4, "thinking blocks before text");
        Assert.Contains(messages, message => message is ClaudeMessage.ControlResponse { Id: "c2", Success: true });
        var result = Assert.IsType<ClaudeMessage.Result>(messages[^1]).Value;
        Assert.True(result.WasAborted && result.IsError, "terminal_reason tells it apart");
    }

    [Fact]
    public void Claude_tool_turn_has_tool_use_then_text()
    {
        var messages = Claude("claude_screen_read.jsonl");
        var tool = Array.FindIndex(messages, message => message is ClaudeMessage.ToolResult);
        Assert.InRange(tool, 0, Array.FindIndex(messages, message => message is ClaudeMessage.TextDelta));
    }

    [Theory]
    [InlineData("claude_bad_model.jsonl", "model_not_found", AskErrorKind.ModelUnavailable)]
    [InlineData("claude_not_logged_in.jsonl", "authentication_failed", AskErrorKind.NotLoggedIn)]
    [InlineData("claude_not_logged_in.jsonl", null, AskErrorKind.NotLoggedIn)] // falls back to the message
    public void Claude_errors(string fixture, string? code, AskErrorKind expected)
    {
        var messages = Claude(fixture);
        var result = Assert.IsType<ClaudeMessage.Result>(messages[^1]).Value;
        Assert.True(result.IsError);
        Assert.Contains(messages, message => message is ClaudeMessage.AssistantError error && (code is null || error.Code == code));
        Assert.Equal(expected, ClaudeParser.Error(result, code, null).Kind);
    }

    [Fact]
    public void Codex_completed_turn()
    {
        var messages = Codex("codex_completed.jsonl");
        Assert.Contains(messages, message => message is CodexMessage.AgentDelta { Delta: "OK" });
        Assert.Contains(messages, message => message is CodexMessage.AgentMessage { Text: "OK" });
        var turn = Assert.IsType<CodexMessage.TurnCompleted>(messages[^1]);
        Assert.Equal(("completed", null, "01a1eefe-8664-7760-8ecc-808c9e3f4c44"), (turn.Status, turn.Error, turn.TurnId));
        Assert.False(messages.OfType<CodexMessage.RateLimits>().First().Limits.AnyReached);
    }

    [Fact]
    public void Codex_interrupted_turn_has_no_final_message()
    {
        var messages = Codex("codex_interrupted.jsonl");
        var text = string.Concat(messages.OfType<CodexMessage.AgentDelta>().Select(delta => delta.Delta));
        Assert.StartsWith("Ocean tides are", text, StringComparison.Ordinal);
        Assert.DoesNotContain(messages, message => message is CodexMessage.AgentMessage);
        Assert.Equal("interrupted", Assert.IsType<CodexMessage.TurnCompleted>(messages[^1]).Status);
    }

    [Fact]
    public void Codex_model_not_found()
    {
        var messages = Codex("codex_model_not_found.jsonl");
        Assert.Equal("modelNotFound", messages.OfType<CodexMessage.ErrorNotice>().First(notice => !notice.WillRetry).Error.Info);
        var turn = Assert.IsType<CodexMessage.TurnCompleted>(messages[^1]);
        Assert.Equal("failed", turn.Status);
        Assert.Equal(AskError.ModelUnavailable, CodexParser.ToAskError(turn.Error, null));
    }

    [Theory]
    [InlineData("2.1.327 (Claude Code)\n", "2.1.327")]
    [InlineData("\n", null)]
    public void Claude_version(string output, string? expected) => Assert.Equal(expected, ClaudeProvider.Version(output));

    [Theory]
    [InlineData("codex-cli 0.166.0\r\n", "0.166.0")]
    [InlineData("", null)]
    public void Codex_version(string output, string? expected) => Assert.Equal(expected, CodexProvider.Version(output));

    [Theory]
    [InlineData("warning: x\n{\"loggedIn\": true, \"email\": \"someone@example.com\"}", true)]
    [InlineData("{\"loggedIn\": false}", false)]
    [InlineData("{\"loggedIn\": 1}", null)]
    [InlineData("oops", null)]
    public void Claude_login(string output, bool? expected) => Assert.Equal(expected, ClaudeProvider.LoggedIn(output));

    [Theory]
    [InlineData(0, "\nLogged in using ChatGPT", true)]
    [InlineData(1, "Not logged in", false)]
    [InlineData(0, "Not logged in", false)]
    [InlineData(1, "Logged in", false)]
    public void Codex_login(int status, string output, bool expected) => Assert.Equal(expected, CodexProvider.LoggedIn(status, output));

    private static ClaudeMessage[] Claude(string fixture) =>
        [.. Fixture.Lines(fixture).Select(line => ClaudeParser.Parse(Encoding.UTF8.GetBytes(line)))];

    private static CodexMessage[] Codex(string fixture) =>
        [.. Fixture.Lines(fixture).Select(line => CodexParser.Parse(Encoding.UTF8.GetBytes(line)))];
}
