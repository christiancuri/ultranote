namespace UltraNote.Agents;

/// <summary>One parsed stdout line of a Claude child, reduced to what the provider acts on.</summary>
internal abstract record ClaudeMessage
{
    /// <summary>Visible answer text.</summary>
    public sealed record TextDelta(string Text) : ClaudeMessage;

    /// <summary>Model activity before or between text: thinking, a tool call.</summary>
    public sealed record Activity : ClaudeMessage;

    /// <summary>A tool result came back; text streamed before it was preamble.</summary>
    public sealed record ToolResult : ClaudeMessage;

    /// <summary>The assistant message carried an API error code (<c>authentication_failed</c>, <c>rate_limit</c>, ...).</summary>
    public sealed record AssistantError(string Code, long? Status) : ClaudeMessage;

    public sealed record RateLimit(ClaudeRateLimit Limit) : ClaudeMessage;

    /// <summary><c>system/api_retry</c>: the CLI is retrying the API call.</summary>
    public sealed record ApiRetry(long? Attempt, long? Status) : ClaudeMessage;

    public sealed record Result(ClaudeResult Value) : ClaudeMessage;

    public sealed record ControlResponse(string Id, bool Success, JsonValue? Response, string? Error) : ClaudeMessage;

    /// <summary>Anything else (init, status, replays, usage, unknown types).</summary>
    public sealed record Ignored : ClaudeMessage;
}

/// <param name="Status"><c>allowed</c>, <c>allowed_warning</c> or <c>rejected</c>.</param>
/// <param name="UsingOverage">Requests keep succeeding past a rejected window while overage is in use.</param>
internal sealed record ClaudeRateLimit(string Status, DateTimeOffset? ResetsAt, bool UsingOverage)
{
    public bool BlocksRequests => Status == "rejected" && !UsingOverage;
}

internal sealed record ClaudeResult(bool IsError, string? Text, string? TerminalReason, long? ApiErrorStatus)
{
    public bool WasAborted => TerminalReason == "aborted_streaming";
}

internal static class ClaudeParser
{
    private static readonly ClaudeMessage Ignored = new ClaudeMessage.Ignored();
    private static readonly ClaudeMessage Activity = new ClaudeMessage.Activity();

    public static ClaudeMessage Parse(ReadOnlyMemory<byte> line) => JsonValue.Parse(line) is { } json ? Parse(json) : Ignored;

    public static ClaudeMessage Parse(JsonValue json) => json["type"]?.StringValue switch
    {
        "stream_event" => ParseStreamEvent(json["event"]),
        "assistant" => json["error"]?.StringValue is { Length: > 0 } code
            ? new ClaudeMessage.AssistantError(code, json["api_error_status"]?.IntValue)
            : Ignored,
        "user" => json["message"]?["content"]?.ArrayValue?.Any(item => item["type"]?.StringValue == "tool_result") == true
            ? new ClaudeMessage.ToolResult()
            : Ignored,
        "system" => json["subtype"]?.StringValue switch
        {
            "thinking_tokens" => Activity,
            "api_retry" => new ClaudeMessage.ApiRetry(json["attempt"]?.IntValue, json["error_status"]?.IntValue),
            _ => Ignored,
        },
        "rate_limit_event" => new ClaudeMessage.RateLimit(ParseRateLimit(json["rate_limit_info"])),
        "result" => new ClaudeMessage.Result(new ClaudeResult(
            json["is_error"]?.BoolValue ?? false,
            json["result"]?.StringValue,
            json["terminal_reason"]?.StringValue,
            json["api_error_status"]?.IntValue)),
        "control_response" => ParseControlResponse(json["response"]),
        _ => Ignored,
    };

    /// <summary>The models in an <c>initialize</c> control response.</summary>
    public static IReadOnlyList<AskModel> Models(JsonValue response)
    {
        var models = new List<AskModel>();
        foreach (var entry in response["models"]?.ArrayValue ?? [])
        {
            if (entry["value"]?.StringValue is not { Length: > 0 } id)
            {
                continue;
            }
            models.Add(new AskModel(id, entry["displayName"]?.StringValue ?? id)
            {
                Description = entry["description"]?.StringValue,
                Efforts = [.. (entry["supportedEffortLevels"]?.ArrayValue ?? []).Select(level => level.StringValue).OfType<string>().Select(level => new AskEffort(level))],
                SupportsFast = entry["supportsFastMode"]?.BoolValue ?? false,
                IsDefault = id == "default",
            });
        }
        return models;
    }

    /// <summary>Maps a failed turn to the error the UI shows.</summary>
    public static AskError Error(ClaudeResult result, string? assistantError, ClaudeRateLimit? rateLimit)
    {
        switch (assistantError)
        {
            case "authentication_failed" or "oauth_org_not_allowed":
                return AskError.NotLoggedIn;
            case "model_not_found":
                return AskError.ModelUnavailable;
            case "rate_limit":
                return AskError.UsageLimit(rateLimit?.ResetsAt);
        }
        switch (result.ApiErrorStatus)
        {
            case 401 or 403:
                return AskError.NotLoggedIn;
            case 404:
                return AskError.ModelUnavailable;
        }
        if (result.ApiErrorStatus == 429 || rateLimit?.BlocksRequests == true)
        {
            return AskError.UsageLimit(rateLimit?.ResetsAt);
        }
        var message = TextRules.Trim(result.Text ?? "");
        if (message.Contains("not logged in", StringComparison.OrdinalIgnoreCase) || message.Contains("/login", StringComparison.OrdinalIgnoreCase))
        {
            return AskError.NotLoggedIn;
        }
        return AskError.Other(message.Length == 0 ? "Claude Code returned an error." : TextRules.Prefix(message, 200));
    }

    private static ClaudeMessage ParseStreamEvent(JsonValue? json)
    {
        switch (json?["type"]?.StringValue)
        {
            case "content_block_delta":
                var delta = json["delta"];
                return delta?["type"]?.StringValue switch
                {
                    "text_delta" => delta["text"]?.StringValue is { Length: > 0 } text ? new ClaudeMessage.TextDelta(text) : Ignored,
                    "thinking_delta" or "input_json_delta" or "signature_delta" => Activity,
                    _ => Ignored,
                };
            case "content_block_start":
                return json["content_block"]?["type"]?.StringValue == "text" ? Ignored : Activity;
            default:
                return Ignored;
        }
    }

    private static ClaudeRateLimit ParseRateLimit(JsonValue? info) => new(
        info?["status"]?.StringValue ?? "allowed",
        TextRules.UnixTime(info?["resetsAt"]?.DoubleValue),
        info?["isUsingOverage"]?.BoolValue ?? false);

    private static ClaudeMessage ParseControlResponse(JsonValue? response) => response?["request_id"]?.StringValue is { } id
        ? new ClaudeMessage.ControlResponse(id, response["subtype"]?.StringValue == "success", response["response"], response["error"]?.StringValue)
        : Ignored;
}
