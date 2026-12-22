using System.Text.Json.Nodes;
using UltraNote.Agents;
using UltraNote.Bridge;

namespace UltraNote.Desktop.AI;

/// <summary>The page's side of Ask AI. <c>EditorController</c> already has both members. Called on the UI thread; may throw.</summary>
public interface IAIPage
{
    /// <summary>Keeps the state and applies it now, or once the page is ready.</summary>
    Task SetAIStateAsync(AIState state);

    Task SendAIEventAsync(AIEvent aiEvent);
}

/// <summary>Where the AI settings are kept: one JSON object, <see cref="Key"/> in the app's settings file.</summary>
public interface IAISettingsStore
{
    /// <summary>The Mac's name for them.</summary>
    const string Key = "aiSettings";

    /// <summary>What is stored; <c>null</c> when there is nothing.</summary>
    JsonNode? Load();

    /// <summary>Replaces what is stored. Must not block on the disk, nor throw.</summary>
    void Save(JsonObject settings);
}

/// <summary>The two CLIs, as this layer uses them.</summary>
public interface IAIProviders
{
    IAskProvider Provider(AskProviderId id);

    /// <summary>Applies the CLI paths of the settings.</summary>
    void ApplyPaths(AISettings settings);

    /// <summary>Forgets where the CLIs were found, so that one installed since is seen.</summary>
    void SearchAgain();
}

/// <summary>The real CLIs. Creating it starts nothing: a process starts with the first check or question.</summary>
public sealed class CliProviders(AskProviders providers) : IAIProviders
{
    /// <param name="appVersion">What Codex is told the client's version is.</param>
    public CliProviders(string appVersion)
        : this(new AskProviders(clientVersion: appVersion))
    {
    }

    public IAskProvider Provider(AskProviderId id) => providers.Provider(id);

    public void ApplyPaths(AISettings settings) => providers.Apply(settings);

    public void SearchAgain() => providers.Locator.Invalidate();
}

/// <summary>What the Open dialog for a CLI program shows.</summary>
/// <param name="Extensions">With the dot.</param>
public sealed record ProgramRequest(AskProviderId Provider, string Title, IReadOnlyList<string> Extensions);
