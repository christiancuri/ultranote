using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace UltraNote.Updates;

internal sealed class VelopackEngine : IUpdateEngine
{
    private readonly UpdateManager? _manager;

    public VelopackEngine(string feedUrl, Action<string>? log)
    {
        try
        {
            var manager = new UpdateManager(new SafeDeltaSource(feedUrl));
            _manager = manager.IsInstalled ? manager : null;
        }
        catch (Exception error)
        {
            log?.Invoke($"updates unavailable: {error.GetType().Name}");
        }
    }

    internal VelopackEngine(IUpdateSource source, IVelopackLocator locator) =>
        _manager = new UpdateManager(source, options: null, locator);

    public bool IsInstalled => _manager is not null;

    public string? CurrentVersion => _manager?.CurrentVersion?.ToString();

    public IUpdatePackage? Pending => _manager?.UpdatePendingRestart is { } asset ? new Package(asset, null) : null;

    public async Task<IUpdatePackage?> CheckAsync() =>
        await Manager.CheckForUpdatesAsync() is { } update ? new Package(update.TargetFullRelease, update) : null;

    public Task DownloadAsync(IUpdatePackage package, Action<int> progress) =>
        Manager.DownloadUpdatesAsync(((Package)package).Update!, progress);

    public void InstallAfterExit(IUpdatePackage package, bool restart) =>
        Manager.WaitExitThenApplyUpdates(((Package)package).Asset, silent: true, restart: restart, restartArgs: []);

    private UpdateManager Manager => _manager ?? throw new InvalidOperationException("Not installed by Setup.exe.");

    private sealed record Package(VelopackAsset Asset, UpdateInfo? Update) : IUpdatePackage
    {
        public string Version => Asset.Version.ToString();
    }
}
