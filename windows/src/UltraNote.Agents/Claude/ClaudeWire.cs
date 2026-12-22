namespace UltraNote.Agents;

/// <summary>Everything written to a <c>claude -p</c> stream-json child: arguments and stdin lines.</summary>
internal static class ClaudeWire
{
    /// <summary>
    /// Stream-json both ways, no session file, the user's CLAUDE.md, hooks, MCP servers, skills and slash commands kept out,
    /// no permission prompts, <c>--restricted</c> confining file reads to the working directory, and no tools at all.
    /// </summary>
    public static IReadOnlyList<string> Arguments(string model, AskEffort? effort, string systemPrompt)
    {
        IEnumerable<string> effortFlag = effort is { } level ? ["--effort", level.RawValue] : [];
        return
        [
            "-p", "--output-format", "stream-json", "--verbose", "--include-partial-messages",
            "--input-format", "stream-json", "--no-session-persistence",
            "--model", model, .. effortFlag,
            "--system-prompt", systemPrompt,
            "--tools", "",
            "--safe-mode", "--setting-sources", "", "--strict-mcp-config", "--disable-slash-commands",
            "--permission-mode", "dontAsk", "--permission-prompts", "none",
            "--restricted",
        ];
    }

    /// <summary>One user turn (plain string content).</summary>
    public static JsonValue UserTurn(string text) =>
        JsonValue.Object(("type", "user"), ("message", JsonValue.Object(("role", "user"), ("content", text))));

    public static JsonValue Initialize(string id) => ControlRequest(id, "initialize");

    public static JsonValue Interrupt(string id) => ControlRequest(id, "interrupt");

    public static JsonValue SetModel(string id, string model) => ControlRequest(id, "set_model", ("model", model));

    public static JsonValue SetEffort(string id, AskEffort effort) =>
        ControlRequest(id, "apply_flag_settings", ("settings", JsonValue.Object(("effortLevel", effort.RawValue))));

    private static JsonValue ControlRequest(string id, string subtype, params (string, JsonValue)[] fields) =>
        JsonValue.Object(("type", "control_request"), ("request_id", id), ("request", JsonValue.Object([.. fields, ("subtype", subtype)])));
}
