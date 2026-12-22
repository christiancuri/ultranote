using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests;

/// <summary>Files changed by another program while the app is open.</summary>
public sealed class ExternalChangeTests
{
    [Fact]
    public void A_changed_note_loads_again() => TestApp.Run(app => app.Write("A.md", "A\n"), async app =>
    {
        app.Write("A.md", "A\n\nfrom outside\n");
        await app.Model.Notes.RefreshAsync();
        Assert.Equal("A\n\nfrom outside\n", app.Editor.Text);

        app.Editor.Type("A\n\nfrom outside and here\n");
        await app.AutosaveAsync();
        Assert.Equal(["A.md"], app.Files()); // No conflict: the new version is the base.
        Assert.Equal("A\n\nfrom outside and here\n", app.Read("A.md"));
    });

    [Fact]
    public void Unsaved_edits_go_to_a_conflict_copy() => TestApp.Run(app => app.Write("A.md", "A\n"), async app =>
    {
        app.Editor.Type("A\n\nmine\n");
        app.Write("A.md", "A\n\ntheirs\n");
        await app.Model.Notes.RefreshAsync();

        Assert.Equal("A\n\ntheirs\n", app.Read("A.md"));
        Assert.Equal("A\n\nmine\n", app.Read("A (conflict).md"));
        Assert.Equal("A (conflict).md", app.Model.Notes.SelectedId);
        Assert.Equal("“A” changed in another app. Your edits were saved as “A (conflict).md”.", app.Model.Notes.Message);

        app.Editor.Type("A\n\nmine again\n");
        await app.AutosaveAsync();
        Assert.Equal("A\n\nmine again\n", app.Read("A (conflict).md"));
        Assert.Equal("A\n\ntheirs\n", app.Read("A.md"));
    });

    [Fact]
    public void A_conflict_found_while_switching_keeps_the_clicked_note() => TestApp.Run(
        app =>
        {
            app.Write("A.md", "A\n");
            app.Write("B.md", "B\n");
        },
        async app =>
        {
            app.Editor.Type("A\n\nmine\n");
            app.Write("A.md", "A\n\ntheirs\n");
            await app.Model.Notes.SelectAsync("B.md");
            Assert.Equal("B.md", app.Model.Notes.SelectedId);
            Assert.Equal(["A (conflict).md", "A.md", "B.md"], app.Files());
        });

    [Fact]
    public void Tags_changed_outside_leave_the_text_and_the_cursor_alone() => TestApp.Run(app => app.Write("A.md", "A\n"), async app =>
    {
        app.Editor.Type("A\n\ntyping\n");
        app.Write("A.md", "---\ntags: [new]\n---\nA\n");
        await app.Model.Notes.RefreshAsync();
        await app.AutosaveAsync();

        Assert.Single(app.Editor.Loaded);
        Assert.Equal("---\ntags: [new]\n---\nA\n\ntyping\n", app.Read("A.md"));
        Assert.Equal(["new"], app.Row("A.md").Tags);
    });

    [Fact]
    public void A_deleted_note_gives_way_to_the_next_one() => TestApp.Run(
        app =>
        {
            app.Write("A.md", "A\n");
            app.Write("B.md", "B\n");
        },
        async app =>
        {
            File.Delete(app.PathOf("A.md"));
            await app.Model.Notes.RefreshAsync();
            Assert.Equal("B.md", app.Model.Notes.SelectedId);
            Assert.Equal("B\n", app.Editor.Text);

            File.Delete(app.PathOf("B.md"));
            await app.Model.Notes.RefreshAsync();
            Assert.Null(app.Model.Notes.SelectedId);
            Assert.Equal("", app.Editor.Text);
            Assert.False(app.Editor.IsEditable);
        });

    [Fact]
    public void A_note_deleted_with_its_folder_while_typing_is_written_again() => TestApp.Run(
        app => app.Write("Work/A.md", "A\n"),
        async app =>
        {
            app.Editor.Type("A\n\nprecious\n");
            Directory.Delete(app.PathOf("Work"), recursive: true);
            await app.Model.Notes.RefreshAsync();
            Assert.Equal("A\n\nprecious\n", app.Editor.Text);

            await app.AutosaveAsync();
            Assert.Null(app.Model.Notes.SaveError);
            Assert.Equal("A\n\nprecious\n", app.Read("Work/A.md"));
        });

    [Fact]
    public void The_folder_is_watched() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        app.Write("A.md", "A\n");
        using var model = app.NewModel(isWatching: true);
        await model.StartAsync();
        app.Write("Work/B.md", "B\n");
        await UiThread.Until(() => model.Notes.Notes.Count == 2);
        Assert.Contains("Work", model.Notes.Folders);
    });
}
