using System.Text.Json.Nodes;
using UltraNote.Desktop.Storage;

namespace UltraNote.Desktop.AI;

/// <summary>The AI settings as one member of the app's settings file.</summary>
public sealed class AISettingsStore(SettingsStore store) : IAISettingsStore
{
    public JsonNode? Load() => store.GetJson(IAISettingsStore.Key);

    public void Save(JsonObject settings) => store.Set(IAISettingsStore.Key, settings);
}
