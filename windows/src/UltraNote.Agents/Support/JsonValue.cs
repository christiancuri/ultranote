using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace UltraNote.Agents;

/// <summary>
/// A JSON document, used for the CLIs' line-delimited wire formats. Parsing is tolerant (unknown keys and types are simply
/// not looked at); encoding sorts keys so request lines are deterministic.
/// </summary>
internal sealed class JsonValue : IEquatable<JsonValue>
{
    public static readonly JsonValue Null = new(null);

    private static readonly JsonDocumentOptions ParseOptions = new() { MaxDepth = 512 };

    // Real UTF-8 for accents and emoji. The lines go to a pipe, never into HTML.
    private static readonly JsonWriterOptions WriteOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 512 };

    /// <summary>null, bool, long, double, string, JsonValue[] or Dictionary of JsonValue.</summary>
    private readonly object? _value;

    private JsonValue(object? value) => _value = value;

    public JsonValue? this[string key] => _value is Dictionary<string, JsonValue> members ? members.GetValueOrDefault(key) : null;

    public JsonValue? this[int index] => _value is JsonValue[] items && index >= 0 && index < items.Length ? items[index] : null;

    public bool IsNull => _value is null;
    public string? StringValue => _value as string;
    public bool? BoolValue => _value as bool?;
    public IReadOnlyList<JsonValue>? ArrayValue => _value as JsonValue[];
    public IReadOnlyDictionary<string, JsonValue>? ObjectValue => _value as Dictionary<string, JsonValue>;

    public double? DoubleValue => _value switch
    {
        long value => value,
        double value => value,
        _ => null,
    };

    public long? IntValue => _value switch
    {
        long value => value,
        double value when Math.Round(value) == value && Math.Abs(value) < 1e15 => (long)value,
        _ => null,
    };

    public static implicit operator JsonValue(string value) => new(value);

    public static implicit operator JsonValue(bool value) => new(value);

    public static implicit operator JsonValue(long value) => new(value);

    public static implicit operator JsonValue(double value) => new(value);

    public static JsonValue Array(params IEnumerable<JsonValue> items) => new(items.ToArray());

    public static JsonValue Object(params IEnumerable<(string Key, JsonValue Value)> members)
    {
        var result = new Dictionary<string, JsonValue>(StringComparer.Ordinal);
        foreach (var (key, value) in members)
        {
            result.TryAdd(key, value); // The first of two equal keys wins, as in Foundation.
        }
        return new JsonValue(result);
    }

    /// <summary>Parses one JSON document; null when <paramref name="utf8"/> is not JSON.</summary>
    public static JsonValue? Parse(ReadOnlyMemory<byte> utf8)
    {
        try
        {
            using var document = JsonDocument.Parse(utf8, ParseOptions);
            return From(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static JsonValue? Parse(string text) => Parse(Encoding.UTF8.GetBytes(text));

    /// <summary>Null when a string holds broken UTF-8 or half a surrogate pair.</summary>
    public static JsonValue? From(JsonElement element)
    {
        try
        {
            return Convert(element);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Compact UTF-8 JSON with sorted keys, no trailing newline.</summary>
    public byte[] Encode()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriteOptions))
        {
            Write(writer);
        }
        return buffer.WrittenSpan.ToArray();
    }

    public override string ToString() => Encoding.UTF8.GetString(Encode());

    public bool Equals(JsonValue? other)
    {
        if (other is null)
        {
            return false;
        }
        return (_value, other._value) switch
        {
            (JsonValue[] mine, JsonValue[] theirs) => mine.SequenceEqual(theirs),
            (Dictionary<string, JsonValue> mine, Dictionary<string, JsonValue> theirs) =>
                mine.Count == theirs.Count && mine.All(m => theirs.TryGetValue(m.Key, out var value) && m.Value.Equals(value)),
            _ => Equals(_value, other._value),
        };
    }

    public override bool Equals(object? obj) => Equals(obj as JsonValue);

    public override int GetHashCode() => _value switch
    {
        JsonValue[] items => items.Length,
        Dictionary<string, JsonValue> members => members.Count,
        _ => _value?.GetHashCode() ?? 0,
    };

    private static JsonValue Convert(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                return new JsonValue(element.GetString());
            case JsonValueKind.True:
            case JsonValueKind.False:
                return element.GetBoolean();
            case JsonValueKind.Number:
                if (element.TryGetInt64(out var integer))
                {
                    return integer;
                }
                return double.Parse(element.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture);
            case JsonValueKind.Array:
                return new JsonValue(element.EnumerateArray().Select(Convert).ToArray());
            case JsonValueKind.Object:
                return Object(element.EnumerateObject().Select(member => (member.Name, Convert(member.Value))));
            default:
                return Null;
        }
    }

    private void Write(Utf8JsonWriter writer)
    {
        switch (_value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case bool value:
                writer.WriteBooleanValue(value);
                break;
            case long value:
                writer.WriteNumberValue(value);
                break;
            case double value:
                writer.WriteNumberValue(value);
                break;
            case string value:
                writer.WriteStringValue(value);
                break;
            case JsonValue[] items:
                writer.WriteStartArray();
                foreach (var item in items)
                {
                    item.Write(writer);
                }
                writer.WriteEndArray();
                break;
            case Dictionary<string, JsonValue> members:
                writer.WriteStartObject();
                foreach (var (key, value) in members.OrderBy(member => member.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(key);
                    value.Write(writer);
                }
                writer.WriteEndObject();
                break;
        }
    }
}
