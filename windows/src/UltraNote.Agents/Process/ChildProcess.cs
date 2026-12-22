using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Threading.Channels;

namespace UltraNote.Agents;

/// <summary>How to start a child process. The environment is always explicit (see <see cref="ChildEnvironment"/>).</summary>
internal sealed record ChildLaunch(
    string Executable,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string> Environment,
    string? CurrentDirectory = null);

/// <summary>What a running child reports, in order: stdout lines, then exactly one <see cref="Exited"/>.</summary>
internal abstract record ChildEvent
{
    public sealed record Line(byte[] Utf8) : ChildEvent;

    public sealed record Exited(int Status) : ChildEvent;
}

/// <summary>The child could not start, or is gone.</summary>
internal sealed class ChildProcessException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// A long-lived child process with an open stdin pipe and line-buffered stdout.
/// <list type="bullet">
/// <item>stdout is delivered line by line through <see cref="Events"/> as soon as each line is complete.</item>
/// <item>stderr is always drained and only its tail kept, for diagnostics (callers never log it verbatim).</item>
/// <item>Writes are serialized; a write to a child that has exited throws <see cref="ChildProcessException"/>.</item>
/// <item><see cref="TerminateAsync"/> closes stdin, waits, then kills.</item>
/// </list>
/// Its handles are released once it has exited.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "The gate never makes a wait handle, and everything else is released at the child's exit.")]
internal abstract class ChildProcess
{
    private readonly Channel<ChildEvent> _events = Channel.CreateUnbounded<ChildEvent>();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly TaskCompletionSource _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _tailLock = new();
    private readonly TailBuffer _stderrTail = new(16 * 1024);
    private long _stderrBytes;
    private Stream _stdin = Stream.Null;

    public abstract int Pid { get; }

    public ChannelReader<ChildEvent> Events => _events.Reader;

    public bool IsRunning => !_exit.Task.IsCompleted;

    /// <summary>How much the child wrote to stderr.</summary>
    public long StderrBytes => Interlocked.Read(ref _stderrBytes);

    /// <summary>The last bytes the child wrote to stderr, for diagnostics.</summary>
    public string StderrText
    {
        get
        {
            lock (_tailLock)
            {
                return _stderrTail.Text;
            }
        }
    }

    /// <exception cref="ChildProcessException">The executable can't run.</exception>
    public static ChildProcess Start(ChildLaunch launch) =>
        OperatingSystem.IsWindows() ? new WindowsChildProcess(launch) : new PortableChildProcess(launch);

    /// <summary>
    /// Runs a short command to completion (stdin closed) and collects its output. Stops it after <paramref name="timeout"/>.
    /// </summary>
    public static async Task<CommandOutput> RunAsync(ChildLaunch launch, TimeSpan timeout)
    {
        ChildProcess child;
        try
        {
            child = Start(launch);
        }
        catch (ChildProcessException)
        {
            return new CommandOutput(-1, "", "", false);
        }
        child.CloseStdin();
        using var finished = new CancellationTokenSource();
        var timer = StopAfterAsync(child, timeout, finished.Token);
        var lines = new List<string>();
        var status = -1;
        await foreach (var item in child.Events.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
            if (item is ChildEvent.Line line)
            {
                lines.Add(Encoding.UTF8.GetString(line.Utf8));
            }
            else if (item is ChildEvent.Exited exited)
            {
                status = exited.Status;
            }
        }
        await finished.CancelAsync().ConfigureAwait(false);
        var timedOut = await timer.ConfigureAwait(false);
        return new CommandOutput(timedOut ? -1 : status, string.Join('\n', lines), child.StderrText, timedOut);
    }

