using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UltraNote.Core;

public enum AttachmentErrorKind
{
    NotAnImage,
    TooLarge,
    InvalidData,
    Unreadable,
}

/// <summary>An image that cannot be saved as an attachment. The message is for logs; the app words each kind.</summary>
public sealed class AttachmentException(AttachmentErrorKind kind, string message, string? fileName = null, long bytes = 0, long limit = 0)
    : Exception(message)
{
    public AttachmentErrorKind Kind { get; } = kind;

    /// <summary>The refused file, for <see cref="AttachmentErrorKind.NotAnImage"/> and <see cref="AttachmentErrorKind.Unreadable"/>.</summary>
    public string? FileName { get; } = fileName;

    /// <summary>The size and the limit, for <see cref="AttachmentErrorKind.TooLarge"/>.</summary>
    public long Bytes { get; } = bytes;

    public long Limit { get; } = limit;
}

/// <summary>
/// Images of the notes live in <c>&lt;notes folder&gt;/attachments/</c>, referenced from the Markdown as
/// <c>attachments/&lt;file&gt;</c>. This type validates and writes them; it never overwrites a file. Its methods block: call them
/// off the UI thread.
/// </summary>
public sealed partial class AttachmentStore(string notesFolder, long maxBytes = AttachmentStore.DefaultMaxBytes)
{
    public const string DirectoryName = "attachments";

    /// <summary>25 MB: a screenshot is far below; anything larger is not a note image.</summary>
    public const long DefaultMaxBytes = 25 * 1024 * 1024;

    private const int MaxStemLength = 80;

    /// <summary>Image extension → MIME type.</summary>
    public static IReadOnlyDictionary<string, string> ImageTypes { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["png"] = "image/png",
        ["jpg"] = "image/jpeg",
        ["jpeg"] = "image/jpeg",
        ["gif"] = "image/gif",
        ["webp"] = "image/webp",
        ["heic"] = "image/heic",
        ["heif"] = "image/heif",
        ["tiff"] = "image/tiff",
        ["tif"] = "image/tiff",
        ["bmp"] = "image/bmp",
        ["svg"] = "image/svg+xml",
    };

    /// <summary>The full path of the attachments folder. It may not exist yet.</summary>
    public string Directory { get; } = Path.Combine(notesFolder, DirectoryName);

    public long MaxBytes { get; } = maxBytes;

    /// <summary>Saves base64 image data sent by the editor. Returns the Markdown path <c>attachments/&lt;file&gt;</c>.</summary>
    public string SaveBase64(string base64, string name, string mime)
    {
        try
        {
            // Line breaks and the like are ignored, as on the Mac.
            return Save(Convert.FromBase64String(NotBase64().Replace(base64, "")), name, mime);
        }
        catch (FormatException)
        {
            throw InvalidData();
        }
    }

