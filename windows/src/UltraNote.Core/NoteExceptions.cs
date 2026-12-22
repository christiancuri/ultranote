namespace UltraNote.Core;

/// <summary>
/// An operation of <see cref="NoteStore"/> that cannot be done. The messages are for logs: the app words each type in the
/// user's language. Disk full, access denied and the like stay <see cref="IOException"/> and
/// <see cref="UnauthorizedAccessException"/>.
/// </summary>
/// <param name="path">The note id, folder or file the error is about.</param>
public abstract class NoteStoreException(string path, string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>The note id or relative folder; a full path for <see cref="NoteFileBusyException"/>.</summary>
    public string Path { get; } = path;
}

/// <summary>The note, or the Trash entry, is not in the notes folder.</summary>
public sealed class NoteNotFoundException(string id)
    : NoteStoreException(id, $"The note {id} is no longer in the notes folder.");

/// <summary>The folder is not in the notes folder.</summary>
public sealed class FolderNotFoundException(string path)
    : NoteStoreException(path, $"The folder {path} is no longer in the notes folder.");

/// <summary>A path that leaves the notes folder, or names a hidden or <c>attachments</c> entry.</summary>
public sealed class InvalidNotePathException(string path)
    : NoteStoreException(path, $"{path} is not a valid place in the notes folder.");

/// <summary>Moving a folder (or a parent note's folder) into itself or one of its subfolders.</summary>
public sealed class InvalidMoveException(string path)
    : NoteStoreException(path, $"{path} cannot be moved into itself.");

/// <summary>
/// Another program (an antivirus, a sync tool, an editor) still holds the file after the retries. Nothing was changed on disk
/// by the step that failed; trying again later is safe.
/// </summary>
public sealed class NoteFileBusyException(string path, Exception inner)
    : NoteStoreException(path, $"{path} is in use by another program.", inner);
