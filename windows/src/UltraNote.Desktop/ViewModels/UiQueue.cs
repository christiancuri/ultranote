namespace UltraNote.Desktop.ViewModels;

/// <summary>
/// Runs operations one at a time, in the order they were asked for, on the UI thread. An operation waits for disk and editor
/// work without blocking the thread; the next one starts only when it has finished, so a save, a switch and an external reload
/// never interleave.
/// <para>An operation must not wait for another one of the same queue: it would wait for itself.</para>
/// </summary>
internal sealed class UiQueue(Action<Exception> onError)
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private Task _last = Task.CompletedTask;

    /// <summary>Nothing is running or waiting.</summary>
    public bool IsIdle => _last.IsCompleted;

    /// <summary>The returned task ends with the operation and never fails: errors go to the handler.</summary>
    public Task Run(Func<Task> operation)
    {
        VerifyThread();
        return _last = RunAfter(_last, operation);
    }

    public void VerifyThread()
    {
        if (Environment.CurrentManagedThreadId != _thread)
        {
            throw new InvalidOperationException("The models are used from the UI thread only.");
        }
    }

    private async Task RunAfter(Task previous, Func<Task> operation)
    {
        await previous;
        await Task.Yield(); // Never inside the caller, which may be in the middle of a change.
        try
        {
            await operation();
        }
        catch (OperationCanceledException)
        {
            // Nothing to say.
        }
#pragma warning disable CA1031 // Every failure has to reach the user, and the queue has to go on.
        catch (Exception error)
#pragma warning restore CA1031
        {
            onError(error);
        }
    }
}
