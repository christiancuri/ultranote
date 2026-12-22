namespace UltraNote.Agents;

/// <summary>Model choice for one request (from the user's settings).</summary>
/// <param name="Model">
/// Claude: an alias (<c>haiku</c>, <c>sonnet</c>, <c>opus</c>, ...) or full id. Codex: a <c>model/list</c> id, or empty for
/// the CLI's default model.
/// </param>
/// <param name="Effort">Null leaves the CLI's default.</param>
/// <param name="Fast">Codex priority tier. Ignored by Claude.</param>
public sealed record AskConfiguration(string Model, AskEffort? Effort = null, bool Fast = false);

/// <summary>One request: the full user turn sent to the model (see <see cref="NotePrompt"/>) and the model choice.</summary>
public sealed record AskRequest(string Prompt, AskConfiguration Configuration);

/// <summary>What the answer stream yields.</summary>
public abstract record AskEvent
{
    private AskEvent()
    {
    }

    public bool IsTerminal => this is Completed or Failed or Cancelled;

    /// <summary>A short label for logs (never text).</summary>
    internal string OutcomeLabel => this switch
    {
        Thinking => "thinking",
        TextDelta => "text",
        Completed => "completed",
        Failed failed => $"failed({failed.Error.Code})",
        _ => "cancelled",
    };

    /// <summary>The model is working before any text. May repeat.</summary>
    public sealed record Thinking : AskEvent;

    /// <summary>More answer text. The concatenation is a preview; replace it with <see cref="Completed"/>'s text.</summary>
    public sealed record TextDelta(string Text) : AskEvent;

    /// <summary>The final answer, cleaned for inserting in the note. Terminal.</summary>
    public sealed record Completed(string Text) : AskEvent;

    /// <summary>Terminal.</summary>
    public sealed record Failed(AskError Error) : AskEvent;

    /// <summary>Ended by a cancel or by the consumer stopping. Carries the text streamed so far. Terminal.</summary>
    public sealed record Cancelled(string PartialText) : AskEvent;
}
