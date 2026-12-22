using UltraNote.Bridge;
using UltraNote.Desktop.Localization;

namespace UltraNote.Desktop.Commands;

/// <summary>Every command of the app. The menus, the shortcuts and the web page name them.</summary>
public enum AppCommand
{
    NewNote,
    NewFolder,
    MoveToTrash,
    RenameFolder,
    ShowTrash,
    ExportPaginatedPdf,
    ExportContinuousPdf,
    ExportPng,
    ExportText,
    ExportMarkdown,
    Print,
    Settings,
    Undo,
    Redo,
    CopyMarkdown,
    Find,
    FindNext,
    FindPrevious,
    Bold,
    Italic,
    Strikethrough,
    InlineCode,
    Link,
    BodyText,
    Heading1,
    Heading2,
    Heading3,
    BulletedList,
    NumberedList,
    TodoList,
    CodeBlock,
    Quote,
    Divider,
    Table,
    MermaidDiagram,
    Image,
    AskAI,
}

/// <summary>A key with its modifiers.</summary>
/// <param name="Key"><c>KeyboardEvent.key</c>: upper case for a letter (compare ignoring case).</param>
public sealed record KeyChord(string Key, bool Ctrl = false, bool Shift = false)
{
    /// <summary>"Ctrl+Shift+N", as Windows writes it.</summary>
    public override string ToString() => (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + Key;
}

/// <summary>Who acts on a shortcut.</summary>
public enum ShortcutOwner
{
    /// <summary>
    /// The app, wherever the focus is: a keyboard accelerator of the window, and a key the page hands over while it has the
    /// focus.
    /// </summary>
    App,

    /// <summary>The editor's own keymap. The app only shows it in the menu: handling it too would run the command twice.</summary>
    Editor,

    /// <summary>The sidebar's list while it has the focus. In the editor the key keeps its meaning.</summary>
    Sidebar,
}

/// <param name="Keys">The first one is shown in the menu; the others also work.</param>
public sealed record Shortcut(AppCommand Command, ShortcutOwner Owner, IReadOnlyList<KeyChord> Keys);

/// <summary>
/// The one list of shortcuts: for the menus, the accelerators and the keys the web page forwards.
/// <para>No Ctrl+Alt: on ABNT2 and many other layouts that is AltGr, which types characters. The Mac's ⌥⌘ shortcuts got other
/// keys for that reason: Ctrl+0 to Ctrl+3 for text and headings, and Ctrl+Shift+K for a code block.</para>
/// </summary>
public static class ShortcutTable
{
    public static IReadOnlyList<Shortcut> All { get; } =
    [
        App(AppCommand.NewNote, Ctrl("N")),
        App(AppCommand.NewFolder, CtrlShift("N")),
        App(AppCommand.Print, Ctrl("P")),
        App(AppCommand.Settings, Ctrl(",")),
        App(AppCommand.CopyMarkdown, CtrlShift("C")),
        App(AppCommand.Find, Ctrl("F")),
        App(AppCommand.FindNext, new("F3"), Ctrl("G")),
        App(AppCommand.FindPrevious, new("F3", Shift: true), CtrlShift("G")),
        App(AppCommand.AskAI, Ctrl("J")),
        App(AppCommand.BodyText, Ctrl("0")),
        App(AppCommand.Heading1, Ctrl("1")),
        App(AppCommand.Heading2, Ctrl("2")),
        App(AppCommand.Heading3, Ctrl("3")),
        App(AppCommand.CodeBlock, CtrlShift("K")),
        Editor(AppCommand.Undo, Ctrl("Z")),
        Editor(AppCommand.Redo, Ctrl("Y"), CtrlShift("Z")),
        Editor(AppCommand.Bold, Ctrl("B")),
        Editor(AppCommand.Italic, Ctrl("I")),
        Editor(AppCommand.Strikethrough, CtrlShift("S")),
        Editor(AppCommand.InlineCode, Ctrl("E")),
        Editor(AppCommand.Link, Ctrl("K")),
        Editor(AppCommand.BulletedList, CtrlShift("8")),
        Editor(AppCommand.NumberedList, CtrlShift("7")),
        Editor(AppCommand.TodoList, CtrlShift("9")),
        Editor(AppCommand.Quote, CtrlShift("B")),
        new(AppCommand.MoveToTrash, ShortcutOwner.Sidebar, [new("Delete")]),
        new(AppCommand.RenameFolder, ShortcutOwner.Sidebar, [new("F2")]),
    ];

    /// <summary>
    /// The keys the web page hands over while it has the focus, by the command's name. Letters go in lower case: that is what
    /// the page compares with.
    /// </summary>
    public static IReadOnlyList<AppShortcut> ForPage { get; } =
    [
        .. All.Where(shortcut => shortcut.Owner == ShortcutOwner.App)
            .SelectMany(shortcut => shortcut.Keys, (shortcut, key) => new AppShortcut(
                shortcut.Command.ToString(), key.Key.Length == 1 ? char.ToLowerInvariant(key.Key[0]).ToString() : key.Key, key.Ctrl, key.Shift)),
    ];

    /// <summary>The keys to show next to a command, <c>null</c> when it has none.</summary>
    public static string? KeysOf(AppCommand command) => All.FirstOrDefault(shortcut => shortcut.Command == command)?.Keys[0].ToString();

    /// <summary>A button's tooltip: "New note (Ctrl+N)".</summary>
    public static string ToolTip(StringKey text, AppCommand command, Strings strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return KeysOf(command) is { } keys ? strings.Format(StringKey.TooltipWithKeys, strings[text], keys) : strings[text];
    }

    private static Shortcut App(AppCommand command, params KeyChord[] keys) => new(command, ShortcutOwner.App, keys);

    private static Shortcut Editor(AppCommand command, params KeyChord[] keys) => new(command, ShortcutOwner.Editor, keys);

    private static KeyChord Ctrl(string key) => new(key, Ctrl: true);

    private static KeyChord CtrlShift(string key) => new(key, Ctrl: true, Shift: true);
}
