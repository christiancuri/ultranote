using System.Text;
using UltraNote.Bridge;

namespace UltraNote.Desktop.AI;

/// <summary>
/// Sends one answer's events to the page: in order, one at a time, and with text that arrives faster than
/// <see cref="Interval"/>, or than the page takes it, joined into one event. The first text and the end never wait. Nothing
/// follows the terminal event. UI thread only.
/// </summary>
internal sealed class AnswerDelivery(string requestId, Func<AIEvent, Task> send, TimeProvider time)
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(50);

    private readonly Queue<AIEvent> _pending = new();
    private readonly StringBuilder _text = new();
    private readonly TaskCompletionSource _closing = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _isPumping;
    private bool _isTerminalSent;

    /// <summary>The page is busy with an event, or some wait.</summary>
    public Task Finished { get; private set; } = Task.CompletedTask;

    private bool IsClosed => _closing.Task.IsCompleted;

    public void Thinking()
    {
        if (IsClosed)
        {
            return;
        }
        FlushText();
        if (_pending.LastOrDefault()?.Type != AIEventType.Thinking)
        {
            _pending.Enqueue(new AIEvent(requestId, AIEventType.Thinking));
        }
        Start();
    }

    public void Text(string delta)
    {
        if (!IsClosed && delta.Length > 0)
        {
            _text.Append(delta);
            Start();
        }
    }

    /// <summary>The terminal event.</summary>
    public void Finish(AIEventType type, string? text = null, AIEventError? error = null)
    {
        if (IsClosed)
        {
            return;
        }
        FlushText();
        _pending.Enqueue(new AIEvent(requestId, type, text, error));
        _closing.SetResult();
        Start();
    }

    /// <summary>Drops whatever was not sent yet; with <paramref name="partial"/>, the page is told the answer was cancelled.</summary>
    public void Stop(string? partial)
    {
        _pending.Clear();
        _text.Clear();
        _closing.TrySetResult();
        if (partial is not null && !_isTerminalSent)
        {
            _pending.Enqueue(new AIEvent(requestId, AIEventType.Cancelled, partial));
            Start();
        }
    }

    private void FlushText()
    {
        if (_text.Length > 0)
        {
            _pending.Enqueue(new AIEvent(requestId, AIEventType.Delta, _text.ToString()));
            _text.Clear();
        }
    }

    private void Start()
    {
        if (!_isPumping)
        {
            _isPumping = true;
            Finished = PumpAsync();
        }
    }

    private async Task PumpAsync()
    {
        while (Next() is { } item)
        {
            _isTerminalSent = item.Type is not (AIEventType.Thinking or AIEventType.Delta);
            try
            {
                await send(item);
            }
#pragma warning disable CA1031 // A page that is gone or stuck says so itself; the next event may work.
            catch (Exception error)
#pragma warning restore CA1031
            {
                AILog.Error("aiEvent", error);
            }
            if (item.Type == AIEventType.Delta && !IsClosed)
            {
                await Task.WhenAny(Task.Delay(Interval, time), _closing.Task);
            }
        }
        _isPumping = false;
    }

    private AIEvent? Next()
    {
        if (_pending.Count == 0)
        {
            FlushText();
        }
        return _pending.TryDequeue(out var item) ? item : null;
    }
}
