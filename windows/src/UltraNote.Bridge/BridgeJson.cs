using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UltraNote.Bridge;

/// <summary>JSON helpers shared by the codec and the page script.</summary>
internal static class BridgeJson
{
    /// <summary>Readable text (accents stay as they are); for messages, never for script source.</summary>
    public static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>A copy with the members of every object in ordinal order, like Swift's <c>.sortedKeys</c>.</summary>
    public static JsonNode? Sorted(JsonNode? node) => node switch
    {
        JsonObject members => new JsonObject(members
            .OrderBy(member => member.Key, StringComparer.Ordinal)
            .Select(member => KeyValuePair.Create(member.Key, Sorted(member.Value)))),
        JsonArray items => new JsonArray([.. items.Select(Sorted)]),
        _ => node?.DeepClone(),
    };

    /// <summary>The string, or null for another type, a missing member or text that is not valid Unicode.</summary>
    public static string? AsString(JsonNode? node) => node is JsonValue value && Try(value, out string? text) ? text : null;

    public static bool? AsBool(JsonNode? node) => node is JsonValue value && value.TryGetValue(out bool flag) ? flag : null;

    /// <summary>A finite number, or null.</summary>
    public static double? AsNumber(JsonNode? node)
    {
        if (node is not JsonValue value || value.GetValueKind() != JsonValueKind.Number)
        {
            return null;
        }

        if (!value.TryGetValue(out double number))
        {
            number = value.TryGetValue(out int integer) ? integer : value.TryGetValue(out long wide) ? wide : double.NaN;
        }

        return double.IsFinite(number) ? number : null;
    }

    private static bool Try(JsonValue value, out string? text)
    {
        try
        {
            return value.TryGetValue(out text);
        }
        catch (InvalidOperationException)
        {
            text = null; // A lone surrogate such as "\ud800".
            return false;
        }
    }
}
