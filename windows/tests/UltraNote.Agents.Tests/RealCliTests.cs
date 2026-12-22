using UltraNote.Agents.Tests.Support;

namespace UltraNote.Agents.Tests;

/// <summary>The user's real CLIs. Both groups stay off unless asked for.</summary>
public sealed class RealCliTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ultranote-real-").FullName;

    private AskProviders Providers => new(new AskProviderOptions { Workspace = new AskWorkspace(_folder) }, clientVersion: "test");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>For a machine with both CLIs installed and nobody logged in. It stops before asking if someone is.</summary>
    [OptInTheory("ULTRANOTE_AGENT_LOGGED_OUT", "it needs both CLIs installed and logged out, and the network.")]
    [InlineData(AskProviderId.Claude, "sonnet")]
    [InlineData(AskProviderId.Codex, "")]
    public async Task Logged_out(AskProviderId id, string model)
    {
        var provider = Providers.Provider(id);
        var status = await provider.GetStatusAsync();
        Assert.True(status is { Installed: true, Version: not null, LoggedIn: false }, status.ToString());
        Assert.Equal(AskError.NotLoggedIn, status.Problem);
        Assert.NotEmpty(await provider.GetModelsAsync());
        var events = await provider.Ask(new AskRequest("Olá", new AskConfiguration(model, AskEffort.Low))).CollectAsync();
        Answers.AssertFailed(AskError.NotLoggedIn, events.Terminal());
        await provider.ShutdownAsync();
    }

    /// <summary>Real model calls on the owner's subscription: a few short turns on the cheapest models.</summary>
    [OptInTheory("ULTRANOTE_AGENT_LIVE", "it makes real model calls with the logged-in CLIs.")]
    [InlineData(AskProviderId.Claude, "haiku")]
    [InlineData(AskProviderId.Codex, "gpt-6-luna")]
    public async Task Live(AskProviderId id, string model)
    {
        var provider = Providers.Provider(id);
        var configuration = new AskConfiguration(model, AskEffort.Low);
        Assert.True((await provider.GetStatusAsync()).LoggedIn);
        Assert.Contains(await provider.GetModelsAsync(), candidate => candidate.Id == model);
        await provider.WarmUpAsync(configuration);

        await AnswerAsync(provider, "Remember this code word for later: KIWI-88. Reply with just: OK", configuration);
        Assert.Contains("KIWI-88", await AnswerAsync(provider, "Reply with only the code word.", configuration), StringComparison.Ordinal);

        AskEvent? last = null;
        await foreach (var item in provider.Ask(new AskRequest("Write a detailed 400-word explanation of how ocean tides work.", configuration)))
        {
            last = item;
            if (item is AskEvent.TextDelta)
            {
                await provider.CancelAsync();
            }
        }
        Assert.IsType<AskEvent.Cancelled>(last);
        Assert.Contains("ready", await AnswerAsync(provider, "Reply with the single word: ready", configuration), StringComparison.OrdinalIgnoreCase);

        var grammar = new NotePrompt("") { Action = NoteAction.Grammar, Selection = "Their are **two** erors in this sentense." };
        var corrected = await AnswerAsync(provider, grammar.Text, configuration);
        Assert.Contains("errors", corrected, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("```", corrected, StringComparison.Ordinal);
        await provider.ShutdownAsync();
    }

    private static async Task<string> AnswerAsync(IAskProvider provider, string prompt, AskConfiguration configuration) =>
        Assert.IsType<AskEvent.Completed>((await provider.Ask(new AskRequest(prompt, configuration)).CollectAsync()).Terminal()).Text;
}
