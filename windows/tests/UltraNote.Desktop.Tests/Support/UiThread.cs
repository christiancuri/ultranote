using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace UltraNote.Desktop.Tests.Support;

/// <summary>
/// Runs a test on one thread that has a synchronization context, like the UI thread: what follows an <c>await</c> comes back to
/// it. A test that hangs fails after 30 seconds.
/// </summary>
internal static class UiThread
{
    public static void Run(Func<Task> test)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            using var context = new Context();
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                context.RunUntil(test());
            }
            catch (Exception error)
            {
                failure = ExceptionDispatchInfo.Capture(error);
            }
        });
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    /// <summary>Lets everything else on the thread go on until a condition holds.</summary>
    public static async Task Until(Func<bool> condition)
    {
        for (var attempt = 0; !condition(); attempt++)
        {
            Assert.True(attempt < 2000, "The condition never held.");
            await Task.Delay(5);
        }
    }

    private sealed class Context : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _work = [];

        public override void Post(SendOrPostCallback d, object? state)
        {
            try
            {
                _work.Add((d, state));
            }
            catch (ObjectDisposedException)
            {
                // After the test.
            }
        }

        public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException("Sync over async.");

        public void RunUntil(Task task)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (!task.IsCompleted)
            {
                if (_work.TryTake(out var item, TimeSpan.FromMilliseconds(100)))
                {
                    item.Callback(item.State);
                }
                Assert.True(DateTime.UtcNow < deadline, "The test hangs.");
            }
            task.GetAwaiter().GetResult();
        }

        public void Dispose() => _work.Dispose();
    }
}
