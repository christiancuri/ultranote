using System.Net;
using Velopack.Exceptions;

namespace UltraNote.Updates;

/// <summary>
/// Checks the feed 30 seconds after <see cref="Start"/> and then hourly, downloads in the background, and installs only when
/// the user asks or the app exits. The updater starts only when the app is past its last save and really going away.
/// </summary>
public sealed class UpdateService : IUpdateService
{
    public static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);

    private readonly IUpdateEngine _engine;
    private readonly Func<Task<bool>> _saveNotes;
    private readonly Action _requestExit;
    private readonly Action<string>? _log;
    private readonly TimeProvider _time;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private readonly CancellationTokenSource _stopped = new();
    private readonly Lock _gate = new();
    private UpdateStatus _status;
    private IUpdatePackage? _ready;
    private Task? _check;
    private bool _isHandedOver;
    private bool _started;

    /// <param name="saveNotes">Writes every open note to disk; false or an exception means "not saved", and nothing is installed.</param>
    /// <param name="requestExit">Closes the app the normal way. It must be gone within a minute.</param>
    /// <param name="feedUrl">The folder that holds <c>releases.win-x64.json</c>; tests point it at a local server.</param>
    /// <param name="log">Diagnostic lines, without personal data.</param>
    public UpdateService(
        Func<Task<bool>> saveNotes,
        Action requestExit,
        string feedUrl = UpdateFeed.DefaultUrl,
        Action<string>? log = null)
        : this(new VelopackEngine(feedUrl, log), saveNotes, requestExit, log, TimeProvider.System)
    {
    }

    internal UpdateService(
        IUpdateEngine engine,
        Func<Task<bool>> saveNotes,
        Action requestExit,
        Action<string>? log,
        TimeProvider time)
    {
        _engine = engine;
        _saveNotes = saveNotes;
        _requestExit = requestExit;
        _log = log;
        _time = time;
        _ready = engine.IsInstalled ? engine.Pending : null;
        _status = new UpdateStatus
        {
            Phase = !engine.IsInstalled ? UpdatePhase.Unavailable
                : _ready is null ? UpdatePhase.Idle
                : UpdatePhase.ReadyToRestart,
            Version = _ready?.Version,
        };
    }

    public event EventHandler? StatusChanged;

    public string? CurrentVersion => _engine.CurrentVersion;

    public UpdateStatus Status
    {
        get
        {
            lock (_gate)
            {
                return _status;
            }
        }
    }

    public bool AutomaticChecks { get; set; } = true;

    public void Start()
    {
        lock (_gate)
        {
            if (_started || !_engine.IsInstalled || _stopped.IsCancellationRequested)
            {
                return;
            }

            _started = true;
        }

        _ = RunScheduleAsync(_stopped.Token);
    }

    public Task CheckAsync()
    {
        lock (_gate)
        {
            // A ready update stays the one to install; anything newer is found after the restart.
            if (_status.Phase is UpdatePhase.Unavailable or UpdatePhase.ReadyToRestart)
            {
                return Task.CompletedTask;
            }

            if (_check is not { IsCompleted: false })
            {
                // Off the caller's thread: Velopack reads and patches files.
                _check = Task.Run(CheckAndDownloadAsync);
            }

            return _check;
        }
    }

    public bool IsRestarting { get; private set; }

    public async Task<bool> RestartToUpdateAsync()
    {
        IUpdatePackage? package;
        lock (_gate)
        {
            package = _ready;
        }

        if (package is null)
        {
            return false;
        }

        // The exit saves again. This first save keeps a window that cannot save from closing at all.
        if (!await SaveAsync(package))
        {
            Set(s => s with { Failure = UpdateFailure.NotesNotSaved });
            return false;
        }

        Set(s => s with { Failure = UpdateFailure.None });
        IsRestarting = true;
        _requestExit();
        return true;
    }

    public void CancelRestart() => IsRestarting = false;

    public bool ApplyOnExit()
    {
        IUpdatePackage? package;
        lock (_gate)
        {
            if (_ready is null || _isHandedOver)
            {
                return _isHandedOver;
            }

            package = _ready;
        }

        try
        {
            _engine.InstallAfterExit(package, IsRestarting);
        }
        catch (Exception error)
        {
            _log?.Invoke($"update {package.Version}: the updater did not start: {Describe(error)}");
            Set(s => s with { Failure = UpdateFailure.InstallFailed });
            return false;
        }

        lock (_gate)
        {
            _isHandedOver = true;
        }

        _log?.Invoke($"update {package.Version}: installing after exit (restart: {IsRestarting})");
        return true;
    }

    /// <summary>Stops the schedule. A download in progress just ends with the process.</summary>
    public void Dispose()
    {
        // Not disposed: the schedule may still be reading the token.
        _stopped.Cancel();
        GC.SuppressFinalize(this);
    }

    private async Task RunScheduleAsync(CancellationToken stopped)
    {
        try
        {
            await Task.Delay(FirstCheckDelay, _time, stopped).ConfigureAwait(false);
            while (true)
            {
                if (AutomaticChecks)
                {
                    await CheckAsync().ConfigureAwait(false);
                }

                await Task.Delay(CheckInterval, _time, stopped).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The app is closing.
        }
    }

    private async Task CheckAndDownloadAsync()
    {
        Set(s => s with { Phase = UpdatePhase.Checking, Version = null, Progress = 0, Failure = UpdateFailure.None, NoFeedYet = false });
        IUpdatePackage? package;
        try
        {
            package = await _engine.CheckAsync().ConfigureAwait(false);
        }
        catch (Exception error)
        {
            // Only while checking: later on, a 404 is a missing package.
            var noFeedYet = IsNotFound(error);
            _log?.Invoke(noFeedYet ? "no update feed yet (404)" : $"update check failed: {Describe(error)}");
            Set(s => noFeedYet
                ? s with { Phase = UpdatePhase.UpToDate, NoFeedYet = true, LastChecked = _time.GetUtcNow() }
                : s with { Phase = UpdatePhase.Failed, Failure = UpdateFailure.CheckFailed });
            return;
        }

        if (package is null)
        {
            Set(s => s with { Phase = UpdatePhase.UpToDate, LastChecked = _time.GetUtcNow() });
            return;
        }

        _log?.Invoke($"update {package.Version}: downloading");
        Set(s => s with { Phase = UpdatePhase.Downloading, Version = package.Version, LastChecked = _time.GetUtcNow() });
        try
        {
            await _engine.DownloadAsync(package, ReportProgress).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            _log?.Invoke($"update {package.Version}: download failed: {Describe(error)}");
            var failure = IsNotFound(error) ? UpdateFailure.PackageMissing
                : error is ChecksumFailedException ? UpdateFailure.PackageDamaged
                : UpdateFailure.DownloadFailed;
            Set(s => s with { Phase = UpdatePhase.Failed, Failure = failure });
            return;
        }

        _log?.Invoke($"update {package.Version}: ready");
        Set(s =>
        {
            _ready = package;
            return s with { Phase = UpdatePhase.ReadyToRestart, Progress = 100 };
        });
    }

    private void ReportProgress(int progress) =>
        Set(s => s.Phase == UpdatePhase.Downloading ? s with { Progress = Math.Clamp(progress, 0, 100) } : s);

    private async Task<bool> SaveAsync(IUpdatePackage package)
    {
        try
        {
            if (await _saveNotes())
            {
                return true;
            }

            _log?.Invoke($"update {package.Version}: not installed, the notes were not saved");
        }
        catch (Exception error)
        {
            _log?.Invoke($"update {package.Version}: not installed, saving failed: {Describe(error)}");
        }

        return false;
    }

    private void Set(Func<UpdateStatus, UpdateStatus> change)
    {
        lock (_gate)
        {
            var next = change(_status);
            if (next == _status)
            {
                return;
            }

            _status = next;
        }

        if (_context is null)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            _context.Post(_ => StatusChanged?.Invoke(this, EventArgs.Empty), null);
        }
    }

    private static bool IsNotFound(Exception error) =>
        error is HttpRequestException { StatusCode: HttpStatusCode.NotFound }
        || (error is AggregateException many && many.InnerExceptions.Any(IsNotFound))
        || (error.InnerException is { } inner && IsNotFound(inner));

    /// <summary>The type and the HTTP status only: messages can carry paths with the user's name.</summary>
    private static string Describe(Exception error) =>
        error is HttpRequestException { StatusCode: { } status } ? $"HTTP {(int)status}" : error.GetType().Name;
}
