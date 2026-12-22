using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace UltraNote.Core;

/// <summary>
/// YAML front matter at the very start of a note:
/// <code>
/// ---
/// tags: [work, ideas]
/// author: me
/// ---
/// # Title
/// </code>
/// Only <c>tags</c> is understood (a flow list <c>[a, b]</c>, a block list of <c>- a</c> lines, or a single scalar
/// <c>a, b</c>). Every other line is kept verbatim.
/// <para>After the opening line and any <c>#</c> comments comes a <c>key:</c> line. Anything else there (a blank line, a heading's
/// text, a list) means that the <c>---</c> is a divider of the note, which stays visible.</para>
/// <para>Lenient: an opening <c>---</c> without a closing line, or a block whose lines do not look like YAML keys (a Markdown
/// thematic break followed by prose, say), is not front matter: the whole text is the body. A malformed <c>tags</c> value reads
/// as no tags and is left as it is until the tags are set.</para>
/// </summary>
public static partial class FrontMatter
{
    private const string Delimiter = "---";

    private static readonly SearchValues<char> NeedQuotes = SearchValues.Create(",[]{}:#\"'&*!|>%@`");

    /// <summary>
    /// The raw front matter block (delimiters and the closing line's newline included, <c>""</c> when there is none) and the
    /// rest of the text. <c>Header + Body</c> is always the original text.
    /// </summary>
    public static (string Header, string Body) Split(string markdown)
    {
        if (!markdown.StartsWith(Delimiter, StringComparison.Ordinal))
        {
            return ("", markdown);
        }
        var isFirst = true;
        var hasKey = false;
        var firstLine = 0;
        for (var start = 0; start < markdown.Length;)
        {
            var newline = markdown.IndexOf('\n', start);
            var next = newline < 0 ? markdown.Length : newline + 1;
            var line = WithoutLineEnd(markdown[start..next]);
            var text = NoteText.TrimBlanks(line);
            if (isFirst)
            {
                if (text != Delimiter)
                {
                    return ("", markdown);
                }
                isFirst = false;
                firstLine = next;
            }
            else if (text is Delimiter or "...")
            {
                // Closed at once: an empty block. Only comments in it: a divider, headings and another divider.
                return hasKey || start == firstLine ? (markdown[..next], markdown[next..]) : ("", markdown);
            }
            else if (hasKey ? !IsYamlLine(line, text) : !text.StartsWith('#') && !KeyLine().IsMatch(line))
            {
                return ("", markdown);
            }
            else
            {
                hasKey |= !text.StartsWith('#');
            }
            start = next;
        }
        return ("", markdown);
    }

    /// <summary>The tags in the front matter of <paramref name="markdown"/>, cleaned (see <see cref="Normalize"/>).</summary>
    public static IReadOnlyList<string> Tags(string markdown)
    {
        var lines = InnerLines(Split(markdown).Header);
        var start = lines.FindIndex(IsTagsKey);
        if (start < 0)
        {
            return [];
        }
        var value = ValueAfterColon(lines[start]);
        if (value.Length == 0)
        {
            return Normalize(lines.Skip(start + 1).TakeWhile(IsContinuation).Select(NoteText.TrimBlanks)
                .Where(line => line.StartsWith('-')).Select(line => Unquote(line[1..])));
        }
        if (value[0] != '[')
        {
            return Normalize(SplitFlow(value).Select(Unquote));
        }
        return value.Length > 1 && value[^1] == ']' ? Normalize(SplitFlow(value[1..^1]).Select(Unquote)) : [];
    }

    /// <summary>
    /// <paramref name="markdown"/> with its tags replaced by <paramref name="tags"/>. The other keys stay verbatim; the block is
    /// added when there was none and removed when nothing else is left in it.
    /// </summary>
    public static string WithTags(string markdown, IEnumerable<string> tags)
    {
        var (header, body) = Split(markdown);
        var lines = InnerLines(header);
        var insertAt = lines.Count;
        var start = lines.FindIndex(IsTagsKey);
        if (start >= 0)
        {
            lines.RemoveRange(start, 1 + lines.Skip(start + 1).TakeWhile(IsContinuation).Count());
            insertAt = start;
        }
        var cleaned = Normalize(tags);
        if (cleaned.Count > 0)
        {
            lines.Insert(insertAt, $"tags: [{string.Join(", ", cleaned.Select(QuoteIfNeeded))}]");
        }
        if (lines.All(line => NoteText.TrimBlanks(line).Length == 0))
        {
            return body;
        }
        if (!lines.SkipWhile(line => NoteText.TrimBlanks(line).StartsWith('#')).Take(1).Any(KeyLine().IsMatch))
        {
            // Without the tags the block starts with something else, and would turn into visible text.
            lines.Insert(insertAt, "tags: []");
        }
        var lineEnd = markdown.AsSpan().IndexOfAny('\r', '\n');
        var newline = lineEnd >= 0 && markdown.AsSpan(lineEnd).StartsWith("\r\n") ? "\r\n" : "\n";
        return string.Join(newline, [Delimiter, .. lines, Delimiter, body]);
    }

