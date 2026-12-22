namespace UltraNote.Core;

/// <summary>
/// File system access of the notes: retries while another program briefly holds a file, atomic replacement, and links that are
/// never followed. Callers run it off the UI thread.
/// </summary>
internal static class NoteFiles
{
    /// <summary>Waits between attempts, about 1.3 s in all: a virus scan or a sync upload of a note takes far less.</summary>
    private static readonly int[] RetryDelays = [20, 40, 80, 160, 250, 250, 250, 250];

    // Set on cloud files whose content is not on this machine (FILE_ATTRIBUTE_RECALL_ON_OPEN and _ON_DATA_ACCESS).
    private const FileAttributes Recall = (FileAttributes)(0x40000 | 0x400000);

    private static readonly EnumerationOptions AllEntries = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    /// <summary>The entries of a folder, hidden ones included. Attributes come with them, without opening the files.</summary>
    public static IEnumerable<FileSystemInfo> Entries(string directory) =>
        new DirectoryInfo(directory).EnumerateFileSystemInfos("*", AllEntries);

    /// <summary>
    /// Whether an entry points somewhere else: a symbolic link or a junction. OneDrive files are reparse points too, but not
    /// links. A reparse point that cannot be read counts as a link: following it is the dangerous mistake.
    /// </summary>
    public static bool IsLink(FileSystemInfo entry)
    {
        if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return false;
        }
        try
        {
            return entry.LinkTarget is not null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    public static bool IsDirectory(FileSystemInfo entry) => entry.Attributes.HasFlag(FileAttributes.Directory);

    /// <summary>Hidden by name (macOS) or by attribute (Windows).</summary>
    public static bool IsHidden(FileSystemInfo entry) => entry.Name.StartsWith('.') || entry.Attributes.HasFlag(FileAttributes.Hidden);

    /// <summary>Reading the file would download it.</summary>
    public static bool IsOnlineOnly(FileSystemInfo entry) => (entry.Attributes & (Recall | FileAttributes.Offline)) != 0;

    /// <summary>The bytes of a file, or <c>null</c> when there is none.</summary>
    public static byte[]? ReadIfExists(string path)
    {
        try
        {
            return Read(path);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public static byte[] Read(string path) => Retry(path, () =>
    {
        // Shares everything, so reading never gets in the way of an editor that is saving.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        var bytes = new byte[stream.Length];
        var length = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        return length == bytes.Length ? bytes : bytes[..length];
    });

    /// <summary>Writes a new file; an existing one is an error and stays as it is.</summary>
    public static void Create(string path, byte[] data)
    {
        using var stream = Retry(path, () => new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1));
        try
        {
            stream.Write(data);
            stream.Flush(flushToDisk: true);
        }
        catch
        {
            stream.Dispose();
            File.Delete(path); // Ours, and cut short.
            throw;
        }
    }

    /// <summary>
    /// Replaces a file's content in one step: readers see the old bytes or the new ones, and a failure leaves the old ones.
    /// </summary>
    public static void Replace(string path, byte[] data)
    {
        // A dot name: neither app lists it. In the same folder, so the last step is a rename and the access rules are the same.
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp");
        Create(temporary, data);
        try
        {
            if (OperatingSystem.IsWindows() && File.Exists(path))
            {
                File.SetCreationTimeUtc(temporary, File.GetCreationTimeUtc(path));
            }
            Retry(path, () =>
            {
                if (OperatingSystem.IsWindows())
                {
                    WindowsRename.Replace(temporary, path);
                }
                else
                {
                    File.Move(temporary, path, overwrite: true);
                }
            });
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    /// <summary>Moves or renames a file or folder. Fails when the destination exists; a link moves itself.</summary>
    public static void Move(string source, string destination) => Retry(source, () =>
    {
        if (Directory.Exists(source))
        {
            Directory.Move(source, destination);
        }
        else
        {
            File.Move(source, destination);
        }
    });

    /// <summary>
    /// Deletes a file or a folder with everything in it, read-only files included. A link is removed; what it points to is not
    /// touched.
    /// </summary>
    public static void DeleteTree(FileSystemInfo entry)
    {
        if (IsDirectory(entry) && !IsLink(entry))
        {
            foreach (var child in Entries(entry.FullName).ToList())
            {
                DeleteTree(child);
            }
        }
        Retry(entry.FullName, () =>
        {
            if (OperatingSystem.IsWindows() && entry.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                entry.Attributes &= ~FileAttributes.ReadOnly;
            }
            // Never recursive: a folder that got new content meanwhile fails instead of losing it.
            if (IsDirectory(entry) && (OperatingSystem.IsWindows() || !IsLink(entry)))
            {
                Directory.Delete(entry.FullName, recursive: false);
            }
            else
            {
                File.Delete(entry.FullName);
            }
        });
    }

    private static void Retry(string path, Action action) => Retry(path, () =>
    {
        action();
        return true;
    });

    private static T Retry<T>(string path, Func<T> action)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (Exception error) when (IsHeldByAnotherProgram(error, path))
            {
                if (attempt == RetryDelays.Length)
                {
                    throw new NoteFileBusyException(path, error);
                }
                Thread.Sleep(RetryDelays[attempt]);
            }
        }
    }

    /// <summary>
    /// Sharing and lock violations, a mapped file, and the "access denied" Windows gives for a file that is being deleted or a
    /// folder with an open file in it. A read-only file is not one: waiting does not help.
    /// </summary>
    private static bool IsHeldByAnotherProgram(Exception error, string path)
    {
        const int accessDenied = 5, sharingViolation = 32, lockViolation = 33, userMappedFile = 1224;
        if (!OperatingSystem.IsWindows() || error is not (IOException or UnauthorizedAccessException))
        {
            return false;
        }
        return (error.HResult & 0xFFFF) switch
        {
            sharingViolation or lockViolation or userMappedFile => true,
            accessDenied => !File.Exists(path) || !File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly),
            _ => false,
        };
    }
}
