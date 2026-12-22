namespace UltraNote.Agents;

/// <summary>
/// The Swift actors' execution model: code runs one piece at a time, in the order it was posted, and other pieces may run
/// at each <c>await</c>. State touched only inside <see cref="RunAsync{T}"/> and <see cref="Post"/> needs no lock.
/// Awaits inside must keep the scheduler (no <c>ConfigureAwait(false)</c>).
/// </summary>
internal sealed class SerialActor
{
    private readonly TaskScheduler _scheduler = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;

    public Task<T> RunAsync<T>(Func<Task<T>> body) =>
        Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.DenyChildAttach, _scheduler).Unwrap();

    public Task RunAsync(Func<Task> body) =>
        Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.DenyChildAttach, _scheduler).Unwrap();

    /// <summary>Runs <paramref name="body"/> without anyone waiting for it.</summary>
    public void Post(Func<Task> body) => Forget(RunAsync(body));

    /// <summary>Observes a task nobody awaits, so a failure is logged instead of lost.</summary>
    public static void Forget(Task task) => task.ContinueWith(
        failed => AgentLog.Error($"background work failed: {AgentLog.Label(failed.Exception!.GetBaseException())}"),
        CancellationToken.None,
        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);

    /// <summary>Waits for someone else's task, whatever its outcome.</summary>
    public static Task SettledAsync(Task task) =>
        task.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
}
