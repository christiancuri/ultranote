using System.Collections;

namespace UltraNote.Agents;

/// <summary>
/// Builds the minimal, explicit environment every CLI child gets. Only a short allowlist of variables is passed through, so
/// API keys (<c>ANTHROPIC_API_KEY</c>, <c>OPENAI_API_KEY</c>, ...) that would switch a CLI away from the user's subscription
/// login never reach it. <c>PATH</c> is replaced by the CLI's own directories plus the system ones.
/// </summary>
internal static class ChildEnvironment
{
    /// <summary>The login lives under the profile (or where the last two say); the rest is what programs need to start.</summary>
    private static readonly string[] WindowsNames =
    [
        "USERPROFILE", "HOMEDRIVE", "HOMEPATH", "USERNAME", "USERDOMAIN", "COMPUTERNAME", "APPDATA", "LOCALAPPDATA", "ProgramData",
        "ALLUSERSPROFILE", "PUBLIC", "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "CommonProgramFiles", "SystemDrive",
        "SystemRoot", "windir", "ComSpec", "PATHEXT", "TEMP", "TMP", "OS", "PROCESSOR_ARCHITECTURE", "NUMBER_OF_PROCESSORS",
        "CODEX_HOME", "CLAUDE_CONFIG_DIR",
    ];

    private static readonly string[] PosixNames =
        ["HOME", "USER", "LOGNAME", "TMPDIR", "SHELL", "LANG", "LC_ALL", "LC_CTYPE", "__CF_USER_TEXT_ENCODING", "CODEX_HOME", "CLAUDE_CONFIG_DIR"];

    public static Dictionary<string, string> Make(IEnumerable<string> pathDirectories)
    {
        var current = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .Select(entry => KeyValuePair.Create((string)entry.Key, entry.Value as string ?? ""));
        return OperatingSystem.IsWindows()
            ? ForWindows(pathDirectories, current, Environment.SystemDirectory)
            : ForPosix(pathDirectories, current);
    }

    /// <summary>Names are compared ignoring case, as Windows does.</summary>
    public static Dictionary<string, string> ForWindows(
        IEnumerable<string> pathDirectories, IEnumerable<KeyValuePair<string, string>> current, string systemDirectory)
    {
        var windows = systemDirectory[..systemDirectory.LastIndexOf('\\')];
        string[] system = [systemDirectory, windows, $@"{systemDirectory}\Wbem", $@"{systemDirectory}\WindowsPowerShell\v1.0"];
        return Make(WindowsNames, pathDirectories.Concat(system), ';', current, StringComparer.OrdinalIgnoreCase);
    }

    public static Dictionary<string, string> ForPosix(IEnumerable<string> pathDirectories, IEnumerable<KeyValuePair<string, string>> current) =>
        Make(PosixNames, pathDirectories.Concat(["/usr/bin", "/bin", "/usr/sbin", "/sbin"]), ':', current, StringComparer.Ordinal);

    private static Dictionary<string, string> Make(
        string[] names, IEnumerable<string> path, char separator, IEnumerable<KeyValuePair<string, string>> current, StringComparer comparer)
    {
        var allowed = names.ToHashSet(comparer);
        var result = new Dictionary<string, string>(comparer);
        foreach (var (name, value) in current)
        {
            if (value.Length > 0 && allowed.Contains(name))
            {
                result[name] = value;
            }
        }
        result["PATH"] = string.Join(separator, path.Distinct(comparer));
        return result;
    }
}
