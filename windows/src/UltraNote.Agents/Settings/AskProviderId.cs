namespace UltraNote.Agents;

/// <summary>Which CLI answers Ask AI requests.</summary>
public enum AskProviderId
{
    Claude,
    Codex,
}

public static class AskProviderIds
{
    /// <summary>The value in settings, and the CLI's command name.</summary>
    public static string ToId(this AskProviderId provider) => provider == AskProviderId.Codex ? "codex" : "claude";

    public static AskProviderId? FromId(string? id) => id switch
    {
        "claude" => AskProviderId.Claude,
        "codex" => AskProviderId.Codex,
        _ => null,
    };

    public static string DisplayName(this AskProviderId provider) => provider == AskProviderId.Codex ? "Codex" : "Claude Code";
}
