using System.Text.Json.Nodes;

namespace UltraNote.Bridge;

/// <summary>
/// A keyboard shortcut of the app that the page hands over while it has focus: XAML keyboard accelerators do not fire then.
/// Shortcuts of the editor itself (Ctrl+B, Ctrl+K, Ctrl+Z…) stay in the page. The list comes from the app's shortcut table.
/// </summary>
/// <param name="Id">What the host is told.</param>
/// <param name="Key">
/// <c>KeyboardEvent.key</c>, in lower case for a letter. Avoid Ctrl+Alt: on many layouts, ABNT2 included, that is AltGr and
/// types a character, so the page never reports it.
/// </param>
public sealed record AppShortcut(string Id, string Key, bool Ctrl = false, bool Shift = false, bool Alt = false)
{
    internal JsonObject Json() => new() { ["id"] = Id, ["key"] = Key, ["ctrl"] = Ctrl, ["shift"] = Shift, ["alt"] = Alt };
}
