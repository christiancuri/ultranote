using UltraNote.Desktop.Commands;
using UltraNote.Desktop.Launch;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Shell;
using UltraNote.Desktop.Storage;
using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests;

public sealed class WindowTests
{
    private static readonly ScreenRect Main = new(0, 0, 1920, 1040);
    private static readonly ScreenRect Left = new(-1280, 100, 1280, 984);

    [Theory]
    [InlineData(100, 80, 1000, 700, 100, 80, 1000, 700)] // Fine as it is.
    [InlineData(1500, 700, 1000, 700, 920, 340, 1000, 700)] // Half outside.
    [InlineData(-1200, 150, 800, 600, -1200, 150, 800, 600)] // On the other screen.
    [InlineData(5000, 5000, 1000, 700, 460, 170, 1000, 700)] // Its screen is gone.
    [InlineData(-50, -50, 4000, 3000, 0, 0, 1920, 1040)] // Larger than the screen.
    public void The_window_stays_on_a_screen(int x, int y, int width, int height, int fitX, int fitY, int fitWidth, int fitHeight) =>
        Assert.Equal(new ScreenRect(fitX, fitY, fitWidth, fitHeight), WindowPlacement.Fit(new ScreenRect(x, y, width, height), [Main, Left]));

    [Fact]
    public void The_place_of_the_window_is_kept() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        var store = new SettingsStore(app.SettingsPath);
        Assert.Null(WindowPlacement.Load(store));
        var placement = new WindowPlacement(new ScreenRect(-20, 30, 900, 600), true);
        placement.Save(store);
        Assert.Equal(placement, WindowPlacement.Load(store));
        Assert.True(await store.FlushAsync());
        Assert.Equal(placement, WindowPlacement.Load(new SettingsStore(app.SettingsPath)));
        store.Set(SettingKeys.WindowBounds, "somewhere");
        Assert.Null(WindowPlacement.Load(store));
    });

    [Fact]
    public void Picking_or_making_a_note_goes_back_to_the_editor() => TestApp.Run(app => app.Write("A.md", "A\n"), async app =>
    {
        var model = app.Model;
        await model.Commands[AppCommand.ShowTrash].RunAsync();
        Assert.Equal(AppPage.Trash, model.Page);
        model.ShowSettings(SettingsTab.About);
        Assert.Equal((AppPage.Settings, SettingsTab.About), (model.Page, model.SettingsTab));
        await model.Commands[AppCommand.ShowTrash].RunAsync();
        Assert.Equal(AppPage.Trash, model.Page);
        await model.Sidebar.SelectAsync(app.Row("A.md"));
        Assert.Equal(AppPage.Note, model.Page);

        model.ShowSettings();
        await model.Commands[AppCommand.Bold].RunAsync();
        Assert.Equal(AppPage.Note, model.Page);

        await model.Trash.ShowAsync();
        await model.Sidebar.NewNoteAsync();
        Assert.Equal(AppPage.Note, model.Page);
    });

    [Fact]
    public void A_restored_note_does_not_close_the_Trash() => TestApp.Run(app => app.Write("A.md", "A\n"), async app =>
    {
        await app.Model.Notes.TrashNoteAsync("A.md");
        await app.Model.Trash.ShowAsync();
        await app.Model.Trash.RestoreAsync(app.Model.Trash.Rows[0]);
        Assert.Equal((AppPage.Trash, "A.md"), (app.Model.Page, app.Model.Notes.SelectedId));
    });

    [Fact]
    public void An_editor_that_works_again_gets_the_note_back() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        app.Write("A.md", "A\n");
        app.Write("B.md", "B\n");
        app.Editor.Unavailable = true;
        await app.StartAsync();
        Assert.Null(app.Model.Notes.SelectedId);
        Assert.Null(app.Model.Notes.Message); // The editor's view says it.
        Assert.False(app.Editor.IsEditable);

        app.Editor.Unavailable = false;
        await app.Model.Notes.ReopenAsync();
        Assert.Equal("A.md", app.Model.Notes.SelectedId);
        Assert.Equal("A\n", app.Editor.Text);
        app.Editor.Type("A2\n");
        await app.AutosaveAsync();
        await app.Model.Notes.ReopenAsync(); // Nothing to do.
        Assert.Equal(["A\n"], app.Editor.Loaded);
    });

    [Fact]
    public void Launch_options()
    {
        var options = LaunchOptions.Parse(["--language", "PT-br", "--theme", "dark", "--size", "800x600", "--theme", "sepia", "--what"]);
        Assert.Equal((LanguageChoice.PortugueseBrazil, Bridge.EditorTheme.Dark, (800, 600)), (options.Language, options.Theme, options.WindowSize));
        Assert.Equal(["--theme", "sepia", "--what"], options.Unrecognized);
    }

    [Theory]
    [InlineData("http://127.0.0.1:47080/feed", true)]
    [InlineData("http://[::1]:47080", true)]
    [InlineData("http://localhost:47080", false)] // A name can be made to mean another machine.
    [InlineData("http://192.168.0.10/feed", false)]
    [InlineData("http://example.com", false)]
    [InlineData("http://127.0.0.1.example.com", false)]
    [InlineData("http://127.0.0.1@example.com", false)]
    [InlineData("https://127.0.0.1", false)]
    [InlineData("file:///C:/feed", false)]
    [InlineData(@"\\127.0.0.1\feed", false)]
    [InlineData("feed", false)]
    public void Only_a_server_on_this_machine_can_replace_the_update_feed(string url, bool isAccepted) =>
        Assert.Equal(isAccepted ? url : null, LaunchOptions.Parse(["--update-feed", url]).UpdateFeed);
}