    /// <summary>
    /// Saves image bytes. The extension comes from the name when it is an image extension, otherwise from the MIME type;
    /// neither being an image is an error.
    /// </summary>
    public string Save(byte[] data, string name, string mime)
    {
        CheckSize(data.Length);
        if (data.Length == 0)
        {
            throw InvalidData();
        }
        var fileName = FileName(name, mime);
        System.IO.Directory.CreateDirectory(Directory);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var number = 1; ; number++)
        {
            var candidate = number == 1 ? fileName : string.Create(CultureInfo.InvariantCulture, $"{stem}-{number}{extension}");
            var path = Path.Combine(Directory, candidate);
            if (Path.Exists(path))
            {
                continue;
            }
            try
            {
                NoteFiles.Create(path, data);
                return DirectoryName + "/" + candidate;
            }
            catch (IOException) when (Path.Exists(path))
            {
                // Taken in between: the next number.
            }
        }
    }

    /// <summary>Copies an image file (file picker, drop) into the attachments folder.</summary>
    public string ImportFile(string path)
    {
        var name = Path.GetFileName(path);
        if (!ImageTypes.ContainsKey(Path.GetExtension(name).TrimStart('.')))
        {
            throw NotAnImage(name);
        }
        byte[] data;
        try
        {
            CheckSize(new FileInfo(path).Length);
            data = NoteFiles.Read(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NoteFileBusyException)
        {
            throw new AttachmentException(AttachmentErrorKind.Unreadable, $"“{name}” could not be read.", name);
        }
        return Save(data, name, "");
    }

    /// <summary>
    /// A safe file name: no separators, control characters or leading dots, no reserved Windows name, at most 80 characters of
    /// stem, and an image extension.
    /// </summary>
    public static string FileName(string name, string mime)
    {
        var original = NotePath.Name(name.TrimEnd('/'));
        var dot = original.LastIndexOf('.');
        var (stem, extension) = dot > 0 ? (original[..dot], original[(dot + 1)..]) : (original, "");
        if (!ImageTypes.ContainsKey(extension))
        {
            // The first extension of a type is its usual one.
            var fromMime = ImageTypes.FirstOrDefault(type => type.Value.Equals(mime, StringComparison.OrdinalIgnoreCase)).Key
                ?? throw NotAnImage(original.Length == 0 ? "image" : original);
            (stem, extension) = (original, fromMime);
        }
        var cleaned = new StringBuilder();
        foreach (var rune in stem.EnumerateRunes())
        {
            var isForbidden = (rune.IsAscii && "/\\:*?\"<>|#%()[]".Contains((char)rune.Value, StringComparison.Ordinal))
                || rune.Value is 0x2028 or 0x2029
                || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format;
            cleaned.Append(isForbidden ? "-" : rune.ToString());
        }
        var text = cleaned.ToString();
        var start = 0;
        var end = text.Length;
        while (start < end && IsTrimmed(text[start]))
        {
            start++;
        }
        while (end > start && IsTrimmed(text[end - 1]))
        {
            end--;
        }
        text = text[start..end].Replace(' ', '-');
        var elements = StringInfo.ParseCombiningCharacters(text);
        if (elements.Length > MaxStemLength)
        {
            text = text[..elements[MaxStemLength]];
        }
        return (text.Length == 0 ? "image" : NoteFileName.AvoidReserved(text)) + "." + extension.ToLowerInvariant();

        static bool IsTrimmed(char character) => character is '.' or '-' || NoteText.IsBlank(character);
    }

    /// <summary>
    /// The distinct <c>attachments/&lt;file&gt;</c> paths a note's Markdown references (image or link destinations), in order of
    /// appearance. Percent-encoded paths are decoded.
    /// </summary>
    public static IReadOnlyList<string> References(string markdown)
    {
        var result = new List<string>();
        foreach (Match match in Reference().Matches(markdown))
        {
            var path = PercentDecoded(match.Groups[1].Value);
            var name = path[(DirectoryName.Length + 1)..];
            if (name is not ("" or "." or "..") && name.AsSpan().IndexOfAny("/\\:\0") < 0 && !result.Contains(path))
            {
                result.Add(path);
            }
        }
        return result;
    }

    /// <summary>Decodes <c>%XX</c>; text with a broken escape, or one that is not UTF-8, stays as it is.</summary>
    private static string PercentDecoded(string text)
    {
        if (!text.Contains('%', StringComparison.Ordinal))
        {
            return text;
        }
        var source = Encoding.UTF8.GetBytes(text);
        var bytes = new List<byte>(source.Length);
        for (var index = 0; index < source.Length; index++)
        {
            if (source[index] != '%')
            {
                bytes.Add(source[index]);
                continue;
            }
            if (index + 2 >= source.Length || !char.IsAsciiHexDigit((char)source[index + 1]) || !char.IsAsciiHexDigit((char)source[index + 2]))
            {
                return text;
            }
            bytes.Add(Convert.FromHexString([(char)source[index + 1], (char)source[index + 2]])[0]);
            index += 2;
        }
        var decoded = Encoding.UTF8.GetString([.. bytes]);
        return decoded.Contains('\uFFFD', StringComparison.Ordinal) ? text : decoded;
    }

    private void CheckSize(long bytes)
    {
        if (bytes > MaxBytes)
        {
            throw new AttachmentException(
                AttachmentErrorKind.TooLarge, $"The image is too large ({bytes} bytes; the limit is {MaxBytes}).", bytes: bytes, limit: MaxBytes);
        }
    }

    private static AttachmentException NotAnImage(string name) => new(
        AttachmentErrorKind.NotAnImage, $"“{name}” is not a supported image (PNG, JPEG, GIF, WebP, HEIC, TIFF, BMP or SVG).", name);

    private static AttachmentException InvalidData() => new(AttachmentErrorKind.InvalidData, "The image data could not be decoded.");

    [GeneratedRegex("[^A-Za-z0-9+/=]")]
    private static partial Regex NotBase64();

    [GeneratedRegex(@"\]\(\s*<?(attachments/[^)\s>]+)>?(?:\s+""[^""]*"")?\s*\)")]
    private static partial Regex Reference();
}
