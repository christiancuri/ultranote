using System.Globalization;
using System.Text.RegularExpressions;

namespace UltraNote.Agents.Tests;

public partial class PresentationTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    private static readonly AskError[] Errors =
    [
        AskError.NotInstalled, AskError.InstallationIncomplete, AskError.NotLoggedIn, AskError.UsageLimit(null), AskError.ModelUnavailable,
        AskError.TimedOut, AskError.ProcessExited, AskError.EmptyAnswer, AskError.Busy, AskError.Other("x"),
    ];

    [Fact]
    public void Error_codes()
    {
        Assert.Equal(
            [
                "notInstalled", "installationIncomplete", "notLoggedIn", "usageLimit", "modelUnavailable",
                "timedOut", "processExited", "emptyAnswer", "busy", "other",
            ],
            Errors.Select(error => error.Code));
        Assert.Equal(
            [AskErrorKind.NotInstalled, AskErrorKind.InstallationIncomplete, AskErrorKind.NotLoggedIn, AskErrorKind.ModelUnavailable],
            Errors.Where(error => error.CanOpenSettings).Select(error => error.Kind));
    }

    [Fact]
    public void Every_text_exists_in_both_languages_with_the_same_arguments()
    {
        Assert.Equal(AskTexts.English.Keys.Order(), AskTexts.Portuguese.Keys.Order());
        Assert.All(AskTexts.English, text => Assert.Equal(
            Placeholders().Matches(text.Value).Select(match => match.Value).Order(),
            Placeholders().Matches(AskTexts.Portuguese[text.Key]).Select(match => match.Value).Order()));
    }

    [Fact]
    public void Every_error_has_a_text()
    {
        foreach (var provider in Enum.GetValues<AskProviderId>())
        {
            Assert.All(Errors, error => Assert.NotEmpty(AskPresentation.Message(error, provider, Now).ToString(Portuguese)));
        }
        Assert.Equal(
            "Codex is not installed on this computer. Install it, or set its path in Settings.",
            AskPresentation.Message(AskError.NotInstalled, AskProviderId.Codex, Now).ToString(English));
        Assert.Equal(
            "Você não está conectado ao Claude Code. Faça login e tente de novo.",
            AskPresentation.Message(AskError.NotLoggedIn, AskProviderId.Claude, Now).ToString(Portuguese));
        Assert.Equal("boom {0}", AskPresentation.Message(AskError.Other(" boom {0}\n"), AskProviderId.Claude, Now).ToString(English));
        Assert.Equal("The request failed. Try again.", AskPresentation.Message(AskError.Other(" "), AskProviderId.Claude, Now).ToString(English));
    }

    [Fact]
    public void A_usage_limit_says_when_it_resets_only_if_that_is_ahead()
    {
        var resetsAt = Now.AddHours(1);
        var time = resetsAt.ToLocalTime().ToString("t", Portuguese);
        Assert.Equal(
            $"Limite de uso do Codex atingido. Ele volta às {time}.",
            AskPresentation.Message(AskError.UsageLimit(resetsAt), AskProviderId.Codex, Now).ToString(Portuguese));
        Assert.Equal("AskErrorUsageLimit", AskPresentation.Message(AskError.UsageLimit(Now), AskProviderId.Codex, Now).Key);
        Assert.Equal("AskErrorUsageLimit", AskPresentation.Message(AskError.UsageLimit(null), AskProviderId.Codex, Now).Key);
    }

    [Fact]
    public void Status_lines()
    {
        static string Line(AskProviderStatus status, AskProviderId provider = AskProviderId.Claude)
        {
            var (text, isProblem) = AskPresentation.StatusLine(status, provider);
            return $"{isProblem}: {text.ToString(English)}";
        }
        Assert.Equal("True: Install Claude Code, then check again", Line(AskProviderStatus.NotInstalled));
        Assert.StartsWith("True: Reinstall Claude Code", Line(new AskProviderStatus(false, InstallationIncomplete: true)), StringComparison.Ordinal);
        Assert.Equal("True: Run `claude` in Terminal and log in", Line(new AskProviderStatus(true, LoggedIn: false)));
        Assert.Equal("True: Run `codex login` in Terminal", Line(new AskProviderStatus(true, LoggedIn: false), AskProviderId.Codex));
        Assert.Equal("False: Codex 0.1 · logged in", Line(new AskProviderStatus(true, Version: "0.1", LoggedIn: true), AskProviderId.Codex));
        Assert.Equal("False: Claude Code · login not confirmed", Line(new AskProviderStatus(true)));
    }

    [Fact]
    public void Status_problem()
    {
        Assert.Equal(AskError.NotInstalled, AskProviderStatus.NotInstalled.Problem);
        Assert.Equal(AskError.InstallationIncomplete, new AskProviderStatus(false, InstallationIncomplete: true).Problem);
        Assert.Equal(AskError.NotLoggedIn, new AskProviderStatus(true, LoggedIn: false).Problem);
        Assert.Null(new AskProviderStatus(true).Problem);
    }

    [Fact]
    public void Effort_names()
    {
        Assert.Equal("Extra alto", AskPresentation.EffortName(AskEffort.ExtraHigh).ToString(Portuguese));
        Assert.Equal("Ultra", AskPresentation.EffortName(new AskEffort("ultra")).ToString(Portuguese));
        Assert.Equal(("Extra high", "Low", ""), (AskEffort.ExtraHigh.DisplayName, AskEffort.Low.DisplayName, default(AskEffort).DisplayName));
    }

    [Fact]
    public void Keeping_an_effort_falls_back()
    {
        var model = new AskModel("m", "M") { Efforts = [AskEffort.Low, AskEffort.Medium, AskEffort.High], DefaultEffort = AskEffort.Medium };
        Assert.Equal(AskEffort.High, model.EffortKeeping(AskEffort.High));
        Assert.Equal(AskEffort.Medium, model.EffortKeeping(AskEffort.Max));
        Assert.Equal(AskEffort.Medium, model.EffortKeeping(null));
        var noDefault = new AskModel("m", "M") { Efforts = [AskEffort.Low, AskEffort.High], DefaultEffort = AskEffort.Max };
        Assert.Equal(AskEffort.Low, noDefault.EffortKeeping(AskEffort.ExtraHigh));
        Assert.Null(new AskModel("m", "M").EffortKeeping(AskEffort.High));
    }

    [Fact]
    public void Every_action_has_the_id_the_editor_sends()
    {
        string[] ids = ["improve", "grammar", "shorter", "longer", "summarize", "translate", "explain", "continue", "brainstorm", "outline"];
        Assert.Equal(ids, Enum.GetValues<NoteAction>().Select(action => action.ToId()));
        Assert.Equal(NoteAction.Continue, NoteActions.FromId("continue"));
        Assert.Null(NoteActions.FromId("Continue"));
        Assert.Null(NoteActions.FromId(null));
    }

    [GeneratedRegex(@"\{\d[^}]*\}")]
    private static partial Regex Placeholders();
}
