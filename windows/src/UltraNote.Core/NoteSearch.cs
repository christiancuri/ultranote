using System.Globalization;
using System.Text;

namespace UltraNote.Core;

/// <summary>In-memory search over the loaded notes.</summary>
public static class NoteSearch
{
    /// <summary>
    /// Notes that match every whitespace-separated term of <paramref name="query"/>, ignoring case and diacritics (<c>acao</c>
    /// finds <c>Ação</c>). A plain term matches the title, the body or a tag; a <c>#tag</c> term matches tags only (a tag
    /// containing it). An empty query returns every note.
    /// </summary>
    public static IReadOnlyList<Note> Filter(IReadOnlyList<Note> notes, string query, CancellationToken cancellationToken = default)
    {
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0)
        {
            return notes;
        }
        var matchers = terms.Select(Matcher).ToArray();
        var result = new List<Note>();
        foreach (var note in notes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (matchers.All(matches => matches(note)))
            {
                result.Add(note);
            }
        }
        return result;
    }

    /// <summary>
    /// The text to compare: lower case, without diacritics, <c>ß</c> as <c>ss</c> and Latin ligatures spelled out. Own folding
    /// instead of <see cref="CompareInfo"/>, whose rules depend on the ICU or NLS version of the machine.
    /// </summary>
    internal static string Fold(string text)
    {
        if (Ascii.IsValid(text))
        {
            return text.ToLowerInvariant();
        }
        var folded = new StringBuilder(text.Length);
        foreach (var character in Normalize(text, NormalizationForm.FormD))
        {
            switch (character)
            {
                case 'ß' or 'ẞ':
                    folded.Append("ss");
                    break;
                case 'ς':
                    folded.Append('σ');
                    break;
                case >= '\uFB00' and <= '\uFB06':
                    folded.Append(character.ToString().Normalize(NormalizationForm.FormKD));
                    break;
                // The kana voicing marks make another letter, not an accented one.
                case '\u3099' or '\u309A':
                    folded.Append(character);
                    break;
                default:
                    if (char.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                    {
                        folded.Append(char.ToLowerInvariant(character));
                    }
                    break;
            }
        }
        // Composed again, so a Hangul syllable does not match the start of another one.
        return Normalize(folded.ToString(), NormalizationForm.FormC);
    }

    private static Func<Note, bool> Matcher(string term)
    {
        var isTag = term.Length > 1 && term[0] == '#';
        var text = isTag ? term.TrimStart('#') : term;
        if (text.Length == 0)
        {
            return _ => true;
        }
        var folded = Fold(text);
        if (folded.Length == 0)
        {
            return _ => false; // Only combining marks.
        }
        bool InTags(Note note) => note.Tags.Any(tag => Fold(tag).Contains(folded, StringComparison.Ordinal));
        return isTag
            ? InTags
            : note => note.SearchTitle.Contains(folded, StringComparison.Ordinal)
                || note.SearchBody.Contains(folded, StringComparison.Ordinal)
                || InTags(note);
    }

    private static string Normalize(string text, NormalizationForm form)
    {
        try
        {
            return text.Normalize(form);
        }
        catch (ArgumentException)
        {
            return text; // Unpaired surrogates.
        }
    }
}
