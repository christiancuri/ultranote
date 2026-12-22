using System.Net;
using System.Text.Json;
using Velopack;
using Velopack.Locators;
using Velopack.Logging;
using Velopack.Sources;

namespace UltraNote.Updates.Tests;

public sealed class SafeDeltaSourceTests : IDisposable
{
    private readonly DirectoryInfo _packages = Directory.CreateTempSubdirectory("ultranote-updates-");

    public void Dispose() => _packages.Delete(recursive: true);

    [Theory]
    [InlineData("1.0.0", "F1.0.0 F1.0.1 D1.0.1", "1.0.1")]
    [InlineData("1.0.0", "F1.0.0 F1.0.1 D1.0.1 F1.0.2 D1.0.2", "1.0.1 1.0.2")]
    // Skipped a release and the feed only has the newest delta: it would patch the wrong files.
    [InlineData("1.0.0", "F1.0.0 F1.0.2 D1.0.2 F1.0.1", "")]
    [InlineData("1.0.0", "F1.0.2 D1.0.2", "")]
    // The installed version was withdrawn from the feed (a rollback).
    [InlineData("1.0.1", "F1.0.0 F1.0.2 D1.0.2", "")]
    public async Task Offers_deltas_only_along_a_complete_path(string installed, string feed, string deltas)
    {
        var update = await Manager(installed, FeedJson(feed)).CheckForUpdatesAsync();
        Assert.NotNull(update);
        Assert.Equal(deltas, string.Join(' ', update.DeltasToTarget.Select(d => d.Version.ToString()).Order()));
    }

    [Fact]
    public async Task The_same_version_is_up_to_date() =>
        Assert.Null(await Manager("1.0.1", FeedJson("F1.0.0 F1.0.1 D1.0.1")).CheckForUpdatesAsync());

    [Fact]
    public async Task Reads_the_channel_file_and_a_404_reaches_the_service_as_no_feed_yet()
    {
        var downloader = new FakeDownloader(null);
        var engine = new VelopackEngine(new SafeDeltaSource(UpdateFeed.DefaultUrl, downloader), Locator("1.0.0"));
        using var service = new UpdateService(engine, () => Task.FromResult(true), () => { }, null, TimeProvider.System);
        await service.CheckAsync();
        Assert.True(service.Status.NoFeedYet);
        Assert.StartsWith(UpdateFeed.DefaultUrl + "/releases.win-x64.json", downloader.LastUrl, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_package_listed_but_absent_is_an_error()
    {
        var engine = new VelopackEngine(
            new SafeDeltaSource(UpdateFeed.DefaultUrl, new FakeDownloader(FeedJson("F1.0.1"))), Locator("1.0.0"));
        using var service = new UpdateService(engine, () => Task.FromResult(true), () => { }, null, TimeProvider.System);
        await service.CheckAsync();
        Assert.Equal((UpdatePhase.Failed, UpdateFailure.PackageMissing), (service.Status.Phase, service.Status.Failure));
    }

    private UpdateManager Manager(string installed, string feed) =>
        new(new SafeDeltaSource("https://example.invalid/feed", new FakeDownloader(feed)), null, Locator(installed));

    private TestVelopackLocator Locator(string installed) => new(
        "UltraNote",
        installed,
        _packages.FullName,
        appDir: null,
        rootDir: _packages.FullName,
        updateExe: null,
        channel: "win-x64",
        logger: null,
        localPackage: new VelopackAsset { PackageId = "UltraNote", Version = SemanticVersion.Parse(installed), Type = VelopackAssetType.Full });

    /// <summary>"F1.0.0 D1.0.1": full and delta packages.</summary>
    private static string FeedJson(string entries) => JsonSerializer.Serialize(new
    {
        Assets = entries.Split(' ').Select(e => new
        {
            PackageId = "UltraNote",
            Version = e[1..],
            Type = e[0] == 'F' ? "Full" : "Delta",
            FileName = $"UltraNote-{e[1..]}-win-x64-{(e[0] == 'F' ? "full" : "delta")}.nupkg",
            SHA1 = new string('0', 40),
            SHA256 = new string('0', 64),
            Size = 10,
        }),
    });

    private sealed class FakeDownloader(string? feed) : IFileDownloader
    {
        public string LastUrl { get; private set; } = "";

        public Task<string> DownloadString(string url, IDictionary<string, string>? headers = null, double timeout = 30)
        {
            LastUrl = url;
            return feed is null ? throw NotFound() : Task.FromResult(feed);
        }

        public Task DownloadFile(string url, string targetFile, Action<int> progress, IDictionary<string, string>? headers = null, double timeout = 30, CancellationToken cancelToken = default) =>
            throw NotFound();

        public Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers = null, double timeout = 30) =>
            throw NotFound();

        private static HttpRequestException NotFound() => new("missing", null, HttpStatusCode.NotFound);
    }
}
