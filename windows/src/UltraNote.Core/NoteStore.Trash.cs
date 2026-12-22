using System.Globalization;
using System.Text;

namespace UltraNote.Core;

/// <summary>A note, a parent note with its children, or a folder in the notes folder's Trash.</summary>
/// <param name="Id">The entry's folder name inside <c>.trash/</c>.</param>
/// <param name="FileName">The note's file name when it was deleted; the folder's name for a folder entry.</param>
/// <param name="Title">The note's title; the folder's name for a folder entry.</param>
/// <param name="Snippet">The note's snippet; <c>""</c> for a folder entry.</param>
/// <param name="DeletedAt">When it was deleted.</param>
/// <param name="IsFolder">A plain folder (no parent note) was trashed.</param>
/// <param name="ChildCount">
/// How many notes the trashed folder holds at any depth (a parent note's children, or a folder's notes). 0 for a single note.
/// </param>
/// <param name="OriginalFolder">
/// The relative folder the entry was trashed from (<c>""</c> for the top level); restore puts it back there.
/// </param>
public sealed record TrashedNote(
    string Id, string FileName, string Title, string Snippet, DateTimeOffset DeletedAt, bool IsFolder, int ChildCount,
    string OriginalFolder)
{
    /// <summary>When the Trash removes it for good, for a retention of <paramref name="retentionDays"/>.</summary>
    public DateTimeOffset Expiry(int retentionDays) => DeletedAt.AddDays(retentionDays);
}

/// <summary>
/// The Trash: deleted notes and folders wait in <c>&lt;notes folder&gt;/.trash/</c> (hidden, so the list skips it) until they
/// are restored, deleted for good, or older than the retention. The macOS app uses the same format.
/// <para>Each entry is a folder <c>&lt;deleted at, Unix seconds&gt;-&lt;random&gt;/</c> holding, under their original names, the
/// note file and/or the folder that was trashed (a parent note brings its children folder; a plain folder comes alone), so the
/// deletion date needs no index that could get out of step. A hidden <c>.origin</c> file in the entry holds the relative folder
/// they came from as UTF-8 text (<c>Work/2026</c>); it is absent for the top level and for entries made before folders.</para>
/// </summary>
public sealed partial class NoteStore
{
    internal const string TrashFolderName = ".trash";
    internal const string OriginFileName = ".origin";

    /// <summary>The full path of the Trash. It may not exist yet.</summary>
    public string TrashFolder => Path.Combine(Folder, TrashFolderName);

    /// <summary>Moves a note into the Trash; a parent note's children folder goes into the same entry.</summary>
    public Task TrashAsync(string id, DateTimeOffset? now = null, CancellationToken cancellationToken = default) =>
        Run(() => TrashNote(id, now), cancellationToken);

    /// <summary>
    /// Moves a folder and everything in it into the Trash as one entry. When it is a parent note's folder, the note goes with
    /// it.
    /// </summary>
    public Task TrashFolderAsync(string path, DateTimeOffset? now = null, CancellationToken cancellationToken = default) => Run(
        () =>
        {
            var folder = ExistingFolder(path, allowRoot: false);
            if (PairedNote(folder) is { } note)
            {
                return TrashNote(note, now);
            }
            MoveToTrash([FullPath(folder)], NotePath.Parent(folder), now);
            Forget(folder);
            return true;
        },
        cancellationToken);

    /// <summary>What is in the Trash, most recently deleted first. Unreadable entries are skipped.</summary>
    public Task<IReadOnlyList<TrashedNote>> TrashedNotesAsync(CancellationToken cancellationToken = default) =>
        Run<IReadOnlyList<TrashedNote>>(TrashedNotes, cancellationToken);

    /// <summary>
    /// Puts an entry back in the folder it came from (recreated when needed; the top level when that fails), under a free name
    /// if its old one is taken there. Returns the note, or <c>null</c> for a plain folder entry.
    /// </summary>
    public Task<Note?> RestoreAsync(string trashedId, CancellationToken cancellationToken = default) =>
        Run(() => Restore(trashedId), cancellationToken);

