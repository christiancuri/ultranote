namespace UltraNote.Agents;

/// <summary>
/// Decides whether a question continues the current conversation: follow-ups within <see cref="Duration"/> of the last
/// answer do; after that (or after <see cref="Reset"/>) the next question starts fresh.
/// </summary>
internal sealed class ConversationWindow(TimeSpan duration)
{
    private TimeSpan _duration = Clamp(duration);

    /// <summary>Zero disables follow-ups.</summary>
    public TimeSpan Duration
    {
        get => _duration;
        set => _duration = Clamp(value);
    }

    /// <summary>When the last answer completed in the current conversation.</summary>
    public DateTimeOffset? LastAnswerAt { get; private set; }

    /// <summary>When the last question was sent (the reference while nothing was answered yet).</summary>
    public DateTimeOffset? LastQuestionAt { get; private set; }

    /// <summary>Questions sent in the current conversation (answered or not).</summary>
    public int Turns { get; private set; }

    /// <summary>When follow-ups stop being accepted; null without an answer in this conversation.</summary>
    public DateTimeOffset? ExpiresAt => Duration > TimeSpan.Zero ? LastAnswerAt + Duration : null;

    /// <summary>
    /// Whether the conversation holds anything a new question must not see: a question was sent and the window has passed
    /// since the last answer (or, with no answer yet, since the last question, so a quick retry after a cancel continues).
    /// </summary>
    public bool NeedsFreshConversation(DateTimeOffset now)
    {
        if (Turns == 0)
        {
            return false;
        }
        return Duration == TimeSpan.Zero || (LastAnswerAt ?? LastQuestionAt) is not { } reference || now >= reference + Duration;
    }

    public void RecordQuestion(DateTimeOffset at)
    {
        Turns++;
        LastQuestionAt = at;
    }

    public void RecordAnswer(DateTimeOffset at) => LastAnswerAt = at;

    /// <summary>Starts a fresh conversation.</summary>
    public void Reset()
    {
        LastAnswerAt = null;
        LastQuestionAt = null;
        Turns = 0;
    }

    private static TimeSpan Clamp(TimeSpan value) => value > TimeSpan.Zero ? value : TimeSpan.Zero;
}
