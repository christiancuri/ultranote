namespace UltraNote.Desktop.Settings;

/// <summary>The keys of <c>settings.json</c>. The ones the Mac app has too are spelled as there.</summary>
public static class SettingKeys
{
    public const string Theme = "theme";
    public const string FontSize = "editorFontSize";
    public const string NotesFolder = "notesFolderPath";
    public const string Language = "interfaceLanguage";

    /// <summary>Days; 0 for never.</summary>
    public const string TrashRetentionDays = "trashRetentionDays";

    /// <summary>The full path of the note to open at launch.</summary>
    public const string LastOpenNote = "lastOpenNotePath";

    // Windows only.

    /// <summary>The expanded sidebar rows (<see cref="Core.NoteTreeNode.Id"/>) of <see cref="ExpandedRowsFolder"/>.</summary>
    public const string ExpandedRows = "expandedRows";

    /// <summary>The notes folder the expanded rows belong to.</summary>
    public const string ExpandedRowsFolder = "expandedRowsFolder";
    public const string LastExportKind = "lastExportFormat";

    /// <summary>The hourly check for updates; on by default.</summary>
    public const string AutomaticUpdateChecks = "automaticUpdateChecks";

    /// <summary><c>[x, y, width, height]</c> of the window when it is not maximized, in physical pixels.</summary>
    public const string WindowBounds = "windowBounds";
    public const string WindowMaximized = "windowMaximized";

    /// <summary>In effective pixels.</summary>
    public const string SidebarWidth = "sidebarWidth";
    public const string SidebarHidden = "sidebarHidden";
}