    /// <summary>Deletes one Trash entry for good. Links in it are removed without touching what they point to.</summary>
    public Task DeletePermanentlyAsync(string trashedId, CancellationToken cancellationToken = default) => Run(
        () =>
        {
            NoteFiles.DeleteTree(TrashEntry(trashedId));
            return true;
        },
        cancellationToken);

    /// <summary>Deletes everything in the Trash for good.</summary>
    public Task EmptyTrashAsync(CancellationToken cancellationToken = default) => Run(
        () =>
        {
            foreach (var note in TrashedNotes())
            {
                NoteFiles.DeleteTree(TrashEntry(note.Id));
            }
            return true;
        },
        cancellationToken);

    /// <summary>
    /// Deletes the entries deleted <paramref name="days"/> days or more before <paramref name="now"/>. Returns how many.
    /// </summary>
    public Task<int> PurgeTrashAsync(int days, DateTimeOffset? now = null, CancellationToken cancellationToken = default) => Run(
        () =>
        {
            var count = 0;
            foreach (var note in TrashedNotes().Where(note => note.Expiry(days) <= (now ?? DateTimeOffset.UtcNow)))
            {
                try
                {
                    NoteFiles.DeleteTree(TrashEntry(note.Id));
                    count++;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or NoteStoreException)
                {
                    // Tried again on the next purge.
                }
            }
            return count;
        },
        cancellationToken);

    /// <summary><c>&lt;Unix seconds&gt;-&lt;random&gt;</c>.</summary>
    internal static string EntryName(DateTimeOffset deletedAt, string random) =>
        string.Create(CultureInfo.InvariantCulture, $"{deletedAt.ToUnixTimeSeconds()}-{random.ToLowerInvariant()}");

