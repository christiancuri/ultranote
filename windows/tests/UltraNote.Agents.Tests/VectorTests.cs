using System.Text;
using System.Text.Json;
using UltraNote.Agents.Tests.Support;

namespace UltraNote.Agents.Tests;

/// <summary>The cases in <c>shared/vectors/agents</c>, also read by the Swift tests.</summary>
public class VectorTests
{
    private static readonly Dictionary<(string File, string Section), Func<JsonValue, JsonValue?>> Sections = new()
    {
        [("claude-wire", "messages")] = item => ClaudeParser.Parse(Line(item)).Vector(),
        [("claude-wire", "models")] = item => ClaudeParser.Parse(Line(item)) is ClaudeMessage.ControlResponse { Response: { } response }
            ? JsonValue.Array(ClaudeParser.Models(response).Select(model => model.Vector()))
            : JsonValue.Null,
        [("claude-wire", "errors")] = ClaudeError,
        [("claude-wire", "arguments")] = item => Vectors.Texts(ClaudeWire.Arguments(item["model"]!.StringValue!, Effort(item), "PROMPT")),
        [("claude-wire", "requests")] = item => ClaudeRequest(item["name"]!.StringValue!, item["value"]?.StringValue ?? ""),
        [("codex-wire", "messages")] = item => CodexParser.Parse(Line(item)).Vector(),
        [("codex-wire", "models")] = CodexModels,
        [("codex-wire", "errors")] = CodexError,
        [("codex-wire", "arguments")] = item => Vectors.Texts(CodexWire.Arguments(item["mcpServers"]!.ArrayValue!.Select(name => name.StringValue!))),
        [("codex-wire", "requests")] = CodexRequest,
        [("codex-wire", "configs")] = item => Vectors.Texts(CodexConfig.McpServerNames(item["toml"]!.StringValue!)),
        [("prompts", "system")] = _ => SystemPrompt.Text,
        [("prompts", "cases")] = item => new NotePrompt(item["instruction"]!.StringValue!)
        {
            Action = NoteActions.FromId(item["action"]?.StringValue),
            Language = item["language"]?.StringValue,
            Selection = item["selection"]?.StringValue,
            Note = item["note"]?.StringValue,
            FollowUp = item["followUp"]?.BoolValue ?? false,
        }.Text,
        [("answer-cleanup", "cases")] = item => AnswerCleanup.Clean(item["input"]!.StringValue!),
        [("settings", "cases")] = Settings,
    };

    public static TheoryData<string, string, int, string> Cases()
    {
        var data = new TheoryData<string, string, int, string>();
        foreach (var (file, section) in Sections.Keys)
        {
            var cases = Vectors.Cases(file, section);
            for (var index = 0; index < cases.Count; index++)
            {
                data.Add(file, section, index, cases[index]["name"]!.StringValue!);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Matches_the_Swift_engine(string file, string section, int index, string name)
    {
        var item = Vectors.Cases(file, section)[index];
        Assert.Equal(name, item["name"]!.StringValue);
        Assert.Equal(item["expected"]!.ToString(), Sections[(file, section)](item)!.ToString());
    }

    [Theory]
    [InlineData("claude-wire")]
    [InlineData("codex-wire")]
    [InlineData("prompts")]
    [InlineData("answer-cleanup")]
    [InlineData("settings")]
    public void Every_section_is_read_and_has_cases(string file)
    {
        var sections = Vectors.Load(file).ObjectValue!.Where(member => member.Value.ArrayValue is not null).ToArray();
        Assert.All(sections, section => Assert.True(Sections.ContainsKey((file, section.Key)) && section.Value.ArrayValue!.Count > 0));
        Assert.Equal(Sections.Keys.Count(key => key.File == file), sections.Length);
    }

    private static byte[] Line(JsonValue item) => Encoding.UTF8.GetBytes(item["line"]!.StringValue!);

    private static IEnumerable<byte[]> Lines(JsonValue item) => item["lines"]!.ArrayValue!.Select(line => Encoding.UTF8.GetBytes(line.StringValue!));

    private static AskEffort? Effort(JsonValue item) => item["effort"]?.StringValue is { } raw ? new AskEffort(raw) : null;

    private static JsonValue? ClaudeError(JsonValue item)
    {
        string? code = null;
        ClaudeRateLimit? limit = null;
        foreach (var message in Lines(item).Select(line => ClaudeParser.Parse(line)))
        {
            switch (message)
            {
                case ClaudeMessage.AssistantError error:
                    code = error.Code;
                    break;
                case ClaudeMessage.RateLimit rateLimit:
                    limit = rateLimit.Limit;
                    break;
                case ClaudeMessage.Result result:
                    return ClaudeParser.Error(result.Value, code, limit).Vector();
            }
        }
        return null;
    }

    private static JsonValue? ClaudeRequest(string name, string value) => name switch
    {
        "userTurn" => ClaudeWire.UserTurn(value),
        "initialize" => ClaudeWire.Initialize("un-1"),
        "interrupt" => ClaudeWire.Interrupt("un-1"),
        "setModel" => ClaudeWire.SetModel("un-1", value),
        "setEffort" => ClaudeWire.SetEffort("un-1", new AskEffort(value)),
        _ => null,
    };

    private static JsonValue? CodexModels(JsonValue item)
    {
        var (models, cursor) = CodexParser.Models(((CodexMessage.Response)CodexParser.Parse(Line(item))).Result!);
        return Vectors.Members(("models", JsonValue.Array(models.Select(model => model.Vector()))), ("nextCursor", Vectors.Text(cursor)));
    }

    private static JsonValue? CodexError(JsonValue item)
    {
        CodexRateLimits? limits = null;
        foreach (var message in Lines(item).Select(line => CodexParser.Parse(line)))
        {
            switch (message)
            {
                case CodexMessage.RateLimits rateLimits:
                    limits = rateLimits.Limits;
                    break;
                case CodexMessage.TurnCompleted turn:
                    return CodexParser.ToAskError(turn.Error, limits).Vector();
            }
        }
        return null;
    }

    private static JsonValue? CodexRequest(JsonValue item)
    {
        var value = item["value"]?.StringValue;
        var configuration = new AskConfiguration("m", Effort(item), item["fast"]?.BoolValue ?? false);
        return item["request"]!.StringValue switch
        {
            "initialize" => CodexWire.Initialize(1, value!),
            "initialized" => CodexWire.Initialized,
            "threadStart" => CodexWire.ThreadStart(1, "m", configuration.Effort, value!, "BASE"),
            "turnStart" => CodexWire.TurnStart(1, "t", value!, configuration),
            "turnInterrupt" => CodexWire.TurnInterrupt(1, "t", "u"),
            "threadUnsubscribe" => CodexWire.ThreadUnsubscribe(1, "t"),
            "modelList" => CodexWire.ModelList(1, value),
            "decline" => CodexWire.DeclineServerRequest(value!),
            _ => null,
        };
    }

    private static JsonValue? Settings(JsonValue item)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<AISettings>(item["json"]!.StringValue!);
            return settings is null ? JsonValue.Null : JsonValue.Parse(JsonSerializer.Serialize(settings));
        }
        catch (JsonException)
        {
            return JsonValue.Null;
        }
    }
}
