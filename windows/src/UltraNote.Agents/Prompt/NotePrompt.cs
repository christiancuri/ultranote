namespace UltraNote.Agents;

/// <summary>A preset the editor offers for an Ask AI request.</summary>
public enum NoteAction
{
    Improve,
    Grammar,
    Shorter,
    Longer,
    Summarize,
    Translate,
    Explain,
    Continue,
    Brainstorm,
    Outline,
}

public static class NoteActions
{
    /// <summary>The preset for the id the editor sends (<c>improve</c>, <c>grammar</c>, ...); null when unknown.</summary>
    public static NoteAction? FromId(string? id)
    {
        foreach (var action in Enum.GetValues<NoteAction>())
        {
            if (action.ToId() == id)
            {
                return action;
            }
        }
        return null;
    }

    public static string ToId(this NoteAction action) => char.ToLowerInvariant(action.ToString()[0]) + action.ToString()[1..];
}

/// <summary>Builds the user turn of an Ask AI request from what the editor sends.</summary>
/// <param name="Instruction">What the user typed (may be empty with an action).</param>
public sealed record NotePrompt(string Instruction)
{
    public NoteAction? Action { get; init; }

    /// <summary>The target language name for <see cref="NoteAction.Translate"/> (e.g. "Portuguese").</summary>
    public string? Language { get; init; }

    /// <summary>The selected text as Markdown, if any.</summary>
    public string? Selection { get; init; }

    /// <summary>The whole note as Markdown, when the user includes it as context.</summary>
    public string? Note { get; init; }

    /// <summary>A follow-up in the same conversation: the note was already sent and is not repeated.</summary>
    public bool FollowUp { get; init; }

    /// <summary>The text sent to the model.</summary>
    public string Text
    {
        get
        {
            var selection = NonBlank(Selection);
            var note = FollowUp ? null : NonBlank(Note);
            var instruction = TextRules.Trim(Instruction);
            var parts = new List<string>();
            if (note is not null)
            {
                parts.Add($"<note>\n{note}\n</note>");
            }
            if (selection is not null)
            {
                parts.Add($"<selection>\n{selection}\n</selection>");
            }
            var task = Action is { } action ? ActionText(action, selection is not null) : "";
            if (instruction.Length > 0)
            {
                task = task.Length == 0 ? instruction : $"{task}\nAdditional instructions from the user: {instruction}";
            }
            if (task.Length == 0 && selection is not null)
            {
                task = "Work on the selected text.";
            }
            parts.Add($"<request>\n{task}\n</request>");
            return string.Join("\n\n", parts);
        }
    }

    private string ActionText(NoteAction action, bool hasSelection)
    {
        var target = hasSelection ? "the selected text" : "the note";
        return action switch
        {
            NoteAction.Improve => $"Improve the writing of {target}: clearer, more fluent and better structured, same meaning and tone. Reply with the rewritten text only.",
            NoteAction.Grammar => $"Fix the spelling, grammar and punctuation of {target}. Change nothing else. Reply with the corrected text only.",
            NoteAction.Shorter => $"Make {target} shorter and more concise, keeping the key points. Reply with the rewritten text only.",
            NoteAction.Longer => $"Make {target} longer, expanding it with relevant detail in the same style. Reply with the rewritten text only.",
            NoteAction.Summarize => $"Summarize {target} concisely, as Markdown.",
            NoteAction.Translate => $"Translate {target} into {NonBlank(Language) ?? "English"}, keeping its Markdown formatting. Reply with the translation only.",
            NoteAction.Explain => $"Explain {target} clearly and simply, as Markdown.",
            NoteAction.Continue => "Continue writing from where the note ends, in the same language, style and format. "
                + "Reply only with the new text that follows, without repeating what is already there.",
            NoteAction.Brainstorm => $"Brainstorm ideas related to {target} as a Markdown bullet list.",
            NoteAction.Outline => $"Write a structured outline for {target} as Markdown headings and nested lists.",
            _ => "",
        };
    }

    private static string? NonBlank(string? text) => text is not null && TextRules.Trim(text).Length > 0 ? text : null;
}
