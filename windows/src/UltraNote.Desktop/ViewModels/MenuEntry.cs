namespace UltraNote.Desktop.ViewModels;

/// <summary>One line of a context menu: an action, a submenu (<see cref="Children"/>) or a separator.</summary>
public sealed record MenuEntry(string Text, UiCommand? Command = null)
{
    public static MenuEntry Separator { get; } = new("");

    public IReadOnlyList<MenuEntry> Children { get; init; } = [];

    /// <summary>The keys shown at the right, <c>null</c> for none.</summary>
    public string? Keys { get; init; }

    /// <summary>Deletes something: shown in red where the design does so.</summary>
    public bool IsDestructive { get; init; }

    public bool IsSeparator => Command is null && Children.Count == 0;

    public bool IsEnabled => Command?.CanRun ?? Children.Any(child => child.IsEnabled);
}