    /// <summary>The deletion date in an entry's name, <c>null</c> for a folder the app did not name.</summary>
    internal static DateTimeOffset? DeletionDate(string entryName) =>
        long.TryParse(entryName.Split('-')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
        && seconds <= DateTimeOffset.MaxValue.AddYears(-1000).ToUnixTimeSeconds()
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;

    /// <summary>The folder in the text of an <c>.origin</c> file: <c>""</c> when it is not a place in the notes folder.</summary>
    internal static string OriginFolder(string text)
    {
        try
        {
            return ValidFolder(text.Trim());
        }
        catch (InvalidNotePathException)
        {
            return "";
        }
    }

    private bool TrashNote(string id, DateTimeOffset? now)
    {
        var children = NotePath.Stem(id);
        List<string> items = [ExistingNote(id)];
        if (Directory.Exists(FullPath(children)))
        {
            items.Add(FullPath(children));
        }
        MoveToTrash(items, NotePath.Parent(id), now);
        _known.Remove(id);
        _renameDue.Remove(id);
        Forget(children);
        return true;
    }

    private void MoveToTrash(List<string> items, string origin, DateTimeOffset? now)
    {
        var trash = Directory.CreateDirectory(TrashFolder);
        if (OperatingSystem.IsWindows() && !trash.Attributes.HasFlag(FileAttributes.Hidden))
        {
            trash.Attributes |= FileAttributes.Hidden; // The dot hides it on a Mac only.
        }
        var entry = trash.CreateSubdirectory(EntryName(now ?? DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N")[..8]));
        var moved = new Stack<(string From, string To)>();
        try
        {
            if (origin.Length > 0)
            {
                NoteFiles.Create(Path.Combine(entry.FullName, OriginFileName), Encoding.UTF8.GetBytes(origin));
            }
            foreach (var item in items)
            {
                var target = Path.Combine(entry.FullName, Path.GetFileName(item));
                NoteFiles.Move(item, target);
                moved.Push((item, target));
            }
        }
        catch
        {
            foreach (var (from, to) in moved)
            {
                NoteFiles.Move(to, from);
            }
            NoteFiles.DeleteTree(entry); // Only `.origin` is left: a move back that failed does not get here.
            throw;
        }
    }

    private Note? Restore(string trashedId)
    {
        var entry = TrashEntry(trashedId);
        var (file, directory, origin) = Contents(entry);
        var main = file ?? directory ?? throw new NoteNotFoundException(trashedId);
        var destination = origin;
        try
        {
            Directory.CreateDirectory(FullPath(destination));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            destination = "";
        }
        var path = NotePath.Join(destination, FreeStem(NotePath.Stem(main.Name), destination));
        Note? restored = null;
        if (file is null)
        {
            NoteFiles.Move(main.FullName, FullPath(path));
        }
        else
        {
            var id = path + NoteFileName.Extension;
            MovePaired(file.FullName, FullPath(id), directory?.FullName ?? "", FullPath(path));
            restored = Read(id);
        }
        try
        {
            // An entry made by hand can hold more than was restored: then it stays.
            if (Contents(entry) is (null, null, _))
            {
                NoteFiles.DeleteTree(entry);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NoteStoreException)
        {
            // An empty entry left behind is not listed.
        }
        return restored;
    }

    private IReadOnlyList<TrashedNote> TrashedNotes()
    {
        try
        {
            return [.. NoteFiles.Entries(TrashFolder).Where(entry => !entry.Name.StartsWith('.') && NoteFiles.IsDirectory(entry))
                .Select(ReadTrashEntry).OfType<TrashedNote>()
                .OrderByDescending(note => note.DeletedAt).ThenBy(note => note.Title, StringComparer.Ordinal)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return []; // No Trash yet.
        }
    }

    private static TrashedNote? ReadTrashEntry(FileSystemInfo entry)
    {
        try
        {
            var (file, directory, origin) = Contents(entry);
            var deletedAt = DeletionDate(entry.Name) ?? entry.CreationTimeUtc;
            var childCount = directory is null ? 0 : CountNotes(directory);
            if (file is null)
            {
                return directory is null
                    ? null
                    : new TrashedNote(entry.Name, directory.Name, directory.Name, "", deletedAt, true, childCount, origin);
            }
            var isOnlineOnly = NoteFiles.IsOnlineOnly(file);
            var markdown = isOnlineOnly ? "" : NoteEncoding.Decode(NoteFiles.Read(file.FullName));
            var note = new Note(file.Name, file.FullName, markdown, deletedAt, isOnlineOnly: isOnlineOnly);
            return new TrashedNote(entry.Name, file.Name, note.Title, note.Snippet, deletedAt, false, childCount, origin);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NoteFileBusyException)
        {
            return null;
        }
    }

    private DirectoryInfo TrashEntry(string trashedId)
    {
        var entry = IsValidComponent(trashedId) ? new DirectoryInfo(Path.Combine(TrashFolder, trashedId)) : null;
        return entry is { Exists: true } ? entry : throw new NoteNotFoundException(trashedId);
    }

    /// <summary>
    /// The trashed note file and folder of an entry, and the folder they came from. Skips dot names only: hiding `.trash` in
    /// Explorer can put the Hidden attribute on everything in it.
    /// </summary>
    private static (FileSystemInfo? File, FileSystemInfo? Directory, string Origin) Contents(FileSystemInfo entry)
    {
        var items = NoteFiles.Entries(entry.FullName).ToList();
        var visible = items.Where(item => !item.Name.StartsWith('.')).ToList();
        var origin = items.Any(item => item.Name == OriginFileName)
            ? OriginFolder(NoteEncoding.Decode(NoteFiles.Read(Path.Combine(entry.FullName, OriginFileName))))
            : "";
        return (
            visible.Find(item => !NoteFiles.IsDirectory(item) && NotePath.HasNoteExtension(item.Name)),
            visible.Find(NoteFiles.IsDirectory),
            origin);
    }

    private static int CountNotes(FileSystemInfo directory)
    {
        if (NoteFiles.IsLink(directory))
        {
            return 0;
        }
        return NoteFiles.Entries(directory.FullName).Where(item => !NoteFiles.IsHidden(item))
            .Sum(item => NoteFiles.IsDirectory(item) ? CountNotes(item) : NotePath.HasNoteExtension(item.Name) ? 1 : 0);
    }
}
