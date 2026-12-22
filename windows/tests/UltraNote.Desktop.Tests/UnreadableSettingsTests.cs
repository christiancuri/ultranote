using System.Text.Json.Nodes;
using UltraNote.Bridge;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Storage;
using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests;

/// <summary>
/// A settings file that is there and cannot be read says nothing about what the user chose: no default may act on the notes.
/// </summary>
public sealed class UnreadableSettingsTests
{
    private const string Damaged = "{ half a fi";

    /// <summary>In the Trash for 40 days: more than the default keeps.</summary>
    private static string TrashOld(TestApp app)
    {
        var entry = $".trash/{app.Time.GetUtcNow().AddDays(-40).ToUnixTimeSeconds()}-aaaaaaaa/Old.md";
        app.Write(entry, "precious\n");
        return entry;
    }

    private static void Store(TestApp app, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(app.SettingsPath)!);
        File.WriteAllText(app.SettingsPath, json);
    }

    private static AppModel Launch(TestApp app, SettingsOverrides? overrides = null) => new(new AppServices(
        app.Editor, app.Exporter, app.Shell, new SettingsStore(app.SettingsPath), new Strings(LanguageChoice.English), overrides, app.Time, false));

    /// <summary>
    /// Makes the file unreadable while <paramref name="test"/> runs: as another program would on Windows, with permissions on the
    /// Mac.
    /// </summary>
    private static async Task WhileHeld(TestApp app, Func<Task> test)
    {
        if (OperatingSystem.IsWindows())
        {
            await using var holder = new FileStream(app.SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            await test();
            return;
        }
        File.SetUnixFileMode(app.SettingsPath, UnixFileMode.None);
        try
        {
            await test();
        }
        finally
        {
            File.SetUnixFileMode(app.SettingsPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Fact]
    public void A_held_file_opens_nothing_deletes_nothing_and_is_read_as_soon_as_it_can_be() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        app.Write("A.md", "A\n");
        var old = TrashOld(app);
        var stored = new JsonObject { ["notesFolderPath"] = app.NotesFolder, ["trashRetentionDays"] = 0, ["theme"] = "dark", ["editorFontSize"] = 20 };
        Store(app, stored.ToJsonString());
        AppModel model = null!;
        await WhileHeld(app, async () =>
        {
            model = Launch(app);
            await model.StartAsync();
            Assert.Null(model.Notes.Folder);
            Assert.Null(model.Settings.NotesFolder);
            Assert.StartsWith("Your settings cannot be read now", model.Notes.LoadError, StringComparison.Ordinal);
            Assert.Equal(model.Notes.LoadError, model.Settings.SaveError);
            model.Settings.FontSize = 22; // Kept for later, not written over the file.
            Assert.False(await WritesSettings(model, app));
        });
        using (model)
        {
            Assert.Equal(stored.ToJsonString(), await File.ReadAllTextAsync(app.SettingsPath));
            app.Time.Advance(TimeSpan.FromSeconds(2));
            await UiThread.Until(() => model.Notes.IsLoaded);
            await model.Notes.WhenIdleAsync();
            Assert.Equal(app.NotesFolder, model.Notes.Folder);
            Assert.Equal((EditorTheme.Dark, 22.0, null), (model.Settings.Theme, model.Settings.FontSize, model.Settings.TrashRetentionDays));
            Assert.Null(model.Notes.LoadError);
            Assert.Null(model.Settings.SaveError);
            Assert.True(app.Exists(old));
        }
    });

    [Fact]
    public void A_damaged_file_waits_for_the_user_to_start_again() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        app.Write("A.md", "A\n");
        var old = TrashOld(app);
        Store(app, Damaged);
        using (var model = Launch(app))
        {
            await model.StartAsync();
            Assert.Null(model.Notes.Folder);
            Assert.StartsWith("Your settings file is damaged.", model.Notes.LoadError, StringComparison.Ordinal);
            model.Settings.Theme = EditorTheme.Dark;
            Assert.False(await WritesSettings(model, app));
            Assert.Equal(Damaged, await File.ReadAllTextAsync(app.SettingsPath));

            Assert.True(await model.Settings.UseFolderAsync(app.NotesFolder));
            await model.Notes.WhenIdleAsync();
            Assert.Null(model.Settings.SaveError);
            Assert.True(await model.SaveBeforeClosingAsync());
        }
        Assert.Equal(Damaged, await File.ReadAllTextAsync(app.SettingsPath + ".bad"));

        using var next = Launch(app); // The Trash is safe at the next launch too, until the user says otherwise.
        await next.StartAsync();
        await next.Notes.WhenIdleAsync();
        Assert.Equal((app.NotesFolder, EditorTheme.Dark, null), (next.Notes.Folder, next.Settings.Theme, next.Settings.TrashRetentionDays));
        Assert.True(app.Exists(old));
        next.Settings.TrashRetentionDays = 30;
        await next.Notes.WhenIdleAsync();
        Assert.False(app.Exists(old));
    });

    [Theory]
    [InlineData(Damaged)]
    [InlineData("[1, 2]")]
    public void A_folder_from_the_command_line_opens_but_its_trash_is_left_alone(string json) => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        app.Write("A.md", "A\n");
        var old = TrashOld(app);
        Store(app, json);
        using var model = Launch(app, new SettingsOverrides(app.NotesFolder));
        await model.StartAsync();
        await model.Notes.WhenIdleAsync();
        Assert.Equal("A.md", model.Notes.SelectedId);
        Assert.NotNull(model.Settings.SaveError);
        model.Settings.TrashRetentionDays = 7;
        await model.Notes.WhenIdleAsync();
        Assert.True(app.Exists(old));
        Assert.Equal(json, await File.ReadAllTextAsync(app.SettingsPath));
    });

    /// <summary>What closing the window does with the file.</summary>
    private static async Task<bool> WritesSettings(AppModel model, TestApp app)
    {
        var before = File.GetLastWriteTimeUtc(app.SettingsPath);
        await model.SaveBeforeClosingAsync();
        return File.GetLastWriteTimeUtc(app.SettingsPath) != before;
    }
}
