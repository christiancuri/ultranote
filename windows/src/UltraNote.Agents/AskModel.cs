namespace UltraNote.Agents;

/// <summary>A model the CLI offers. <see cref="Id"/> is the value to put in <see cref="AskConfiguration.Model"/>.</summary>
public sealed record AskModel(string Id, string DisplayName)
{
    public string? Description { get; init; }
    public IReadOnlyList<AskEffort> Efforts { get; init; } = [];
    public AskEffort? DefaultEffort { get; init; }
    public bool SupportsFast { get; init; }
    public bool IsDefault { get; init; }

    /// <summary>
    /// The effort to keep when this model is chosen: <paramref name="current"/> when the model supports it, else the model's
    /// default, else its lowest level; null for a model without effort levels.
    /// </summary>
    public AskEffort? EffortKeeping(AskEffort? current)
    {
        if (Efforts.Count == 0)
        {
            return null;
        }
        if (current is { } wanted && Efforts.Contains(wanted))
        {
            return wanted;
        }
        return DefaultEffort is { } fallback && Efforts.Contains(fallback) ? fallback : Efforts[0];
    }
}
