using System.Text.RegularExpressions;

namespace UltraNote.Agents;

/// <summary>
/// Reads the <c>.cmd</c> files npm and pnpm install instead of running them: <c>cmd.exe</c> reparses arguments, which cuts
/// them at a newline and can run injected commands.
/// </summary>
internal static partial class CommandShim
{
    /// <summary>
    /// The program a shim starts, relative to the shim's folder: the quoted <c>%dp0%</c> path right before <c>%*</c>. Null for
    /// anything that is not an <c>.exe</c> or a Node script.
    /// </summary>
    public static string? Target(string text)
    {
        var match = TargetPattern().Matches(text).LastOrDefault();
        if (match is null)
        {
            return null;
        }
        var target = match.Groups[1].Value;
        return IsProgram(target) || text.Contains("node", StringComparison.OrdinalIgnoreCase) && NodeScript().IsMatch(target) ? target : null;
    }

    public static bool IsProgram(string path) => path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("""
        "%(?:~dp0|dp0%)\\*([^"%\r\n]+)"[ \t]+%\*
        """)]
    private static partial Regex TargetPattern();

    /// <summary>A script, or a bare name (npm packages may ship their launcher without an extension).</summary>
    [GeneratedRegex(@"(?:\.[cm]?js|[\\/][^\\/.]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex NodeScript();
}
