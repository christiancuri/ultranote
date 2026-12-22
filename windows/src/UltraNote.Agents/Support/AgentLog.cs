using System.Globalization;

namespace UltraNote.Agents;

public enum AgentLogLevel
{
    Info,
    Error,
}

/// <summary>
/// Where Ask AI's log lines go: process lifecycle, timings and error routes. Never request or answer text, never account
/// fields, never raw stderr. The app sets <see cref="Sink"/>; it is called from any thread and must not throw.
/// </summary>
public static class AgentLog
{
    public static Action<AgentLogLevel, string>? Sink { get; set; }

    internal static void Info(FormattableString message) => Write(AgentLogLevel.Info, message);

    internal static void Error(FormattableString message) => Write(AgentLogLevel.Error, message);

    /// <summary>What to log for an exception: the error code or the type name, never a message.</summary>
    internal static string Label(Exception error) => error is AskException ask ? ask.Error.Code : error.GetType().Name;

    private static void Write(AgentLogLevel level, FormattableString message) =>
        Sink?.Invoke(level, message.ToString(CultureInfo.InvariantCulture));
}
