using System.Text.Json;
using UltraNote.Agents.Tests.Support;

namespace UltraNote.Agents.Tests;

/// <summary>Decoding and encoding are covered by the settings vectors; this is the rest.</summary>
public class AISettingsTests
{
    [Fact]
    public void Defaults_are_an_empty_document()
    {
        var settings = AISettings.Defaults;
        Assert.True(settings.Enabled && settings.IncludeNote && !settings.CodexFast);
        Assert.Equal((AskProviderId.Claude, "sonnet", AskEffort.Low), (settings.Provider, settings.ClaudeModel, settings.ClaudeEffort));
        Assert.Equal(("", AskEffort.Low), (settings.CodexModel, settings.CodexEffort));
        Assert.Null(settings.ClaudePath);
        Assert.Null(settings.CodexPath);
        Assert.Equal(settings, JsonSerializer.Deserialize<AISettings>("{}"));
    }

    [Fact]
    public void Round_trips()
    {
        var settings = new AISettings
        {
            Enabled = false,
            Provider = AskProviderId.Codex,
            ClaudeModel = "opus",
            ClaudeEffort = AskEffort.Max,
            CodexModel = "gpt-6-luna",
            CodexEffort = null,
            CodexFast = true,
            IncludeNote = false,
            ClaudePath = @"C:\Usuário Ção\claude.exe",
            CodexPath = @"C:\x\codex.cmd",
        };
        var json = JsonSerializer.Serialize(settings);
        Assert.Contains("\"codexEffort\":null", json, StringComparison.Ordinal);
        Assert.Equal(settings, JsonSerializer.Deserialize<AISettings>(json));
    }

    [Fact]
    public void Works_inside_another_document()
    {
        var holder = JsonSerializer.Deserialize<Holder>("""{"AI":{"provider":"codex","claudeEffort":7},"Other":3}""")!;
        Assert.Equal((AskProviderId.Codex, 3), (holder.AI.Provider, holder.Other));
        Assert.Equal(holder, JsonSerializer.Deserialize<Holder>(JsonSerializer.Serialize(holder)));
    }

    [Fact]
    public void Configuration_per_provider()
    {
        var settings = new AISettings
        {
            Provider = AskProviderId.Codex,
            ClaudeModel = "haiku",
            ClaudeEffort = AskEffort.High,
            CodexEffort = AskEffort.Medium,
            CodexFast = true,
            ClaudePath = "/x/claude",
        };
        Assert.Equal(new AskConfiguration("haiku", AskEffort.High), settings.ConfigurationFor(AskProviderId.Claude));
        Assert.Equal(new AskConfiguration("", AskEffort.Medium, Fast: true), settings.ConfigurationFor(AskProviderId.Codex));
        Assert.Equal(settings.ConfigurationFor(AskProviderId.Codex), settings.Configuration);
        Assert.Equal("haiku", settings.ModelFor(AskProviderId.Claude));
        Assert.Equal("", settings.ModelFor(AskProviderId.Codex));
        Assert.Equal("/x/claude", settings.PathOverrideFor(AskProviderId.Claude));
        Assert.Null(settings.PathOverrideFor(AskProviderId.Codex));
    }

    [Fact]
    public async Task Apply_sets_the_path_overrides()
    {
        var search = new FixedSearch(null);
        var providers = new AskProviders(locator: new BinaryLocator(search));
        providers.Apply(new AISettings { ClaudePath = " /x/claude " });
        await providers.Locator.LocateAsync(AskProviderId.Claude);
        Assert.Equal("/x/claude", search.LastOverride);
        await providers.Locator.LocateAsync(AskProviderId.Codex);
        Assert.Null(search.LastOverride);
        Assert.Same(providers.Codex, providers.Provider(AskProviderId.Codex));
        Assert.Same(providers.Claude, providers.Provider(AskProviderId.Claude));
    }

    private sealed record Holder(AISettings AI, int Other);
}
