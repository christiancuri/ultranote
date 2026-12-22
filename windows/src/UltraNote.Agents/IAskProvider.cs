namespace UltraNote.Agents;

/// <summary>
/// An Ask AI answering backend: the user's own installed agent CLI (Claude Code or Codex) running as a long-lived child
/// process on their subscription.
/// <para>
/// <see cref="WarmUpAsync"/> spawns (or keeps) the process. <see cref="Ask"/> returns the answer as a stream that ends with
/// exactly one terminal event (completed, failed or cancelled) and never throws. <see cref="CancelAsync"/> interrupts the
/// answer in-process; the conversation stays usable.
/// </para>
/// <para>
/// Follow-ups within the conversation window of the last answer continue the same conversation; after that, or after
/// <see cref="ResetConversationAsync"/>, the next request starts a fresh one. Providers never log request or answer text,
/// nor account fields. Every member may be called from any thread.
/// </para>
/// </summary>
public interface IAskProvider
{
    AskProviderId Id { get; }

    /// <summary>
    /// Spawns the process (if needed) and prepares the conversation, without any model call. Cheap when everything is
    /// already warm. Errors surface on the next <see cref="Ask"/>.
    /// </summary>
    Task WarmUpAsync(AskConfiguration configuration);

    /// <summary>
    /// Sends one question, at once (not when the stream is first read). Only one question runs at a time: asking while
    /// another answer is streaming yields a busy failure. Cancelling <paramref name="cancellationToken"/> or leaving the
    /// <c>await foreach</c> early cancels the answer. The stream can be read once.
    /// </summary>
    IAsyncEnumerable<AskEvent> Ask(AskRequest request, CancellationToken cancellationToken = default);

    /// <summary>Interrupts the running answer, if any (its stream ends with <see cref="AskEvent.Cancelled"/>).</summary>
    Task CancelAsync();

    /// <summary>Forgets the conversation: the next question starts fresh.</summary>
    Task ResetConversationAsync();

    /// <summary>Stops the child process and everything it started. The provider respawns on next use.</summary>
    Task ShutdownAsync();

    /// <summary>When the current conversation stops accepting follow-ups (null when there is none).</summary>
    Task<DateTimeOffset?> GetConversationExpiresAtAsync();

    /// <summary>Changes the conversation window. Zero makes every question start fresh.</summary>
    Task SetConversationWindowAsync(TimeSpan window);

    /// <summary>Installation and login preflight. Never runs a model call and never reads account fields.</summary>
    Task<AskProviderStatus> GetStatusAsync();

    /// <summary>The models the installed CLI offers (no model call).</summary>
    /// <exception cref="AskException">The CLI is missing or did not answer.</exception>
    Task<IReadOnlyList<AskModel>> GetModelsAsync();
}
