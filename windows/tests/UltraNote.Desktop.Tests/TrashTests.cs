using UltraNote.Desktop.Tests.Support;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Tests;

public sealed class TrashTests
{
    private static async Task TrashAsync(TestApp app, string id)
    {
        app.Model.Sidebar.AskTrashNote(id);
        await app.Model.Sidebar.Dialog!.AcceptAsync();
    }

    [Fact]
    public void Trashing_the_last_note_empties_the_editor() => TestApp.Run(app => app.Write("A.md", "A\n\nsecret\n"), async app =>
    {
        var token = app.Editor.Token;
        await TrashAsync(app, "A.md");

        Assert.Equal("", app.Editor.Text);
        Assert.NotEqual(token, app.Editor.Token);
        Assert.False(app.Editor.IsEditable);
        Assert.Null(app.Model.Notes.SelectedId);
        Assert.Equal("UltraNote", app.Model.WindowTitle);
        Assert.Equal([".trash/A.md"], app.Files());

        app.Editor.Send(token, "A\n\nlate edit\n");
        await app.Model.Notes.WhenIdleAsync();
        Assert.True(await app.Model.SaveBeforeClosingAsync());
        Assert.Equal([".trash/A.md"], app.Files());
    });

    [Fact]
    public void An_autosave_in_flight_never_brings_a_trashed_note_back() => TestApp.Run(
        app =>
        {
            app.Write("A.md", "A\n");
            app.Write("B.md", "B\n");
        },
        async app =>
        {
            app.Editor.Type("A\n\nlast keystrokes\n");
            app.Time.Advance(TimeSpan.FromMilliseconds(300)); // The save is queued, not done.
            var trashing = app.Model.Notes.TrashNoteAsync("A.md");
            app.Editor.Send(app.Editor.Token, "A\n\neven later\n");
            await trashing;
            await app.Model.Notes.WhenIdleAsync();

            Assert.Equal([".trash/A.md", "B.md"], app.Files());
            Assert.Equal("B.md", app.Model.Notes.SelectedId);
            var entry = Directory.GetDirectories(app.PathOf(".trash")).Single();
            Assert.Equal("A\n\nlast keystrokes\n", await File.ReadAllTextAsync(Path.Combine(entry, "A.md")));
        });

    [Fact]
    public void Trashing_a_note_that_an_autosave_just_renamed_finds_it() => TestApp.Run(app => app.Write("A.md", "A\n"), async app =>
    {
        app.Model.Sidebar.AskTrashNote("A.md");
        app.Editor.Type("Plan\n");
        await app.AutosaveAsync(); // While the question is on screen.
        await app.Model.Sidebar.Dialog!.AcceptAsync();
        Assert.Equal([".trash/Plan.md"], app.Files());
        Assert.Null(app.Model.Notes.Message);
    });

    [Fact]
    public void Trashing_a_parent_note_closes_its_open_subnote() => TestApp.Run(
        app =>
        {
            app.Write("Project/Task.md", "Task\n");
            app.Write("Project.md", "Project\n");
            app.Write("Z.md", "Z\n");
        },
        async app =>
        {
            Assert.Equal("Project/Task.md", app.Model.Notes.SelectedId);
            app.Editor.Type("Task\n\ndone\n");
            await TrashAsync(app, "Project.md");
            await app.AutosaveAsync();
            Assert.Equal("Z.md", app.Model.Notes.SelectedId);
            Assert.Equal([".trash/Project.md", ".trash/Project/Task.md", "Z.md"], app.Files());
        });

    [Fact]
    public void Trashing_another_note_leaves_the_open_one_alone() => TestApp.Run(
        app =>
        {
            app.Write("A.md", "A\n");
            app.Write("B.md", "B\n");
        },
        async app =>
        {
            app.Editor.Type("A\n\ntyping\n");
            await TrashAsync(app, "B.md");
            Assert.Equal("A.md", app.Model.Notes.SelectedId);
            Assert.Equal("A\n\ntyping\n", app.Editor.Text);
            Assert.Single(app.Editor.Loaded);
        });

    [Fact]
    public void A_version_the_user_has_not_seen_is_not_trashed() => TestApp.Run(app => app.Write("A.md", "A\n"), async app =>
    {
        app.Editor.Type("A\n\nmine\n");
        app.Write("A.md", "A\n\ntheirs\n");
        await TrashAsync(app, "A.md");
        Assert.Equal(["A (conflict).md", "A.md"], app.Files());
        Assert.NotNull(app.Model.Notes.Message);
    });

    [Fact]
    public void A_trashed_folder_takes_the_open_note_with_it() => TestApp.Run(
        app =>
        {
            app.Write("Work/A.md", "A\n");
            app.Write("B.md", "B\n");
        },
        async app =>
        {
            app.Model.Sidebar.AskTrashFolder("Work");
            var question = Assert.IsType<ConfirmationModel>(app.Model.Sidebar.Dialog);
            Assert.Equal("Move “Work” and everything in it to the Trash?", question.Title);
            Assert.Equal("You can restore it from the Trash for 30 days.", question.Text);
            await question.AcceptAsync();

            Assert.Null(app.Model.Sidebar.Dialog);
            Assert.Equal("B.md", app.Model.Notes.SelectedId);
            var row = Assert.Single(app.Model.Trash.Rows);
            Assert.Equal("Work", row.Title);
            Assert.True(row.IsFolder);
            Assert.Equal("1 note · Deleted now · 30 days left", row.Detail);
        });

