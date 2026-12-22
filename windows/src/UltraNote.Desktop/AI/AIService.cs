using UltraNote.Agents;

namespace UltraNote.Desktop.AI;

/// <summary>The settings before and after a change.</summary>
public sealed class AISettingsChangedEventArgs(AISettings previous, AISettings current) : EventArgs
{
    public AISettings Previous { get; } = previous;

    public AISettings Current { get; } = current;
}

/// <summary>What is known about one CLI.</summary>
public sealed record CliState
{
    /// <summary>Null: not checked yet, or the check failed.</summary>
    public AskProviderStatus? Status { get; init; }

    public bool IsChecking { get; init; }

    /// <summary>The check itself could not be done.</summary>
    public bool CheckFailed { get; init; }

    /// <summary>Null: not read yet.</summary>
    public IReadOnlyList<AskModel>? Models { get; init; }

    public bool IsLoadingModels { get; init; }

    public bool ModelsFailed { get; init; }
}

/// <summary>
/// The app's handle on the CLIs: stores the AI settings, hands them to the CLIs, and remembers what Settings › AI shows about
/// each (installed, logged in, models). Never sees request or answer text. UI thread only; the CLIs work in the background.
/// </summary>
public sealed class AIService
{
    /// <summary>
    /// The longest closing the app waits for the CLIs. One that does not leave by itself is killed after 2 s; whatever is left
    /// ends with the app, whose job object the processes are in.
    /// </summary>
    public static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(4);

    private readonly IAIProviders _providers;
    private readonly IAISettingsStore _store;
    private readonly TimeProvider _time;
    private readonly Dictionary<AskProviderId, Cli> _clis = Enum.GetValues<AskProviderId>().ToDictionary(id => id, _ => new Cli());
    private AIStoredSettings _stored;
    private Task _applied;
    private Task? _shutdown;

    public AIService(IAIProviders providers, IAISettingsStore store, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(store);
        _providers = providers;
        _store = store;
        _time = time ?? TimeProvider.System;
        _stored = AIStoredSettings.Load(store);
        providers.ApplyPaths(Settings);
        _applied = ApplyAsync(Task.CompletedTask, isNewWindow: ConversationWindow != AIStoredSettings.DefaultConversationWindow, []);
    }

    /// <summary>Raised after the new settings were stored.</summary>
    public event EventHandler<AISettingsChangedEventArgs>? SettingsChanged;

    /// <summary><see cref="ConversationWindow"/> or something <see cref="StateOf"/> answers changed.</summary>
    public event EventHandler? StateChanged;

    public AISettings Settings => _stored.Settings;

    /// <summary>For how long after an answer a follow-up continues the conversation. Zero: never.</summary>
    public TimeSpan ConversationWindow => _stored.ConversationWindow;

    public bool IsClosed => _shutdown is not null;

    public CliState StateOf(AskProviderId id) => _clis[id].State;

    /// <summary>Changes and stores the settings. A CLI that no longer answers, or whose path changed, is stopped.</summary>
    public void Update(Func<AISettings, AISettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var previous = Settings;
        var next = change(previous);
        if (next == previous || IsClosed)
        {
            return;
        }
        Store(_stored with { Settings = next });
        _providers.ApplyPaths(next);
        List<AskProviderId> stopped = [];
        foreach (var (id, cli) in _clis)
        {
            var isNewPath = previous.PathOverrideFor(id) != next.PathOverrideFor(id);
            if (isNewPath)
            {
                cli.Forget();
            }
            if (isNewPath || (id == previous.Provider && (id != next.Provider || !next.Enabled)))
            {
                stopped.Add(id);
            }
        }
        _applied = ApplyAsync(_applied, isNewWindow: false, stopped);
        SettingsChanged?.Invoke(this, new AISettingsChangedEventArgs(previous, next));
    }

    public void SetConversationWindow(TimeSpan window)
    {
        if (window == ConversationWindow || IsClosed)
        {
            return;
        }
        Store(_stored with { ConversationWindow = window });
        _applied = ApplyAsync(_applied, isNewWindow: true, []);
        RaiseState();
    }

    /// <summary>The settings could be read only now.</summary>
    internal void Reload()
    {
        var stored = AIStoredSettings.Load(_store);
        Update(_ => stored.Settings);
        SetConversationWindow(stored.ConversationWindow);
    }

