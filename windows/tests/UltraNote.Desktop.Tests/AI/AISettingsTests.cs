using System.Text.RegularExpressions;
using UltraNote.Agents;
using UltraNote.Desktop.AI;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests.AI;

public sealed partial class AISettingsTests
{
    private static readonly AskModel[] CodexModels =
    [
        new("big", "Big") { Efforts = [AskEffort.Low, AskEffort.High, new("ultra")], DefaultEffort = AskEffort.High, SupportsFast = true, IsDefault = true, Description = "The big one" },
        new("small", "Small") { Efforts = [AskEffort.Medium], DefaultEffort = AskEffort.Medium },
        new("plain", "Plain"),
    ];

    public static TheoryData<AITextKey> Keys => [.. Enum.GetValues<AITextKey>()];

    private static void Run(Func<AIApp, AISettingsModel, Task> test, string? settings = null) => AIApp.Run(app =>
    {
        app.Codex.Models = () => Task.FromResult<IReadOnlyList<AskModel>>(CodexModels);
        return test(app, app.Model.Settings);
    }, settings);

    private static string[] Texts(IEnumerable<AIChoice> choices) => [.. choices.Select(choice => choice.Text)];

    private static AIChoice Pick(IEnumerable<AIChoice> choices, string id) => choices.Single(choice => choice.Id == id);

    [Theory]
    [MemberData(nameof(Keys))]
    public void Every_text_exists_in_both_languages_with_the_same_placeholders(AITextKey key)
    {
        var english = AITexts.For(key, UiLanguage.English);
        var portuguese = AITexts.For(key, UiLanguage.PortugueseBrazil);
        Assert.False(string.IsNullOrWhiteSpace(english));
        Assert.False(string.IsNullOrWhiteSpace(portuguese));
        Assert.NotEqual(english, portuguese);
        Assert.Equal(Placeholders(english), Placeholders(portuguese));
        Assert.DoesNotMatch(@"\bMac\b|Finder|[⌘⌥⇧]|Ajustes", english + portuguese);
    }

    [Fact]
    public void Defaults_are_the_ones_of_the_Mac() => Run((app, settings) =>
    {
        Assert.True(settings.IsEnabled);
        Assert.True(settings.IncludesNote);
        Assert.Equal(["Claude Code", "Codex"], Texts(settings.Providers));
        Assert.Equal(("claude", "sonnet", "low", "30"), (settings.SelectedProvider!.Id, settings.SelectedModel!.Id, settings.SelectedEffort!.Id, settings.SelectedConversationWindow!.Id));
        Assert.Equal(["Don't remember", "5 minutes", "15 minutes", "30 minutes", "1 hour", "2 hours"], Texts(settings.ConversationWindows));
        Assert.Equal((AIStatusKind.Unknown, "Not checked yet"), (settings.StatusKind, settings.StatusText));
        Assert.Equal(0, app.Store.Saves);
        Assert.Empty(app.Claude.Calls);
        return Task.CompletedTask;
    });

    [Fact]
    public void Opening_the_page_checks_the_cli_and_reads_its_models_once() => Run(async (app, settings) =>
    {
        var status = new TaskCompletionSource<AskProviderStatus>();
        app.Codex.Status = () => status.Task;
        var opening = settings.OpenAsync();
        Assert.Equal((AIStatusKind.Checking, "Checking Codex…"), (settings.StatusKind, settings.StatusText));
        Assert.False(settings.CheckAgainCommand.CanRun);
        status.SetResult(FakeProvider.LoggedIn);
        await opening;
        Assert.Equal((AIStatusKind.Fine, "Codex 1.2.3 · logged in", "/bin/cli"), (settings.StatusKind, settings.StatusText, settings.ProgramPath));
        Assert.Equal(["Default", "Big", "Small", "Plain"], Texts(settings.Models));
        Assert.Equal(("", "The big one"), (settings.SelectedModel!.Id, settings.ModelDescription));
        Assert.Equal(["Low", "High", "Ultra"], Texts(settings.Efforts));
        Assert.True(settings.ShowsFastMode);
        await settings.OpenAsync();
        Assert.Equal(["status", "models"], app.Codex.Calls);
        await settings.CheckAgainCommand.RunAsync();
        Assert.Equal(["status", "models", "status"], app.Codex.Calls);
        Assert.Equal(2, app.Providers.Searches); // A CLI installed since is found.
    }, """{"provider": "codex"}""");