    [Fact]
    public void Restoring_a_note_opens_it() => TestApp.Run(
        app =>
        {
            app.Write("Work/A.md", "A\n");
            app.Write("B.md", "B\n");
        },
        async app =>
        {
            await TrashAsync(app, "Work/A.md");
            Assert.Equal("Trash (1)", app.Model.Trash.ButtonText);
            await app.Model.Trash.Rows[0].RestoreCommand.RunAsync();
            Assert.Equal("Work/A.md", app.Model.Notes.SelectedId);
            Assert.Equal("A\n", app.Editor.Text);
            Assert.Equal("Trash", app.Model.Trash.ButtonText);
            Assert.True(app.Model.Trash.IsEmpty);
        });

    [Fact]
    public void Restoring_a_folder_selects_it() => TestApp.Run(
        app =>
        {
            app.Write("Work/2026/A.md", "A\n");
            app.Write("B.md", "B\n");
        },
        async app =>
        {
            app.Model.Sidebar.AskTrashFolder("Work/2026");
            await app.Model.Sidebar.Dialog!.AcceptAsync();
            await app.Model.Trash.Rows[0].RestoreCommand.RunAsync();
            Assert.Equal("Work/2026", app.Model.Sidebar.SelectedFolder);
            Assert.Equal("folder:Work/2026", app.Model.Sidebar.SelectedRow?.Id);
        });

    [Fact]
    public void Deleting_for_good_asks_first() => TestApp.Run(
        app =>
        {
            app.Write("A.md", "A\n");
            app.Write("B.md", "B\n");
        },
        async app =>
        {
            await TrashAsync(app, "A.md");
            await TrashAsync(app, "B.md");
            var trash = app.Model.Trash;
            var row = trash.Rows.Single(candidate => candidate.Title == "A");
            await row.DeleteCommand.RunAsync();
            Assert.Equal("Delete “A” permanently?", trash.Dialog!.Title);
            Assert.Equal(2, trash.Rows.Count);
            await trash.Dialog.AcceptAsync();
            Assert.Equal(["B"], trash.Rows.Select(candidate => candidate.Title));

            Assert.True(trash.EmptyCommand.CanRun);
            await trash.EmptyCommand.RunAsync();
            await trash.Dialog!.AcceptAsync();
            Assert.Empty(app.Files());
            Assert.False(trash.EmptyCommand.CanRun);
        });

    [Fact]
    public void Old_items_go_at_launch_and_every_hour() => TestApp.Run(
        app =>
        {
            var now = app.Time.GetUtcNow();
            app.Write($".trash/{now.AddDays(-31).ToUnixTimeSeconds()}-aaaaaaaa/Old.md", "Old\n");
            app.Write($".trash/{now.AddDays(-30).AddMinutes(30).ToUnixTimeSeconds()}-bbbbbbbb/Almost.md", "Almost\n");
            app.Write($".trash/{now.AddDays(-1).ToUnixTimeSeconds()}-cccccccc/New.md", "New\n");
        },
        async app =>
        {
            await app.Model.Notes.WhenIdleAsync();
            Assert.Equal(["New", "Almost"], app.Model.Trash.Rows.Select(row => row.Title));
            Assert.Equal("Deleted yesterday · 29 days left", app.Model.Trash.Rows[0].Detail);
            Assert.EndsWith("1 day left", app.Model.Trash.Rows[1].Detail, StringComparison.Ordinal);

            app.Time.Advance(TimeSpan.FromHours(1));
            await UiThread.Until(() => app.Model.Trash.Rows.Count == 1);
            Assert.Equal([".trash/New.md"], app.Files());
        });

    [Fact]
    public void The_retention_applies_at_once_and_never_means_never() => TestApp.Run(
        app => app.Write($".trash/{app.Time.GetUtcNow().AddDays(-10).ToUnixTimeSeconds()}-aaaaaaaa/A.md", "A\n"),
        async app =>
        {
            app.Model.Settings.TrashRetentionDays = null;
            Assert.Equal("Notes stay in the Trash until you empty it.", app.Model.Trash.RetentionText);
            Assert.Equal("Deleted last week", app.Model.Trash.Rows[0].Detail);
            app.Time.Advance(TimeSpan.FromDays(1000));
            await app.Model.Notes.WhenIdleAsync();
            Assert.Single(app.Model.Trash.Rows);

            app.Model.Settings.TrashRetentionDays = 7;
            await app.Model.Notes.WhenIdleAsync();
            Assert.Empty(app.Model.Trash.Rows);
        });
}
