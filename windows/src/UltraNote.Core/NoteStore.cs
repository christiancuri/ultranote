namespace UltraNote.Core;

/// <summary>
/// The notes folder: <c>.md</c> files in it and in its subfolders. Hidden entries (<c>.trash</c>, dotfiles, the Hidden
/// attribute), links and <c>attachments/</c> folders are ignored at every level.
/// <para>Note ids are paths relative to the folder (<c>Work/Plan.md</c>, or <c>Plan.md</c> at the top level). A note
/// <c>X.md</c> with a sibling folder <c>X/</c> is a parent note: the folder holds its children, and renaming, moving or
/// trashing the note does the same to the folder.</para>
/// <para>The store remembers the bytes it last read or wrote for each note it opened. A save over a file that changed on disk
/// since then is a conflict: the edits go to a <c>&lt;name&gt; (conflict).md</c> copy and the file on disk stays as it is.
/// Nothing is overwritten silently.</para>
/// <para>Operations run one at a time, in the order they were called, on the thread pool. Cancelling one only stops it from
/// starting (a list also stops midway): a change to the disk is never left half done.</para>
/// </summary>
public sealed partial class NoteStore
{
    private readonly Lock _queue = new();
    private Task _last = Task.CompletedTask;

    /// <summary>Note id → the bytes last read or written, for the notes this store opened.</summary>
    private readonly Dictionary<string, byte[]> _known = new(NotePath.Comparer);

    /// <summary>
    /// Notes whose title changed in a save and whose file still has to follow it: a rename that failed is tried again on the
    /// next save.
    /// </summary>
    private readonly HashSet<string> _renameDue = new(NotePath.Comparer);

    public NoteStore(string folder) => Folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    /// <summary>The full path of the notes folder.</summary>
    public string Folder { get; }

