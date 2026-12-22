namespace UltraNote.Updates;

public enum UpdatePhase
{
    /// <summary>Not installed by Setup.exe (a development build): there is nothing to update.</summary>
    Unavailable,

    /// <summary>Not checked yet in this run.</summary>
    Idle,
    Checking,
    UpToDate,
    Downloading,

    /// <summary>Downloaded and verified. Installed on "Restart to update" or when the app next exits; never on its own.</summary>
    ReadyToRestart,
    Failed,
}

public enum UpdateFailure
{
    None,

    /// <summary>The feed could not be read (offline, a server error, a broken file).</summary>
    CheckFailed,

    /// <summary>The feed lists a package that is not there: a publishing mistake, not "up to date".</summary>
    PackageMissing,

    /// <summary>The package did not match its checksum and was thrown away.</summary>
    PackageDamaged,
    DownloadFailed,

    /// <summary>The notes could not be saved, so nothing was installed. The update stays ready.</summary>
    NotesNotSaved,

    /// <summary>The updater program could not be started. The update stays ready.</summary>
    InstallFailed,
}

/// <summary>A snapshot of the updater. The app turns it into text (English and pt-BR).</summary>
public sealed record UpdateStatus
{
    public required UpdatePhase Phase { get; init; }

    /// <summary>The version being downloaded, ready to install, or whose download failed.</summary>
    public string? Version { get; init; }

    /// <summary>0 to 100, while <see cref="UpdatePhase.Downloading"/>.</summary>
    public int Progress { get; init; }

    /// <summary>Set when <see cref="UpdatePhase.Failed"/>, and when a <see cref="UpdatePhase.ReadyToRestart"/> update could not be installed.</summary>
    public UpdateFailure Failure { get; init; }

    /// <summary>With <see cref="UpdatePhase.UpToDate"/>: there is no feed yet, so no Windows version was ever published there.</summary>
    public bool NoFeedYet { get; init; }

    /// <summary>When the feed last answered.</summary>
    public DateTimeOffset? LastChecked { get; init; }
}
