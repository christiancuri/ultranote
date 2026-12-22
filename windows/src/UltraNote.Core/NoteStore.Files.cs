namespace UltraNote.Core;

/// <summary>Paths, reading and moving.</summary>
public sealed partial class NoteStore
{
    /// <summary>
    /// <paramref name="path"/> without surrounding slashes, after checking every component is a visible, non-<c>attachments</c>
    /// name. <c>""</c> is the top level.
    /// </summary>
    internal static string ValidFolder(string path)
    {
        var trimmed = path.Trim('/');
        if (trimmed.Length > 0
            && !trimmed.Split('/').All(name => IsValidComponent(name) && !NotePath.Comparer.Equals(name, AttachmentStore.DirectoryName)))
        {
            throw new InvalidNotePathException(path);
        }
        return trimmed;
    }

    /// <summary>
    /// One visible name. Windows drops trailing dots and spaces from a path and reads <c>\</c> and <c>:</c> as separators, so a
    /// name with them would mean another file.
    /// </summary>
    internal static bool IsValidComponent(string name) =>
        name.Length > 0 && name[0] != '.' && name[^1] is not ('.' or ' ') && name.AsSpan().IndexOfAny("/\\:\0") < 0;

    /// <summary>Same text but for the line endings: the editor hands back LF for a CRLF file.</summary>
    private static bool IsSameText(string left, string right) =>
        left == right
        || left.Replace("\r\n", "\n", StringComparison.Ordinal) == right.Replace("\r\n", "\n", StringComparison.Ordinal);

    private string FullPath(string relative) =>
        relative.Length == 0 ? Folder : Path.Combine(Folder, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>The path of a note id after checking it stays inside the notes folder.</summary>
    private string NoteFile(string id)
    {
        try
        {
            ValidFolder(NotePath.Parent(id));
        }
        catch (InvalidNotePathException)
        {
            throw new NoteNotFoundException(id);
        }
        return NotePath.HasNoteExtension(id) && !id.StartsWith('/') && IsValidComponent(NotePath.Name(id))
            ? FullPath(id)
            : throw new NoteNotFoundException(id);
    }

    private string ExistingNote(string id)
    {
        var path = NoteFile(id);
        return File.Exists(path) ? path : throw new NoteNotFoundException(id);
    }

    /// <summary>
    /// Every folder and <c>.md</c> file under <paramref name="folder"/>, skipping hidden entries, <c>attachments</c> folders,
    /// links and names no path can hold. A subfolder that cannot be read is skipped; the notes folder itself is an error.
    /// </summary>
    private IEnumerable<(string Path, FileSystemInfo Entry)> Walk(string folder, CancellationToken cancellationToken)
    {
        List<FileSystemInfo> entries;
        try
        {
            entries = [.. NoteFiles.Entries(FullPath(folder))];
        }
        catch (Exception error) when (folder.Length > 0 && error is IOException or UnauthorizedAccessException)
        {
            yield break;
        }
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (NoteFiles.IsHidden(entry) || !IsValidComponent(entry.Name) || NoteFiles.IsLink(entry))
            {
                continue;
            }
            var path = NotePath.Join(folder, entry.Name);
            if (!NoteFiles.IsDirectory(entry))
            {
                if (NotePath.HasNoteExtension(entry.Name))
                {
                    yield return (path, entry);
                }
            }
            else if (!NotePath.Comparer.Equals(entry.Name, AttachmentStore.DirectoryName))
            {
                yield return (path, entry);
                foreach (var item in Walk(path, cancellationToken))
                {
                    yield return item;
                }
            }
        }
    }

    /// <summary>
    /// A stem in <paramref name="folder"/> such that neither <c>stem.md</c> nor a folder <c>stem</c> exists, not counting the
    /// item being renamed (<paramref name="except"/>).
    /// </summary>
    private string FreeStem(string baseName, string folder, string? except = null)
    {
        IEnumerable<string> taken = [];
        try
        {
            taken = [.. NoteFiles.Entries(FullPath(folder)).Select(entry => NotePath.Stem(entry.Name))];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // No list: a name that is taken makes the write or the move fail, never overwrite.
        }
        return NoteFileName.UniqueStem(baseName, except is null ? taken : taken.Where(name => !NotePath.Same(name, except)));
    }

    private Note Read(string id) => MakeNote(id, NoteFiles.Read(FullPath(id)));

    /// <summary>
    /// Reads a note after the work on it is done. A file that cannot be read back now does not undo that work: the note is then
    /// the bytes known before.
    /// </summary>
    private Note ReadBack(string id, byte[]? known)
    {
        try
        {
            return Read(id);
        }
        catch (Exception error) when (known is not null && error is IOException or UnauthorizedAccessException or NoteFileBusyException)
        {
            return MakeNote(id, known);
        }
    }

    private Note MakeNote(string id, byte[] data)
    {
        var path = FullPath(id);
        return new Note(id, path, NoteEncoding.Decode(data), File.GetLastWriteTimeUtc(path), isParent: Directory.Exists(FullPath(NotePath.Stem(id))));
    }

    private Note OnlineOnly(string id, FileSystemInfo entry) =>
        new(id, entry.FullName, "", entry.LastWriteTimeUtc, Directory.Exists(FullPath(NotePath.Stem(id))), isOnlineOnly: true);

    /// <summary>
    /// Moves a note to <c>folder/stem.md</c>, its children folder (when it is a parent) to <c>folder/stem/</c>, and follows the
    /// move in the conflict bases.
    /// </summary>
    private Note Relocate(string id, string folder, string stem)
    {
        var newChildren = NotePath.Join(folder, stem);
        var newId = newChildren + NoteFileName.Extension;
        // Before the move: a note that cannot be read is an error while everything is still in its place.
        var data = _known.GetValueOrDefault(id) ?? NoteFiles.Read(FullPath(id));
        MovePaired(FullPath(id), FullPath(newId), FullPath(NotePath.Stem(id)), FullPath(newChildren));
        Rekey(NotePath.Stem(id), newChildren);
        if (_known.Remove(id))
        {
            _known[newId] = data;
        }
        return ReadBack(newId, data);
    }

    /// <summary>Moves a note's file and, when it is there, its children folder: both or neither.</summary>
    private static void MovePaired(string file, string newFile, string children, string newChildren)
    {
        NoteFiles.Move(file, newFile);
        if (!Directory.Exists(children))
        {
            return;
        }
        try
        {
            NoteFiles.Move(children, newChildren);
        }
        catch
        {
            NoteFiles.Move(newFile, file);
            throw;
        }
    }

    /// <summary>Follows a folder move in the conflict bases of the notes inside it.</summary>
    private void Rekey(string oldFolder, string newFolder)
    {
        foreach (var key in KnownInside(oldFolder))
        {
            _known.Remove(key, out var data);
            _known[newFolder + key[oldFolder.Length..]] = data!;
        }
    }

    /// <summary>Stops tracking the notes inside a folder that left the notes folder.</summary>
    private void Forget(string folder)
    {
        foreach (var key in KnownInside(folder))
        {
            _known.Remove(key);
        }
    }

    private List<string> KnownInside(string folder) =>
        [.. _known.Keys.Where(key => key.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))];
}
