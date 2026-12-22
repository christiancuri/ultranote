using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Storage;
using UltraNote.Desktop.Tests.Support;
using UltraNote.Desktop.Updating;
using UltraNote.Updates;

namespace UltraNote.Desktop.Tests;

public sealed class UpdatesModelTests
{
    private sealed class FakeUpdates : IUpdateService
    {
        public event EventHandler? StatusChanged;

        public string? CurrentVersion => "1.2.0";

        public UpdateStatus Status { get; private set; } = new() { Phase = UpdatePhase.Idle };

        public bool AutomaticChecks { get; set; }

        public int Checks { get; private set; }

        public void Set(UpdateStatus status)
        {
            Status = status;
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Start()
        {
        }

        public Task CheckAsync()
        {
            Checks++;
            return Task.CompletedTask;
        }

        public Task<bool> RestartToUpdateAsync() => Task.FromResult(true);

        public bool IsRestarting => false;

        public bool ApplyOnExit() => false;

        public void CancelRestart()
        {
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public void Every_state_has_words_and_the_right_buttons() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        var service = new FakeUpdates();
        using var model = new UpdatesModel(service, new SettingsStore(app.SettingsPath), new Strings(LanguageChoice.English), "0.0.0", app.Time);
        Assert.Equal("Version 1.2.0", model.VersionText);
        await model.CheckCommand.RunAsync();
        Assert.Equal(1, service.Checks);

        service.Set(new() { Phase = UpdatePhase.UpToDate, LastChecked = app.Time.GetUtcNow() });
        Assert.Equal("UltraNote is up to date. Last checked: now.", model.StatusText);
        service.Set(new() { Phase = UpdatePhase.Downloading, Version = "1.3.0", Progress = 40 });
        Assert.Equal(("Downloading version 1.3.0: 40%", 40, false), (model.StatusText, model.Progress, model.CheckCommand.CanRun));
        service.Set(new() { Phase = UpdatePhase.ReadyToRestart, Version = "1.3.0" });
        Assert.Contains("1.3.0 is ready", model.StatusText, StringComparison.Ordinal);
        Assert.True(model.IsReady && model.RestartCommand.CanRun && !model.CheckCommand.CanRun);
        service.Set(new() { Phase = UpdatePhase.ReadyToRestart, Version = "1.3.0", Failure = UpdateFailure.NotesNotSaved });
        Assert.StartsWith("The update was not installed", model.StatusText, StringComparison.Ordinal);
        service.Set(new() { Phase = UpdatePhase.Failed, Failure = UpdateFailure.CheckFailed });
        Assert.StartsWith("Could not check", model.StatusText, StringComparison.Ordinal);
        Assert.True(model.CheckCommand.CanRun);
        service.Set(new() { Phase = UpdatePhase.Unavailable });
        Assert.False(model.IsAvailable || model.CheckCommand.CanRun || model.RestartCommand.CanRun);
    });

    [Fact]
    public void Automatic_checks_are_on_until_turned_off_for_good() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        var (store, strings) = (new SettingsStore(app.SettingsPath), new Strings(LanguageChoice.English));
        using var model = new UpdatesModel(new FakeUpdates(), store, strings, "0.0.0");
        Assert.True(model.AutomaticChecks);
        model.AutomaticChecks = false;
        Assert.True(await store.FlushAsync());
        var next = new FakeUpdates { AutomaticChecks = true };
        using var later = new UpdatesModel(next, new SettingsStore(app.SettingsPath), strings, "0.0.0");
        Assert.False(next.AutomaticChecks);
    });
}
