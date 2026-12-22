using System.Threading.Channels;

namespace UltraNote.Core.Tests;

public class FolderWatcherTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    /// <summary>Counts the batches of a watcher with short intervals and waits for them.</summary>
    private sealed class Probe : IDisposable
    {
        private readonly Channel<bool> _batches = Channel.CreateUnbounded<bool>();
        private int _count;

        public Probe(string folder, int latency = 50)
        {
            Watcher = new FolderWatcher(folder, TimeSpan.FromMilliseconds(latency), TimeSpan.FromMilliseconds(100));
            Watcher.Changed += (_, _) =>
            {
                Interlocked.Increment(ref _count);
                _batches.Writer.TryWrite(true);
            };
        }

        public FolderWatcher Watcher { get; }

        public int Count => Volatile.Read(ref _count);

        public async Task Until(Func<Task<bool>> condition)
        {
            using var limit = new CancellationTokenSource(Limit);
            do
            {
                await _batches.Reader.ReadAsync(limit.Token);
            }
            while (!await condition());
        }

        /// <summary>Late events of the setup (FSEvents reports them) are over, and forgotten.</summary>
        public async Task Settle()
        {
            await Task.Delay(500);
            while (_batches.Reader.TryRead(out _))
            {
            }
        }

        public void Dispose() => Watcher.Dispose();
    }

    [Fact]
    public async Task Picks_up_an_external_edit()
    {
        using var folder = new TemporaryFolder();
        folder.MakeDirectory("Work");
        folder.Write("Work/A.md", "# A\nv1");
        using var probe = new Probe(folder.Root);
        Assert.True(probe.Watcher.Start());
        await probe.Settle();
        var store = new NoteStore(folder.Root);
        await store.OpenAsync("Work/A.md");
        folder.Write("Work/A.md", "# A\nv2 from another editor");
        await probe.Until(async () =>
            await store.GetDiskStateAsync("Work/A.md") is DiskChanged change && change.Note.Markdown.Contains("another editor", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Many_changes_make_few_batches()
    {
        using var folder = new TemporaryFolder();
        using var probe = new Probe(folder.Root, latency: 200);
        probe.Watcher.Start();
        await probe.Settle();
        var before = probe.Count;
        for (var number = 0; number < 300; number++)
        {
            folder.Write($"{number}.md", "x");
        }
        await probe.Until(() => Task.FromResult(true));
        await Task.Delay(1_000);
        Assert.InRange(probe.Count - before, 1, 10);
    }

    [Fact]
    public async Task Survives_the_folder_being_deleted_and_created_again()
    {
        using var parent = new TemporaryFolder();
        parent.MakeDirectory("Notes");
        parent.Write("Notes/A.md", "x");
        using var probe = new Probe(parent.Path("Notes"));
        probe.Watcher.Start();
        await probe.Settle();
        Directory.Delete(parent.Path("Notes"), recursive: true);
        await probe.Until(() => Task.FromResult(!parent.Exists("Notes")));
        await probe.Settle();
        parent.MakeDirectory("Notes");
        await probe.Until(() => Task.FromResult(true));
        await probe.Settle();
        parent.Write("Notes/B.md", "back");
        await probe.Until(() => Task.FromResult(true));
    }

    [Fact]
    public async Task Waits_for_a_folder_that_is_not_there_yet()
    {
        using var parent = new TemporaryFolder();
        using var probe = new Probe(parent.Path("Later"));
        Assert.False(probe.Watcher.Start());
        parent.MakeDirectory("Later");
        await probe.Until(() => Task.FromResult(true));
    }

    [Fact]
    public async Task Is_silent_after_dispose()
    {
        using var folder = new TemporaryFolder();
        using var probe = new Probe(folder.Root);
        probe.Watcher.Start();
        await probe.Settle();
        probe.Watcher.Dispose();
        var before = probe.Count;
        folder.Write("A.md", "x");
        await Task.Delay(500);
        Assert.Equal(before, probe.Count);
        Assert.Throws<ObjectDisposedException>(() => probe.Watcher.Start());
    }
}
