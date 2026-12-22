using System.Globalization;
using UltraNote.Agents;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.AI;

/// <summary>One item of a choice in Settings › AI.</summary>
public sealed record AIChoice(string Id, string Text)
{
    public override string ToString() => Text;
}

/// <summary>What the icon beside <see cref="AISettingsModel.StatusText"/> says.</summary>
public enum AIStatusKind
{
    /// <summary>No icon.</summary>
    Unknown,

    /// <summary>A progress ring.</summary>
    Checking,
    Fine,
    Problem,
}

/// <summary>
/// Settings › AI. Changes apply at once. Every list is an ItemsSource and the Selected property next to it the SelectedItem of
/// the same box, two-way: a list is announced before its selection, and the <c>null</c> a box writes while its items change is
/// ignored. A saved value the CLI does not offer stays in the list.
/// </summary>
public sealed class AISettingsModel : ObservableObject
{
    private static readonly int[] ConversationMinutes = [0, 5, 15, 30, 60, 120];

    private readonly AIService _service;
    private readonly Strings _strings;
    private IReadOnlyList<AIChoice> _models = [];
    private IReadOnlyList<AIChoice> _efforts = [];
    private IReadOnlyList<AIChoice> _windows = [];

    /// <param name="pickProgram">The Open dialog; returns the full path, <c>null</c> when cancelled.</param>
    public AISettingsModel(AIService service, Strings strings, Func<ProgramRequest, Task<string?>> pickProgram)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(pickProgram);
        _service = service;
        _strings = strings;
        Providers = [.. Enum.GetValues<AskProviderId>().Select(id => new AIChoice(id.ToId(), id.DisplayName()))];
        ClaudePath = new AIPathModel(AskProviderId.Claude, service, strings, pickProgram, OnPathChanged);
        CodexPath = new AIPathModel(AskProviderId.Codex, service, strings, pickProgram, OnPathChanged);
        CheckAgainCommand = new UiCommand(CheckAgainAsync, () => !State.IsChecking);
        ReloadModelsCommand = new UiCommand(() => service.LoadModelsAsync(Provider), () => !State.IsLoadingModels);
        UpdateLists();
        service.SettingsChanged += (_, _) => Refresh();
        service.StateChanged += (_, _) => Refresh();
        strings.Changed += (_, _) =>
        {
            Refresh();
            ClaudePath.RaiseTexts();
            CodexPath.RaiseTexts();
        };
    }

    /// <summary>The switch at the top. The rest of the page shows only while it is on.</summary>
    public bool IsEnabled
    {
        get => _service.Settings.Enabled;
        set
        {
            if (Change(settings => settings with { Enabled = value }))
            {
                _ = RefreshStatusAsync();
            }
        }
    }

    public IReadOnlyList<AIChoice> Providers { get; }

    public AIChoice? SelectedProvider
    {
        get => Providers.First(choice => choice.Id == Provider.ToId());
        set
        {
            if (AskProviderIds.FromId(value?.Id) is { } id && Change(settings => settings with { Provider = id }))
            {
                _ = RefreshStatusAsync();
            }
        }
    }

    // Status

    public AIStatusKind StatusKind => State switch
    {
        { IsChecking: true } => AIStatusKind.Checking,
        { CheckFailed: true } => AIStatusKind.Problem,
        { Status: { } status } => status.Problem is null ? AIStatusKind.Fine : AIStatusKind.Problem,
        _ => AIStatusKind.Unknown,
    };

    public bool IsCheckingStatus => State.IsChecking;

    /// <summary>The version and login state, or what to do about them.</summary>
    public string StatusText
    {
        get
        {
            if (State.IsChecking)
            {
                return _strings.Format(StringKey.AIChecking, Provider.DisplayName());
            }
            if (State.CheckFailed)
            {
                return AITexts.Get(AITextKey.CheckFailed, _strings, Provider.DisplayName());
            }
            return State.Status is { } status
                ? Quoted(AskPresentation.StatusLine(status, Provider).Text.ToString(_strings.Culture))
                : _strings[StringKey.AINotCheckedYet];
        }
    }

    /// <summary>The program in use, for a tooltip of the status; <c>null</c> when none was found.</summary>
    public string? ProgramPath => State.Status?.Executable;

    public UiCommand CheckAgainCommand { get; }

    // Model

    public IReadOnlyList<AIChoice> Models => _models;

    public AIChoice? SelectedModel
    {
        get => _models.FirstOrDefault(choice => choice.Id == ModelId);
        set
        {
            if (value is not null && value.Id != ModelId)
            {
                ChooseModel(value.Id);
            }
        }
    }

    public bool IsLoadingModels => State.IsLoadingModels;

    /// <summary>Show <see cref="StringKey.AIModelListUnreadable"/> and <see cref="ReloadModelsCommand"/>.</summary>
    public bool ShowsModelsError => State is { ModelsFailed: true, IsLoadingModels: false };

    /// <summary>What the CLI says about the chosen model; <c>null</c> without a text.</summary>
    public string? ModelDescription => State.IsLoadingModels || State.ModelsFailed ? null : ModelInUse?.Description;

    public UiCommand ReloadModelsCommand { get; }

    // Effort and speed

    public IReadOnlyList<AIChoice> Efforts => _efforts;

    public AIChoice? SelectedEffort
    {
        get => _efforts.FirstOrDefault(choice => choice.Id == EffortId);
        set
        {
            if (value is not null && value.Id != EffortId)
            {
                AskEffort? effort = value.Id.Length == 0 ? null : new AskEffort(value.Id);
                Change(settings => WithEffort(settings, effort));
            }
        }
    }

    /// <summary>False for a model without effort levels.</summary>
    public bool ShowsEffort => _efforts.Count > 0;

    /// <summary>Codex only, and only for a model that has it.</summary>
    public bool ShowsFastMode => Provider == AskProviderId.Codex && ModelInUse is { SupportsFast: true };

    public bool IsFastMode
    {
        get => _service.Settings.CodexFast;
        set => Change(settings => settings with { CodexFast = value });
    }

    // Context

    public bool IncludesNote
    {
        get => _service.Settings.IncludeNote;
        set => Change(settings => settings with { IncludeNote = value });
    }

    public IReadOnlyList<AIChoice> ConversationWindows => _windows;

    public AIChoice? SelectedConversationWindow
    {
        get => _windows.FirstOrDefault(choice => choice.Id == WindowId);
        set
        {
            if (int.TryParse(value?.Id, CultureInfo.InvariantCulture, out var minutes))
            {
                _service.SetConversationWindow(TimeSpan.FromMinutes(minutes));
            }
        }
    }

    public string ConversationWindowLabel => AITexts.Get(AITextKey.ConversationWindow, _strings);

    public string ConversationWindowHelp => AITexts.Get(AITextKey.ConversationWindowHelp, _strings);

    // Advanced

    public AIPathModel ClaudePath { get; }

    public AIPathModel CodexPath { get; }

    private AskProviderId Provider => _service.Settings.Provider;

    private CliState State => _service.StateOf(Provider);

    private string ModelId => _service.Settings.ModelFor(Provider);

    private AskEffort? Effort => _service.Settings.ConfigurationFor(Provider).Effort;

    /// <summary>Empty: the CLI's default.</summary>
    private string EffortId => Effort?.RawValue ?? "";

    private string WindowId => ((int)_service.ConversationWindow.TotalMinutes).ToString(CultureInfo.InvariantCulture);

    /// <summary>The chosen model; with no choice, the CLI's default. Null when the CLI does not list it, or was not asked yet.</summary>
    private AskModel? ModelInUse => Find(ModelId);

    /// <summary>
    /// The page is shown: checks the chosen CLI and reads its models, unless that is known. Never throws.
    /// </summary>
    public Task OpenAsync() => RefreshStatusAsync();

    /// <summary>The page is left: stores a path still being typed.</summary>
    public void Close()
    {
        ClaudePath.Commit();
        CodexPath.Commit();
    }

    private async Task RefreshStatusAsync()
    {
        var id = Provider;
        if (!_service.Settings.Enabled)
        {
            return;
        }
        var status = _service.StateOf(id).Status ?? await _service.CheckStatusAsync(id);
        if (status is { Problem: null } && _service.StateOf(id).Models is null)
        {
            await _service.LoadModelsAsync(id);
        }
    }

    private async Task CheckAgainAsync()
    {
        var id = Provider;
        var status = await _service.CheckStatusAsync(id);
        if (status is { Problem: null } && _service.StateOf(id) is { Models: null } or { ModelsFailed: true })
        {
            await _service.LoadModelsAsync(id);
        }
    }

    private void OnPathChanged() => _ = RefreshStatusAsync();

    private bool Change(Func<AISettings, AISettings> change)
    {
        var before = _service.Settings;
        _service.Update(change);
        return _service.Settings != before;
    }

    private AskModel? Find(string id)
    {
        var models = State.Models ?? [];
        return id.Length == 0
            ? models.FirstOrDefault(model => model.IsDefault) ?? (models.Count > 0 ? models[0] : null)
            : models.FirstOrDefault(model => model.Id == id);
    }

    /// <summary>Another model keeps the effort and the fast mode only if it has them.</summary>
    private void ChooseModel(string id)
    {
        var model = Find(id);
        Change(settings =>
        {
            settings = settings.Provider == AskProviderId.Codex ? settings with { CodexModel = id } : settings with { ClaudeModel = id };
            if (model is null)
            {
                return settings;
            }
            settings = WithEffort(settings, model.EffortKeeping(settings.Configuration.Effort));
            return settings.Provider == AskProviderId.Codex && !model.SupportsFast ? settings with { CodexFast = false } : settings;
        });
    }

    private static AISettings WithEffort(AISettings settings, AskEffort? effort) =>
        settings.Provider == AskProviderId.Codex ? settings with { CodexEffort = effort } : settings with { ClaudeEffort = effort };

    private void UpdateLists()
    {
        Update(ref _models, ModelChoices());
        Update(ref _efforts, EffortChoices());
        Update(ref _windows, WindowChoices());
    }

    /// <summary>The same list stays the same object, so that an open box does not close.</summary>
    private static bool Update(ref IReadOnlyList<AIChoice> list, IEnumerable<AIChoice> choices)
    {
        AIChoice[] next = [.. choices];
        if (list.SequenceEqual(next))
        {
            return false;
        }
        list = next;
        return true;
    }

    private IEnumerable<AIChoice> ModelChoices()
    {
        var models = State.Models ?? [];
        if (Provider == AskProviderId.Codex)
        {
            yield return new AIChoice("", _strings[StringKey.AIEffortDefault]);
        }
        foreach (var model in models)
        {
            yield return new AIChoice(model.Id, model.DisplayName);
        }
        // The saved model stays selectable while the list loads, or when the CLI no longer lists it.
        if (ModelId.Length > 0 && models.All(model => model.Id != ModelId))
        {
            yield return new AIChoice(ModelId, models.Count == 0 ? ModelId : _strings.Format(StringKey.AIModelNotListed, ModelId));
        }
    }

    private IEnumerable<AIChoice> EffortChoices()
    {
        IReadOnlyList<AskEffort> offered;
        if (ModelInUse is { } model)
        {
            offered = model.Efforts;
            if (offered.Count == 0)
            {
                yield break;
            }
        }
        else
        {
            offered = [];
        }
        if (Effort is null)
        {
            yield return new AIChoice("", _strings[StringKey.AIEffortDefault]);
        }
        foreach (var effort in offered)
        {
            yield return Choice(effort);
        }
        if (Effort is { } saved && !offered.Contains(saved))
        {
            yield return Choice(saved);
        }

        AIChoice Choice(AskEffort effort) => new(effort.RawValue, AskPresentation.EffortName(effort).ToString(_strings.Culture));
    }

    private IEnumerable<AIChoice> WindowChoices()
    {
        var saved = (int)_service.ConversationWindow.TotalMinutes;
        return ConversationMinutes.Append(saved).Distinct().Order().Select(minutes => new AIChoice(
            minutes.ToString(CultureInfo.InvariantCulture),
            minutes switch
            {
                0 => AITexts.Get(AITextKey.ConversationNone, _strings),
                60 => AITexts.Get(AITextKey.ConversationOneHour, _strings),
                _ when minutes % 60 == 0 => AITexts.Get(AITextKey.ConversationHours, _strings, minutes / 60),
                _ => AITexts.Get(AITextKey.ConversationMinutes, _strings, minutes),
            }));
    }

    private void Refresh()
    {
        ClaudePath.Refresh();
        CodexPath.Refresh();
        // Every selection is announced after its list, also when the list is the same.
        RefreshList(ref _models, ModelChoices(), nameof(Models), nameof(SelectedModel));
        RefreshList(ref _efforts, EffortChoices(), nameof(Efforts), nameof(SelectedEffort));
        RefreshList(ref _windows, WindowChoices(), nameof(ConversationWindows), nameof(SelectedConversationWindow));
        RaiseAll(
            nameof(IsEnabled), nameof(SelectedProvider), nameof(StatusKind), nameof(IsCheckingStatus), nameof(StatusText),
            nameof(ProgramPath), nameof(IsLoadingModels), nameof(ShowsModelsError), nameof(ModelDescription), nameof(ShowsEffort),
            nameof(ShowsFastMode), nameof(IsFastMode), nameof(IncludesNote), nameof(ConversationWindowLabel), nameof(ConversationWindowHelp));
        CheckAgainCommand.Refresh();
        ReloadModelsCommand.Refresh();
    }

    private void RefreshList(ref IReadOnlyList<AIChoice> list, IEnumerable<AIChoice> choices, string listName, string selectionName)
    {
        if (Update(ref list, choices))
        {
            Raise(listName);
        }
        Raise(selectionName);
    }

    private void RaiseAll(params ReadOnlySpan<string> names)
    {
        foreach (var name in names)
        {
            Raise(name);
        }
    }

    /// <summary>The texts mark commands as Markdown code; a text block shows them in quotes.</summary>
    private static string Quoted(string text)
    {
        var parts = text.Split('`');
        return string.Concat(parts.Select((part, index) => index == 0 ? part : (index % 2 == 1 ? "“" : "”") + part));
    }
}
