using System.Text.Json;
using System.Text.Json.Serialization;

namespace UltraNote.Agents;

/// <summary>
/// The user's Ask AI settings. Plain values, serialized with the same keys as on the Mac and decoded leniently, so one bad
/// value keeps the rest.
/// </summary>
[JsonConverter(typeof(AISettingsConverter))]
public sealed record AISettings
{
    public static readonly AISettings Defaults = new();

    /// <summary>Whether the editor shows its AI entry points at all.</summary>
    public bool Enabled { get; init; } = true;
    public AskProviderId Provider { get; init; } = AskProviderId.Claude;
    public string ClaudeModel { get; init; } = "sonnet";

    /// <summary>Null is the CLI's default.</summary>
    public AskEffort? ClaudeEffort { get; init; } = AskEffort.Low;

    /// <summary>Empty means the CLI's default model (the <c>isDefault</c> entry of <c>model/list</c>).</summary>
    public string CodexModel { get; init; } = "";

    /// <summary>Null is the CLI's default.</summary>
    public AskEffort? CodexEffort { get; init; } = AskEffort.Low;
    public bool CodexFast { get; init; }

    /// <summary>Send the whole note as context with each request.</summary>
    public bool IncludeNote { get; init; } = true;

    /// <summary>A path that wins over discovery; null or empty to search.</summary>
    public string? ClaudePath { get; init; }

    /// <summary>A path that wins over discovery; null or empty to search.</summary>
    public string? CodexPath { get; init; }

    /// <summary>The configuration for the selected provider.</summary>
    [JsonIgnore]
    public AskConfiguration Configuration => ConfigurationFor(Provider);

    /// <summary>The model id saved for <paramref name="provider"/> (Codex may be empty: the CLI default).</summary>
    public string ModelFor(AskProviderId provider) => provider == AskProviderId.Codex ? CodexModel : ClaudeModel;

    public AskConfiguration ConfigurationFor(AskProviderId provider) => provider == AskProviderId.Codex
        ? new AskConfiguration(CodexModel, CodexEffort, CodexFast)
        : new AskConfiguration(ClaudeModel, ClaudeEffort);

    public string? PathOverrideFor(AskProviderId provider) => provider == AskProviderId.Codex ? CodexPath : ClaudePath;
}

internal sealed class AISettingsConverter : JsonConverter<AISettings>
{
    public override AISettings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var json = JsonValue.From(document.RootElement);
        if (json?.ObjectValue is null)
        {
            throw new JsonException("Ask AI settings are not an object.");
        }
        var defaults = AISettings.Defaults;
        return new AISettings
        {
            Enabled = json["enabled"]?.BoolValue ?? defaults.Enabled,
            Provider = AskProviderIds.FromId(json["provider"]?.StringValue) ?? defaults.Provider,
            ClaudeModel = NonBlank(json["claudeModel"]) ?? defaults.ClaudeModel,
            ClaudeEffort = Effort(json["claudeEffort"], defaults.ClaudeEffort),
            CodexModel = json["codexModel"]?.StringValue is { } model ? TextRules.TrimSpaces(model) : defaults.CodexModel,
            CodexEffort = Effort(json["codexEffort"], defaults.CodexEffort),
            CodexFast = json["codexFast"]?.BoolValue ?? defaults.CodexFast,
            IncludeNote = json["includeNote"]?.BoolValue ?? defaults.IncludeNote,
            ClaudePath = NonBlank(json["claudePath"]),
            CodexPath = NonBlank(json["codexPath"]),
        };
    }

    /// <summary>Writes a null effort as <c>null</c> (the CLI's default), so it survives a round trip.</summary>
    public override void Write(Utf8JsonWriter writer, AISettings value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteBoolean("enabled", value.Enabled);
        writer.WriteString("provider", value.Provider.ToId());
        writer.WriteString("claudeModel", value.ClaudeModel);
        writer.WriteString("claudeEffort", value.ClaudeEffort?.RawValue);
        writer.WriteString("codexModel", value.CodexModel);
        writer.WriteString("codexEffort", value.CodexEffort?.RawValue);
        writer.WriteBoolean("codexFast", value.CodexFast);
        writer.WriteBoolean("includeNote", value.IncludeNote);
        if (value.ClaudePath is { } claudePath)
        {
            writer.WriteString("claudePath", claudePath);
        }
        if (value.CodexPath is { } codexPath)
        {
            writer.WriteString("codexPath", codexPath);
        }
        writer.WriteEndObject();
    }

    /// <summary>An explicit <c>null</c> is the CLI default (null); a missing or bad value is <paramref name="fallback"/>.</summary>
    private static AskEffort? Effort(JsonValue? value, AskEffort? fallback)
    {
        if (value is { IsNull: true })
        {
            return null;
        }
        return value?.StringValue is { } raw ? new AskEffort(raw) : fallback;
    }

    private static string? NonBlank(JsonValue? value) =>
        value?.StringValue is { } text && TextRules.TrimSpaces(text).Length > 0 ? text : null;
}
