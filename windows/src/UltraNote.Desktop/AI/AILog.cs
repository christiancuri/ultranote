using UltraNote.Agents;

namespace UltraNote.Desktop.AI;

/// <summary>Writes to the engine's log. Never request or answer text, nor an exception's message.</summary>
internal static class AILog
{
    public static void Info(string line) => AgentLog.Sink?.Invoke(AgentLogLevel.Info, line);

    public static void Error(string what, Exception error) =>
        AgentLog.Sink?.Invoke(AgentLogLevel.Error, $"{what} failed: {(error is AskException ask ? ask.Error.Code : error.GetType().Name)}");
}
