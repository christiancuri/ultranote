using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace UltraNote.Updates;

/// <summary>
/// Velopack applies whatever deltas are newer than the local package without checking that the first one was built from it,
/// so a client that skipped a release can report the new version and keep old files. Deltas are offered only when the feed
/// still lists the full package of the version this client would patch and every later version has a delta.
/// </summary>
internal sealed class SafeDeltaSource(string baseUrl, IFileDownloader? downloader = null) : SimpleWebSource(baseUrl, downloader)
{
    public override async Task<VelopackAssetFeed> GetReleaseFeed(
        IVelopackLogger logger,
        string? appId,
        string channel,
        Guid? stagingId = null,
        VelopackAsset? latestLocalRelease = null)
    {
        var feed = await base.GetReleaseFeed(logger, appId, channel, stagingId, latestLocalRelease);
        var from = latestLocalRelease?.Version;
        var fulls = feed.Assets.Where(a => a.Type == VelopackAssetType.Full).Select(a => a.Version).ToHashSet();
        var deltas = feed.Assets.Where(a => a.Type == VelopackAssetType.Delta).Select(a => a.Version).ToHashSet();
        if (from is not null && fulls.Contains(from) && fulls.Where(v => v > from).All(deltas.Contains))
        {
            return feed;
        }

        logger.Log(VelopackLogLevel.Information, $"No safe delta path from {from}: full package only.", null);
        return new VelopackAssetFeed { Assets = [.. feed.Assets.Where(a => a.Type == VelopackAssetType.Full)] };
    }
}
