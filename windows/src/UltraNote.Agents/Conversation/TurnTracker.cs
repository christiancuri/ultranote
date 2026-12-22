using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace UltraNote.Agents;

/// <summary>The state of one question's answer stream inside a provider.</summary>
[SuppressMessage("Design", "CA1001", Justification = "Finish, which every turn reaches, disposes the timers.")]
internal sealed class TurnTracker(int id, AnswerStream stream)
{
    private readonly StringBuilder _text = new();
    private readonly CancellationTokenSource _timers = new();
    private long? _sentAt;
    private long? _firstActivityAt;
    private long? _firstTextAt;
    private bool _showingThinking;

    public enum Timeout
    {
        FirstToken,
        Overall,
    }

    public int Id { get; } = id;
    public bool CancelRequested { get; set; }

    /// <summary>Whether the question went out to the CLI.</summary>
    public bool WasSent => _sentAt is not null;

    /// <summary>Any sign of the model working (stops the first-token timeout from firing).</summary>
    public bool SawActivity => _firstActivityAt is not null;

    /// <summary>Streamed answer text.</summary>
    public string Text => _text.ToString();

    /// <summary>
    /// Marks the question as sent and starts the first-token and overall timers; <paramref name="fire"/> runs on expiry
    /// unless the turn ended.
    /// </summary>
    public void Sent(AskProviderOptions options, Action<Timeout> fire)
    {
        _sentAt = Stopwatch.GetTimestamp();
        StartTimer(options.FirstTokenTimeout, Timeout.FirstToken, fire);
        StartTimer(options.OverallTimeout, Timeout.Overall, fire);
    }

    public void Activity()
    {
        _firstActivityAt ??= Stopwatch.GetTimestamp();
        if (!_showingThinking)
        {
            _showingThinking = true;
            stream.Yield(new AskEvent.Thinking());
        }
    }

    public void Append(string delta)
    {
        if (delta.Length == 0)
        {
            return;
        }
        var now = Stopwatch.GetTimestamp();
        _firstActivityAt ??= now;
        _firstTextAt ??= now;
        _showingThinking = false;
        _text.Append(delta);
        stream.Yield(new AskEvent.TextDelta(delta));
    }

    public void Finish(AskEvent outcome)
    {
        _timers.Cancel();
        _timers.Dispose();
        stream.Finish(outcome);
    }

    /// <summary>Timings and size for the log line at the end of a turn (no text).</summary>
    public string Summary(AskEvent outcome) => string.Create(CultureInfo.InvariantCulture,
        $"{outcome.OutcomeLabel}: first activity {Since(_firstActivityAt)} s, first text {Since(_firstTextAt)} s, total {Since(Stopwatch.GetTimestamp())} s, {_text.Length} chars");

    private string Since(long? instant) => _sentAt is { } sent && instant is { } end
        ? Stopwatch.GetElapsedTime(sent, end).TotalSeconds.ToString("F2", CultureInfo.InvariantCulture)
        : "-";

    private void StartTimer(TimeSpan delay, Timeout kind, Action<Timeout> fire)
    {
        var token = _timers.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            fire(kind);
        }, CancellationToken.None);
    }
}
