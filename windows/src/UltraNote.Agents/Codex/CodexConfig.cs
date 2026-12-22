namespace UltraNote.Agents;

/// <summary>
/// Reads the MCP server NAMES from the user's Codex <c>config.toml</c> (nothing else; auth lives in other files and is never
/// touched).
/// </summary>
internal static class CodexConfig
{
    private const string Table = "mcp_servers";

    /// <summary><c>CODEX_HOME</c>'s <c>config.toml</c>, else the one in <c>.codex</c> in the user's profile.</summary>
    public static string ConfigPath(string? codexHome, string home) =>
        Path.Combine(string.IsNullOrEmpty(codexHome) ? Path.Combine(home, ".codex") : codexHome, "config.toml");

    public static IReadOnlyList<string> McpServerNames()
    {
        var path = ConfigPath(Environment.GetEnvironmentVariable("CODEX_HOME"), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        try
        {
            return McpServerNames(File.ReadAllText(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Server names from <c>[mcp_servers.name]</c> table headers and from <c>name = { ... }</c> entries inside a
    /// <c>[mcp_servers]</c> table, in file order.
    /// </summary>
    public static IReadOnlyList<string> McpServerNames(string toml)
    {
        var names = new List<string>();
        var inServersTable = false;
        foreach (var rawLine in TextRules.Lines(toml))
        {
            var line = TextRules.TrimSpaces(rawLine);
            var key = "";
            if (line.StartsWith('['))
            {
                var header = line.Trim('[', ']', ' ', '\t');
                inServersTable = header == Table;
                key = header.StartsWith(Table + ".", StringComparison.Ordinal) ? header[(Table.Length + 1)..] : "";
            }
            else if (inServersTable && !line.StartsWith('#') && line.IndexOf('=', StringComparison.Ordinal) is >= 0 and var equals)
            {
                key = line[..equals];
            }
            var name = FirstKey(key);
            if (name.Length > 0 && !names.Contains(name))
            {
                names.Add(name);
            }
        }
        return names;
    }

    /// <summary>The first segment of a dotted TOML key, unquoted: <c>"my server".env</c> gives <c>my server</c>.</summary>
    private static string FirstKey(string key)
    {
        var trimmed = TextRules.TrimSpaces(key);
        if (trimmed.StartsWith('"') || trimmed.StartsWith('\''))
        {
            var end = trimmed.IndexOf(trimmed[0], 1);
            return end < 0 ? "" : trimmed[1..end];
        }
        return TextRules.TrimSpaces(trimmed.Split('.')[0]);
    }
}
