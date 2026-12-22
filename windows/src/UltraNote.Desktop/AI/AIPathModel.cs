using UltraNote.Agents;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.AI;

/// <summary>
/// The path of one CLI, for a text box with a button. Stored by <see cref="Commit"/> (Enter, or the box losing focus), not with
/// every key.
/// </summary>
public sealed class AIPathModel : ObservableObject
{
    private static readonly string[] Extensions = [".exe", ".cmd"];

    private readonly AskProviderId _provider;
    private readonly AIService _service;
    private readonly Strings _strings;
    private readonly Action _changed;
    private string _stored;
    private string _text;

    internal AIPathModel(AskProviderId provider, AIService service, Strings strings, Func<ProgramRequest, Task<string?>> pickProgram, Action changed)
    {
        _provider = provider;
        _service = service;
        _strings = strings;
        _changed = changed;
        _stored = _text = Stored;
        BrowseCommand = new UiCommand(async () =>
        {
            var title = AITexts.Get(AITextKey.ChooseProgram, _strings, provider.DisplayName());
            if (await pickProgram(new ProgramRequest(provider, title, Extensions)) is { } path)
            {
                Text = path;
                Commit();
            }
        });
    }

    public string Title => _strings[_provider == AskProviderId.Codex ? StringKey.AICodexPath : StringKey.AIClaudePath];

    /// <summary>What the empty box says.</summary>
    public string Placeholder => _strings[StringKey.AIFoundAutomatically];

    public string Text
    {
        get => _text;
        set => Set(ref _text, value ?? "");
    }

    /// <summary>The button beside the box.</summary>
    public UiCommand BrowseCommand { get; }

    private string Stored => _service.Settings.PathOverrideFor(_provider) ?? "";

    /// <summary>Stores what was typed, and checks the CLI again if that is another path. Empty: found automatically.</summary>
    public void Commit()
    {
        var typed = Text.Trim();
        Text = typed;
        if (typed == Stored)
        {
            return;
        }
        var path = typed.Length == 0 ? null : typed; // The search expands ~ and %VARS%, and drops quotes.
        _service.Update(settings => _provider == AskProviderId.Codex ? settings with { CodexPath = path } : settings with { ClaudePath = path });
        _changed();
    }

    internal void Refresh()
    {
        if (Stored != _stored)
        {
            _stored = Stored;
            Text = _stored;
        }
    }

    internal void RaiseTexts()
    {
        Raise(nameof(Title));
        Raise(nameof(Placeholder));
    }
}
