using System.Text.Json;
using System.Text.Json.Nodes;

namespace UltraNote.Bridge;

public enum BridgeCodecError
{
    /// <summary>Not JSON, not an envelope, or a payload that does not match its <c>type</c>.</summary>
    Malformed,

    /// <summary>The envelope's <c>v</c> is not <see cref="BridgeContract.Version"/>.</summary>
    UnsupportedVersion,

    /// <summary>A <c>type</c> this build does not know (a newer page, or a message of a later phase).</summary>
    UnknownType,
}

/// <summary>A message that could not be decoded. <see cref="Detail"/>: what is wrong, the version, or the unknown type.</summary>
public sealed class BridgeCodecException(BridgeCodecError error, string detail) : Exception(Describe(error, detail))
{
    public BridgeCodecError Error { get; } = error;

    public string Detail { get; } = detail;

    /// <summary>The type of a message whose payload is wrong; null when not even that could be read.</summary>
    public string? MessageType { get; init; }

    private static string Describe(BridgeCodecError error, string detail) => error switch
    {
        BridgeCodecError.UnsupportedVersion => $"Unsupported editor message version {detail}",
        BridgeCodecError.UnknownType => $"Unknown editor message type \"{detail}\"",
        _ => $"Malformed editor message: {detail}",
    };
}

/// <summary>
/// Encodes and decodes the envelope of the page's messages. The page is the only real encoder; <see cref="Encode"/> exists
/// for tests and tools.
/// </summary>
public static class BridgeCodec
{
    public static EditorMessage Decode(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw Malformed("invalid JSON");
        }

        using (document)
        {
            var envelope = new Members(document.RootElement, string.Empty);
            var version = envelope.Integer("v");
            if (version != BridgeContract.Version)
            {
                throw new BridgeCodecException(
                    BridgeCodecError.UnsupportedVersion, version.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            var type = envelope.String("type");
            try
            {
                return Message(type, envelope);
            }
            catch (BridgeCodecException exception)
            {
                throw new BridgeCodecException(exception.Error, exception.Detail) { MessageType = type };
            }
        }
    }

    public static string Encode(EditorMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var envelope = new JsonObject { ["v"] = BridgeContract.Version, ["type"] = message.Type, ["payload"] = message.Payload() };
        return BridgeJson.Sorted(envelope)!.ToJsonString(BridgeJson.Plain);
    }

    private static EditorMessage Message(string type, Members envelope)
    {
        switch (type)
        {
            case ReadyMessage.TypeName:
                var ready = envelope.Object("payload");
                return new ReadyMessage(WireNames.Mode(ready.String("mode")) ?? throw Malformed("invalid value at \"payload.mode\""));
            case ContentChangedMessage.TypeName:
                var change = envelope.Object("payload");
                return new ContentChangedMessage(change.String("noteId"), change.Integer("revision"), change.String("markdown"));
            case OpenLinkMessage.TypeName:
                return new OpenLinkMessage(envelope.Object("payload").String("url"));
            case LogMessage.TypeName:
                var line = envelope.Object("payload");
                return new LogMessage(WireNames.Level(line.OptionalString("level")) ?? LogLevel.Info, line.String("message"));
            case SaveAttachmentMessage.TypeName:
                var image = envelope.Object("payload");
                return new SaveAttachmentMessage(
                    image.OptionalString("name") ?? string.Empty, image.OptionalString("mime") ?? string.Empty, image.String("base64"));
            case PickImageMessage.TypeName:
                return new PickImageMessage(); // The payload is `{}`; whatever it holds is ignored.
            case AIAskMessage.TypeName:
                var ask = envelope.Object("payload");
                return new AIAskMessage(ask.String("requestId"), ask.OptionalString("instruction") ?? string.Empty)
                {
                    Action = ask.OptionalString("action"),
                    Language = ask.OptionalString("language"),
                    Selection = ask.OptionalString("selection"),
                    Note = ask.OptionalString("note"),
                    FollowUp = ask.OptionalBool("followUp") ?? false,
                };
            case AICancelMessage.TypeName:
                return new AICancelMessage(envelope.Object("payload").String("requestId"));
            case AIResetMessage.TypeName:
                return new AIResetMessage();
            case AIOpenSettingsMessage.TypeName:
                return new AIOpenSettingsMessage();
            default:
                throw new BridgeCodecException(BridgeCodecError.UnknownType, type);
        }
    }

    private static BridgeCodecException Malformed(string detail) => new(BridgeCodecError.Malformed, detail);

    /// <summary>The members of one JSON object: required ones throw with their path, optional ones are lenient.</summary>
    private readonly struct Members
    {
        private readonly JsonElement _element;
        private readonly string _path;

        public Members(JsonElement element, string path)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw Malformed($"wrong type at \"{path}\"");
            }

            _element = element;
            _path = path;
        }

        public Members Object(string name) => new(Required(name), PathOf(name));

        public string String(string name)
        {
            var value = Required(name);
            return value.ValueKind == JsonValueKind.String ? Text(value) ?? throw Malformed($"invalid value at \"{PathOf(name)}\"") : throw WrongType(name);
        }

        public long Integer(string name)
        {
            var value = Required(name);
            if (value.ValueKind != JsonValueKind.Number)
            {
                throw WrongType(name);
            }

            if (value.TryGetInt64(out var integer))
            {
                return integer;
            }

            // JavaScript has one number type: 1.0 is an integer too.
            return value.TryGetDouble(out var number) && number == Math.Floor(number) && Math.Abs(number) < 9e15
                ? (long)number
                : throw Malformed($"invalid value at \"{PathOf(name)}\"");
        }

        public string? OptionalString(string name) =>
            _element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? Text(value) : null;

        public bool? OptionalBool(string name) =>
            _element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? value.GetBoolean()
                : null;

        private JsonElement Required(string name) =>
            _element.TryGetProperty(name, out var value) ? value : throw Malformed($"missing \"{PathOf(name)}\"");

        private BridgeCodecException WrongType(string name) => Malformed($"wrong type at \"{PathOf(name)}\"");

        private string PathOf(string name) => _path.Length == 0 ? name : _path + "." + name;

        private static string? Text(JsonElement value)
        {
            try
            {
                return value.GetString();
            }
            catch (InvalidOperationException)
            {
                return null; // A lone surrogate such as "\ud800".
            }
        }
    }
}
