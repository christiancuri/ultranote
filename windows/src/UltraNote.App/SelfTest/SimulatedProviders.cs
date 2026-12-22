using System.Runtime.CompilerServices;
using UltraNote.Agents;
using UltraNote.Desktop.AI;

namespace UltraNote.App.SelfTest;

/// <summary><c>--simulate-ai</c>: answers without a CLI, to look at streaming, cancelling and closing in the real page.</summary>
internal sealed class SimulatedProviders(string how) : IAIProviders
{
    private readonly SimulatedProvider _claude = new(AskProviderId.Claude, how), _codex = new(AskProviderId.Codex, how);

    public IAskProvider Provider(AskProviderId id) => id == AskProviderId.Codex ? _codex : _claude;

    public void ApplyPaths(AISettings settings)
    {
    }

    public void SearchAgain()
    {
    }
}

internal sealed class SimulatedProvider(AskProviderId id, string how) : IAskProvider
{
    private DateTimeOffset? _expires;
    private int _questions;

    public AskProviderId Id => id;

    public Task WarmUpAsync(AskConfiguration configuration) => Task.CompletedTask;

    public async IAsyncEnumerable<AskEvent> Ask(AskRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var words = $"Answer number {++_questions} of the simulated CLI. ".Split(' ')
            .Concat(string.Concat(Enumerable.Repeat("It writes **some** words, one after the other, as a model would. ", 8)).Split(' ')).ToList();
        var text = "";
        yield return new AskEvent.Thinking();
        for (var index = -1; index < words.Count; index++)
        {
            if (!await PauseAsync(index < 0 ? 800 : how == "slow" ? 400 : 40, cancellationToken))
            {
                yield return new AskEvent.Cancelled(text);
                yield break;
            }

            if (index >= 0)
            {
                text += words[index] + " ";
                yield return new AskEvent.TextDelta(words[index] + " ");
            }
        }

        _expires = DateTimeOffset.UtcNow.AddMinutes(30);
        yield return new AskEvent.Completed(text.Trim());
    }

    public Task CancelAsync() => Task.CompletedTask;

    public Task ResetConversationAsync()
    {
        _expires = null;
        _questions = 0;
        return Task.CompletedTask;
    }

    public Task ShutdownAsync() => Task.CompletedTask;

    public Task<DateTimeOffset?> GetConversationExpiresAtAsync() => Task.FromResult(_expires);

    public Task SetConversationWindowAsync(TimeSpan window) => Task.CompletedTask;

    public async Task<AskProviderStatus> GetStatusAsync()
    {
        await Task.Delay(700);
        return new AskProviderStatus(true, @"C:\Tools\" + id.ToId() + ".exe", "1.2.3", true);
    }

    public async Task<IReadOnlyList<AskModel>> GetModelsAsync()
    {
        await Task.Delay(700);
        return
        [
            new AskModel("sonnet", "Sonnet")
            {
                Description = "Simulated: good for most notes.", Efforts = [AskEffort.Low, AskEffort.Medium, AskEffort.High], SupportsFast = true, IsDefault = true,
            },
            new AskModel("haiku", "Haiku") { Description = "Simulated: fast, without effort levels." },
        ];
    }

    private static async Task<bool> PauseAsync(int milliseconds, CancellationToken cancelled)
    {
        try
        {
            await Task.Delay(milliseconds, cancelled);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
