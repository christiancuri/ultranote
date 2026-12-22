using System.Globalization;
using System.Net;
using UltraNote.Bridge;
using UltraNote.Desktop.Localization;

namespace UltraNote.Desktop.Launch;

/// <summary>
/// Command line of the app. Everything here is for tests and tools: the VM runner cannot pass environment variables.
/// <list type="bullet">
/// <item><c>--notes-dir &lt;folder&gt;</c>: the notes folder, instead of the one in the settings.</item>
/// <item><c>--data-dir &lt;folder&gt;</c>: settings, logs and web view data, instead of the user's app data. Each data folder has its own running instance.</item>
/// <item><c>--theme light|dark|system</c> and <c>--language en|pt-BR|system</c>: instead of the settings.</item>
/// <item><c>--size WIDTHxHEIGHT</c>: the window's size.</item>
/// <item><c>--update-feed &lt;url&gt;</c>: updates from a server on this machine, for this run only. Only <c>http</c> on a loopback
/// address is accepted, so it can never point the app at another computer.</item>
/// <item><c>--self-test &lt;folder&gt;</c>: Debug builds only; checks the editor and every export, writes <c>report.json</c> there and exits 0 or 1.</item>
/// <item><c>--simulate-ai fine|slow</c> and <c>--simulate-update &lt;phase&gt;</c>: Debug builds only; no CLI and no server.</item>
/// </list>
/// </summary>
public sealed record LaunchOptions
{
    /// <summary>Full path, or null.</summary>
    public string? NotesDirectory { get; init; }

    /// <summary>Full path, or null.</summary>
    public string? DataDirectory { get; init; }

    public EditorTheme? Theme { get; init; }

    public LanguageChoice? Language { get; init; }

    public (int Width, int Height)? WindowSize { get; init; }

    /// <summary>A feed on this machine; null for the real one.</summary>
    public string? UpdateFeed { get; init; }

    /// <summary>Full path, or null.</summary>
    public string? SelfTestDirectory { get; init; }

    /// <summary>Debug builds only: how a simulated CLI answers Ask AI (<c>fine</c> or <c>slow</c>).</summary>
    public string? SimulatedAI { get; init; }

    /// <summary>Debug builds only: the state a simulated updater shows (<c>ready</c>, <c>downloading</c>, <c>failed</c>, ...).</summary>
    public string? SimulatedUpdate { get; init; }

    /// <summary>Arguments that were not understood; the app ignores them, tests and logs can see them.</summary>
    public IReadOnlyList<string> Unrecognized { get; init; } = [];

    public static LaunchOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var options = new LaunchOptions();
        var unrecognized = new List<string>();
        for (var index = 0; index < args.Count; index++)
        {
            var name = args[index].ToLowerInvariant();
            var value = index + 1 < args.Count && !args[index + 1].StartsWith("--", StringComparison.Ordinal) ? args[index + 1] : null;
            if (value is not null && options.With(name, value) is { } changed)
            {
                options = changed;
                index++;
            }
            else
            {
                unrecognized.Add(args[index]);
            }
        }

        return options with { Unrecognized = unrecognized };
    }

    /// <summary>The options with one more argument, or null when the name or the value is not known.</summary>
    private LaunchOptions? With(string name, string value)
    {
        switch (name)
        {
            case "--notes-dir":
                return FullPath(value) is { } notes ? this with { NotesDirectory = notes } : null;
            case "--data-dir":
                return FullPath(value) is { } data ? this with { DataDirectory = data } : null;
            case "--update-feed":
                return IsLocalServer(value) ? this with { UpdateFeed = value } : null;
            case "--self-test":
                return FullPath(value) is { } output ? this with { SelfTestDirectory = output } : null;
            case "--simulate-ai":
                return this with { SimulatedAI = value };
            case "--simulate-update":
                return this with { SimulatedUpdate = value };
            case "--theme":
                return WireNames.Theme(value.ToLowerInvariant()) is { } theme ? this with { Theme = theme } : null;
            case "--language":
                return LanguageNames.Parse(value) is { } language ? this with { Language = language } : null;
            case "--size":
                return Size(value) is { } size ? this with { WindowSize = size } : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// The address itself, not a name: what a name means is configurable. No user part, which can make a URL look local.
    /// </summary>
    private static bool IsLocalServer(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp && uri.UserInfo.Length == 0
        && IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address);

    private static string? FullPath(string path)
    {
        try
        {
            return string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static (int Width, int Height)? Size(string text)
    {
        var parts = text.ToLowerInvariant().Split('x');
        return parts.Length == 2 && Side(parts[0]) is { } width && Side(parts[1]) is { } height ? (width, height) : null;
    }

    private static int? Side(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var side) && side is >= 200 and <= 10_000 ? side : null;
}
