using System.Globalization;

namespace UltraNote.Agents;

/// <summary>
/// Last-resort clean-up of a final answer before it goes into the note. The system prompt already asks for bare Markdown;
/// this only removes the wrappers models still add now and then, and never touches formatting inside the answer.
/// </summary>
public static class AnswerCleanup
{
    private const string Fence = "```";

    /// <summary>The info strings of a fence that wraps the whole answer as a document (not code).</summary>
    private static readonly string[] DocumentFenceInfos = ["", "markdown", "md", "gfm"];

    private static readonly string[] Openers =
        ["here is", "here's", "here are", "sure", "certainly", "aqui está", "aqui estão", "segue"];

    public static string Clean(string text) => TextRules.Trim(StripWrappingFence(StripPreamble(TextRules.Trim(text))));

    /// <summary>
    /// "```markdown\n...\n```" (the whole answer, a single block) becomes its body. Code fences in other languages (```swift,
    /// ```mermaid) are content and stay.
    /// </summary>
    internal static string StripWrappingFence(string text)
    {
        if (text.Length < 6 || !text.StartsWith(Fence, StringComparison.Ordinal) || !text.EndsWith(Fence, StringComparison.Ordinal))
        {
            return text;
        }
        var body = text[3..^3];
        var newline = TextRules.IndexOfNewline(body);
        if (newline < 0 || !DocumentFenceInfos.Contains(TextRules.TrimSpaces(body[..newline]).ToLowerInvariant()))
        {
            return text;
        }
        body = body[(newline + 1)..];
        // A fence inside means several blocks: leave the text alone.
        return body.Contains(Fence, StringComparison.Ordinal) ? text : TextRules.TrimNewlines(body);
    }

    /// <summary>A one-line "Here is the improved text:" before the answer is dropped.</summary>
    internal static string StripPreamble(string text)
    {
        var newline = TextRules.IndexOfNewline(text);
        if (newline < 0)
        {
            return text;
        }
        var first = TextRules.TrimSpaces(text[..newline]);
        if (!first.EndsWith(':') || new StringInfo(first).LengthInTextElements > 80)
        {
            return text;
        }
        var lowered = first.ToLowerInvariant();
        var isOpener = Openers.Any(opener => lowered.StartsWith(opener, StringComparison.Ordinal)
            || lowered.StartsWith(opener.Normalize(System.Text.NormalizationForm.FormD), StringComparison.Ordinal));
        return isOpener ? TextRules.Trim(text[(newline + 1)..]) : text;
    }
}
