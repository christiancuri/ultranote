namespace UltraNote.Agents;

/// <summary>Result of the installation and login preflight.</summary>
/// <param name="Executable">The file that was found (on Windows it may be an npm <c>.cmd</c>).</param>
/// <param name="Version">The CLI's version, e.g. <c>2.1.327</c>.</param>
/// <param name="LoggedIn">Null when it could not be determined.</param>
/// <param name="InstallationIncomplete">Not installed, but a package without its program was found.</param>
public sealed record AskProviderStatus(
    bool Installed,
    string? Executable = null,
    string? Version = null,
    bool? LoggedIn = null,
    bool InstallationIncomplete = false)
{
    public static readonly AskProviderStatus NotInstalled = new(false);

    /// <summary>The error a question would fail with, if any.</summary>
    public AskError? Problem
    {
        get
        {
            if (!Installed)
            {
                return InstallationIncomplete ? AskError.InstallationIncomplete : AskError.NotInstalled;
            }
            return LoggedIn == false ? AskError.NotLoggedIn : null;
        }
    }
}