    [Fact]
    public void A_problem_says_what_to_do() => Run(async (app, settings) =>
    {
        app.Claude.Status = () => Task.FromResult(FakeProvider.LoggedIn with { LoggedIn = false });
        await settings.OpenAsync();
        Assert.Equal((AIStatusKind.Problem, "Run “claude” in Terminal and log in"), (settings.StatusKind, settings.StatusText));
        Assert.Equal(["status"], app.Claude.Calls);
        app.Claude.Status = () => throw new IOException("x");
        await settings.CheckAgainCommand.RunAsync();
        Assert.Equal((AIStatusKind.Problem, "Claude Code could not be checked. Try again."), (settings.StatusKind, settings.StatusText));
    });

    [Fact]
    public void Models_that_cannot_be_read_can_be_tried_again() => Run(async (app, settings) =>
    {
        app.Codex.Models = () => throw new AskException(AskError.TimedOut);
        await settings.OpenAsync();
        Assert.True(settings.ShowsModelsError);
        app.Codex.Models = () => Task.FromResult<IReadOnlyList<AskModel>>(CodexModels);
        await settings.ReloadModelsCommand.RunAsync();
        Assert.False(settings.ShowsModelsError);
        Assert.Equal(4, settings.Models.Count);
    }, """{"provider": "codex"}""");

    [Fact]
    public void Effort_and_fast_mode_follow_the_model() => Run(async (app, settings) =>
    {
        await settings.OpenAsync();
        settings.IsFastMode = true;
        settings.SelectedEffort = Pick(settings.Efforts, "ultra");
        settings.SelectedModel = Pick(settings.Models, "small");
        Assert.Equal(new AskConfiguration("small", AskEffort.Medium), app.Model.Service.Settings.Configuration);
        Assert.False(settings.ShowsFastMode);
        settings.SelectedModel = Pick(settings.Models, "plain");
        Assert.False(settings.ShowsEffort);
        Assert.Null(app.Model.Service.Settings.CodexEffort);
        settings.SelectedModel = Pick(settings.Models, "");
        Assert.Equal(new AskConfiguration("", AskEffort.High), app.Model.Service.Settings.Configuration);
    }, """{"provider": "codex"}""");

