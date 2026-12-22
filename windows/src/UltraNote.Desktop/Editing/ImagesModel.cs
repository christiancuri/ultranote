using UltraNote.Core;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Notes;
using UltraNote.Desktop.Shell;

namespace UltraNote.Desktop.Editing;

/// <summary>
/// Images: pasted in the page, chosen in the Open dialog, or dropped on the editor. All of them are copied into the notes
/// folder's <c>attachments</c> and referenced from the note by <c>attachments/&lt;file&gt;</c>. Failures go to
/// <see cref="NotesModel.Message"/>.
/// </summary>
public sealed class ImagesModel(NotesModel notes, INoteEditor editor, IDesktopShell shell, Strings strings)
{
    /// <summary>
    /// The page's <c>saveAttachment</c>. Returns the path to answer with. Throws when the image cannot be stored, which rejects
    /// the page's request.
    /// </summary>
    public Task<string> SaveAsync(string name, string mime, string base64) =>
        StoreAsync(store => store.SaveBase64(base64, name, mime));

    /// <summary>The page's <c>pickImage</c>: <c>null</c> when the user cancelled. Throws like <see cref="SaveAsync"/>.</summary>
    public async Task<string?> PickAsync()
    {
        var extensions = AttachmentStore.ImageTypes.Keys.Select(extension => "." + extension).ToList();
        var file = await shell.PickImageAsync(strings[StringKey.ChooseImage], strings[StringKey.Insert], extensions);
        return file is null ? null : await StoreAsync(store => store.ImportFile(file));
    }

    /// <summary>
    /// Stores dropped files and inserts them: the first at the drop point, the others after it. One that fails does not stop
    /// the rest.
    /// </summary>
    public async Task InsertAsync(IReadOnlyList<string> files, EditorPosition? at)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (var file in files)
        {
            try
            {
                var path = await StoreAsync(store => store.ImportFile(file));
                if (await editor.InsertImageAsync(path, at))
                {
                    at = null;
                }
            }
#pragma warning disable CA1031 // The disk and the editor fail in many ways, and the user has to know.
            catch (Exception error)
#pragma warning restore CA1031
            {
                notes.Message = ErrorText.For(error, strings);
            }
        }
    }

    /// <summary>Decoding and writing up to 25 MB stays off the UI thread.</summary>
    private async Task<string> StoreAsync(Func<AttachmentStore, string> save)
    {
        var folder = notes.Folder ?? throw new InvalidOperationException("No notes folder is open.");
        try
        {
            return await Task.Run(() => save(new AttachmentStore(folder)));
        }
        catch (Exception error)
        {
            notes.Message = ErrorText.For(error, strings);
            throw;
        }
    }
}
