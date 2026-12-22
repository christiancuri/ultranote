using System.Text.Json.Nodes;

namespace UltraNote.Bridge;

// Ask AI: the page's messages and the calls of the AI panel.

/// <summary><c>aiAsk</c>: one request from the AI panel. The reply is null; the answer arrives as <c>aiEvent</c> calls.</summary>
/// <param name="RequestId">Echoed in every event of the answer.</param>
/// <param name="Instruction">What the user typed (may be empty with an action).</param>
public sealed record AIAskMessage(string RequestId, string Instruction) : EditorMessage
{
    public const string TypeName = "aiAsk";

    /// <summary>
    /// <c>improve</c>, <c>grammar</c>, <c>shorter</c>, <c>longer</c>, <c>summarize</c>, <c>translate</c>, <c>explain</c>,
    /// <c>continue</c>, <c>brainstorm</c> or <c>outline</c>. Kept raw; the host ignores a value it does not know.
    /// </summary>
    public string? Action { get; init; }

    /// <summary>Target language name, with <c>translate</c> only.</summary>
    public string? Language { get; init; }

    /// <summary>The selection as Markdown.</summary>
    public string? Selection { get; init; }

    /// <summary>The whole note as Markdown.</summary>
    public string? Note { get; init; }

    /// <summary>A follow-up in the panel's current conversation.</summary>
    public bool FollowUp { get; init; }

    public override string Type => TypeName;

    internal override JsonObject Payload()
    {
        var payload = new JsonObject { ["requestId"] = RequestId, ["instruction"] = Instruction, ["followUp"] = FollowUp };
        foreach (var (name, value) in new[] { ("action", Action), ("language", Language), ("selection", Selection), ("note", Note) })
        {
            if (value is not null)
            {
                payload[name] = value;
            }
        }

        return payload;
    }
}

/// <summary><c>aiCancel</c>: stop the running request.</summary>
public sealed record AICancelMessage(string RequestId) : EditorMessage
{
    public const string TypeName = "aiCancel";

    public override string Type => TypeName;

    internal override JsonObject Payload() => new() { ["requestId"] = RequestId };
}

/// <summary><c>aiReset</c>: the panel closed; forget the conversation.</summary>
public sealed record AIResetMessage : EditorMessage
{
    public const string TypeName = "aiReset";

    public override string Type => TypeName;

    internal override JsonObject Payload() => [];
}

/// <summary><c>aiOpenSettings</c>: open Settings on the AI tab.</summary>
public sealed record AIOpenSettingsMessage : EditorMessage
{
    public const string TypeName = "aiOpenSettings";

    public override string Type => TypeName;

    internal override JsonObject Payload() => [];
}

/// <summary>The <c>type</c> of an <c>aiEvent</c>.</summary>
public enum AIEventType
{
    Thinking,
    Delta,
    Completed,
    Failed,
    Cancelled,
}

/// <summary>A failure shown in the AI panel.</summary>
/// <param name="Code">
/// <c>notInstalled</c>, <c>notLoggedIn</c>, <c>usageLimit</c>, <c>modelUnavailable</c>, <c>timedOut</c>, <c>processExited</c>,
/// <c>emptyAnswer</c>, <c>busy</c>, <c>disabled</c> or <c>other</c>.
/// </param>
/// <param name="Message">Localized, user-facing.</param>
/// <param name="CanOpenSettings">Whether the panel offers "Open Settings".</param>
public sealed record AIEventError(string Code, string Message, bool CanOpenSettings);

/// <summary>Argument of <c>aiEvent</c>.</summary>
/// <param name="Text">Delta: the chunk; Completed: the final Markdown; Cancelled: the partial text.</param>
public sealed record AIEvent(string RequestId, AIEventType Type, string? Text = null, AIEventError? Error = null)
{
    internal JsonObject Json()
    {
        var type = Type switch
        {
            AIEventType.Thinking => "thinking",
            AIEventType.Delta => "delta",
            AIEventType.Completed => "completed",
            AIEventType.Failed => "failed",
            _ => "cancelled",
        };
        var members = new JsonObject { ["requestId"] = RequestId, ["type"] = type };
        if (Text is not null)
        {
            members["text"] = Text;
        }

        if (Error is not null)
        {
            members["error"] = new JsonObject
            {
                ["code"] = Error.Code,
                ["message"] = Error.Message,
                ["canOpenSettings"] = Error.CanOpenSettings,
            };
        }

        return members;
    }
}

/// <summary>Argument of <c>setAIState</c>.</summary>
/// <param name="Enabled">False hides every AI entry point.</param>
/// <param name="ProviderName">"Claude Code" or "Codex".</param>
public sealed record AIState(bool Enabled, string ProviderName);
