using System.Globalization;
using System.Text;

namespace UltraNote.Desktop.Diagnostics;

/// <summary>
/// Writes one file per crash into the logs folder. The report holds no personal data: no exception messages (they may
/// carry addresses or file names), no file paths from the stack, only types, method names and the app and OS versions.
/// </summary>
public static class CrashLog
{
    public static string? Write(string logsDirectory, Exception exception, string appVersion, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(logsDirectory);
        ArgumentNullException.ThrowIfNull(exception);
        try
        {
            Directory.CreateDirectory(logsDirectory);
            var name = string.Create(CultureInfo.InvariantCulture, $"crash-{now.UtcDateTime:yyyyMMdd-HHmmss-fff}.log");
            var path = Path.Combine(logsDirectory, name);
            File.WriteAllText(path, Format(exception, appVersion, now));
            return path;
        }
        catch (IOException)
        {
            return null; // Reporting a crash must never throw.
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string Format(Exception exception, string appVersion, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var text = new StringBuilder();
        text.Append("UltraNote crash report\n");
        text.Append(CultureInfo.InvariantCulture, $"time: {now.UtcDateTime:O}\n");
        text.Append(CultureInfo.InvariantCulture, $"app: {appVersion}\n");
        text.Append(CultureInfo.InvariantCulture, $"os: {Environment.OSVersion.VersionString}\n");
        text.Append(CultureInfo.InvariantCulture, $"runtime: {Environment.Version}\n");
        var depth = 0;
        for (var current = exception; current is not null && depth < 8; current = current.InnerException, depth++)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n[{depth}] {current.GetType().FullName} (HResult 0x{current.HResult:X8})\n");
            foreach (var line in (current.StackTrace ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                text.Append(Frame(line)).Append('\n');
            }
        }

        return text.ToString();
    }

    /// <summary>Keeps "at Namespace.Type.Method(Type arg)" and drops " in C:\path\file.cs:line 12".</summary>
    internal static string Frame(string line)
    {
        var trimmed = line.Trim();
        var marker = trimmed.IndexOf(" in ", StringComparison.Ordinal);
        return "  " + (marker >= 0 ? trimmed[..marker] : trimmed);
    }
}