    /// <summary>Asks the CLI whether it is installed and logged in; joins a check already running. Null when that failed.</summary>
    public Task<AskProviderStatus?> CheckStatusAsync(AskProviderId id)
    {
        if (IsClosed)
        {
            return Task.FromResult<AskProviderStatus?>(null);
        }
        var cli = _clis[id];
        if (cli.Checking is { } running)
        {
            return running;
        }
        var version = cli.Version;
        cli.State = cli.State with { IsChecking = true, CheckFailed = false };
        var check = CheckAsync();
        if (!check.IsCompleted)
        {
            cli.Checking = check;
        }
        RaiseState();
        return check;

        async Task<AskProviderStatus?> CheckAsync()
        {
            AskProviderStatus? status = null;
            try
            {
                await _applied;
                if (IsClosed)
                {
                    return null;
                }
                _providers.SearchAgain();
                status = await _providers.Provider(id).GetStatusAsync();
            }
#pragma warning disable CA1031 // Settings says that the check failed.
            catch (Exception error)
#pragma warning restore CA1031
            {
                AILog.Error($"{id.ToId()} status", error);
            }
            if (cli.Version != version)
            {
                return await CheckStatusAsync(id); // Another path was chosen meanwhile: this was not about it.
            }
            cli.Checking = null;
            cli.State = cli.State with { Status = status, IsChecking = false, CheckFailed = status is null };
            RaiseState();
            return status;
        }
    }

    /// <summary>
    /// What a question has to know first. A CLI known to be fine is not asked again; a problem is, as the user may have fixed it.
    /// </summary>
    public Task<AskProviderStatus?> PreflightAsync(AskProviderId id) =>
        StateOf(id).Status is { Problem: null } fine ? Task.FromResult<AskProviderStatus?>(fine) : CheckStatusAsync(id);

    /// <summary>Reads the models the CLI offers.</summary>
    public async Task LoadModelsAsync(AskProviderId id)
    {
        var cli = _clis[id];
        if (cli.State.IsLoadingModels || IsClosed)
        {
            return;
        }
        var version = cli.Version;
        cli.State = cli.State with { IsLoadingModels = true, ModelsFailed = false };
        RaiseState();
        IReadOnlyList<AskModel>? models = null;
        try
        {
            await _applied;
            if (IsClosed)
            {
                return;
            }
            models = await _providers.Provider(id).GetModelsAsync();
        }
#pragma warning disable CA1031 // Settings says that the list could not be read.
        catch (Exception error)
#pragma warning restore CA1031
        {
            AILog.Error($"{id.ToId()} models", error);
        }
        if (cli.Version == version)
        {
            cli.State = cli.State with { Models = models ?? cli.State.Models, IsLoadingModels = false, ModelsFailed = models is null };
            RaiseState();
        }
    }

    internal IAskProvider ProviderFor(AskProviderId id) => _providers.Provider(id);

    /// <summary>A question failed: what was known about the CLI may be out of date.</summary>
    internal void Learn(AskProviderId id, AskError error)
    {
        if (error.Kind is AskErrorKind.NotInstalled or AskErrorKind.InstallationIncomplete or AskErrorKind.NotLoggedIn
            && StateOf(id).Status is { Problem: null })
        {
            _ = CheckStatusAsync(id);
        }
    }

    /// <summary>Waits until the last change reached the CLIs. Never throws.</summary>
    internal Task WhenAppliedAsync() => _applied;

    /// <summary>
    /// Stops both CLIs (see <see cref="AIRunner.ShutdownAsync"/>). Ends within <see cref="ShutdownTimeout"/>, whatever they do, and never throws. Nothing starts afterwards.
    /// </summary>
    internal Task ShutdownAsync() => _shutdown ??= StopAllAsync();

    private async Task StopAllAsync()
    {
        try
        {
            await Task.WhenAll(_clis.Keys.Select(StopAsync)).WaitAsync(ShutdownTimeout, _time);
        }
        catch (TimeoutException error)
        {
            AILog.Error("ai shutdown", error);
        }
    }

    private async Task StopAsync(AskProviderId id)
    {
        try
        {
            await _providers.Provider(id).ShutdownAsync();
        }
#pragma warning disable CA1031 // Nobody can do anything about it, and the app has to go on, or to close.
        catch (Exception error)
#pragma warning restore CA1031
        {
            AILog.Error($"{id.ToId()} shutdown", error);
        }
    }

    private async Task ApplyAsync(Task previous, bool isNewWindow, IReadOnlyList<AskProviderId> stopped)
    {
        var window = ConversationWindow;
        await previous;
        if (isNewWindow)
        {
            try
            {
                await Task.WhenAll(_clis.Keys.Select(id => _providers.Provider(id).SetConversationWindowAsync(window)));
            }
#pragma warning disable CA1031 // The old window is a harmless answer.
            catch (Exception error)
#pragma warning restore CA1031
            {
                AILog.Error("conversation window", error);
            }
        }
        await Task.WhenAll(stopped.Select(StopAsync));
    }

    private void Store(AIStoredSettings next)
    {
        var previous = _stored;
        _stored = next;
        next.Save(_store, previous);
    }

    private void RaiseState() => StateChanged?.Invoke(this, EventArgs.Empty);

    private sealed class Cli
    {
        public CliState State { get; set; } = new();

        public Task<AskProviderStatus?>? Checking { get; set; }

        /// <summary>Grows with every new path, so that an answer about the old one is recognized.</summary>
        public int Version { get; private set; }

        public void Forget()
        {
            Version++;
            State = new CliState();
            Checking = null;
        }
    }
}
