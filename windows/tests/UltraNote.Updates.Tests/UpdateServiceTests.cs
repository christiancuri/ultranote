using System.Net;
using Velopack.Exceptions;

namespace UltraNote.Updates.Tests;

public sealed class UpdateServiceTests
{
    private readonly ManualTime _time = new();
    private readonly List<string> _events = [];
    private Func<Task<bool>> _save = () => Task.FromResult(true);

    [Fact]
    public async Task A_development_build_never_checks()
    {
        var engine = new FakeEngine { IsInstalled = false };
        using var service = Create(engine);
        service.Start();
        await service.CheckAsync();

        Assert.Equal(UpdatePhase.Unavailable, service.Status.Phase);
        Assert.Equal(0, engine.Checks);
        Assert.Equal(0, _time.PendingTimers);
        Assert.False(service.ApplyOnExit());
    }

    [Fact]
    public void The_real_engine_is_unavailable_when_not_installed()
    {
        using var service = new UpdateService(() => Task.FromResult(true), () => { }, "http://127.0.0.1:1");
        Assert.Equal(UpdatePhase.Unavailable, service.Status.Phase);
        Assert.Null(service.CurrentVersion);
    }

    [Fact]
    public async Task Checks_after_30_seconds_and_then_hourly()
    {
        var engine = new FakeEngine();
        using var service = Create(engine);
        service.Start();
        service.Start();
        await _time.AdvanceAsync(TimeSpan.FromSeconds(29));
        Assert.Equal(0, engine.Checks);
        await _time.AdvanceAsync(TimeSpan.FromSeconds(1));
        await ManualTime.WaitUntil(() => engine.Checks == 1);
        await _time.AdvanceAsync(TimeSpan.FromMinutes(59));
        Assert.Equal(1, engine.Checks);
        await _time.AdvanceAsync(TimeSpan.FromMinutes(1));
        await ManualTime.WaitUntil(() => engine.Checks == 2);
        await ManualTime.WaitUntil(() => _time.PendingTimers == 1);

        service.Dispose();
        await ManualTime.WaitUntil(() => _time.PendingTimers == 0);
    }

    [Fact]
    public async Task Automatic_checks_can_be_turned_off_and_manual_ones_still_work()
    {
        var engine = new FakeEngine();
        using var service = Create(engine);
        service.AutomaticChecks = false;
        service.Start();
        await _time.AdvanceAsync(UpdateService.FirstCheckDelay);
        await ManualTime.WaitUntil(() => _time.PendingTimers == 1);
        Assert.Equal(0, engine.Checks);

        await service.CheckAsync();
        Assert.Equal(1, engine.Checks);
        Assert.Equal(UpdatePhase.UpToDate, service.Status.Phase);
        Assert.Equal(_time.GetUtcNow(), service.Status.LastChecked);
        Assert.False(service.Status.NoFeedYet);
    }

    [Fact]
    public async Task Goes_through_checking_downloading_and_ready_without_installing()
    {
        var engine = Newer();
        engine.Download = progress =>
        {
            progress(40);
            progress(100);
            return Task.CompletedTask;
        };
        using var service = Create(engine);
        var seen = new List<(UpdatePhase, int)>();
        service.StatusChanged += (_, _) => seen.Add((service.Status.Phase, service.Status.Progress));
        await service.CheckAsync();

        Assert.Equal(
            [(UpdatePhase.Checking, 0), (UpdatePhase.Downloading, 0), (UpdatePhase.Downloading, 40), (UpdatePhase.Downloading, 100), (UpdatePhase.ReadyToRestart, 100)],
            seen);
        Assert.Equal("1.1.0", service.Status.Version);
        Assert.Empty(engine.Installs);
        Assert.Empty(_events);

        await service.CheckAsync();
        Assert.Equal(1, engine.Checks);
    }

    [Fact]
    public async Task Two_checks_at_once_are_one()
    {
        var answer = new TaskCompletionSource<IUpdatePackage?>();
        var engine = new FakeEngine { Check = () => answer.Task };
        using var service = Create(engine);
        var first = service.CheckAsync();
        var second = service.CheckAsync();
        answer.SetResult(null);
        await Task.WhenAll(first, second);
        Assert.Equal(1, engine.Checks);
    }

    [Fact]
    public async Task A_missing_feed_is_no_feed_yet()
    {
        var engine = new FakeEngine { Check = () => throw Http(HttpStatusCode.NotFound) };
        using var service = Create(engine);
        await service.CheckAsync();
        Assert.Equal(UpdatePhase.UpToDate, service.Status.Phase);
        Assert.True(service.Status.NoFeedYet);

        engine.Check = () => Task.FromResult<IUpdatePackage?>(null);
        await service.CheckAsync();
        Assert.False(service.Status.NoFeedYet);
    }

    [Fact]
    public async Task Being_offline_is_an_error_that_the_next_check_clears()
    {
        var engine = new FakeEngine { Check = () => throw new HttpRequestException("offline") };
        using var service = Create(engine);
        await service.CheckAsync();
        Assert.Equal((UpdatePhase.Failed, UpdateFailure.CheckFailed), (service.Status.Phase, service.Status.Failure));
        Assert.Null(service.Status.LastChecked);

        engine.Check = () => Task.FromResult<IUpdatePackage?>(null);
        await service.CheckAsync();
        Assert.Equal((UpdatePhase.UpToDate, UpdateFailure.None), (service.Status.Phase, service.Status.Failure));
    }

