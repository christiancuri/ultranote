namespace UltraNote.Agents;

/// <summary>Everything written to a <c>codex app-server</c> child: spawn flags and JSON-RPC lines.</summary>
internal static class CodexWire
{
    /// <summary>
    /// Features turned off at spawn. Never pass a <c>features</c> table in a thread's config: it discards these flags.
    /// </summary>
    public static readonly IReadOnlyList<string> DisabledFeatures =
    [
        "plugins", "apps", "shell_tool", "memories", "hooks", "goals", "image_generation",
        "browser_use", "computer_use", "tool_suggest", "skill_search", "sleep_tool",
    ];

    public static readonly JsonValue Initialized = JsonValue.Object(("method", "initialized"), ("params", JsonValue.Object()));

    /// <summary>
    /// Each name in <paramref name="mcpServers"/> (from the user's <c>config.toml</c>) is disabled. Only configured names: an
    /// override for a server that is not in the file makes the app-server exit with "invalid transport".
    /// </summary>
    public static IReadOnlyList<string> Arguments(IEnumerable<string> mcpServers) =>
    [
        "app-server",
        .. mcpServers.SelectMany(name => new[] { "-c", $"mcp_servers.{TomlKey(name)}.enabled=false" }),
        .. DisabledFeatures.SelectMany(feature => new[] { "--disable", feature }),
    ];

    public static JsonValue Initialize(long id, string version) => Request(id, "initialize",
        ("clientInfo", JsonValue.Object(("name", "ultranote"), ("title", "UltraNote"), ("version", version))));

    /// <summary>
    /// <c>thread/start</c>: neutral working directory, no approvals, read-only sandbox, ephemeral, explicit tier, our base
    /// instructions and the lean <c>config</c> block (no <c>features</c> key, see above).
    /// </summary>
    public static JsonValue ThreadStart(long id, string model, AskEffort? effort, string cwd, string baseInstructions)
    {
        var config = new List<(string, JsonValue)>
        {
            ("web_search", "disabled"),
            ("project_doc_max_bytes", 0),
            ("include_permissions_instructions", false),
            ("include_collaboration_mode_instructions", false),
            ("include_environment_context", false),
            ("include_apps_instructions", false),
            ("skills", JsonValue.Object(("include_instructions", false), ("bundled", JsonValue.Object(("enabled", false))))),
        };
        if (effort is { } level)
        {
            config.Add(("model_reasoning_effort", level.RawValue));
        }
        return Request(id, "thread/start",
            ("model", model),
            ("approvalPolicy", "never"),
            ("sandbox", "read-only"),
            ("ephemeral", true),
            ("serviceTier", "default"),
            ("baseInstructions", baseInstructions),
            ("cwd", cwd),
            ("config", JsonValue.Object(config)));
    }

    /// <summary><c>turn/start</c> with the request text and per-turn model, effort and tier.</summary>
    public static JsonValue TurnStart(long id, string threadId, string text, AskConfiguration configuration)
    {
        var parameters = new List<(string, JsonValue)>
        {
            ("threadId", threadId),
            ("input", JsonValue.Array(JsonValue.Object(("type", "text"), ("text", text)))),
            ("model", configuration.Model),
            ("serviceTierForTurn", configuration.Fast ? "priority" : "default"),
        };
        if (configuration.Effort is { } effort)
        {
            parameters.Add(("effort", effort.RawValue));
        }
        return Request(id, "turn/start", [.. parameters]);
    }

    public static JsonValue TurnInterrupt(long id, string threadId, string turnId) =>
        Request(id, "turn/interrupt", ("threadId", threadId), ("turnId", turnId));

    public static JsonValue ThreadUnsubscribe(long id, string threadId) => Request(id, "thread/unsubscribe", ("threadId", threadId));

    public static JsonValue ModelList(long id, string? cursor)
    {
        var parameters = new List<(string, JsonValue)> { ("limit", 100), ("includeHidden", false) };
        if (cursor is not null)
        {
            parameters.Add(("cursor", cursor));
        }
        return Request(id, "model/list", [.. parameters]);
    }

    /// <summary>Declines a server to client request (approvals, elicitations) we never expect.</summary>
    public static JsonValue DeclineServerRequest(JsonValue id) =>
        JsonValue.Object(("id", id), ("error", JsonValue.Object(("code", -32601), ("message", "Not supported by this client"))));

    private static JsonValue Request(long id, string method, params (string, JsonValue)[] parameters) =>
        JsonValue.Object(("id", id), ("method", method), ("params", JsonValue.Object(parameters)));

    /// <summary>A bare TOML key when possible, else a quoted one.</summary>
    private static string TomlKey(string name)
    {
        if (name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
        {
            return name;
        }
        return $"\"{name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
    }
}