    [Fact]
    public void A_box_that_empties_itself_changes_nothing() => Run((app, settings) =>
    {
        settings.SelectedProvider = null;
        settings.SelectedModel = null;
        settings.SelectedEffort = null;
        settings.SelectedConversationWindow = null;
        Assert.Equal(AISettings.Defaults, app.Model.Service.Settings);
        Assert.Equal(0, app.Store.Saves);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_list_is_announced_before_its_selection_and_only_when_it_changed() => Run(async (_, settings) =>
    {
        await settings.OpenAsync();
        List<string?> raised = [];
        settings.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        settings.IncludesNote = false;
        Assert.DoesNotContain(nameof(settings.Models), raised);
        raised.Clear();
        settings.SelectedProvider = Pick(settings.Providers, "claude");
        Assert.True(raised.IndexOf(nameof(settings.Models)) >= 0);
        Assert.True(raised.IndexOf(nameof(settings.Models)) < raised.IndexOf(nameof(settings.SelectedModel)));
        await UiThread.Until(() => settings.StatusKind == AIStatusKind.Fine);
    }, """{"provider": "codex"}""");

    [Fact]
    public void Values_from_the_future_stay_until_that_setting_changes() => Run(async (app, settings) =>
    {
        Assert.Equal(("codex", "gpt-99", "cosmic", "45"), (settings.SelectedProvider!.Id, settings.SelectedModel!.Id, settings.SelectedEffort!.Id, settings.SelectedConversationWindow!.Id));
        await settings.OpenAsync();
        Assert.Equal("gpt-99 (not listed)", settings.SelectedModel!.Text);
        settings.IncludesNote = false;
        var stored = app.Store.Stored!.AsObject();
        Assert.Equal("""{"a":1}""", stored["later"]!.ToJsonString());
        Assert.Equal("cosmic", stored["codexEffort"]!.GetValue<string>());
        Assert.Equal(7, stored["claudeModel"]!.GetValue<int>());
        Assert.False(stored["includeNote"]!.GetValue<bool>());
        app.Model.Service.Update(value => value with { ClaudeModel = "opus" });
        Assert.Equal("opus", app.Store.Stored!["claudeModel"]!.GetValue<string>());
    }, """{"provider": "codex", "codexModel": "gpt-99", "codexEffort": "cosmic", "claudeModel": 7, "conversationWindowMinutes": 45, "later": {"a": 1}}""");

    [Theory]
    [InlineData("[1]")]
    [InlineData("\"x\"")]
    [InlineData("""{"provider": "gemini", "enabled": "yes", "conversationWindowMinutes": -3}""")]
    [InlineData("""{"conversationWindowMinutes": "long", "claudePath": 3}""")]
    public void Bad_settings_are_the_defaults(string json) => Run((app, settings) =>
    {
        Assert.Equal(AISettings.Defaults, app.Model.Service.Settings);
        Assert.Equal("30", settings.SelectedConversationWindow!.Id);
        settings.IncludesNote = false;
        Assert.False(app.Store.Stored!["includeNote"]!.GetValue<bool>());
        return Task.CompletedTask;
    }, json);

    [Fact]
    public void The_conversation_window_reaches_both_clis() => Run(async (app, settings) =>
    {
        await AIApp.SettleAsync();
        Assert.Equal(["window 5"], app.Codex.Calls);
        settings.SelectedConversationWindow = Pick(settings.ConversationWindows, "0");
        await AIApp.SettleAsync();
        Assert.Equal(["window 5", "window 0"], app.Claude.Calls);
        Assert.Equal(0, app.Store.Stored!["conversationWindowMinutes"]!.GetValue<int>());
    }, """{"conversationWindowMinutes": 5}""");

    [Fact]
    public void A_path_is_stored_when_the_box_is_left_and_the_cli_checked_again() => Run(async (app, settings) =>
    {
        var old = new TaskCompletionSource<AskProviderStatus>();
        app.Claude.Status = () => old.Task;
        _ = settings.OpenAsync();
        settings.ClaudePath.Text = "  /new/claude ";
        Assert.Equal(0, app.Store.Saves);
        app.Claude.Status = () => Task.FromResult(FakeProvider.LoggedIn with { Version = "2.0" });
        settings.ClaudePath.Commit();
        settings.ClaudePath.Commit();
        Assert.Equal(("/new/claude", null), app.Providers.Paths);
        Assert.Equal("/new/claude", app.Store.Stored!["claudePath"]!.GetValue<string>());
        await UiThread.Until(() => settings.StatusKind == AIStatusKind.Fine);
        old.SetResult(AskProviderStatus.NotInstalled); // About the old path.
        await AIApp.SettleAsync();
        Assert.Equal("Claude Code 2.0 · logged in", settings.StatusText);
        Assert.Equal(1, app.Claude.Calls.Count(call => call == "shutdown")); // The old program must not go on answering.

        settings.ClaudePath.Text = "";
        settings.Close();
        Assert.Null(app.Model.Service.Settings.ClaudePath);
        Assert.False(app.Store.Stored!.AsObject().ContainsKey("claudePath"));
    });

    [Fact]
    public void The_button_picks_a_program() => Run(async (app, settings) =>
    {
        await settings.CodexPath.BrowseCommand.RunAsync(); // Cancelled.
        Assert.Equal("", settings.CodexPath.Text);
        app.PickedPath = "/x/codex.exe";
        await settings.CodexPath.BrowseCommand.RunAsync();
        Assert.Equal("Choose the Codex program", app.Picked!.Title);
        Assert.Equal([".exe", ".cmd"], app.Picked.Extensions);
        Assert.Equal(("/x/codex.exe", "/x/codex.exe"), (settings.CodexPath.Text, app.Model.Service.Settings.CodexPath));
    });

    [Fact]
    public void A_new_language_reaches_every_text() => Run((app, settings) =>
    {
        List<string?> raised = [];
        settings.CodexPath.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        app.Strings.Apply(LanguageChoice.PortugueseBrazil);
        Assert.Equal("Ainda não verificado", settings.StatusText);
        Assert.Equal("Baixo", settings.SelectedEffort!.Text);
        Assert.Equal("30 minutos", settings.SelectedConversationWindow!.Text);
        Assert.Equal("Caminho do Codex", settings.CodexPath.Title);
        Assert.Contains(nameof(AIPathModel.Title), raised);
        return Task.CompletedTask;
    });

    private static string[] Placeholders(string text) => [.. Placeholder().Matches(text).Select(match => match.Value).Order(StringComparer.Ordinal)];

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex Placeholder();
}
