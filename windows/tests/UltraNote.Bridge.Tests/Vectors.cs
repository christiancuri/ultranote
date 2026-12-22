using System.Text.Json.Nodes;

namespace UltraNote.Bridge.Tests;

/// <summary>Cases of <c>shared/vectors/bridge</c>, read by the Swift tests too.</summary>
internal static class Vectors
{
    public static JsonNode Load(string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", "bridge", name + ".json")))!;

    public static IEnumerable<JsonNode> Items(this JsonNode node, string member) => node[member]!.AsArray().Select(item => item!);

    /// <summary>The vectors write the page's origin as on macOS.</summary>
    public static string Url(string url)
    {
        const string mac = "app://editor";
        if (!url.StartsWith(mac, StringComparison.OrdinalIgnoreCase) || (url.Length > mac.Length && url[mac.Length] is not ('/' or '?' or '#')))
        {
            return url;
        }

        var origin = BridgeContract.Origin.TrimEnd('/');
        // Keeps the capitals of a case-insensitivity case.
        return (url.StartsWith("APP", StringComparison.Ordinal) ? origin.ToUpperInvariant() : origin) + url[mac.Length..];
    }

    public static string Text(this JsonNode node, string member) => (string?)node[member] ?? string.Empty;
}
