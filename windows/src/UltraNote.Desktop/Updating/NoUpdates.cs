using UltraNote.Updates;

namespace UltraNote.Desktop.Updating;

/// <summary>For a run that must not look for updates: a self-test.</summary>
public sealed class NoUpdates : IUpdateService
{
    public event EventHandler? StatusChanged
    {
        add { }
        remove { }
    }

    public string? CurrentVersion => null;

    public UpdateStatus Status { get; } = new() { Phase = UpdatePhase.Unavailable };

    public bool AutomaticChecks { get; set; } = true;

    public void Start()
    {
    }

    public Task CheckAsync() => Task.CompletedTask;

    public Task<bool> RestartToUpdateAsync() => Task.FromResult(false);

    public bool IsRestarting => false;

    public bool ApplyOnExit() => false;

    public void CancelRestart()
    {
    }

    public void Dispose()
    {
    }
}
