namespace UltraNote.Agents;

/// <summary>One parsed app-server message, reduced to what the provider acts on.</summary>
internal abstract record CodexMessage
{
    public sealed record Response(long Id, JsonValue? Result, string? Error) : CodexMessage;

    public sealed record ServerRequest(JsonValue Id, string Method) : CodexMessage;

    public sealed record AgentDelta(string? ThreadId, string? TurnId, string Delta) : CodexMessage;

    /// <summary>A non-message item started (reasoning, tool call): model activity.</summary>
    public sealed record Activity(string? ThreadId, string? TurnId) : CodexMessage;

    public sealed record AgentMessage(string? ThreadId, string? TurnId, string Text) : CodexMessage;

    public sealed record TurnCompleted(string? ThreadId, string? TurnId, string Status, CodexTurnError? Error) : CodexMessage;

    /// <summary>An <c>error</c> notification; <paramref name="WillRetry"/> ones are transient.</summary>
    public sealed record ErrorNotice(string? ThreadId, string? TurnId, CodexTurnError Error, bool WillRetry) : CodexMessage;

    public sealed record RateLimits(CodexRateLimits Limits) : CodexMessage;

    public sealed record Ignored : CodexMessage;
}

/// <param name="Info">
/// <c>codexErrorInfo</c> as a string (<c>usageLimitExceeded</c>, <c>unauthorized</c>, ...) or, for the object variants, its
/// single key (<c>httpConnectionFailed</c>, ...).
/// </param>
internal sealed record CodexTurnError(string Message, string? Info = null);

/// <param name="ReachedResets">When each window at or past its limit resets.</param>
internal sealed record CodexRateLimits(IReadOnlyList<DateTimeOffset?> ReachedResets)
{
    public bool AnyReached => ReachedResets.Count > 0;

    /// <summary>When the latest reached window resets.</summary>
    public DateTimeOffset? ResetsAt => ReachedResets.Max();
}

/// <summary>A JSON-RPC error response.</summary>
internal sealed class CodexRpcException(string message) : Exception(message);

internal static class CodexParser
{
    private static readonly CodexMessage Ignored = new CodexMessage.Ignored();

    public static CodexMessage Parse(ReadOnlyMemory<byte> line) => JsonValue.Parse(line) is { } json ? Parse(json) : Ignored;

    public static CodexMessage Parse(JsonValue json)
    {
        if (json["method"]?.StringValue is not { } method)
        {
            return json["id"]?.IntValue is { } responseId
                ? new CodexMessage.Response(responseId, json["result"], json["error"] is { } error ? error["message"]?.StringValue ?? "error" : null)
                : Ignored;
        }
        if (json["id"] is { } id)
        {
            return new CodexMessage.ServerRequest(id, method);
        }
        var parameters = json["params"] ?? JsonValue.Null;
        var threadId = parameters["threadId"]?.StringValue;
        var turnId = parameters["turnId"]?.StringValue;
        switch (method)
        {
            case "item/agentMessage/delta":
                return new CodexMessage.AgentDelta(threadId, turnId, parameters["delta"]?.StringValue ?? "");
            case "item/started":
                return parameters["item"]?["type"]?.StringValue is "agentMessage" or "userMessage"
                    ? Ignored
                    : new CodexMessage.Activity(threadId, turnId);
            case "item/completed":
                return parameters["item"] is { } item && item["type"]?.StringValue == "agentMessage"
                    ? new CodexMessage.AgentMessage(threadId, turnId, item["text"]?.StringValue ?? "")
                    : Ignored;
            case "item/reasoning/summaryTextDelta" or "item/reasoning/textDelta":
                return new CodexMessage.Activity(threadId, turnId);
            case "turn/completed":
                var turn = parameters["turn"];
                return new CodexMessage.TurnCompleted(
                    threadId, turn?["id"]?.StringValue ?? turnId, turn?["status"]?.StringValue ?? "completed", TurnError(turn?["error"]));
            case "error":
                return TurnError(parameters["error"]) is { } notice
                    ? new CodexMessage.ErrorNotice(threadId, turnId, notice, parameters["willRetry"]?.BoolValue ?? false)
                    : Ignored;
            case "account/rateLimits/updated":
                return parameters["rateLimits"] is { } limits ? new CodexMessage.RateLimits(RateLimits(limits)) : Ignored;
            default:
                return Ignored;
        }
    }

    public static CodexTurnError? TurnError(JsonValue? json)
    {
        if (json?.ObjectValue is null)
        {
            return null;
        }
        var info = json["codexErrorInfo"];
        return new CodexTurnError(
            json["message"]?.StringValue ?? "",
            info?.StringValue ?? info?.ObjectValue?.Keys.Order(StringComparer.Ordinal).FirstOrDefault());
    }

    public static CodexRateLimits RateLimits(JsonValue json)
    {
        var resets = new List<DateTimeOffset?>();
        foreach (var window in new[] { json["primary"], json["secondary"] })
        {
            if (window?["usedPercent"]?.DoubleValue >= 100)
            {
                resets.Add(TextRules.UnixTime(window["resetsAt"]?.DoubleValue));
            }
        }
        if (resets.Count == 0 && json["rateLimitReachedType"] is { IsNull: false })
        {
            resets.Add(TextRules.UnixTime(json["primary"]?["resetsAt"]?.DoubleValue));
        }
        return new CodexRateLimits(resets);
    }

    /// <summary>Maps a failed turn (or <c>error</c> notification) to the error the UI shows.</summary>
    public static AskError ToAskError(CodexTurnError? error, CodexRateLimits? rateLimits)
    {
        switch (error?.Info)
        {
            case "usageLimitExceeded":
                return AskError.UsageLimit(rateLimits?.ResetsAt);
            case "unauthorized":
                return AskError.NotLoggedIn;
            case "modelNotFound":
                return AskError.ModelUnavailable;
        }
        if (rateLimits?.AnyReached == true)
        {
            return AskError.UsageLimit(rateLimits.ResetsAt);
        }
        var message = TextRules.Trim(error?.Message ?? "");
        if (message.Contains("401 Unauthorized", StringComparison.Ordinal))
        {
            return AskError.NotLoggedIn;
        }
        return AskError.Other(message.Length == 0 ? "Codex returned an error." : TextRules.Prefix(message, 200));
    }

    /// <summary>The models in a <c>model/list</c> result, and the cursor of the next page.</summary>
    public static (IReadOnlyList<AskModel> Models, string? NextCursor) Models(JsonValue result)
    {
        var models = new List<AskModel>();
        foreach (var entry in result["data"]?.ArrayValue ?? [])
        {
            if ((entry["id"] ?? entry["model"])?.StringValue is not { Length: > 0 } id || entry["hidden"]?.BoolValue == true)
            {
                continue;
            }
            models.Add(new AskModel(id, entry["displayName"]?.StringValue ?? id)
            {
                Description = entry["description"]?.StringValue,
                Efforts = [.. Strings(entry["supportedReasoningEfforts"], "reasoningEffort").Select(level => new AskEffort(level))],
                DefaultEffort = entry["defaultReasoningEffort"]?.StringValue is { } level ? new AskEffort(level) : null,
                SupportsFast = Strings(entry["serviceTiers"], "id").Contains("priority"),
                IsDefault = entry["isDefault"]?.BoolValue ?? false,
            });
        }
        return (models, result["nextCursor"]?.StringValue);
    }

    private static IEnumerable<string> Strings(JsonValue? list, string key) =>
        (list?.ArrayValue ?? []).Select(item => item[key]?.StringValue).OfType<string>();
}
