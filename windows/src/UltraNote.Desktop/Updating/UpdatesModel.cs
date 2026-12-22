using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Storage;
using UltraNote.Desktop.ViewModels;
using UltraNote.Updates;

namespace UltraNote.Desktop.Updating;

/// <summary>Settings › About and the "Restart to update" hint, over the update service.</summary>
public sealed class UpdatesModel : ObservableObject, IDisposable
{
    private readonly IUpdateService _service;
    private readonly SettingsStore _settings;
    private readonly Strings _strings;
    private readonly string _version;
    private readonly TimeProvider _time;

    /// <param name="version">The program's own version, for a build that was not installed by the setup.</param>
    public UpdatesModel(IUpdateService service, SettingsStore settings, Strings strings, string version, TimeProvider? time = null)
    {
        _service = service;
        _settings = settings;
        _strings = strings;
        _version = service.CurrentVersion ?? version;
        _time = time ?? TimeProvider.System;
        service.AutomaticChecks = settings.GetFlag(SettingKeys.AutomaticUpdateChecks) ?? true;
        CheckCommand = new UiCommand(service.CheckAsync, () => IsAvailable && !IsWorking && !IsReady);
        RestartCommand = new UiCommand(() => service.RestartToUpdateAsync(), () => IsReady);
        service.StatusChanged += OnStatusChanged;
        strings.Changed += OnLanguageChanged;
    }

    /// <summary>False in a development build: there is nothing to update.</summary>
    public bool IsAvailable => _service.Status.Phase != UpdatePhase.Unavailable;

    /// <summary>Checking or downloading.</summary>
    public bool IsWorking => _service.Status.Phase is UpdatePhase.Checking or UpdatePhase.Downloading;

    public bool IsDownloading => _service.Status.Phase == UpdatePhase.Downloading;

    /// <summary>0 to 100.</summary>
    public double Progress => _service.Status.Progress;

    /// <summary>A newer version waits for a restart.</summary>
    public bool IsReady => _service.Status.Phase == UpdatePhase.ReadyToRestart;

    public string VersionText => _strings.Format(StringKey.VersionValue, _version);

    /// <summary>What the updater is doing, or what went wrong.</summary>
    public string StatusText
    {
        get
        {
            var status = _service.Status;
            return status.Phase switch
            {
                UpdatePhase.Unavailable => _strings[StringKey.UpdatesNotAvailable],
                UpdatePhase.Checking => _strings[StringKey.UpdateChecking],
                UpdatePhase.UpToDate => _strings.Format(
                    StringKey.UpdateUpToDate, RelativeTime.Format(status.LastChecked ?? _time.GetUtcNow(), _time.GetLocalNow(), _strings)),
                UpdatePhase.Downloading => _strings.Format(StringKey.UpdateDownloading, status.Version ?? "", status.Progress),
                UpdatePhase.ReadyToRestart => status.Failure switch
                {
                    UpdateFailure.NotesNotSaved => _strings[StringKey.UpdateNotesNotSaved],
                    UpdateFailure.InstallFailed => _strings[StringKey.UpdateInstallFailed],
                    _ => _strings.Format(StringKey.UpdateReady, status.Version ?? ""),
                },
                UpdatePhase.Failed => _strings[status.Failure switch
                {
                    UpdateFailure.CheckFailed => StringKey.UpdateCheckFailed,
                    UpdateFailure.PackageDamaged => StringKey.UpdatePackageDamaged,
                    _ => StringKey.UpdateDownloadFailed,
                }],
                _ => _strings[StringKey.UpdatesEveryHour],
            };
        }
    }

    /// <summary>The hourly check. Stored; checking by hand always works.</summary>
    public bool AutomaticChecks
    {
        get => _service.AutomaticChecks;
        set
        {
            if (_service.AutomaticChecks != value)
            {
                _service.AutomaticChecks = value;
                _settings.Set(SettingKeys.AutomaticUpdateChecks, value);
                Raise();
            }
        }
    }

    public UiCommand CheckCommand { get; }

    /// <summary>Saves the notes, closes the app and opens the new version. When it cannot, <see cref="StatusText"/> says why.</summary>
    public UiCommand RestartCommand { get; }

    /// <summary>The settings could be read only now.</summary>
    internal void Reload()
    {
        _service.AutomaticChecks = _settings.GetFlag(SettingKeys.AutomaticUpdateChecks) ?? true;
        Raise(string.Empty);
    }

    public void Dispose()
    {
        _service.StatusChanged -= OnStatusChanged;
        _strings.Changed -= OnLanguageChanged;
    }

    private void OnStatusChanged(object? sender, EventArgs e)
    {
        Raise(string.Empty);
        CheckCommand.Refresh();
        RestartCommand.Refresh();
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => Raise(string.Empty);
}
