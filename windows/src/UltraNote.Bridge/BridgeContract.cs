namespace UltraNote.Bridge;

/// <summary>
/// Names and URLs shared with the web editor. The source of truth is "Contract details" in <c>docs/plan.md</c>; the
/// TypeScript side (<c>Editor/src/bridge.ts</c>) and the Swift one mirror the same values. Only the origin differs: macOS
/// serves the page from <c>app://editor/</c>, Windows from <see cref="Origin"/>, answered by the app and never by the network.
/// </summary>
public static class BridgeContract
{
    /// <summary>Envelope version (<c>v</c>) this build understands.</summary>
    public const int Version = 1;

    public const string Scheme = "https";
    public const string Host = "editor.ultranote";
    public const string Origin = Scheme + "://" + Host + "/";

    /// <summary><c>window.webkit.messageHandlers.&lt;name&gt;</c>, provided by <see cref="PageScript"/>.</summary>
    public const string MessageHandlerName = "ultranote";

    /// <summary>Global object holding the functions the app calls (<c>window.ultranote.setNote(…)</c>).</summary>
    public const string ScriptNamespace = "window.ultranote";

    public const string EntryPath = "index.html";

    /// <summary>First path segment reserved for the notes folder's attachments.</summary>
    public const string AttachmentsDirectory = "attachments";

    /// <summary><c>…/index.html</c>, with <c>?mode=export</c> for the export view.</summary>
    public static string EntryUrl(EditorMode mode) =>
        Origin + EntryPath + (mode == EditorMode.Export ? "?mode=" + mode.ToWire() : string.Empty);
}

/// <summary>What the page was loaded as: the interactive editor or the read-only export view.</summary>
public enum EditorMode
{
    Edit,
    Export,
}

public enum EditorTheme
{
    Light,
    Dark,
    System,
}

public enum LogLevel
{
    Info,
    Warn,
    Error,
}

/// <summary>The names enum values have on the wire and in the settings file.</summary>
public static class WireNames
{
    public static string ToWire(this EditorMode mode) => mode == EditorMode.Export ? "export" : "edit";

    public static string ToWire(this EditorTheme theme) => theme switch
    {
        EditorTheme.Light => "light",
        EditorTheme.Dark => "dark",
        _ => "system",
    };

    public static string ToWire(this LogLevel level) => level switch
    {
        LogLevel.Warn => "warn",
        LogLevel.Error => "error",
        _ => "info",
    };

    public static EditorMode? Mode(string? wire) => wire switch
    {
        "edit" => EditorMode.Edit,
        "export" => EditorMode.Export,
        _ => null,
    };

    public static EditorTheme? Theme(string? wire) => wire switch
    {
        "light" => EditorTheme.Light,
        "dark" => EditorTheme.Dark,
        "system" => EditorTheme.System,
        _ => null,
    };

    public static LogLevel? Level(string? wire) => wire switch
    {
        "info" => LogLevel.Info,
        "warn" => LogLevel.Warn,
        "error" => LogLevel.Error,
        _ => null,
    };
}