    /// <summary>
    /// Trimmed, without a leading <c>#</c>, empty ones dropped, duplicates (ignoring case) dropped, first spelling kept.
    /// </summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string> tags) =>
        [.. tags.Select(tag => NoteText.TrimBlanks(tag.Trim().TrimStart('#')))
            .Where(tag => tag.Length > 0)
            .DistinctBy(NotePath.Key, NotePath.Comparer)];

    /// <summary>The lines between the delimiters, without their line ends.</summary>
    private static List<string> InnerLines(string header)
    {
        if (header.Length == 0)
        {
            return [];
        }
        var lines = header.Split('\n').Select(WithoutLineEnd).ToList();
        if (lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }
        return lines[1..^1];
    }

    private static string WithoutLineEnd(string line)
    {
        var end = line.EndsWith('\n') ? line.Length - 1 : line.Length;
        return end > 0 && line[end - 1] == '\r' ? line[..(end - 1)] : line[..end];
    }

    /// <summary>Blank, comment, indented or list lines, or <c>key:</c> lines.</summary>
    private static bool IsYamlLine(string line, string text) =>
        text.Length == 0 || text[0] == '#' || text == "-" || text.StartsWith("- ", StringComparison.Ordinal)
        || line[0] is ' ' or '\t' || KeyLine().IsMatch(line);

    private static bool IsTagsKey(string line) => TagsLine().IsMatch(line);

    /// <summary>Lines that belong to the key above them: indented or <c>- item</c> lines.</summary>
    private static bool IsContinuation(string line) => line.Length > 0 && line[0] is ' ' or '\t' or '-';

    private static string ValueAfterColon(string line)
    {
        var value = line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..];
        // A trailing comment (` # …`) is not part of the value.
        var scanner = new QuoteScanner();
        for (var index = 0; index < value.Length; index++)
        {
            if (!scanner.IsQuoted(value[index]) && value[index] == '#' && index > 0 && value[index - 1] == ' ')
            {
                return NoteText.TrimBlanks(value[..index]);
            }
        }
        return NoteText.TrimBlanks(value);
    }

    /// <summary>Splits on commas outside quotes.</summary>
    private static List<string> SplitFlow(string text)
    {
        var items = new List<string>();
        var scanner = new QuoteScanner();
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (!scanner.IsQuoted(text[index]) && text[index] == ',')
            {
                items.Add(text[start..index]);
                start = index + 1;
            }
        }
        items.Add(text[start..]);
        return items;
    }

    private static string Unquote(string item)
    {
        var text = NoteText.TrimBlanks(item);
        if (text.Length < 2 || text[0] is not ('"' or '\'') || text[^1] != text[0])
        {
            return text;
        }
        var inner = text[1..^1];
        return text[0] == '"'
            ? inner.Replace("\\\"", "\"", StringComparison.Ordinal).Replace(@"\\", @"\", StringComparison.Ordinal)
            : inner.Replace("''", "'", StringComparison.Ordinal);
    }

    private static string QuoteIfNeeded(string tag)
    {
        if (tag.AsSpan().IndexOfAny(NeedQuotes) < 0)
        {
            return tag;
        }
        return new StringBuilder(tag).Replace(@"\", @"\\").Replace("\"", "\\\"").Insert(0, '"').Append('"').ToString();
    }

    // `.` in Swift stops at every line break character, not only at `\n`.
    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_ .\-]*:(\s[^\n\r\v\f\x85\u2028\u2029]*)?\z")]
    private static partial Regex KeyLine();

    [GeneratedRegex(@"^tags\s*:[^\n\r\v\f\x85\u2028\u2029]*\z")]
    private static partial Regex TagsLine();

    /// <summary>
    /// Follows the quotes of a flow list. A quote opens only at the start of an item (<c>don't</c> has none), and <c>\"</c>
    /// inside double quotes does not close them.
    /// </summary>
    private struct QuoteScanner()
    {
        private char _open;
        private bool _escaped;
        private bool _atItemStart = true;

        /// <summary>Whether <paramref name="character"/>, the next one, is a quote mark or inside quotes.</summary>
        public bool IsQuoted(char character)
        {
            if (_open != default)
            {
                if (_escaped)
                {
                    _escaped = false;
                }
                else if (character == '\\' && _open == '"')
                {
                    _escaped = true;
                }
                else if (character == _open)
                {
                    _open = default;
                }
                return true;
            }
            if (_atItemStart && character is '"' or '\'')
            {
                _open = character;
                _atItemStart = false;
                return true;
            }
            _atItemStart = character is ',' or '[' || (_atItemStart && character is ' ' or '\t');
            return false;
        }
    }
}
