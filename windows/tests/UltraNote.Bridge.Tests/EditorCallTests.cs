using System.Text.Json.Nodes;

namespace UltraNote.Bridge.Tests;

public class EditorCallTests
{
    [Fact]
    public void Calls_match_the_shared_vectors()
    {
        foreach (var item in Vectors.Load("calls").Items("cases"))
        {
            var function = item.Text("function");
            var call = Make(function, item["with"] ?? new JsonObject());
            Assert.Equal(function, call.Function);
            Assert.True(JsonNode.DeepEquals(call.Argument, item["argument"]), $"{function}: {call.Argument?.ToJsonString()}");
            Assert.Equal((bool)item["returnsValue"]!, call.ReturnsValue);
        }
    }

    private static EditorCall Make(string function, JsonNode input) => function switch
    {
        "setNote" => EditorCall.SetNote(input.Text("noteId"), input.Text("markdown")),
        "getMarkdown" => (bool?)input["hold"] == true ? EditorCall.GetMarkdownAndHold : EditorCall.GetMarkdown,
        "releaseHold" => EditorCall.ReleaseHold,
        "getText" => EditorCall.GetText,
        "debugInfo" => EditorCall.DebugInfo,
        "runCommand" => EditorCall.RunCommand(new EditorCommand(input.Text("name"))),
        "setAppearance" => EditorCall.SetAppearance(new EditorAppearance(
            WireNames.Theme(input.Text("theme"))!.Value, (string?)input["accent"], (double?)input["fontSize"], (string?)input["locale"])),
        "renderExport" => EditorCall.RenderExport(input.Text("markdown")),
        "insertImage" => EditorCall.InsertImage(
            input.Text("path"), input["x"] is { } x ? new EditorPoint((double)x, (double)input["y"]!) : null),
        "aiEvent" => EditorCall.SendAIEvent(new AIEvent(
            input.Text("requestId"),
            Enum.Parse<AIEventType>(input.Text("type"), ignoreCase: true),
            (string?)input["text"],
            input["error"] is { } error ? new AIEventError(error.Text("code"), error.Text("message"), (bool)error["canOpenSettings"]!) : null)),
        "setAIState" => EditorCall.SetAIState(new AIState((bool)input["enabled"]!, input.Text("providerName"))),
        _ => throw new ArgumentOutOfRangeException(nameof(function), function, "unknown function"),
    };

    [Fact]
    public void An_expression_calls_the_page_and_keeps_only_contract_results()
    {
        Assert.Equal("window.ultranote.getMarkdown()", EditorCall.GetMarkdown.Expression);
        Assert.Equal("window.ultranote.runCommand(\"bold\")", EditorCall.RunCommand(EditorCommand.Bold).Expression);
        Assert.Equal("window.ultranote.renderExport({\"markdown\":\"a\"}).then(() => null)", EditorCall.RenderExport("a").Expression);
    }

    [Fact]
    public void Note_text_cannot_leave_its_literal()
    {
        const string text = "\"); alert(1); (\"\\ \u2028\u2029 </script> é 😀\n";
        var expression = EditorCall.RenderExport(text).Expression;
        Assert.All(expression, character => Assert.InRange(character, ' ', '~'));
        var literal = expression["window.ultranote.renderExport(".Length..^").then(() => null)".Length];
        Assert.Equal(text, (string?)JsonNode.Parse(literal)!["markdown"]);
    }
}

public class ScriptResultTests
{
    [Fact]
    public void Reads_the_value()
    {
        Assert.Equal("a", (string?)ScriptResult.Parse("""{"result":{"type":"string","value":"a"}}"""));
        Assert.True((bool)ScriptResult.Parse("""{"result":{"type":"boolean","value":true}}""")!);
        Assert.Null(ScriptResult.Parse("""{"result":{"type":"undefined"}}"""));
        Assert.Null(ScriptResult.Parse("""{"result":{"type":"object","subtype":"null","value":null}}"""));
    }

    [Theory]
    [InlineData("""{"result":{},"exceptionDetails":{"text":"Uncaught (in promise)","exception":{"description":"Error: boom\n    at x"}}}""", "Error: boom")]
    [InlineData("""{"result":{},"exceptionDetails":{"text":"Uncaught","exception":{"value":"plain"}}}""", "plain")]
    [InlineData("""{"result":{},"exceptionDetails":{"text":"Uncaught"}}""", "Uncaught")]
    public void Throws_the_first_line_of_an_error(string json, string message) =>
        Assert.Equal(message, Assert.Throws<ScriptException>(() => ScriptResult.Parse(json)).Message);
}