    /// <summary>Writes <paramref name="line"/> plus a newline to stdin.</summary>
    /// <exception cref="ChildProcessException">The child is gone.</exception>
    public async Task SendAsync(byte[] line)
    {
        byte[] payload = [.. line, (byte)'\n'];
        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsRunning)
            {
                throw new ChildProcessException("not running");
            }
            // On the pool: a pipe write blocks while the child is not reading.
            await Task.Run(() =>
            {
                _stdin.Write(payload);
                _stdin.Flush();
            }).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or NotSupportedException)
        {
            throw new ChildProcessException("not running", error);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>Closes stdin after the writes already queued (both CLIs exit on EOF).</summary>
    public void CloseStdin() => _ = Task.Run(async () =>
    {
        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await _stdin.DisposeAsync().ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The child is already gone.
        }
        finally
        {
            _writeGate.Release();
        }
    });

    /// <summary>
    /// Closes stdin and, if the child is still running after <paramref name="grace"/>, kills it with everything it started.
    /// Returns true when the child left by itself.
    /// </summary>
    public async Task<bool> TerminateAsync(TimeSpan grace)
    {
        CloseStdin();
        if (!IsRunning)
        {
            return true;
        }
        AskToStop();
        if (await WaitForExitAsync(grace).ConfigureAwait(false))
        {
            return true;
        }
        Kill();
        await WaitForExitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        return false;
    }

    public Task<bool> TerminateAsync() => TerminateAsync(TimeSpan.FromSeconds(2));

    /// <summary>True when the child exited within <paramref name="timeout"/>.</summary>
    public async Task<bool> WaitForExitAsync(TimeSpan timeout)
    {
        try
        {
            await _exit.Task.WaitAsync(timeout).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    /// <summary>Kills the child and its descendants now.</summary>
    public abstract void Kill();

    /// <summary>A polite stop signal besides stdin's end, where the system has one.</summary>
    protected virtual void AskToStop()
    {
    }

    /// <summary>Blocks until the child ends; returns its exit status.</summary>
    protected abstract int WaitForExit();

    /// <summary>Releases process handles. Called once, after the exit was reported.</summary>
    protected abstract void Release();

    /// <summary>Starts reading. The subclass calls it once, at the end of its constructor.</summary>
    protected void Attach(Stream stdin, Stream stdout, Stream stderr)
    {
        _stdin = stdin;
        Task[] readers = [OnThread(() => ReadStdout(stdout)), OnThread(() => ReadStderr(stderr))];
        _ = OnThread(() =>
        {
            var status = WaitForExit();
            _exit.TrySetResult();
            // A grandchild may keep a pipe open; don't wait on it for long.
            Task.WaitAll(readers, TimeSpan.FromSeconds(1));
            _events.Writer.TryWrite(new ChildEvent.Exited(status));
            _events.Writer.TryComplete();
            CloseStdin();
            Release();
        });
    }

    private static async Task<bool> StopAfterAsync(ChildProcess child, TimeSpan timeout, CancellationToken finished)
    {
        try
        {
            await Task.Delay(timeout, finished).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        await child.TerminateAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
        return true;
    }

    private static Task OnThread(Action body) =>
        Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static void Drain(Stream stream, Action<ReadOnlySpan<byte>> consume)
    {
        var buffer = new byte[64 * 1024];
        using (stream)
        {
            try
            {
                for (int count; (count = stream.Read(buffer)) > 0;)
                {
                    consume(buffer.AsSpan(0, count));
                }
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException)
            {
                Debug.WriteLine(error.GetType().Name); // The pipe broke: same as its end.
            }
        }
    }

    private void ReadStdout(Stream stream)
    {
        var splitter = new LineSplitter();
        Drain(stream, chunk =>
        {
            foreach (var line in splitter.Append(chunk))
            {
                _events.Writer.TryWrite(new ChildEvent.Line(line));
            }
        });
        if (splitter.Finish() is { } tail)
        {
            _events.Writer.TryWrite(new ChildEvent.Line(tail));
        }
    }

    private void ReadStderr(Stream stream) => Drain(stream, chunk =>
    {
        Interlocked.Add(ref _stderrBytes, chunk.Length);
        lock (_tailLock)
        {
            _stderrTail.Append(chunk);
        }
    });
}

/// <summary>Output of a short-lived command.</summary>
/// <param name="Status">Exit status; -1 when the command could not start or was killed by the timeout.</param>
/// <param name="Stderr">The tail of stderr (some CLIs print their status there).</param>
internal sealed record CommandOutput(int Status, string Stdout, string Stderr, bool TimedOut)
{
    public bool Succeeded => Status == 0 && !TimedOut;
}
