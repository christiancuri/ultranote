using System.Text.Json.Nodes;

namespace UltraNote.Bridge.Tests;

public class PageScriptTests
{
    [Fact]
    public void Fills_in_the_origin_the_handler_and_the_shortcuts()
    {
        var script = PageScript.Build([new AppShortcut("find", "f", Ctrl: true)]);
        Assert.Contains("location.origin !== \"https://editor.ultranote\"", script, StringComparison.Ordinal);
        Assert.Contains("messageHandlers: { ultranote:", script, StringComparison.Ordinal);
        Assert.Contains("""[{"id":"find","key":"f","ctrl":true,"shift":false,"alt":false}]""", script, StringComparison.Ordinal);
        Assert.DoesNotContain("__", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Parses_messages_and_shortcuts()
    {
        Assert.Equal(new PageMessage(3, "{}", null), PageMessage.Parse("""{"id":3,"body":"{}"}"""));
        Assert.Equal(new PageMessage(0, null, "find"), PageMessage.Parse("""{"shortcut":"find"}"""));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("3")]
    [InlineData("\"text\"")]
    [InlineData("[1]")]
    [InlineData("{}")]
    [InlineData("""{"id":1}""")]
    [InlineData("""{"id":"1","body":"{}"}""")]
    [InlineData("""{"id":1,"body":{}}""")]
    [InlineData("""{"shortcut":4}""")]
    [InlineData("not json")]
    public void Refuses_anything_else(string json) => Assert.Null(PageMessage.Parse(json));

    [Fact]
    public void Replies_carry_the_id()
    {
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(PageMessage.Reply(2, "{\"path\":\"a\"}")), JsonNode.Parse("""{"id":2,"reply":"{\"path\":\"a\"}"}""")));
        Assert.Equal("""{"id":2,"reply":null}""", PageMessage.Reply(2, null));
        Assert.Equal("""{"id":2,"error":"no"}""", PageMessage.Rejection(2, "no"));
    }
}

public class NavigationPolicyTests
{
    [Fact]
    public void Navigations_match_the_shared_vectors()
    {
        var vectors = Vectors.Load("navigation");
        foreach (var item in vectors.Items("navigations"))
        {
            var url = (string?)item["url"] is { } text ? Vectors.Url(text) : null;
            var decision = NavigationPolicy.Decide(url, (bool)item["link"]!);
            var name = decision.Action switch
            {
                NavigationAction.Allow => "allow",
                NavigationAction.OpenExternally => "openExternally",
                _ => "cancel",
            };
            Assert.True(name == item.Text("decision"), $"{url}: {name}");
            Assert.Equal(decision.Action == NavigationAction.OpenExternally, decision.Url is not null);
        }

        foreach (var item in vectors.Items("openLink"))
        {
            var url = Vectors.Url(item.Text("url"));
            Assert.True(NavigationPolicy.ExternalUrl(url) is not null == (bool)item["opens"]!, url);
        }
    }

    [Theory]
    [InlineData("https://editor.ultranote:8443/index.html")]
    [InlineData("https://someone@editor.ultranote/index.html")]
    [InlineData("http://editor.ultranote/index.html")]
    [InlineData("https://editor.ultranote.example/index.html")]
    public void Only_the_exact_origin_is_the_editor(string url) =>
        Assert.Equal(NavigationAction.Cancel, NavigationPolicy.Decide(url, isLinkActivation: false).Action);

    [Theory]
    [InlineData(@"C:\Windows\System32\calc.exe")]
    [InlineData(@"\\server\share\a.exe")]
    [InlineData("shell:startup")]
    [InlineData(null)]
    public void Windows_paths_are_never_opened(string? text) => Assert.Null(NavigationPolicy.ExternalUrl(text));
}
