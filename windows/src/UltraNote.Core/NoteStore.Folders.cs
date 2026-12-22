namespace UltraNote.Core;

/// <summary>
/// Folders and parent notes.
/// <para>Every new or moved name is unique among the entries of its destination, counting a note <c>X.md</c> and a folder
/// <c>X/</c> as the same name, so an unrelated note and folder never pair up as a parent note by accident.
/// <see cref="CreateChildAsync"/> and <see cref="ChildrenFolderAsync"/> pair them on purpose.</para>
/// </summary>
public sealed partial class NoteStore
{
    /// <summary>
    /// Creates a folder named after <paramref name="name"/> (sanitized like a file name) inside <paramref name="parent"/>
    /// (<c>""</c> for the top level). Returns its relative path.
    /// </summary>
    public Task<string> CreateFolderAsync(string name, string parent = "", CancellationToken cancellationToken = default) => Run(
        () =>
        {
            var folder = ExistingFolder(parent);
            var path = NotePath.Join(folder, FreeStem(NoteFileName.BaseFor(name), folder));
            Directory.CreateDirectory(FullPath(path));
            return path;
        },
        cancellationToken);

    /// <summary>
    /// Renames a folder in place. When it is a parent note's folder, the note file is renamed with it so they stay paired (the
    /// next title change renames both after the title). Returns the new relative path.
    /// </summary>
    public Task<string> RenameFolderAsync(string path, string name, CancellationToken cancellationToken = default) => Run(
        () =>
        {
            var folder = ExistingFolder(path, allowRoot: false);
            var oldName = NotePath.Name(folder);
            var baseName = NoteFileName.BaseFor(name);
            // The unchanged name may follow an older rule: confirming it is not a rename.
            if (name == oldName || baseName == oldName)
            {
                return folder;
            }
            var parent = NotePath.Parent(folder);
            return MoveFolderItems(folder, parent, FreeStem(baseName, parent, except: oldName));
        },
        cancellationToken);

    /// <summary>
    /// Moves a note (and a parent note's folder) into <paramref name="folder"/>, keeping its name unless it is taken there.
    /// Returns the moved note.
    /// </summary>
    public Task<Note> MoveNoteAsync(string id, string folder, CancellationToken cancellationToken = default) => Run(
        () =>
        {
            ExistingNote(id);
            var destination = ExistingFolder(folder);
            if (NotePath.Same(destination, NotePath.Parent(id)))
            {
                return Read(id);
            }
            var children = NotePath.Stem(id);
            if (Directory.Exists(FullPath(children)) && NotePath.IsSameOrInside(destination, children))
            {
                throw new InvalidMoveException(id);
            }
            return Relocate(id, destination, FreeStem(NotePath.Name(children), destination));
        },
        cancellationToken);

    /// <summary>
    /// Moves a folder (with its paired parent note, if any) into <paramref name="destination"/>. Refuses to move it into itself
    /// or one of its subfolders. Returns the new relative path.
    /// </summary>
    public Task<string> MoveFolderAsync(string path, string destination, CancellationToken cancellationToken = default) => Run(
        () =>
        {
            var folder = ExistingFolder(path, allowRoot: false);
            var target = ExistingFolder(destination);
            if (NotePath.IsSameOrInside(target, folder))
            {
                throw new InvalidMoveException(folder);
            }
            return NotePath.Same(target, NotePath.Parent(folder))
                ? folder
                : MoveFolderItems(folder, target, FreeStem(NotePath.Name(folder), target));
        },
        cancellationToken);

    /// <summary>
    /// A new empty note under a note: it goes into the note's sibling folder (<c>Name/</c> next to <c>Name.md</c>), created when
    /// needed, which makes the note a parent.
    /// </summary>
    public Task<Note> CreateChildAsync(string noteId, CancellationToken cancellationToken = default) =>
        Run(() => CreateNote("", MakeChildrenFolder(noteId)), cancellationToken);

    /// <summary>
    /// The note's children folder (<c>Name/</c> next to <c>Name.md</c>), created when missing, which makes the note a parent.
    /// Returns its relative path; for moving items under a note.
    /// </summary>
    public Task<string> ChildrenFolderAsync(string noteId, CancellationToken cancellationToken = default) =>
        Run(() => MakeChildrenFolder(noteId), cancellationToken);

    /// <summary>The parent note paired with a folder (<c>Project.md</c> for <c>Project/</c>), if there is one.</summary>
    public Task<string?> ParentNoteIdAsync(string folder, CancellationToken cancellationToken = default) =>
        Run(() => PairedNote(folder), cancellationToken);

    private string MakeChildrenFolder(string noteId)
    {
        ExistingNote(noteId);
        var children = NotePath.Stem(noteId);
        Directory.CreateDirectory(FullPath(children));
        return children;
    }

    private string? PairedNote(string folder) =>
        folder.Length > 0 && File.Exists(FullPath(folder + NoteFileName.Extension)) ? folder + NoteFileName.Extension : null;

    /// <summary>A validated folder path that exists on disk.</summary>
    private string ExistingFolder(string path, bool allowRoot = true)
    {
        var folder = ValidFolder(path);
        if (folder.Length == 0 && !allowRoot)
        {
            throw new InvalidNotePathException(path);
        }
        return Directory.Exists(FullPath(folder)) ? folder : throw new FolderNotFoundException(folder);
    }

    /// <summary>Moves a folder to <c>destination/stem</c>, and its paired note to <c>destination/stem.md</c>.</summary>
    private string MoveFolderItems(string path, string destination, string stem)
    {
        if (PairedNote(path) is { } note)
        {
            return Relocate(note, destination, stem).ChildrenFolder;
        }
        var newPath = NotePath.Join(destination, stem);
        NoteFiles.Move(FullPath(path), FullPath(newPath));
        Rekey(path, newPath);
        return newPath;
    }
}
