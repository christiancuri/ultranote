using System.Globalization;

namespace UltraNote.Agents;

/// <summary>Text helpers that follow Foundation's rules, so both apps cut the same strings in the same places.</summary>
internal static class TextRules
{
    /// <summary>Foundation's <c>.whitespaces</c>: space separators and tab, plus U+200B.</summary>
    private static bool IsSpace(char c) =>
        c is '\t' or '\u200B' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator;

    private static bool IsNewline(char c) => c is (>= '\n' and <= '\r') or '\u0085' or '\u2028' or '\u2029';

    /// <summary>Trims spaces and newlines.</summary>
    public static string Trim(string text) => Trim(text, c => IsSpace(c) || IsNewline(c));

    /// <summary>Trims spaces and tabs, not newlines.</summary>
    public static string TrimSpaces(string text) => Trim(text, IsSpace);

    public static string TrimNewlines(string text) => Trim(text, IsNewline);

    /// <summary>The first <c>\n</c> that is not part of a <c>\r\n</c> (one character in Swift); -1 without one.</summary>
    public static int IndexOfNewline(string text)
    {
        for (var index = text.IndexOf('\n', StringComparison.Ordinal); index >= 0; index = text.IndexOf('\n', index + 1))
        {
            if (index == 0 || text[index - 1] != '\r')
            {
                return index;
            }
        }
        return -1;
    }

    public static string[] Lines(string text) =>
        text.Split(['\n', '\r', '\v', '\f', '\u0085', '\u2028', '\u2029'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The first <paramref name="count"/> user-perceived characters (never half an emoji).</summary>
    public static string Prefix(string text, int count)
    {
        var info = new StringInfo(text);
        return info.LengthInTextElements <= count ? text : info.SubstringByTextElements(0, count);
    }

    /// <summary>A Unix time in seconds; null when it is not a representable date.</summary>
    public static DateTimeOffset? UnixTime(double? seconds) =>
        seconds is >= -62_135_596_800 and < 253_402_300_800 ? DateTimeOffset.UnixEpoch.AddSeconds(seconds.Value) : null;

    private static string Trim(string text, Func<char, bool> drop)
    {
        var start = 0;
        var end = text.Length;
        while (start < end && drop(text[start]))
        {
            start++;
        }
        while (end > start && drop(text[end - 1]))
        {
            end--;
        }
        return text[start..end];
    }
}
