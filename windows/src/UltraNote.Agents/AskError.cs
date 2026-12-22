namespace UltraNote.Agents;

/// <summary>Failures the UI tells apart.</summary>
public enum AskErrorKind
{
    NotInstalled,

    /// <summary>npm left a placeholder instead of the program (its install scripts were skipped).</summary>
    InstallationIncomplete,
    NotLoggedIn,

    /// <summary>The subscription's usage limit is reached.</summary>
    UsageLimit,

    /// <summary>The configured model does not exist or the account has no access to it.</summary>
    ModelUnavailable,

    /// <summary>No sign of the model within the first-token timeout, or the answer ran past the overall timeout.</summary>
    TimedOut,

    /// <summary>The CLI process ended unexpectedly (it is respawned on the next question).</summary>
    ProcessExited,

    /// <summary>The model finished without any text.</summary>
    EmptyAnswer,

    /// <summary>Another request is still being answered.</summary>
    Busy,
    Other,
}

/// <summary>Why a question failed.</summary>
public sealed record AskError
{
    public static readonly AskError NotInstalled = new(AskErrorKind.NotInstalled);
    public static readonly AskError InstallationIncomplete = new(AskErrorKind.InstallationIncomplete);
    public static readonly AskError NotLoggedIn = new(AskErrorKind.NotLoggedIn);
    public static readonly AskError ModelUnavailable = new(AskErrorKind.ModelUnavailable);
    public static readonly AskError TimedOut = new(AskErrorKind.TimedOut);
    public static readonly AskError ProcessExited = new(AskErrorKind.ProcessExited);
    public static readonly AskError EmptyAnswer = new(AskErrorKind.EmptyAnswer);
    public static readonly AskError Busy = new(AskErrorKind.Busy);

    private AskError(AskErrorKind kind) => Kind = kind;

    public AskErrorKind Kind { get; }

    /// <summary>When a usage limit resets, if the CLI reported it.</summary>
    public DateTimeOffset? ResetsAt { get; private init; }

    /// <summary>The message of <see cref="AskErrorKind.Other"/>: short and safe to show (no account fields).</summary>
    public string? Detail { get; private init; }

    public static AskError UsageLimit(DateTimeOffset? resetsAt) => new(AskErrorKind.UsageLimit) { ResetsAt = resetsAt };

    public static AskError Other(string message) => new(AskErrorKind.Other) { Detail = message };

    /// <summary>The stable code the editor receives (<c>aiEvent</c> <c>error.code</c>).</summary>
    public string Code => Kind switch
    {
        AskErrorKind.NotInstalled => "notInstalled",
        AskErrorKind.InstallationIncomplete => "installationIncomplete",
        AskErrorKind.NotLoggedIn => "notLoggedIn",
        AskErrorKind.UsageLimit => "usageLimit",
        AskErrorKind.ModelUnavailable => "modelUnavailable",
        AskErrorKind.TimedOut => "timedOut",
        AskErrorKind.ProcessExited => "processExited",
        AskErrorKind.EmptyAnswer => "emptyAnswer",
        AskErrorKind.Busy => "busy",
        _ => "other",
    };

    /// <summary>Problems the user fixes in Settings, AI.</summary>
    public bool CanOpenSettings => Kind is AskErrorKind.NotInstalled or AskErrorKind.InstallationIncomplete
        or AskErrorKind.NotLoggedIn or AskErrorKind.ModelUnavailable;
}

/// <summary>An <see cref="AskError"/> thrown outside an answer stream.</summary>
public sealed class AskException(AskError error) : Exception($"Ask AI failed: {error.Code}")
{
    public AskError Error { get; } = error;
}