    public static TheoryData<Exception, UpdateFailure> DownloadErrors => new()
    {
        { Http(HttpStatusCode.NotFound), UpdateFailure.PackageMissing },
        { new AggregateException(Http(HttpStatusCode.NotFound)), UpdateFailure.PackageMissing },
        { Http(HttpStatusCode.BadGateway), UpdateFailure.DownloadFailed },
        { new ChecksumFailedException("package.nupkg"), UpdateFailure.PackageDamaged },
        { new IOException("disk full"), UpdateFailure.DownloadFailed },
    };

    [Theory]
    [MemberData(nameof(DownloadErrors))]
    public async Task A_failed_download_is_an_error_and_never_up_to_date(Exception error, UpdateFailure failure)
    {
        var engine = Newer();
        engine.Download = _ => throw error;
        using var service = Create(engine);
        await service.CheckAsync();
        Assert.Equal((UpdatePhase.Failed, failure, "1.1.0"), (service.Status.Phase, service.Status.Failure, service.Status.Version));
        Assert.False(service.ApplyOnExit());
        Assert.Empty(engine.Installs);

        engine.Download = _ => Task.CompletedTask;
        await service.CheckAsync();
        Assert.Equal(UpdatePhase.ReadyToRestart, service.Status.Phase);
    }

    [Fact]
    public async Task Restart_starts_the_updater_only_from_the_exit_and_once()
    {
        var engine = Newer();
        engine.Install = () => _events.Add("install");
        using var service = Create(engine);
        await service.CheckAsync();

        Assert.True(await service.RestartToUpdateAsync());
        Assert.Equal(["save", "exit"], _events);
        Assert.Empty(engine.Installs); // The exit has its own last save, which can still keep the app open.
        Assert.True(service.IsRestarting);

        Assert.True(service.ApplyOnExit());
        Assert.True(service.ApplyOnExit());
        Assert.Equal(["save", "exit", "install"], _events);
        Assert.Equal([("1.1.0", true)], engine.Installs);
    }

    [Fact]
    public async Task Keep_open_cancels_the_restart_and_the_update_stays_ready()
    {
        var engine = Newer();
        using var service = Create(engine);
        await service.CheckAsync();
        Assert.True(await service.RestartToUpdateAsync());
        service.CancelRestart();
        Assert.False(service.IsRestarting);
        Assert.Empty(engine.Installs);
        Assert.Equal(UpdatePhase.ReadyToRestart, service.Status.Phase);

        Assert.True(service.ApplyOnExit()); // Closed for good, later: nobody asked for the app to come back.
        Assert.Equal([("1.1.0", false)], engine.Installs);
    }

    [Fact]
    public async Task A_normal_exit_installs_without_reopening()
    {
        var engine = Newer();
        using var service = Create(engine);
        await service.CheckAsync();
        Assert.True(service.ApplyOnExit());
        Assert.Equal([("1.1.0", false)], engine.Installs);
        Assert.Empty(_events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unsaved_notes_stop_the_install_and_it_can_be_retried(bool throws)
    {
        var engine = Newer();
        using var service = Create(engine);
        await service.CheckAsync();
        _save = () => throws ? throw new IOException("disk full") : Task.FromResult(false);

        Assert.False(await service.RestartToUpdateAsync());
        Assert.Equal((UpdatePhase.ReadyToRestart, UpdateFailure.NotesNotSaved), (service.Status.Phase, service.Status.Failure));
        Assert.Empty(engine.Installs);
        Assert.DoesNotContain("exit", _events);

        _save = () => Task.FromResult(true);
        Assert.True(await service.RestartToUpdateAsync());
        Assert.Equal(UpdateFailure.None, service.Status.Failure);
    }

    [Fact]
    public async Task An_updater_that_does_not_start_is_reported()
    {
        var engine = Newer();
        engine.Install = () => throw new FileNotFoundException("Update.exe");
        using var service = Create(engine);
        await service.CheckAsync();
        Assert.True(await service.RestartToUpdateAsync());
        Assert.False(service.ApplyOnExit());
        Assert.Equal((UpdatePhase.ReadyToRestart, UpdateFailure.InstallFailed), (service.Status.Phase, service.Status.Failure));

        engine.Install = () => { };
        Assert.True(service.ApplyOnExit()); // It can be tried again.
    }

    [Fact]
    public async Task An_update_left_by_an_earlier_run_is_ready_at_launch()
    {
        var engine = new FakeEngine { Pending = new FakePackage("1.0.5") };
        using var service = Create(engine);
        Assert.Equal((UpdatePhase.ReadyToRestart, "1.0.5"), (service.Status.Phase, service.Status.Version));
        Assert.True(service.ApplyOnExit());
        Assert.Equal([("1.0.5", false)], engine.Installs);
    }

    private static FakeEngine Newer() => new() { Check = () => Task.FromResult<IUpdatePackage?>(new FakePackage("1.1.0")) };

    private static HttpRequestException Http(HttpStatusCode status) => new("failed", null, status);

    /// <summary>Without a synchronization context, so events arrive in order on the thread that raised them.</summary>
    private UpdateService Create(FakeEngine engine)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            return new UpdateService(
                engine,
                () =>
                {
                    _events.Add("save");
                    return _save();
                },
                () => _events.Add("exit"),
                log: null,
                _time);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
}
