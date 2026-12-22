using UltraNote.Agents.Tests.Support;

namespace UltraNote.Agents.Tests;

/// <summary>The conversation window, the workspace, the child environment and the locator's cache.</summary>
public class StateTests
{
    [Fact]
    public void Conversation_window()
    {
        var start = DateTimeOffset.FromUnixTimeSeconds(1000);
        var window = new ConversationWindow(TimeSpan.FromSeconds(300));
        Assert.False(window.NeedsFreshConversation(start), "nothing asked yet");
        Assert.Null(window.ExpiresAt);
        window.RecordQuestion(start);
        Assert.False(window.NeedsFreshConversation(start.AddSeconds(10)), "a retry right after a cancel continues");
        Assert.True(window.NeedsFreshConversation(start.AddSeconds(300)), "unanswered and expired");
        Assert.Null(window.ExpiresAt);
        window.RecordAnswer(start);
        Assert.Equal(start.AddSeconds(300), window.ExpiresAt);
        Assert.False(window.NeedsFreshConversation(start.AddSeconds(299.9)));
        Assert.True(window.NeedsFreshConversation(start.AddSeconds(300)));
        window.Reset();
        Assert.Equal(0, window.Turns);
        Assert.Null(window.ExpiresAt);

        var disabled = new ConversationWindow(TimeSpan.Zero);
        disabled.RecordQuestion(start);
        disabled.RecordAnswer(start);
        Assert.Null(disabled.ExpiresAt);
        Assert.True(disabled.NeedsFreshConversation(start));
        Assert.Equal(TimeSpan.Zero, new ConversationWindow(TimeSpan.FromSeconds(-5)).Duration);
    }

    [Fact]
    public void Workspace_is_created_outside_the_install_folder()
    {
        var root = Directory.CreateTempSubdirectory("ultranote-ws-").FullName;
        var workspace = new AskWorkspace(Path.Combine(root, "a", "AIWorkspace"));
        workspace.Prepare();
        workspace.Prepare();
        Assert.True(Directory.Exists(workspace.Directory));
        Directory.Delete(root, recursive: true);
        Assert.EndsWith(Path.Combine("UltraNote Data", "AIWorkspace"), AskWorkspace.Standard.Directory, StringComparison.Ordinal);
    }

    [Fact]
    public void Codex_config_path()
    {
        Assert.Equal(Path.Combine("home", ".codex", "config.toml"), CodexConfig.ConfigPath(null, "home"));
        Assert.Equal(Path.Combine("home", ".codex", "config.toml"), CodexConfig.ConfigPath("", "home"));
        Assert.Equal(Path.Combine("elsewhere", "config.toml"), CodexConfig.ConfigPath("elsewhere", "home"));
    }

    [Fact]
    public void Posix_environment_drops_keys_and_replaces_the_path()
    {
        Dictionary<string, string> current = new()
        {
            ["HOME"] = "/Users/u",
            ["ANTHROPIC_API_KEY"] = "dummy",
            ["OPENAI_API_KEY"] = "dummy",
            ["LANG"] = "en_US.UTF-8",
            ["LC_ALL"] = "",
            ["PATH"] = "/evil",
            ["CODEX_HOME"] = "/c",
        };
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["HOME"] = "/Users/u",
                ["LANG"] = "en_US.UTF-8",
                ["CODEX_HOME"] = "/c",
                ["PATH"] = "/a:/usr/bin:/bin:/usr/sbin:/sbin",
            },
            ChildEnvironment.ForPosix(["/a", "/usr/bin"], current));
    }

    [Fact]
    public void Windows_environment_ignores_case_and_drops_keys()
    {
        string[] secrets =
        [
            "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "CLAUDE_CODE_OAUTH_TOKEN", "CLAUDE_CODE_USE_BEDROCK", "OPENAI_API_KEY",
            "codex_api_key", "CODEX_ACCESS_TOKEN", "AWS_SECRET_ACCESS_KEY", "GITHUB_TOKEN", "NODE_OPTIONS",
        ];
        var current = secrets.Select(name => KeyValuePair.Create(name, "dummy")).Concat(
        [
            KeyValuePair.Create("SYSTEMROOT", @"C:\Windows"), KeyValuePair.Create("UserProfile", @"C:\Users\Zé"), KeyValuePair.Create("Path", @"C:\evil"),
        ]);
        var environment = ChildEnvironment.ForWindows([@"C:\npm", @"c:\windows"], current, @"C:\Windows\System32");
        Assert.Equal(["PATH", "SYSTEMROOT", "UserProfile"], environment.Keys.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(
            @"C:\npm;c:\windows;C:\Windows\System32;C:\Windows\System32\Wbem;C:\Windows\System32\WindowsPowerShell\v1.0", environment["Path"]);
    }

    [Fact]
    public async Task Locator_caches_until_something_changes()
    {
        var search = new FixedSearch(null);
        var locator = new BinaryLocator(search);
        await locator.LocateAsync(AskProviderId.Claude);
        await locator.LocateAsync(AskProviderId.Claude);
        Assert.Equal(1, search.Count);
        locator.SetOverride(AskProviderId.Claude, "  ");
        await locator.LocateAsync(AskProviderId.Claude);
        Assert.Equal(1, search.Count); // A blank path is no change.
        locator.SetOverride(AskProviderId.Claude, "/x");
        await locator.LocateAsync(AskProviderId.Claude);
        Assert.Equal((2, "/x"), (search.Count, search.LastOverride));
        locator.Invalidate();
        await locator.LocateAsync(AskProviderId.Claude);
        Assert.Equal(3, search.Count);
    }

    [Fact]
    public async Task Locator_does_not_cache_a_search_overtaken_by_a_change()
    {
        var search = new FixedSearch(null, delay: TimeSpan.FromMilliseconds(200));
        var locator = new BinaryLocator(search);
        var running = locator.LocateAsync(AskProviderId.Claude);
        locator.SetOverride(AskProviderId.Claude, "/x");
        await running;
        await locator.LocateAsync(AskProviderId.Claude);
        Assert.Equal((2, "/x"), (search.Count, search.LastOverride));
    }
}