    /// <summary><c>UltraNote</c> in the user's Documents folder, wherever Windows or OneDrive put it.</summary>
    public static string DefaultFolder
    {
        get
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (documents.Length == 0)
            {
                documents = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents");
            }
            return Path.Combine(documents, "UltraNote");
        }
    }

    /// <summary>Creates the folder if it does not exist.</summary>
    public Task PrepareAsync(CancellationToken cancellationToken = default) =>
        Run(() => Directory.CreateDirectory(Folder), cancellationToken);

    /// <summary>Every note at every level, most recently modified first. Cloud files are listed without downloading them.</summary>
    public Task<IReadOnlyList<Note>> ListAsync(CancellationToken cancellationToken = default) => Run<IReadOnlyList<Note>>(
        () =>
        {
            var notes = new List<Note>();
            foreach (var (path, entry) in Walk("", cancellationToken).Where(item => !NoteFiles.IsDirectory(item.Entry)))
            {
                try
                {
                    notes.Add(NoteFiles.IsOnlineOnly(entry) ? OnlineOnly(path, entry) : Read(path));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or NoteFileBusyException)
                {
                    // Gone or unreadable: the next list picks it up.
                }
            }
            return [.. notes.OrderByDescending(note => note.Modified).ThenBy(note => note.Title, StringComparer.Ordinal)];
        },
        cancellationToken);

    /// <summary>Every folder's relative path (<c>Work</c>, <c>Work/2026</c>), sorted.</summary>
    public Task<IReadOnlyList<string>> FoldersAsync(CancellationToken cancellationToken = default) => Run<IReadOnlyList<string>>(
        () => [.. Walk("", cancellationToken).Where(item => NoteFiles.IsDirectory(item.Entry)).Select(item => item.Path)
            .Order(NoteTree.NameComparer)],
        cancellationToken);

    /// <summary>
    /// Reads a note and remembers its bytes as the base for conflict checks. The editor gets <see cref="Note.Body"/>. Never
    /// writes.
    /// </summary>
    public Task<Note> OpenAsync(string id, CancellationToken cancellationToken = default) => Run(
        () =>
        {
            var data = NoteFiles.ReadIfExists(ExistingNote(id)) ?? throw new NoteNotFoundException(id);
            _known[id] = data;
            return MakeNote(id, data);
        },
        cancellationToken);

    /// <summary>
    /// A new note in <paramref name="folder"/> (<c>""</c> for the top level; created if missing) whose file name follows the
    /// title of <paramref name="markdown"/> (the whole file, front matter allowed).
    /// </summary>
    public Task<Note> CreateAsync(string markdown = "", string folder = "", CancellationToken cancellationToken = default) =>
        Run(() => CreateNote(markdown, folder), cancellationToken);

    /// <summary>
    /// Writes <paramref name="body"/> under the note's current front matter atomically, then renames the file (and a parent's
    /// folder) when the title changed. A file whose name never followed its title, or follows an older naming rule, keeps it
    /// until then. An unchanged body keeps the file's original bytes (line endings, BOM, encoding). When the file changed on
    /// disk since it was opened, writes a conflict copy instead (see <see cref="NoteConflict"/>).
    /// </summary>
    public Task<SaveOutcome> SaveAsync(string id, string body, CancellationToken cancellationToken = default) =>
        Run(() => Save(id, body), cancellationToken);

    /// <summary>
    /// Replaces the note's tags, rewriting only its front matter (removed when nothing else is in it). The body and the other
    /// keys keep their bytes. Like a save, it never overwrites an external change: the tags are applied to what is on disk.
    /// </summary>
    public Task<Note> SetTagsAsync(string id, IEnumerable<string> tags, CancellationToken cancellationToken = default) => Run(
        () =>
        {
            var path = NoteFile(id);
            var onDisk = NoteFiles.ReadIfExists(path) ?? throw new NoteNotFoundException(id);
            var text = NoteEncoding.Decode(onDisk);
            var updatedText = FrontMatter.WithTags(text, tags);
            var updated = updatedText == text ? onDisk : NoteEncoding.Encode(updatedText, onDisk);
            if (!updated.AsSpan().SequenceEqual(onDisk))
            {
                NoteFiles.Replace(path, updated);
            }
            // Keep an open note's conflict base in step when it had no external change pending.
            if (_known.TryGetValue(id, out var known) && known.AsSpan().SequenceEqual(onDisk))
            {
                _known[id] = updated;
            }
            return MakeNote(id, updated);
        },
        cancellationToken);

    /// <summary>
    /// Renames a note's file to follow <paramref name="title"/> (unique suffix on collision), in its folder. A parent note's
    /// folder is renamed with it.
    /// </summary>
    public Task<Note> RenameAsync(string id, string title, CancellationToken cancellationToken = default) =>
        Run(() => Rename(id, title), cancellationToken);

    /// <summary>Compares the file on disk with the bytes this store last read or wrote for it.</summary>
    public Task<DiskState> GetDiskStateAsync(string id, CancellationToken cancellationToken = default) => Run<DiskState>(
        () =>
        {
            try
            {
                if (NoteFiles.ReadIfExists(NoteFile(id)) is not { } data)
                {
                    return new DiskMissing();
                }
                return _known.TryGetValue(id, out var known) && known.AsSpan().SequenceEqual(data)
                    ? new DiskUnchanged()
                    : new DiskChanged(MakeNote(id, data));
            }
            catch (NoteNotFoundException)
            {
                return new DiskMissing();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NoteFileBusyException)
            {
                return new DiskUnchanged(); // There, but not readable now.
            }
        },
        cancellationToken);

    /// <summary>Stops tracking a note (it is no longer open).</summary>
    public Task CloseAsync(string id) => Run(() => _renameDue.Remove(id) | _known.Remove(id), CancellationToken.None);

    private SaveOutcome Save(string id, string body)
    {
        var path = NoteFile(id);
        var onDisk = NoteFiles.ReadIfExists(path);
        var known = _known.GetValueOrDefault(id);
        var basis = known ?? onDisk;
        var (header, oldBody) = basis is null ? ("", null) : FrontMatter.Split(NoteEncoding.Decode(basis));
        var data = basis is not null && IsSameText(oldBody!, body) ? basis : NoteEncoding.Encode(header + body, basis);
        if (onDisk is not null && known is not null && !onDisk.AsSpan().SequenceEqual(known) && !onDisk.AsSpan().SequenceEqual(data))
        {
            var copy = WriteConflictCopy(id, data);
            _known[id] = onDisk;
            return new NoteConflict(MakeNote(id, onDisk), copy);
        }
        if (onDisk is null || !onDisk.AsSpan().SequenceEqual(data))
        {
            NoteFiles.Replace(path, data);
        }
        _known[id] = data;
        var title = NoteText.Title(body);
        if (oldBody is null || NoteText.Title(oldBody) != title)
        {
            _renameDue.Add(id);
        }
        if (!_renameDue.Contains(id))
        {
            return new NoteSaved(MakeNote(id, data));
        }
        var renamed = Rename(id, title);
        _renameDue.Remove(id);
        return new NoteSaved(renamed);
    }

    private Note Rename(string id, string title)
    {
        ExistingNote(id);
        var name = NotePath.Name(id);
        var baseName = NoteFileName.BaseFor(title, name);
        if (NoteFileName.Follows(name, baseName))
        {
            return ReadBack(id, _known.GetValueOrDefault(id));
        }
        var parent = NotePath.Parent(id);
        return Relocate(id, parent, FreeStem(baseName, parent, except: NotePath.Stem(name)));
    }

    private Note CreateNote(string markdown, string folder)
    {
        folder = ValidFolder(folder);
        Directory.CreateDirectory(FullPath(folder));
        var baseName = NoteFileName.BaseFor(NoteText.Title(FrontMatter.Split(markdown).Body));
        var id = NotePath.Join(folder, FreeStem(baseName, folder) + NoteFileName.Extension);
        return WriteNew(id, NoteEncoding.Encode(markdown, null));
    }

    private Note WriteConflictCopy(string id, byte[] data)
    {
        var parent = NotePath.Parent(id);
        // A new file: its name follows the current rule even when the original's does not.
        var stem = NoteFileName.BaseFor(NotePath.Stem(NotePath.Name(id))) + NoteFileName.ConflictMarker;
        return WriteNew(NotePath.Join(parent, FreeStem(stem, parent) + NoteFileName.Extension), data);
    }

    private Note WriteNew(string id, byte[] data)
    {
        NoteFiles.Create(FullPath(id), data);
        _known[id] = data;
        return MakeNote(id, data);
    }

    /// <summary>Runs <paramref name="work"/> on the thread pool after every operation called before it.</summary>
    private Task<T> Run<T>(Func<T> work, CancellationToken cancellationToken)
    {
        lock (_queue)
        {
            // Lazy cancellation: a cancelled operation still waits for its turn, so the next one cannot overtake a running one.
            var task = _last.ContinueWith(
                _ => work(), cancellationToken, TaskContinuationOptions.LazyCancellation | TaskContinuationOptions.DenyChildAttach,
                TaskScheduler.Default);
            _last = task;
            return task;
        }
    }
}
