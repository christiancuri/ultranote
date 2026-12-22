namespace UltraNote.Agents.Tests.Support;

/// <summary><c>shared/vectors/agents/*.json</c>. The Swift tests write the expected values.</summary>
internal static class Vectors
{
    public static JsonValue Load(string file) => JsonValue.Parse(
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "vectors", "agents", file + ".json"))) ?? throw new InvalidDataException(file);

    public static IReadOnlyList<JsonValue> Cases(string file, string section) => Load(file)[section]?.ArrayValue ?? [];

    // Neutral JSON forms of the parsed values, the same as in the Swift tests' Vectors.swift.

    public static JsonValue Vector(this AskError error) =>
        Members(("code", error.Code), ("resetsAt", Seconds(error.ResetsAt)), ("detail", Text(error.Detail)));

    public static JsonValue Vector(this AskModel model) => Members(
        ("id", model.Id), ("displayName", model.DisplayName), ("description", Text(model.Description)),
        ("efforts", Texts(model.Efforts.Select(effort => effort.RawValue))), ("defaultEffort", Text(model.DefaultEffort?.RawValue)),
        ("supportsFast", model.SupportsFast), ("isDefault", model.IsDefault));

    public static JsonValue Vector(this ClaudeMessage message) => message switch
    {
        ClaudeMessage.TextDelta delta => Members(("kind", "textDelta"), ("text", delta.Text)),
        ClaudeMessage.Activity => Members(("kind", "activity")),
        ClaudeMessage.ToolResult => Members(("kind", "toolResult")),
        ClaudeMessage.AssistantError error => Members(("kind", "assistantError"), ("code", error.Code), ("status", Number(error.Status))),
        ClaudeMessage.RateLimit { Limit: var limit } => Members(
            ("kind", "rateLimit"), ("status", limit.Status), ("resetsAt", Seconds(limit.ResetsAt)),
            ("usingOverage", limit.UsingOverage), ("blocksRequests", limit.BlocksRequests)),
        ClaudeMessage.ApiRetry retry => Members(("kind", "apiRetry"), ("attempt", Number(retry.Attempt)), ("status", Number(retry.Status))),
        ClaudeMessage.Result { Value: var result } => Members(
            ("kind", "result"), ("isError", result.IsError), ("text", Text(result.Text)), ("terminalReason", Text(result.TerminalReason)),
            ("apiErrorStatus", Number(result.ApiErrorStatus)), ("wasAborted", result.WasAborted)),
        ClaudeMessage.ControlResponse response => Members(
            ("kind", "controlResponse"), ("id", response.Id), ("success", response.Success), ("response", response.Response), ("error", Text(response.Error))),
        _ => Members(("kind", "ignored")),
    };

    public static JsonValue Vector(this CodexMessage message) => message switch
    {
        CodexMessage.Response response => Members(("kind", "response"), ("id", response.Id), ("result", response.Result), ("error", Text(response.Error))),
        CodexMessage.ServerRequest request => Members(("kind", "serverRequest"), ("id", request.Id), ("method", request.Method)),
        CodexMessage.AgentDelta delta => Turn("agentDelta", delta.ThreadId, delta.TurnId, ("delta", delta.Delta)),
        CodexMessage.Activity activity => Turn("activity", activity.ThreadId, activity.TurnId),
        CodexMessage.AgentMessage answer => Turn("agentMessage", answer.ThreadId, answer.TurnId, ("text", answer.Text)),
        CodexMessage.TurnCompleted turn => Turn("turnCompleted", turn.ThreadId, turn.TurnId, ("status", turn.Status), ("error", TurnError(turn.Error))),
        CodexMessage.ErrorNotice notice => Turn("error", notice.ThreadId, notice.TurnId, ("error", TurnError(notice.Error)), ("willRetry", notice.WillRetry)),
        CodexMessage.RateLimits { Limits: var limits } => Members(
            ("kind", "rateLimits"), ("reached", limits.ReachedResets.Count), ("resetsAt", Seconds(limits.ResetsAt))),
        _ => Members(("kind", "ignored")),
    };

    public static JsonValue Texts(IEnumerable<string> values) => JsonValue.Array(values.Select(value => (JsonValue)value));

    public static JsonValue Members(params (string Key, JsonValue? Value)[] members) =>
        JsonValue.Object(members.Where(member => member.Value is not null).Select(member => (member.Key, member.Value!)));

    public static JsonValue? Text(string? value) => value is null ? null : (JsonValue)value;

    private static JsonValue? Number(long? value) => value is { } number ? (JsonValue)number : null;

    private static JsonValue Turn(string kind, string? threadId, string? turnId, params (string, JsonValue?)[] fields) =>
        Members([("kind", kind), ("threadId", Text(threadId)), ("turnId", Text(turnId)), .. fields]);

    private static JsonValue? TurnError(CodexTurnError? error) =>
        error is null ? null : Members(("message", error.Message), ("info", Text(error.Info)));

    private static JsonValue? Seconds(DateTimeOffset? date)
    {
        if (date is not { } value)
        {
            return null;
        }
        var seconds = (value - DateTimeOffset.UnixEpoch).TotalSeconds;
        return Math.Round(seconds) == seconds ? (JsonValue)(long)seconds : seconds;
    }
}
