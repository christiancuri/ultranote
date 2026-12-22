using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace UltraNote.Agents;

/// <summary>One answer's events, from the provider to whoever reads it. Read once.</summary>
internal sealed class AnswerStream : IAsyncEnumerable<AskEvent>
{
    private readonly Channel<AskEvent> _events = Channel.CreateUnbounded<AskEvent>();
    private readonly Lock _lock = new();
    private Action? _onAbandoned;
    private bool _abandoned;
    private bool _finished;
    private CancellationTokenRegistration _registration;

    /// <summary>
    /// Calls <paramref name="onAbandoned"/> once if the reader leaves early or <paramref name="cancellationToken"/> is
    /// cancelled before the end.
    /// </summary>
    public void Start(Action onAbandoned, CancellationToken cancellationToken)
    {
        bool already;
        lock (_lock)
        {
            already = _abandoned;
            _onAbandoned = onAbandoned;
        }
        if (already)
        {
            onAbandoned();
            return;
        }
        _registration = cancellationToken.Register(Abandon);
    }

    public void Yield(AskEvent item) => _events.Writer.TryWrite(item);

    /// <summary>Yields the terminal event and closes the stream.</summary>
    public void Finish(AskEvent item)
    {
        lock (_lock)
        {
            _finished = true;
        }
        // Not Dispose: it waits for a running callback.
        _registration.Unregister();
        _events.Writer.TryWrite(item);
        _events.Writer.TryComplete();
    }

    public IAsyncEnumerator<AskEvent> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        ReadAsync(cancellationToken).GetAsyncEnumerator(CancellationToken.None);

    private async IAsyncEnumerable<AskEvent> ReadAsync(CancellationToken cancellationToken, [EnumeratorCancellation] CancellationToken _ = default)
    {
        using var registration = cancellationToken.Register(Abandon);
        try
        {
            // Never cancelled here: the provider answers a cancellation with the terminal event.
            while (await _events.Reader.WaitToReadAsync(CancellationToken.None))
            {
                while (_events.Reader.TryRead(out var item))
                {
                    yield return item;
                }
            }
        }
        finally
        {
            Abandon();
        }
    }

    private void Abandon()
    {
        Action? notify;
        lock (_lock)
        {
            if (_finished || _abandoned)
            {
                return;
            }
            _abandoned = true;
            notify = _onAbandoned;
        }
        notify?.Invoke();
    }
}
