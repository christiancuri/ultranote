using System.Text.Json.Nodes;
using System.Threading.Channels;
using UltraNote.Agents;
using UltraNote.Bridge;
using UltraNote.Desktop.AI;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests.AI;

/// <summary>A CLI that says what the test tells it to, and answers a cancellation as the real ones do.</summary>
internal sealed class FakeProvider(AskProviderId id) : IAskProvider
{
    public static readonly AskProviderStatus LoggedIn = new(true, "/bin/cli", "1.2.3", true);

    private Channel<AskEvent>? _answer;
    private string _text = "";

    public AskProviderId Id => id;

    /// <summary>Every call, in order.</summary>
    public List<string> Calls { get; } = [];

    public List<AskRequest> Requests { get; } = [];

    public Func<Task<AskProviderStatus>> Status { get; set; } = () => Task.FromResult(LoggedIn);

    public Func<Task<IReadOnlyList<AskModel>>> Models { get; set; } = () => Task.FromResult<IReadOnlyList<AskModel>>([]);

    public Func<Task> Shutdown { get; set; } = () => Task.CompletedTask;

    /// <summary>False: a cancelled answer goes on until the test ends it.</summary>
    public bool EndsWhenCancelled { get; set; } = true;

    public bool IsCancelled { get; private set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public bool IsAsked => _answer is not null;

    public void Say(AskEvent item)
    {
        _text += (item as AskEvent.TextDelta)?.Text;
        var answer = _answer!;
        answer.Writer.TryWrite(item);
        if (item.IsTerminal)
        {
            _answer = null;
            answer.Writer.TryComplete();
        }
    }

    public void Say(string text) => Say(new AskEvent.TextDelta(text));

    public void Break(Exception error) => _answer!.Writer.TryComplete(error);

    public IAsyncEnumerable<AskEvent> Ask(AskRequest request, CancellationToken cancellationToken = default)
    {
        Calls.Add("ask");
        Requests.Add(request);
        var answer = Channel.CreateUnbounded<AskEvent>();
        if (_answer is not null)
        {
            answer.Writer.TryWrite(new AskEvent.Failed(AskError.Busy));
            answer.Writer.TryComplete();
            return answer.Reader.ReadAllAsync(CancellationToken.None);
        }
        _answer = answer;
        _text = "";
        IsCancelled = false;
        cancellationToken.Register(() =>
        {
            IsCancelled = true;
            if (EndsWhenCancelled && _answer == answer)
            {
                Say(new AskEvent.Cancelled(_text));
            }
        });
        return answer.Reader.ReadAllAsync(CancellationToken.None);
    }

    public Task WarmUpAsync(AskConfiguration configuration) => Did($"warm {configuration.Model}");

    public Task CancelAsync() => Did("cancel");

    public Task ResetConversationAsync()
    {
        ExpiresAt = null;
        return Did("reset");
    }

    public Task ShutdownAsync()
    {
        Calls.Add("shutdown");
        if (_answer is not null)
        {
            Say(new AskEvent.Cancelled(_text));
        }
        return Shutdown();
    }

    public Task<DateTimeOffset?> GetConversationExpiresAtAsync() => Task.FromResult(ExpiresAt);

    public Task SetConversationWindowAsync(TimeSpan window) => Did($"window {window.TotalMinutes}");

    public Task<AskProviderStatus> GetStatusAsync()
    {
        Calls.Add("status");
        return Status();
    }

    public Task<IReadOnlyList<AskModel>> GetModelsAsync()
    {
        Calls.Add("models");
        return Models();
    }

    private Task Did(string call)
    {
        Calls.Add(call);
        return Task.CompletedTask;
    }
}

internal sealed class FakeProviders : IAIProviders
{
    public FakeProvider Claude { get; } = new(AskProviderId.Claude);

    public FakeProvider Codex { get; } = new(AskProviderId.Codex);

    public (string? Claude, string? Codex) Paths { get; private set; }

    public int Searches { get; private set; }

    public IAskProvider Provider(AskProviderId id) => id == AskProviderId.Codex ? Codex : Claude;

    public void ApplyPaths(AISettings settings) => Paths = (settings.ClaudePath, settings.CodexPath);

    public void SearchAgain() => Searches++;
}

internal sealed class FakePage : IAIPage
{
    public List<AIEvent> Events { get; } = [];

    public List<AIState> States { get; } = [];

    /// <summary>What the page does with an event before it takes the next one.</summary>
    public Func<Task> Work { get; set; } = () => Task.CompletedTask;

    public Task SetAIStateAsync(AIState state)
    {
        States.Add(state);
        return Work();
    }

    public Task SendAIEventAsync(AIEvent aiEvent)
    {
        Events.Add(aiEvent);
        return Work();
    }

    /// <summary>The events of a request as <c>type:text</c>.</summary>
    public string[] Of(string requestId) =>
        [.. Events.Where(item => item.RequestId == requestId).Select(item => $"{item.Type}:{item.Error?.Code ?? item.Text}".TrimEnd(':'))];
}

internal sealed class MemoryStore(string? json = null) : IAISettingsStore
{
    public JsonNode? Stored { get; private set; } = json is null ? null : JsonNode.Parse(json);

    public int Saves { get; private set; }

    public JsonNode? Load() => Stored;

    public void Save(JsonObject settings)
    {
        Saves++;
        Stored = settings;
    }
}

/// <summary>Ask AI over two fake CLIs and a fake page.</summary>
internal sealed class AIApp
{
    public AIApp(string? settings = null, LanguageChoice language = LanguageChoice.English)
    {
        Store = new MemoryStore(settings);
        Strings = new Strings(language);
        Model = new AskAIModel(new AskAIServices(Page, Providers, Store, Strings, request =>
        {
            Picked = request;
            return Task.FromResult(PickedPath);
        }, Time));
    }

    public ManualTime Time { get; } = new();

    public FakeProviders Providers { get; } = new();

    public FakePage Page { get; } = new();

    public MemoryStore Store { get; }

    public Strings Strings { get; }

    public AskAIModel Model { get; }

    public ProgramRequest? Picked { get; private set; }

    public string? PickedPath { get; set; }

    public FakeProvider Claude => Providers.Claude;

    public FakeProvider Codex => Providers.Codex;

    public static void Run(Func<AIApp, Task> test, string? settings = null, LanguageChoice language = LanguageChoice.English) =>
        UiThread.Run(() => test(new AIApp(settings, language)));

    /// <summary>Asks and waits until the CLI has the question.</summary>
    public async Task AskAsync(string requestId, bool followUp = false, FakeProvider? provider = null)
    {
        var asked = (provider ?? Claude).Requests.Count;
        Model.Runner.Ask(Question(requestId, followUp));
        await UiThread.Until(() => (provider ?? Claude).Requests.Count > asked);
    }

    public static AIAskMessage Question(string requestId, bool followUp = false) =>
        new(requestId, "Why?") { Note = "the note", FollowUp = followUp };

    /// <summary>Waits until the page has this many events, then lets anything else that is on its way arrive too.</summary>
    public async Task EventsAsync(int count)
    {
        await UiThread.Until(() => Page.Events.Count >= count);
        await SettleAsync();
        Assert.Equal(count, Page.Events.Count);
    }

    public static async Task SettleAsync()
    {
        for (var turn = 0; turn < 5; turn++)
        {
            await Task.Delay(2);
        }
    }

    public void Interval() => Time.Advance(AnswerDelivery.Interval);
}
