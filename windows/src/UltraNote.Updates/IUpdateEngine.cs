namespace UltraNote.Updates;

/// <summary>The part that needs a real installation, so the service can be tested without one.</summary>
internal interface IUpdateEngine
{
    bool IsInstalled { get; }

    string? CurrentVersion { get; }

    /// <summary>An update an earlier run downloaded and did not install.</summary>
    IUpdatePackage? Pending { get; }

    /// <summary>Null when this is the newest version.</summary>
    Task<IUpdatePackage?> CheckAsync();

    Task DownloadAsync(IUpdatePackage package, Action<int> progress);

    /// <summary>Starts the updater, which waits for this process to exit (about a minute at most) before it installs.</summary>
    void InstallAfterExit(IUpdatePackage package, bool restart);
}

internal interface IUpdatePackage
{
    string Version { get; }
}
