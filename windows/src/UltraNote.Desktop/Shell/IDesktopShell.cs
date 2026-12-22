namespace UltraNote.Desktop.Shell;

/// <summary>What the models ask of Windows. The view implements it; everything is called on the UI thread.</summary>
public interface IDesktopShell
{
    /// <summary>The Save As dialog. Returns the full path, <c>null</c> when cancelled. The dialog asks before replacing a file.</summary>
    /// <param name="suggestedName">With its extension.</param>
    /// <param name="extension">With the dot.</param>
    Task<string?> PickSaveFileAsync(string suggestedName, string extension);

    /// <summary>The folder dialog. Returns the full path, <c>null</c> when cancelled.</summary>
    Task<string?> PickFolderAsync(string title, string acceptText);

    /// <summary>The Open dialog for one image. Returns the full path, <c>null</c> when cancelled.</summary>
    /// <param name="extensions">With the dot.</param>
    Task<string?> PickImageAsync(string title, string acceptText, IReadOnlyList<string> extensions);

    /// <summary>The Open dialog for a program. Returns the full path, <c>null</c> when cancelled.</summary>
    /// <param name="extensions">With the dot.</param>
    Task<string?> PickProgramAsync(string title, IReadOnlyList<string> extensions);

    void CopyText(string text);

    void ShowInFileExplorer(string path);
}
