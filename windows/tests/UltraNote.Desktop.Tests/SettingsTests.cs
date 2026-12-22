using System.Text.Json.Nodes;
using UltraNote.Bridge;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Storage;
using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests;

public sealed class SettingsTests
{
    private static void Store(TestApp app, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(app.SettingsPath)!);
        File.WriteAllText(app.SettingsPath, json);
    }

    private static JsonObject Stored(TestApp app) => JsonNode.Parse(File.ReadAllText(app.SettingsPath))!.AsObject();

    private static SettingsModel Load(TestApp app, SettingsOverrides? overrides = null)
    {
        var store = new SettingsStore(app.SettingsPath);
        return new AppModel(new AppServices(app.Editor, app.Exporter, app.Shell, store, new Strings(LanguageChoice.System, ["pt-PT"]), overrides, app.Time, false)).Settings;
    }

    [Fact]
    public void Defaults_are_the_ones_of_the_Mac() => TestApp.Run(_ => { }, app =>
    {
        var settings = Load(app);
        Assert.Equal(Core.NoteStore.DefaultFolder, settings.NotesFolder);
        Assert.Equal((EditorTheme.System, LanguageChoice.System, 16.0, 30), (settings.Theme, settings.Language, settings.FontSize, settings.TrashRetentionDays));
        Assert.Equal(["Depois de 7 dias", "Depois de 30 dias", "Depois de 60 dias", "Depois de 90 dias", "Nunca"], settings.TrashRetentions.Select(choice => choice.Text));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("""{"theme": 7, "editorFontSize": "big", "interfaceLanguage": "fr", "trashRetentionDays": -4, "notesFolderPath": ""}""")]
    public void Bad_values_fall_back_one_by_one(string json) => TestApp.Run(_ => { }, app =>
    {
        app.Model.Dispose();
        Store(app, json);
        var settings = Load(app);
        Assert.Equal((EditorTheme.System, 16.0, 30), (settings.Theme, settings.FontSize, settings.TrashRetentionDays));
        return Task.CompletedTask;
    });

    [Fact]
    public void Changes_are_stored_under_the_names_of_the_Mac_and_other_keys_stay() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        Store(app, """{"fromTheFuture": {"a": [1]}, "theme": "light", "editorFontSize": 18}""");
        var store = new SettingsStore(app.SettingsPath);
        using var model = new AppModel(new AppServices(app.Editor, app.Exporter, app.Shell, store, Time: app.Time, WatchesFolder: false));
        var appearances = 0;
        model.Settings.AppearanceChanged += (_, _) => appearances++;
        Assert.Equal((EditorTheme.Light, 18.0), (model.Settings.Theme, model.Settings.FontSize));

        // Another part of the app writes the same file.
        Store(app, """{"fromTheFuture": {"a": [1]}, "theme": "light", "aiEnabled": true}""");
        model.Settings.Theme = EditorTheme.Dark;
        model.Settings.Language = LanguageChoice.PortugueseBrazil;
        model.Settings.FontSize = 99;
        model.Settings.TrashRetentionDays = null;
        Assert.True(await model.Settings.UseFolderAsync(app.OtherFolder));
        Assert.True(await store.FlushAsync());

        var stored = Stored(app);
        Assert.Equal("""{"a":[1]}""", stored["fromTheFuture"]!.ToJsonString());
        Assert.True(stored["aiEnabled"]!.GetValue<bool>());
        Assert.Equal("dark", stored["theme"]!.GetValue<string>());
        Assert.Equal("pt-BR", stored["interfaceLanguage"]!.GetValue<string>());
        Assert.Equal(24, stored["editorFontSize"]!.GetValue<double>());
        Assert.Equal(0, stored["trashRetentionDays"]!.GetValue<int>());
        Assert.Equal(app.OtherFolder, stored["notesFolderPath"]!.GetValue<string>());
        Assert.Equal(3, appearances);
        Assert.Equal([SettingsStore.FileName], Directory.GetFiles(Path.GetDirectoryName(app.SettingsPath)!).Select(Path.GetFileName));
    });

    [Fact]
    public void Stored_values_match_the_shared_vectors() => TestApp.Run(_ => { }, app =>
    {
        var vectors = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", "bridge", "preferences.json")))!;
        foreach (var item in vectors["preferences"]!.AsArray())
        {
            Store(app, item!["stored"]!.ToJsonString());
            var (settings, read) = (Load(app), item["read"]!);
            Assert.Equal(
                (WireNames.Theme((string?)read["theme"]), (double)read["fontSize"]!, LanguageNames.Parse((string?)read["language"]), (int?)read["trashRetentionDays"]),
                (settings.Theme, settings.FontSize, settings.Language, settings.TrashRetentionDays));
        }
        foreach (var item in vectors["languages"]!.AsArray())
        {
            var preferred = item!["preferred"]!.AsArray().Select(name => (string)name!).ToList();
            Assert.Equal((string?)item["shown"], new Strings(LanguageNames.Parse((string?)item["choice"])!.Value, preferred).LanguageTag);
        }
        return Task.CompletedTask;
    });

    [Fact]
    public void The_editor_gets_the_language_on_screen() => TestApp.Run(_ => { }, app =>
    {
        Assert.Equal(new EditorAppearance(EditorTheme.System, null, 16, "pt-BR"), Load(app).Appearance);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_file_damaged_after_launch_is_set_aside_and_nothing_known_is_lost() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        Store(app, """{"trashRetentionDays": 0, "notesFolderPath": "/n"}""");
        var store = new SettingsStore(app.SettingsPath);
        Store(app, "{ half a fi");
        store.Set("theme", "dark");
        Assert.True(await store.FlushAsync());
        Assert.Equal("{ half a fi", await File.ReadAllTextAsync(app.SettingsPath + ".bad"));
        var next = new SettingsStore(app.SettingsPath);
        Assert.Equal(("dark", 0.0, "/n"), (next.GetString("theme"), next.GetNumber("trashRetentionDays"), next.GetString("notesFolderPath")));
    });

    [Fact]
    public void A_write_that_fails_is_reported_and_done_later() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        var folder = Path.GetDirectoryName(app.SettingsPath)!;
        await File.WriteAllTextAsync(folder, "a file in the way");
        var store = new SettingsStore(app.SettingsPath);
        using var model = new AppModel(new AppServices(app.Editor, app.Exporter, app.Shell, store, new Strings(LanguageChoice.System, ["en"]), Time: app.Time, WatchesFolder: false));
        model.Settings.Theme = EditorTheme.Dark;
        Assert.False(await store.FlushAsync());
        await UiThread.Until(() => model.Settings.SaveError is not null);

        File.Delete(folder);
        model.Settings.FontSize = 20;
        Assert.True(await store.FlushAsync());
        Assert.Equal("dark", Stored(app)["theme"]!.GetValue<string>());
        Assert.Equal(20, Stored(app)["editorFontSize"]!.GetValue<double>());
    });

    [Fact]
    public void Overrides_are_not_stored() => TestApp.Run(_ => { }, async app =>
    {
        Assert.Equal(app.NotesFolder, app.Model.Settings.NotesFolder);
        await app.Model.Notes.NewNoteAsync();
        await app.Model.SaveBeforeClosingAsync();
        Assert.False(Stored(app).ContainsKey("notesFolderPath"));
        Assert.False(Stored(app).ContainsKey("interfaceLanguage"));
        Assert.Equal(app.PathOf("Untitled.md"), Stored(app)["lastOpenNotePath"]!.GetValue<string>());
    });

    [Fact]
    public void The_folder_buttons_use_the_shell() => TestApp.Run(_ => { }, async app =>
    {
        await app.Model.Settings.ShowFolderCommand.RunAsync();
        Assert.Equal(app.NotesFolder, app.Shell.Shown);
        await app.Model.Settings.ChooseFolderCommand.RunAsync(); // Cancelled.
        Assert.Equal(app.NotesFolder, app.Model.Settings.NotesFolder);
        app.Shell.Answer = app.OtherFolder;
        await app.Model.Settings.ChooseFolderCommand.RunAsync();
        Assert.Equal(app.OtherFolder, app.Model.Notes.Folder);
    });

    [Fact]
    public void A_new_language_reaches_every_model() => TestApp.Run(app => app.Write("A.md", "A\n"), app =>
    {
        app.Model.Settings.Language = LanguageChoice.PortugueseBrazil;
        Assert.Equal("Nenhum texto adicional", app.Row("A.md").Snippet);
        Assert.Equal("há 1 minuto", app.Row("A.md").DateText);
        Assert.Equal("Lixo", app.Model.Trash.ButtonText);
        Assert.Equal("Nova nota", app.Model.Commands.TextOf(Commands.AppCommand.NewNote));
        Assert.Equal("pt-BR", app.Model.Strings.LanguageTag);
        return Task.CompletedTask;
    });
}
