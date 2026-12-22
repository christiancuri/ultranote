using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;
using UltraNote.Desktop.Shell;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace UltraNote.App.Shell;

/// <summary>The dialogs, the clipboard and File Explorer, for the window that owns them.</summary>
internal sealed class DesktopShell(WindowId window) : IDesktopShell
{
    public async Task<string?> PickSaveFileAsync(string suggestedName, string extension)
    {
        var picker = new FileSavePicker(window)
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedName) is { Length: > 0 } name ? name : suggestedName,
            DefaultFileExtension = extension,
        };
        picker.FileTypeChoices.Add(extension.TrimStart('.').ToUpperInvariant(), [extension]);
        return (await picker.PickSaveFileAsync())?.Path;
    }

    public async Task<string?> PickFolderAsync(string title, string acceptText)
    {
        var picker = new FolderPicker(window) { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, CommitButtonText = acceptText };
        return (await picker.PickSingleFolderAsync())?.Path;
    }

    public async Task<string?> PickImageAsync(string title, string acceptText, IReadOnlyList<string> extensions)
    {
        var picker = new FileOpenPicker(window)
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            ViewMode = PickerViewMode.Thumbnail,
            CommitButtonText = acceptText,
        };
        foreach (var extension in extensions)
        {
            picker.FileTypeFilter.Add(extension);
        }

        return (await picker.PickSingleFileAsync())?.Path;
    }

    public async Task<string?> PickProgramAsync(string title, IReadOnlyList<string> extensions)
    {
        var picker = new FileOpenPicker(window) { SuggestedStartLocation = PickerLocationId.ComputerFolder, ViewMode = PickerViewMode.List };
        foreach (var extension in extensions)
        {
            picker.FileTypeFilter.Add(extension);
        }

        return (await picker.PickSingleFileAsync())?.Path;
    }

    public void CopyText(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
        Clipboard.Flush(); // It stays after the app closes.
    }

    public void ShowInFileExplorer(string path) => _ = Launcher.LaunchFolderPathAsync(path);
}
