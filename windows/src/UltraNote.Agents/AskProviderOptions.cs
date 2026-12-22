namespace UltraNote.Agents;

/// <summary>Tunables shared by both providers.</summary>
public sealed record AskProviderOptions
{
    /// <summary>Follow-ups within this time of the last answer continue the conversation.</summary>
    public TimeSpan ConversationWindow { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>Longest wait for the first sign of the model (thinking, tool use or text).</summary>
    public TimeSpan FirstTokenTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Longest a whole answer may take.</summary>
    public TimeSpan OverallTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>The dedicated, empty working directory of the CLI children.</summary>
    public AskWorkspace Workspace { get; init; } = AskWorkspace.Standard;

    /// <summary>Wall clock, injectable for tests.</summary>
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.UtcNow;
}
