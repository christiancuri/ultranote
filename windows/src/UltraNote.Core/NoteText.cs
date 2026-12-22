using System.Buffers;
using System.Globalization;
using System.Text.RegularExpressions;

namespace UltraNote.Core;

/// <summary>Title and snippet derivation from Markdown.</summary>
public static partial class NoteText
{
    /// <summary>The title of a note without text.</summary>
    public const string Untitled = "Untitled";

    /// <summary>In user-perceived characters, like Swift's <c>String.count</c>.</summary>
    internal const int SnippetLength = 140;

    private static readonly SearchValues<char> LineBreaks = SearchValues.Create("\n\r\v\f\u0085\u2028\u2029");

    /// <summary>
    /// The first non-empty line, without its heading, list or quote marker and without inline Markdown. A note normally starts
    /// with its heading, which this picks up. Fence lines are skipped. <see cref="Untitled"/> when there is no text.
    /// </summary>
    public static string Title(string markdown) => TextLines(markdown).FirstOrDefault() ?? Untitled;

    /// <summary>The text lines after the title, joined by spaces and cut to about 140 characters.</summary>
    public static string Snippet(string markdown)
    {
        // A preview needs the start of the text only: stop well past the cut, whatever the size of the note.
        var joined = string.Join(' ', TextLines(markdown).Skip(1).TakeWhile(EnoughText()));
        if (joined.Length <= SnippetLength)
        {
            return joined;
        }
        var end = 0;
        for (var count = 0; count < SnippetLength && end < joined.Length; count++)
        {
            end += StringInfo.GetNextTextElementLength(joined.AsSpan(end));
        }
        return end == joined.Length ? joined : TrimBlanks(joined[..end]) + "…";
    }

    /// <summary><paramref name="text"/> without the blanks at both ends (line breaks are not blanks).</summary>
    internal static string TrimBlanks(string text)
    {
        var span = text.AsSpan();
        while (span.Length > 0 && IsBlank(span[0]))
        {
            span = span[1..];
        }
        while (span.Length > 0 && IsBlank(span[^1]))
        {
            span = span[..^1];
        }
        return span.Length == text.Length ? text : span.ToString();
    }

    /// <summary>Foundation's <c>CharacterSet.whitespaces</c>: tab, the space separators and the zero width space.</summary>
    internal static bool IsBlank(char character) =>
        character is '\t' or '\u200B' || char.GetUnicodeCategory(character) == UnicodeCategory.SpaceSeparator;

    /// <summary>
    /// Continues until the lines seen hold far more text than a snippet shows. The limit is in UTF-16 units, so it leaves room
    /// for characters made of many.
    /// </summary>
    private static Func<string, bool> EnoughText()
    {
        var length = 0;
        return line =>
        {
            var wanted = length < SnippetLength * 64;
            length += line.Length;
            return wanted;
        };
    }

    /// <summary>Non-empty lines, cleaned up, in order.</summary>
    private static IEnumerable<string> TextLines(string markdown)
    {
        var start = 0;
        while (start < markdown.Length)
        {
            var length = markdown.AsSpan(start).IndexOfAny(LineBreaks);
            var end = length < 0 ? markdown.Length : start + length;
            if (end > start && Clean(markdown[start..end]) is { Length: > 0 } line)
            {
                yield return line;
            }
            start = end + 1;
        }
    }

    /// <summary>
    /// Strips block markers (<c>#</c>, <c>-</c>, <c>1.</c>, <c>&gt;</c>, <c>- [ ]</c>, fences, table rules) and inline markup
    /// (emphasis, code, links, images) from one line.
    /// </summary>
    private static string Clean(string line)
    {
        var text = TrimBlanks(line);
        if (text.StartsWith("```", StringComparison.Ordinal) || text.StartsWith("~~~", StringComparison.Ordinal))
        {
            return "";
        }
        text = QuoteMarker().Replace(text, "");
        text = HeadingMarker().Replace(text, "");
        text = ClosingHashes().Replace(text, "");
        text = ListMarker().Replace(text, "");
        text = TaskBox().Replace(text, "");
        // Images (`![alt](src)` → `alt`) and links (`[text](url)` → `text`).
        text = Link().Replace(text, "$1");
        foreach (var marker in (string[])["**", "__", "~~", "`"])
        {
            text = text.Replace(marker, "", StringComparison.Ordinal);
        }
        if (text.StartsWith('|'))
        {
            // Table rows: cells separated by spaces; the `---` rule becomes empty.
            text = string.Join(' ', text.Split('|').Select(TrimBlanks).Where(cell => cell.AsSpan().ContainsAnyExcept('-', ':')));
        }
        return text.AsSpan().ContainsAnyExcept("-*_ ") ? TrimBlanks(text) : "";
    }

    [GeneratedRegex(@"^(>\s*)+")]
    private static partial Regex QuoteMarker();

    [GeneratedRegex(@"^#{1,6}(\s+|$)")]
    private static partial Regex HeadingMarker();

    [GeneratedRegex(@"\s+#+\s*$")]
    private static partial Regex ClosingHashes();

    [GeneratedRegex(@"^([-*+]|\d+[.)])\s+")]
    private static partial Regex ListMarker();

    [GeneratedRegex(@"^\[[ xX]\]\s*")]
    private static partial Regex TaskBox();

    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Link();
}
