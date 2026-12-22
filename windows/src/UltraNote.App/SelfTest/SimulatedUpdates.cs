using UltraNote.Updates;

namespace UltraNote.App.SelfTest;

/// <summary><c>--simulate-update &lt;phase&gt;</c>: shows a state of the updater; checking goes through all of them.</summary>
internal sealed class SimulatedUpdates : IUpdateService
{
    private readonly Action _requestExit;

    public SimulatedUpdates(string phase, Action requestExit)
    {
        _requestExit = requestExit;
        Status = new UpdateStatus
        {
            Phase = phase.ToUpperInvariant() switch
            {
                "READY" => UpdatePhase.ReadyToRestart,
                "DOWNLOADING" => UpdatePhase.Downloading,
                "FAILED" => UpdatePhase.Failed,
                _ => UpdatePhase.Idle,
            },
            Version = "1.2.0",
            Progress = 42,
            Failure = phase.Equals("failed", StringComparison.OrdinalIgnoreCase) ? UpdateFailure.CheckFailed : UpdateFailure.None,
        };
    }

    public event EventHandler? StatusChanged;

    public string? CurrentVersion => "1.1.0";

    public UpdateStatus Status { get; private set; }

    public bool AutomaticChecks { get; set; } = true;

    public void Start()
    {
    }

    public async Task CheckAsync()
    {
        Show(new UpdateStatus { Phase = UpdatePhase.Checking });
        await Task.Delay(1000);
        for (var progress = 0; progress <= 100; progress += 5)
        {
            Show(new UpdateStatus { Phase = UpdatePhase.Downloading, Version = "1.2.0", Progress = progress });
            await Task.Delay(100);
        }

        Show(new UpdateStatus { Phase = UpdatePhase.ReadyToRestart, Version = "1.2.0" });
    }

    public Task<bool> RestartToUpdateAsync()
    {
        _requestExit();
        return Task.FromResult(true);
    }

    public bool IsRestarting => false;

    public bool ApplyOnExit() => false;

    public void CancelRestart()
    {
    }

    public void Dispose()
    {
    }

    private void Show(UpdateStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
