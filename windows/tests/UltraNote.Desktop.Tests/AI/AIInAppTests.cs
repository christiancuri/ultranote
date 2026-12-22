using System.Text.Json.Nodes;
using UltraNote.Agents;
using UltraNote.Desktop.AI;
using UltraNote.Desktop.Commands;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Storage;
using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests.AI;

/// <summary>Ask AI as part of <see cref="AppModel"/>.</summary>
public sealed class AIInAppTests
{
    [Fact]
    public void The_command_is_offered_only_while_enabled_and_the_settings_share_the_file() => TestApp.Run(
        app => app.Write("a.md", "# A\n"),
        async app =>
        {
            var store = new SettingsStore(app.SettingsPath);
            using var model = new AppModel(new AppServices(
                app.Editor, app.Exporter, app.Shell, store, new Strings(LanguageChoice.English), new SettingsOverrides(app.NotesFolder), app.Time, false,
                AI: new AIServices(new FakePage(), new FakeProviders())));
            await model.StartAsync();
            await model.Sidebar.SelectAsync(model.Sidebar.Rows[0]);
            var refreshed = 0;
            model.Commands[AppCommand.AskAI].CanExecuteChanged += (_, _) => refreshed++;
            Assert.True(model.IsAIAvailable);
            Assert.True(model.Commands[AppCommand.AskAI].CanRun);

            model.AI!.Settings.IsEnabled = false;
            Assert.False(model.IsAIAvailable);
            Assert.False(model.Commands[AppCommand.AskAI].CanRun);
            Assert.True(refreshed > 0);

            model.Settings.FontSize = 18;
            await model.StopAsync();
            var stored = JsonNode.Parse(File.ReadAllText(app.SettingsPath))!;
            Assert.False((bool)stored[IAISettingsStore.Key]!["enabled"]!);
            Assert.Equal(18, (double)stored[SettingKeys.FontSize]!);
            Assert.True(model.AI.Service.IsClosed);
        });

    [Fact]
    public void Without_the_providers_there_is_no_command() => TestApp.Run(
        app => app.Write("a.md", "# A\n"),
        async app =>
        {
            await app.Model.Sidebar.SelectAsync(app.Model.Sidebar.Rows[0]);
            Assert.False(app.Model.IsAIAvailable);
            Assert.False(app.Model.Commands[AppCommand.AskAI].CanRun);
        });
}
