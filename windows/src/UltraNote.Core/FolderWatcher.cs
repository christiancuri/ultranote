namespace UltraNote.Core;

/// <summary>
/// Watches a folder and everything in it, and raises <see cref="Changed"/> once per batch of changes. It does not say what
/// changed: consumers re-read the folder, so a lost event cannot leave them out of step.
/// <para>It survives the folder being deleted, renamed or not there yet: it looks for it every couple of seconds and starts again
/// when it is back.</para>
/// </summary>
public sealed class FolderWatcher : IDisposable
{
    private readonly Lock _lock = new();
    private readonly TimeSpan _latency;
    private readonly TimeSpan _checkInterval;
    private readonly Timer _batch;
    private readonly Timer _check;
    private FileSystemWatcher? _watcher;
    private bool _isStarted;
    private bool _isDisposed;
    private long _batchStart = -1;

    /// <param name="folder">The full path of the folder. It may not exist yet.</param>
    /// <param name="latency">
    /// How long without a change ends a batch; 150 ms by default. A folder that never rests is reported at least every ten
    /// latencies.
    /// </param>
    public FolderWatcher(string folder, TimeSpan? latency = null)
        : this(folder, latency ?? TimeSpan.FromMilliseconds(150), TimeSpan.FromSeconds(2))
    {
    }

    internal FolderWatcher(string folder, TimeSpan latency, TimeSpan checkInterval)
    {
        Folder = Path.GetFullPath(folder);
        _latency = latency;
        _checkInterval = checkInterval;
        _batch = new Timer(_ => EndBatch());
        _check = new Timer(_ => Check());
    }

    /// <summary>Raised on a thread pool thread. Changes the app makes itself are reported too.</summary>
    public event EventHandler? Changed;

    public string Folder { get; }

    /// <summary>Starts watching. Returns whether the folder is there now; when it is not, the watcher waits for it.</summary>
    public bool Start()
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            if (!_isStarted)
            {
                _isStarted = true;
                Attach();
                _check.Change(_checkInterval, _checkInterval);
            }
            return _watcher is not null;
        }
    }

    /// <summary>Stops watching. An event already being raised may still arrive.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            _isDisposed = true;
            _batch.Dispose();
            _check.Dispose();
            Detach();
        }
    }

    private void Attach()
    {
        if (!Directory.Exists(Folder))
        {
            return;
        }
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(Folder)
            {
                IncludeSubdirectories = true,
                InternalBufferSize = 64 * 1024, // The most a network folder takes, too.
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            watcher.Created += OnChange;
            watcher.Changed += OnChange;
            watcher.Deleted += OnChange;
            watcher.Renamed += OnChange;
            watcher.Error += OnError;
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            watcher?.Dispose(); // Gone in between: the next check tries again.
        }
    }

    private void Detach()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    private void OnChange(object sender, FileSystemEventArgs change) => Report();

    /// <summary>
    /// Either events were lost (a full buffer) or the folder cannot be watched any more (deleted, network gone). Both need a
    /// new look at the folder; the second one, a new watcher, which the next check makes.
    /// </summary>
    private void OnError(object sender, ErrorEventArgs error)
    {
        if (error.GetException() is not InternalBufferOverflowException)
        {
            // Off this callback: a watcher must not be disposed from its own event.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                lock (_lock)
                {
                    if (ReferenceEquals(sender, _watcher))
                    {
                        Detach();
                    }
                }
            });
        }
        Report();
    }

    private void Check()
    {
        lock (_lock)
        {
            if (_isDisposed || Directory.Exists(Folder) == (_watcher is not null))
            {
                return;
            }
            if (_watcher is null)
            {
                Attach();
                if (_watcher is null)
                {
                    return;
                }
            }
            else
            {
                Detach(); // Renamed away: Windows would go on watching it under its new name.
            }
        }
        Report();
    }

    private void Report()
    {
        lock (_lock)
        {
            if (_isDisposed)
            {
                return;
            }
            var now = Environment.TickCount64;
            if (_batchStart < 0)
            {
                _batchStart = now;
            }
            var left = _batchStart + (_latency.TotalMilliseconds * 10) - now;
            _batch.Change(TimeSpan.FromMilliseconds(Math.Clamp(left, 0, _latency.TotalMilliseconds)), Timeout.InfiniteTimeSpan);
        }
    }

    private void EndBatch()
    {
        lock (_lock)
        {
            if (_isDisposed || _batchStart < 0)
            {
                return;
            }
            _batchStart = -1;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
