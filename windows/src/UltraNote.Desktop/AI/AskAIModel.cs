using UltraNote.Agents;
using UltraNote.Bridge;
using UltraNote.Desktop.Localization;

namespace UltraNote.Desktop.AI;

/// <summary>What Ask AI needs from the app.</summary>
/// <param name="PickProgram">The Open dialog for a CLI program; returns the full path, <c>null</c> when cancelled.</param>
public sealed record AskAIServices(
    IAIPage Page,
    IAIProviders Providers,
    IAISettingsStore Store,
    Strings Strings,
    Func<ProgramRequest, Task<string?>> PickProgram,
    TimeProvider? Time = null);

/// <summary>
/// Ask AI as one object: connect the page's messages to <see cref="Runner"/>, show <see cref="Settings"/> in Settings › AI and
/// call <see cref="ShutdownAsync"/> before the app exits. Create and use it on the UI thread. It starts no process by itself.
/// </summary>
public sealed class AskAIModel
{
    private readonly IAIPage _page;
    private AIState? _told;

    public AskAIModel(AskAIServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _page = services.Page;
        Service = new AIService(services.Providers, services.Store, services.Time);
        Runner = new AIRunner(Service, services.Page, services.Strings, services.Time);
        Settings = new AISettingsModel(Service, services.Strings, services.PickProgram);
        Service.SettingsChanged += (_, _) =>
        {
            TellPage(always: false);
            EnabledChanged?.Invoke(this, EventArgs.Empty);
        };
        TellPage(always: true);
    }

    /// <summary><see cref="IsEnabled"/> may have changed: show or hide the Ask AI menu item.</summary>
    public event EventHandler? EnabledChanged;

    public AIService Service { get; }

    public AIRunner Runner { get; }

    public AISettingsModel Settings { get; }

    public bool IsEnabled => Service.Settings.Enabled;

    /// <summary>What the page is told: whether to show its AI entry points, and who answers.</summary>
    public AIState PageState => new(Service.Settings.Enabled, Service.Settings.Provider.DisplayName());

    /// <summary>The page became ready, or stopped being it (it loads again, crashed or failed).</summary>
    public void PageChanged(bool isReady)
    {
        if (isReady)
        {
            TellPage(always: true);
        }
        else
        {
            Runner.PageLost();
        }
    }

    /// <summary>Before the app exits. Ends within <see cref="AIService.ShutdownTimeout"/> and never throws.</summary>
    public Task ShutdownAsync() => Runner.ShutdownAsync();

    private void TellPage(bool always)
    {
        var state = PageState;
        if (always || state != _told)
        {
            _told = state;
            _ = SendAsync(state);
        }
    }

    private async Task SendAsync(AIState state)
    {
        try
        {
            await _page.SetAIStateAsync(state);
        }
#pragma warning disable CA1031 // The page is told again when it is ready.
        catch (Exception error)
#pragma warning restore CA1031
        {
            AILog.Error("setAIState", error);
        }
    }
}
