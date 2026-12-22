using System.Text.Json.Nodes;

namespace UltraNote.Bridge;

/// <summary>
/// A message the page posts to the app. On the wire it is a JSON string holding the envelope
/// <c>{ "v": 1, "type": string, "payload": object }</c>.
/// </summary>
public abstract record EditorMessage
{
    private protected EditorMessage()
    {
    }

    /// <summary>The <c>type</c> field of the envelope.</summary>
    public abstract string Type { get; }

    internal abstract JsonObject Payload();
}

/// <summary>The editor mounted; the app may now call <c>window.ultranote</c>.</summary>
public sealed record ReadyMessage(EditorMode Mode) : EditorMessage
{
    public const string TypeName = "ready";

    public override string Type => TypeName;

    internal override JsonObject Payload() => new() { ["mode"] = Mode.ToWire() };
}

/// <summary>Debounced autosave of the current note.</summary>
public sealed record ContentChangedMessage(string NoteId, long Revision, string Markdown) : EditorMessage
{
    public const string TypeName = "contentChanged";

    public override string Type => TypeName;

    internal override JsonObject Payload() => new() { ["noteId"] = NoteId, ["revision"] = Revision, ["markdown"] = Markdown };
}

/// <summary>The user activated a link; open it outside the app.</summary>
public sealed record OpenLinkMessage(string Url) : EditorMessage
{
    public const string TypeName = "openLink";

    public override string Type => TypeName;

    internal override JsonObject Payload() => new() { ["url"] = Url };
}

/// <summary>A page-side log line. An unknown level becomes <see cref="LogLevel.Info"/>: a line is never dropped because of it.</summary>
public sealed record LogMessage(LogLevel Level, string Message) : EditorMessage
{
    public const string TypeName = "log";

    public override string Type => TypeName;

    internal override JsonObject Payload() => new() { ["level"] = Level.ToWire(), ["message"] = Message };
}

/// <summary>
/// A pasted or dropped image to store in <c>attachments/</c>. Reply: <see cref="AttachmentReply"/>. <paramref name="Name"/>
/// may be empty or a generic <c>image.png</c>; the host validates the image whatever <paramref name="Mime"/> says.
/// </summary>
public sealed record SaveAttachmentMessage(string Name, string Mime, string Base64) : EditorMessage
{
    public const string TypeName = "saveAttachment";

    public override string Type => TypeName;

    internal override JsonObject Payload() => new() { ["name"] = Name, ["mime"] = Mime, ["base64"] = Base64 };
}

/// <summary>The user wants to choose an image file. Reply: like <see cref="SaveAttachmentMessage"/>, or null when cancelled.</summary>
public sealed record PickImageMessage : EditorMessage
{
    public const string TypeName = "pickImage";

    public override string Type => TypeName;

    internal override JsonObject Payload() => [];
}

/// <summary>The reply to <c>saveAttachment</c> and <c>pickImage</c>.</summary>
public static class AttachmentReply
{
    /// <summary><c>{"path":"…"}</c>.</summary>
    public static string Json(string path) => new JsonObject { ["path"] = path }.ToJsonString(BridgeJson.Plain);
}
