using System.Globalization;
using System.Text;

namespace UltraNote.Bridge;

/// <summary>A file the editor's origin serves, and the MIME type to serve it with.</summary>
public sealed record EditorResource(string FilePath, string MimeType)
{
    /// <summary><c>Content-Type</c> header value: the MIME type, plus the charset for textual types.</summary>
    public string ContentType => MimeTypes.IsTextual(MimeType) ? MimeType + "; charset=utf-8" : MimeType;
}

/// <summary>Why a URL maps to no file. The values are the HTTP status codes it is answered with.</summary>
public enum EditorResourceError
{
    None = 0,

    /// <summary>Not a URL of the editor's origin.</summary>
    UnsupportedUrl = 400,

    /// <summary>The path tries to leave its root, or holds a segment that is never a file name.</summary>
    Forbidden = 403,

    /// <summary>Nothing can be served there: no path, or attachments are not configured.</summary>
    NotFound = 404,
}

/// <summary>
/// Maps a URL of the editor's origin to a file. The result may point at a file that does not exist. Symbolic links and
/// junctions are resolved (the only file-system access): a path that ends up outside its root, through a link inside the root
/// or a linked folder, is forbidden.
/// <list type="bullet">
/// <item><c>/&lt;path&gt;</c> is <c>&lt;editorRoot&gt;/&lt;path&gt;</c> (the Vite bundle).</item>
/// <item><c>/attachments/&lt;path&gt;</c> is <c>&lt;attachmentsRoot&gt;/&lt;path&gt;</c>; not found while there is no such root.</item>
/// </list>
/// </summary>
public sealed record EditorResourceResolver(string EditorRoot, string? AttachmentsRoot = null)
{
    private static readonly string OriginWithoutSlash = BridgeContract.Origin.TrimEnd('/');

    /// <summary>Paths are compared the way the file system does; a test on another system has case-sensitive paths.</summary>
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// Works on the raw text: <see cref="Uri"/> would collapse dot segments before they can be refused. Returns the resource,
    /// or null with the reason.
    /// </summary>
    public EditorResource? Resolve(string url, out EditorResourceError error)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (PathOf(url) is not { } path)
        {
            error = EditorResourceError.UnsupportedUrl;
            return null;
        }

        if (Segments(path) is not { } segments)
        {
            error = EditorResourceError.Forbidden;
            return null;
        }

        var root = EditorRoot;
        if (segments.Count > 0 && segments[0] == BridgeContract.AttachmentsDirectory)
        {
            if (AttachmentsRoot is null)
            {
                error = EditorResourceError.NotFound;
                return null;
            }

            root = AttachmentsRoot;
            segments.RemoveAt(0);
        }

        if (segments.Count == 0)
        {
            error = EditorResourceError.NotFound;
            return null;
        }

        var fullRoot = Path.GetFullPath(root);
        var file = segments.Aggregate(fullRoot, Path.Combine);
        // The segment checks rule out `..`; links are what can still lead outside.
        if (!IsInside(Path.GetFullPath(file), fullRoot) || RealPath(file) is not { } realFile || RealPath(fullRoot) is not { } realRoot
            || !IsInside(realFile, realRoot))
        {
            error = EditorResourceError.Forbidden;
            return null;
        }

        error = EditorResourceError.None;
        return new EditorResource(file, MimeTypes.ForExtension(Path.GetExtension(file)));
    }

    private static bool IsInside(string path, string root) =>
        path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, PathComparison);

    /// <summary>The percent-encoded path of an editor URL without query and fragment, or null for another origin.</summary>
    private static string? PathOf(string url)
    {
        if (!url.StartsWith(OriginWithoutSlash, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rest = url[OriginWithoutSlash.Length..];
        if (rest.Length > 0 && rest[0] is not ('/' or '?' or '#'))
        {
            return null; // editor.ultranote.example, another port, or credentials.
        }

        var end = rest.IndexOfAny(['?', '#']);
        return end >= 0 ? rest[..end] : rest;
    }

    /// <summary>
    /// Splits on the literal <c>/</c> first and percent-decodes each segment after, so an encoded separator (<c>%2F</c>) or
    /// dot segment (<c>%2e%2e</c>) cannot smuggle a traversal past the check.
    /// </summary>
    private static List<string>? Segments(string percentEncodedPath)
    {
        var segments = new List<string>();
        foreach (var raw in percentEncodedPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (Decode(raw) is not { } segment || IsUnsafe(segment))
            {
                return null;
            }

            segments.Add(segment);
        }

        return segments;
    }

    private static bool IsUnsafe(string segment) =>
        segment is "." or ".."
        // A colon is a drive or an alternate data stream; `?` and `*` never name a file.
        || segment.IndexOfAny(['/', '\\', ':', '?', '*']) >= 0
        || segment.Any(character => char.GetUnicodeCategory(character) == UnicodeCategory.Control)
        // Windows drops trailing dots and spaces, so "name." would open "name", and ".. " would be "..".
        || segment[^1] is '.' or ' '
        || IsDeviceName(segment);

    /// <summary><c>NUL</c>, <c>COM1</c>, <c>con.png</c>…: opened as a device, not as a file.</summary>
    private static bool IsDeviceName(string segment)
    {
        var name = segment.Split('.')[0].TrimEnd().ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || (name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal))
                && name[3] is (>= '0' and <= '9') or '¹' or '²' or '³');
    }

    /// <summary>Percent-decodes strict UTF-8; null for a broken escape.</summary>
    private static string? Decode(string raw)
    {
        var bytes = new List<byte>(raw.Length);
        for (var index = 0; index < raw.Length; index++)
        {
            if (raw[index] != '%')
            {
                var length = char.IsHighSurrogate(raw[index]) && index + 1 < raw.Length ? 2 : 1;
                bytes.AddRange(Encoding.UTF8.GetBytes(raw.Substring(index, length)));
                index += length - 1;
                continue;
            }

            if (index + 2 >= raw.Length
                || !byte.TryParse(raw.AsSpan(index + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
            {
                return null;
            }

            bytes.Add(value);
            index += 2;
        }

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString([.. bytes]);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// The path with every symbolic link and junction on the way replaced by its target; parts that do not exist are kept.
    /// Cloud placeholders (OneDrive) are reparse points too, but have no link target. Null for a loop of links or a path that
    /// cannot be read.
    /// </summary>
    private static string? RealPath(string path)
    {
        var pending = new Stack<string>();
        var current = Push(Path.GetFullPath(path), pending);
        var links = 0;
        try
        {
            while (pending.TryPop(out var name))
            {
                var next = Path.Combine(current, name);
                var target = new FileInfo(next).LinkTarget;
                if (target is null)
                {
                    current = next;
                    continue;
                }

                if (++links > 40)
                {
                    return null;
                }

                current = Push(Path.GetFullPath(target, current), pending);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }

        return current;
    }

    /// <summary>Queues the parts of an absolute path and returns its root.</summary>
    private static string Push(string fullPath, Stack<string> pending)
    {
        var root = Path.GetPathRoot(fullPath) ?? string.Empty;
        var parts = fullPath[root.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts.Reverse())
        {
            pending.Push(part);
        }

        return root;
    }
}
