namespace UltraNote.Agents;

/// <summary>What the panel and Settings say about errors, the CLIs' status and effort levels.</summary>
public static class AskPresentation
{
    /// <summary>The panel's error text for <paramref name="error"/>. <paramref name="now"/> hides a reset time already past.</summary>
    public static AskText Message(AskError error, AskProviderId provider, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(error);
        var name = provider.DisplayName();
        switch (error.Kind)
        {
            case AskErrorKind.UsageLimit when error.ResetsAt is { } resetsAt && resetsAt > now:
                return new AskText("AskErrorUsageLimitResets", name, resetsAt.ToLocalTime());
            case AskErrorKind.Other:
                var detail = TextRules.Trim(error.Detail ?? "");
                return detail.Length == 0 ? new AskText("AskErrorOther") : new AskText("AskErrorDetail", detail);
            default:
                return new AskText($"AskError{error.Kind}", name);
        }
    }

    /// <summary>The status line under the provider picker: the version and login state, or the fix.</summary>
    public static (AskText Text, bool IsProblem) StatusLine(AskProviderStatus status, AskProviderId provider)
    {
        ArgumentNullException.ThrowIfNull(status);
        var name = provider.DisplayName();
        switch (status.Problem?.Kind)
        {
            case AskErrorKind.NotInstalled:
                return (new AskText("AskStatusNotInstalled", name), true);
            case AskErrorKind.InstallationIncomplete:
                return (new AskText("AskStatusInstallationIncomplete", name), true);
            case AskErrorKind.NotLoggedIn:
                return (new AskText(provider == AskProviderId.Codex ? "AskStatusLogInCodex" : "AskStatusLogInClaude"), true);
            default:
                var version = status.Version is { } number ? $"{name} {number}" : name;
                return (new AskText(status.LoggedIn == true ? "AskStatusLoggedIn" : "AskStatusLoginNotConfirmed", version), false);
        }
    }

    public static AskText EffortName(AskEffort effort) => effort.RawValue switch
    {
        "low" => new AskText("AskEffortLow"),
        "medium" => new AskText("AskEffortMedium"),
        "high" => new AskText("AskEffortHigh"),
        "xhigh" => new AskText("AskEffortExtraHigh"),
        "max" => new AskText("AskEffortMax"),
        _ => new AskText("AskEffortOther", effort.DisplayName),
    };
}
