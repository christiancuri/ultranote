namespace UltraNote.Updates.Tests;

internal sealed record FakePackage(string Version) : IUpdatePackage;

internal sealed class FakeEngine : IUpdateEngine
{
    public bool IsInstalled { get; init; } = true;

    public string? CurrentVersion => IsInstalled ? "1.0.0" : null;

    public IUpdatePackage? Pending { get; init; }

    public Func<Task<IUpdatePackage?>> Check { get; set; } = () => Task.FromResult<IUpdatePackage?>(null);

    public Func<Action<int>, Task> Download { get; set; } = _ => Task.CompletedTask;

    public Action Install { get; set; } = () => { };

    public int Checks { get; private set; }

    public List<(string Version, bool Restart)> Installs { get; } = [];

    public Task<IUpdatePackage?> CheckAsync()
    {
        Checks++;
        return Check();
    }

    public Task DownloadAsync(IUpdatePackage package, Action<int> progress) => Download(progress);

    public void InstallAfterExit(IUpdatePackage package, bool restart)
    {
        Install();
        Installs.Add((package.Version, restart));
    }
}
