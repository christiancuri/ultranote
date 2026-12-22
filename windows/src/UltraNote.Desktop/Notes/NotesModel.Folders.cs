using UltraNote.Core;

namespace UltraNote.Desktop.Notes;

/// <summary>
/// Folders and moves. A moved note stays open, with its cursor and undo history: only its path changes.
/// </summary>
public sealed partial class NotesModel
{
    /// <summary>Creates a folder in <paramref name="parent"/> (<c>""</c> for the top level). Returns its path.</summary>
    public async Task<string?> NewFolderAsync(string name, string parent = "")
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }
        var since = _moves.Count;
        string? path = null;
        await Run(async store =>
        {
            path = await store.CreateFolderAsync(name.Trim(), Current(parent, since));
            await ReloadListAsync(store);
        });
        return path;
    }

    /// <summary>Returns the new path, <c>null</c> when it was not renamed.</summary>
    public Task<string?> RenameFolderAsync(string path, string name) => string.IsNullOrWhiteSpace(name)
        ? Task.FromResult<string?>(null)
        : RelocateAsync(path, "", (store, item, _) => store.RenameFolderAsync(item, name.Trim()));

    /// <summary>Returns the new path, <c>null</c> when it was not moved.</summary>
    public Task<string?> MoveFolderAsync(string path, string destination) =>
        RelocateAsync(path, destination, (store, item, folder) => store.MoveFolderAsync(item, folder));

    /// <summary>Returns the new id, <c>null</c> when it was not moved.</summary>
    public Task<string?> MoveNoteAsync(string id, string folder) =>
        RelocateAsync(id, folder, async (store, item, destination) => (await store.MoveNoteAsync(item, destination)).Id);

    /// <summary>
    /// Moves a note or a folder under a note: into its children folder, created when needed. Returns the new path.
    /// </summary>
    public Task<string?> MoveUnderNoteAsync(string path, bool isFolder, string noteId) => RelocateAsync(path, noteId, async (store, item, note) =>
    {
        if (NotePath.IsSameOrInside(NotePath.Stem(note), NotePath.Stem(item)))
        {
            throw new InvalidMoveException(item); // Before the children folder is made.
        }
        var children = await store.ChildrenFolderAsync(note);
        return isFolder ? await store.MoveFolderAsync(item, children) : (await store.MoveNoteAsync(item, children)).Id;
    });

    /// <summary>Moves a folder and everything in it to the Trash.</summary>
    public Task TrashFolderAsync(string path) => TrashAsync(path, (store, item) => store.TrashFolderAsync(item, _time.GetUtcNow()));

    private async Task<string?> RelocateAsync(string item, string target, Func<NoteStore, string, string, Task<string>> move)
    {
        var since = _moves.Count;
        string? newPath = null;
        await Run(async store =>
        {
            var path = Current(item, since);
            try
            {
                newPath = await move(store, path, Current(target, since));
                FollowMove(path, newPath);
            }
            finally
            {
                await TryReloadListAsync(store); // After a failure too: the list may be what was wrong.
            }
        });
        return newPath;
    }
}
