namespace UltraNote.Agents;

/// <summary>Both Ask AI providers sharing one binary locator; what the app holds.</summary>
public sealed class AskProviders
{
    public AskProviders(AskProviderOptions? options = null, BinaryLocator? locator = null, string clientVersion = "1.0")
    {
        options ??= new AskProviderOptions();
        Locator = locator ?? new BinaryLocator();
        Claude = new ClaudeProvider(Locator, options);
        Codex = new CodexProvider(Locator, options, clientVersion);
    }

    public BinaryLocator Locator { get; }
    public ClaudeProvider Claude { get; }
    public CodexProvider Codex { get; }

    public IAskProvider Provider(AskProviderId id) => id == AskProviderId.Codex ? Codex : Claude;

    /// <summary>Applies the CLI path overrides from <paramref name="settings"/>.</summary>
    public void Apply(AISettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var id in Enum.GetValues<AskProviderId>())
        {
            Locator.SetOverride(id, settings.PathOverrideFor(id));
        }
    }

    /// <summary>Stops both children (app exit).</summary>
    public Task ShutdownAsync() => Task.WhenAll(Claude.ShutdownAsync(), Codex.ShutdownAsync());
}
