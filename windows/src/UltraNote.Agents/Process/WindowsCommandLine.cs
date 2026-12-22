using System.Text;

namespace UltraNote.Agents;

/// <summary>What <c>CreateProcessW</c> takes instead of an argument list and a dictionary.</summary>
internal static class WindowsCommandLine
{
    /// <summary>The documented limit, without the final NUL.</summary>
    public const int MaxLength = 32766;

    /// <summary>Quotes for <c>CommandLineToArgvW</c> and the MSVC runtime, which .NET, Node and Rust programs all follow.</summary>
    public static string Build(IEnumerable<string> arguments)
    {
        var result = new StringBuilder();
        foreach (var argument in arguments)
        {
            if (argument.Contains('\0', StringComparison.Ordinal))
            {
                throw new ChildProcessException("NUL in an argument");
            }
            if (result.Length > 0)
            {
                result.Append(' ');
            }
            AppendQuoted(result, argument);
        }
        return result.Length <= MaxLength ? result.ToString() : throw new ChildProcessException("command line too long");
    }

    /// <summary><c>NAME=value</c> entries, sorted ignoring case, each ending in NUL, plus a final NUL.</summary>
    public static string EnvironmentBlock(IReadOnlyDictionary<string, string> environment)
    {
        var result = new StringBuilder();
        foreach (var (key, value) in environment.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
        {
            result.Append(key).Append('=').Append(value).Append('\0');
        }
        return result.Append('\0').ToString();
    }

    private static void AppendQuoted(StringBuilder result, string argument)
    {
        result.Append('"');
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }
            // Backslashes are doubled only before a quote.
            result.Append('\\', c == '"' ? (backslashes * 2) + 1 : backslashes).Append(c);
            backslashes = 0;
        }
        result.Append('\\', backslashes * 2).Append('"');
    }
}
