using System.Text.Json;
using System.Text.Json.Nodes;
using UltraNote.Agents;

namespace UltraNote.Desktop.AI;

/// <summary>
/// The AI settings as stored: the Mac's <see cref="AISettings"/> and, in the same object, how long a conversation lasts.
/// Reading is lenient, value by value. Writing touches only what changed, so a value or a key this version does not know stays
/// until the user changes that very setting.
/// </summary>
internal sealed record AIStoredSettings(AISettings Settings, TimeSpan ConversationWindow)
{
    public const string ConversationWindowKey = "conversationWindowMinutes";
    public static readonly TimeSpan DefaultConversationWindow = TimeSpan.FromMinutes(30);
    private const double MaxMinutes = 24 * 60;

    public static AIStoredSettings Load(IAISettingsStore store)
    {
        if (store.Load() is not JsonObject stored)
        {
            return new AIStoredSettings(AISettings.Defaults, DefaultConversationWindow);
        }
        AISettings settings;
        try
        {
            settings = stored.Deserialize<AISettings>() ?? AISettings.Defaults;
        }
        catch (JsonException)
        {
            settings = AISettings.Defaults;
        }
        var window = stored[ConversationWindowKey] is JsonValue value && value.TryGetValue(out double minutes) && minutes is >= 0 and <= MaxMinutes
            ? TimeSpan.FromMinutes(Math.Floor(minutes))
            : DefaultConversationWindow;
        return new AIStoredSettings(settings, window);
    }

    /// <summary>Stores what is different from <paramref name="previous"/>.</summary>
    public void Save(IAISettingsStore store, AIStoredSettings previous)
    {
        var stored = store.Load() is JsonObject current ? current.DeepClone().AsObject() : [];
        var before = previous.Members();
        var after = Members();
        foreach (var name in before.Select(member => member.Key).Union(after.Select(member => member.Key)).ToList())
        {
            var isThere = after.TryGetPropertyValue(name, out var value);
            if (before.ContainsKey(name) == isThere && JsonNode.DeepEquals(before[name], value))
            {
                continue;
            }
            stored.Remove(name);
            if (isThere)
            {
                stored[name] = value?.DeepClone();
            }
        }
        store.Save(stored);
    }

    private JsonObject Members()
    {
        var members = JsonSerializer.SerializeToNode(Settings)!.AsObject();
        members[ConversationWindowKey] = (int)ConversationWindow.TotalMinutes;
        return members;
    }
}
