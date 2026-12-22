using System.Text.Json.Nodes;

namespace UltraNote.Bridge;

/// <summary>
/// A call from the app to the page: one async function on <c>window.ultranote</c>, with at most one argument. The host runs
/// <see cref="Expression"/> through <c>Runtime.evaluate</c> and awaits its promise.
/// </summary>
/// <param name="ReturnsValue">
/// False for functions whose result is not part of the contract: the result is then discarded in the page, so an
/// unserializable value can never fail the call.
/// </param>
public sealed record EditorCall(string Function, JsonNode? Argument, bool ReturnsValue)
{
    /// <summary>
    /// A JavaScript expression that yields the promise. The argument is written into it as JSON with everything but plain
    /// ASCII escaped, so note text can never end the literal or change the script.
    /// </summary>
    public string Expression
    {
        get
        {
            var invocation = $"{BridgeContract.ScriptNamespace}.{Function}({Argument?.ToJsonString() ?? string.Empty})";
            return ReturnsValue ? invocation : $"{invocation}.then(() => null)";
        }
    }

    /// <summary>Current document through the Markdown adapter (<c>string</c>).</summary>
    public static EditorCall GetMarkdown { get; } = new("getMarkdown", null, true);

    /// <summary>
    /// The same, and from that very step the page refuses every edit: until <see cref="SetNote"/>, <see cref="ReleaseHold"/> or
    /// 10 s later. Asking again starts the 10 s again.
    /// </summary>
    public static EditorCall GetMarkdownAndHold { get; } = new("getMarkdown", new JsonObject { ["hold"] = true }, true);

    /// <summary>Ends the hold of <see cref="GetMarkdownAndHold"/>. Harmless without one.</summary>
    public static EditorCall ReleaseHold { get; } = new("releaseHold", null, false);

    /// <summary>Plain text, blocks separated by a blank line (<c>string</c>).</summary>
    public static EditorCall GetText { get; } = new("getText", null, true);

    /// <summary><c>{ mode, mermaidRendered, mermaidFailed, blocks }</c>, for the self-test.</summary>
    public static EditorCall DebugInfo { get; } = new("debugInfo", null, true);

    /// <summary>Replaces the document, clears the undo history, emits no <c>contentChanged</c>.</summary>
    public static EditorCall SetNote(string noteId, string markdown) =>
        new("setNote", new JsonObject { ["noteId"] = noteId, ["markdown"] = markdown }, false);

    /// <summary>Runs an editor command; the page answers whether it applied (<c>boolean</c>).</summary>
    public static EditorCall RunCommand(EditorCommand command) => new("runCommand", JsonValue.Create(command.Name), true);

    public static EditorCall SetAppearance(EditorAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        var members = new JsonObject { ["theme"] = appearance.Theme.ToWire() };
        if (appearance.Accent is not null)
        {
            members["accent"] = appearance.Accent;
        }

        if (appearance.FontSize is { } fontSize)
        {
            members["fontSize"] = fontSize;
        }

        if (appearance.Locale is not null)
        {
            members["locale"] = appearance.Locale;
        }

        return new("setAppearance", members, false);
    }

    /// <summary>Export mode only. Resolves when fonts, images and Mermaid diagrams are final.</summary>
    public static EditorCall RenderExport(string markdown) => new("renderExport", new JsonObject { ["markdown"] = markdown }, false);

    /// <summary>
    /// Inserts <c>![](path)</c> (an <c>attachments/&lt;file&gt;</c> path). With a point (CSS pixels in the view), at the document
    /// position under it, such as a drop location. Returns <c>boolean</c>.
    /// </summary>
    public static EditorCall InsertImage(string path, EditorPoint? at = null)
    {
        var members = new JsonObject { ["path"] = path };
        if (at is { } point)
        {
            members["x"] = point.X;
            members["y"] = point.Y;
        }

        return new("insertImage", members, true);
    }

    /// <summary>Streams one AI panel event.</summary>
    public static EditorCall SendAIEvent(AIEvent aiEvent)
    {
        ArgumentNullException.ThrowIfNull(aiEvent);
        return new("aiEvent", aiEvent.Json(), false);
    }

    /// <summary>Shows or hides the AI entry points and names the provider.</summary>
    public static EditorCall SetAIState(AIState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new("setAIState", new JsonObject { ["enabled"] = state.Enabled, ["providerName"] = state.ProviderName }, false);
    }
}

/// <summary>A point in the view in CSS pixels, from the top left corner.</summary>
public readonly record struct EditorPoint(double X, double Y);

/// <summary>Name of an editor command for <c>runCommand</c>. New names need no change of the bridge.</summary>
public readonly record struct EditorCommand(string Name)
{
    public static readonly EditorCommand Bold = new("bold");
    public static readonly EditorCommand Italic = new("italic");
    public static readonly EditorCommand Undo = new("undo");
    public static readonly EditorCommand Redo = new("redo");
    public static readonly EditorCommand Strike = new("strike");
    public static readonly EditorCommand Code = new("code");
    public static readonly EditorCommand Link = new("link");
    public static readonly EditorCommand Heading1 = new("heading1");
    public static readonly EditorCommand Heading2 = new("heading2");
    public static readonly EditorCommand Heading3 = new("heading3");
    public static readonly EditorCommand Paragraph = new("paragraph");
    public static readonly EditorCommand BulletList = new("bulletList");
    public static readonly EditorCommand OrderedList = new("orderedList");
    public static readonly EditorCommand TaskList = new("taskList");
    public static readonly EditorCommand CodeBlock = new("codeBlock");
    public static readonly EditorCommand Quote = new("quote");
    public static readonly EditorCommand Divider = new("divider");
    public static readonly EditorCommand InsertTable = new("insertTable");
    public static readonly EditorCommand InsertMermaid = new("insertMermaid");
    public static readonly EditorCommand InsertImage = new("insertImage");

    /// <summary>Opens the AI panel (Ctrl+J).</summary>
    public static readonly EditorCommand AskAI = new("askAI");
}

/// <summary>Argument of <c>setAppearance</c>. Null members are left out, and the page keeps its value.</summary>
/// <param name="Accent">CSS color.</param>
/// <param name="FontSize">CSS pixels.</param>
/// <param name="Locale">Interface language of the page: <c>en</c> or <c>pt-BR</c>.</param>
public sealed record EditorAppearance(EditorTheme Theme, string? Accent = null, double? FontSize = null, string? Locale = null);
