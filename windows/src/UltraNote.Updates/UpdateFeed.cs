namespace UltraNote.Updates;

/// <summary>Where updates come from (docs/windows-release.md).</summary>
public static class UpdateFeed
{
    /// <summary>
    /// The fixed <c>windows-feed</c> release. Never <c>releases/latest</c>: that one belongs to the macOS app's Sparkle feed.
    /// </summary>
    public const string DefaultUrl = "https://github.com/christiancuri/ultranote/releases/download/windows-feed";
}
