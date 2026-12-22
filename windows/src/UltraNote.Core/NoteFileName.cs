using System.Globalization;
using System.Text;

namespace UltraNote.Core;

/// <summary>File names that follow a note's title: <c>&lt;sanitized title&gt;.md</c>, <c>&lt;title&gt; 2.md</c> on collision.</summary>
public static class NoteFileName
{
    /// <summary>The extension of a note, dot included.</summary>
    public const string Extension = ".md";

    /// <summary>Marks the copy written on a save conflict: <c>&lt;name&gt; (conflict).md</c>.</summary>
    public const string ConflictMarker = " (conflict)";

    /// <summary>In UTF-16 units, which is what both NTFS and APFS count (255 for a whole name).</summary>
    internal const int MaxBaseLength = 100;

    /// <summary>Names Windows reserves for devices, alone or before an extension.</summary>
    private static readonly HashSet<string> ReservedNames = new(
        "123456789¹²³".SelectMany(number => new[] { "COM" + number, "LPT" + number })
            .Concat(["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"]),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The title as a file name base that is valid on macOS and Windows (the macOS app has the same rule;
    /// <c>shared/vectors/notes/file-names.json</c> keeps them equal):
    /// <list type="number">
    /// <item>composed (NFC); each of <c>/ \ : ? * &lt; &gt; " |</c> becomes <c>-</c>; control and format characters and line
    /// breaks become spaces; whitespace runs become one space;</item>
    /// <item>dots and spaces are stripped from both ends;</item>
    /// <item>a reserved device name gets a <c>-</c> (<c>CON</c> → <c>CON-</c>, <c>nul.txt</c> → <c>nul-.txt</c>);</item>
    /// <item>at most 100 UTF-16 units, never cutting inside a surrogate pair or before a combining mark; <c>Untitled</c> when
    /// nothing is left.</item>
    /// </list>
    /// It applies to new and renamed items only: a file with an older name keeps it.
    /// </summary>
    public static string BaseFor(string title)
    {
        var text = new StringBuilder(title.Length);
        var spaceDue = false;
        // Enumerating runes turns unpaired surrogates into U+FFFD, which Normalize accepts.
        foreach (var rune in string.Concat(title.EnumerateRunes()).Normalize(NormalizationForm.FormC).EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format)
            {
                spaceDue = true;
                continue;
            }
            if (spaceDue && text.Length > 0)
            {
                text.Append(' ');
            }
            spaceDue = false;
            text.Append(rune.Value is '/' or '\\' or ':' or '?' or '*' or '<' or '>' or '"' or '|' ? "-" : rune.ToString());
        }
        var name = Capped(AvoidReserved(text.ToString().Trim('.', ' '))).Trim('.', ' ');
        return name.Length == 0 ? NoteText.Untitled : name;
    }

    /// <summary>
    /// The base a note's file should have for <paramref name="title"/>. A conflict copy keeps its marker, so renaming it after
    /// its title still says it is a conflict copy.
    /// </summary>
    public static string BaseFor(string title, string currentFileName) =>
        currentFileName.Contains(ConflictMarker, StringComparison.OrdinalIgnoreCase) ? BaseFor(title) + ConflictMarker : BaseFor(title);

    /// <summary>
    /// Whether <paramref name="fileName"/> is that of a conflict copy: <c>&lt;name&gt; (conflict).md</c>, or
    /// <c>&lt;name&gt; (conflict) &lt;n&gt;.md</c>.
    /// </summary>
    public static bool IsConflictCopy(string fileName)
    {
        var marker = fileName.LastIndexOf(ConflictMarker, StringComparison.OrdinalIgnoreCase);
        return marker > 0 && Follows(fileName, fileName[..(marker + ConflictMarker.Length)]);
    }

    /// <summary>
    /// Whether <paramref name="fileName"/> already follows <paramref name="baseName"/>: <c>base.md</c> or <c>base &lt;n&gt;.md</c>
    /// (ignoring case), so a note that got a suffix on collision is not renamed back and forth.
    /// </summary>
    public static bool Follows(string fileName, string baseName)
    {
        if (!NotePath.HasNoteExtension(fileName))
        {
            return false;
        }
        var stem = NotePath.Key(NotePath.Stem(fileName));
        var expected = NotePath.Key(baseName);
        if (NotePath.Comparer.Equals(stem, expected))
        {
            return true;
        }
        return stem.StartsWith(expected + " ", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(stem.AsSpan(expected.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && number >= 2;
    }

    /// <summary><c>base.md</c>, or the first <c>base &lt;n&gt;.md</c> (n ≥ 2) not in <paramref name="taken"/>.</summary>
    public static string Unique(string baseName, IEnumerable<string> taken) => FirstFree(baseName, Extension, taken);

    /// <summary>
    /// <paramref name="baseName"/>, or the first <c>base &lt;n&gt;</c> (n ≥ 2) not in <paramref name="taken"/>. Used where a note
    /// <c>X.md</c> and a folder <c>X/</c> must both be free, so an unrelated note and folder never pair up as a parent note by
    /// accident.
    /// </summary>
    public static string UniqueStem(string baseName, IEnumerable<string> taken) => FirstFree(baseName, "", taken);

    /// <summary><paramref name="name"/> with a <c>-</c> after a leading reserved device name.</summary>
    internal static string AvoidReserved(string name)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        var device = (dot < 0 ? name : name[..dot]).TrimEnd(' ');
        return ReservedNames.Contains(device) ? device + "-" + name[device.Length..] : name;
    }

    private static string FirstFree(string baseName, string extension, IEnumerable<string> taken)
    {
        var names = taken.Select(NotePath.Key).ToHashSet(NotePath.Comparer);
        var candidate = baseName + extension;
        for (var number = 2; names.Contains(NotePath.Key(candidate)); number++)
        {
            candidate = string.Create(CultureInfo.InvariantCulture, $"{baseName} {number}{extension}");
        }
        return candidate;
    }

    private static string Capped(string text)
    {
        if (text.Length <= MaxBaseLength)
        {
            return text;
        }
        var cut = char.IsLowSurrogate(text[MaxBaseLength]) ? MaxBaseLength - 1 : MaxBaseLength;
        // Keep a letter and its marks together: drop both. (All marks: a plain cut.)
        var boundary = cut;
        while (boundary > 0 && ExtendsPrevious(Rune.GetRuneAt(text, boundary)))
        {
            boundary -= boundary > 1 && char.IsLowSurrogate(text[boundary - 1]) ? 2 : 1;
        }
        return text[..(boundary > 0 ? boundary : cut)];
    }

    /// <summary>Combining marks, variation selectors and emoji skin tones.</summary>
    private static bool ExtendsPrevious(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
        || rune.Value is >= 0x1F3FB and <= 0x1F3FF;
}
