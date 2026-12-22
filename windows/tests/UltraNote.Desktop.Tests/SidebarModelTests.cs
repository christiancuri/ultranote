using System.Collections.Specialized;
using UltraNote.Desktop.Sidebar;
using UltraNote.Desktop.Tests.Support;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Tests;

public sealed class SidebarModelTests
{
    private static void Tree(TestApp app)
    {
        app.Write("Inbox.md", "Inbox\n\nfirst line\n");
        app.Write("Project.md", "---\ntags: [work, big]\n---\nProject\n");
        app.Write("Project/Task.md", "Task\n");
        app.Write("Work/2026/Plan.md", "---\ntags: [Work]\n---\nPlan\n");
        app.Write("Work/Notes.md", "Notes\n");
        Directory.CreateDirectory(app.PathOf("Empty"));
    }

    private static string Text(MenuEntry entry) => entry.IsSeparator
        ? "-"
        : entry.Text + (entry.IsEnabled ? "" : " (off)") + (entry.Children.Count > 0 ? $" [{string.Join(", ", entry.Children.Select(Text))}]" : "");

    private static string[] Menu(TestApp app, string? id) =>
        [.. app.Model.Sidebar.MenuFor(id is null ? null : app.Row(id)).Select(Text)];

    [Fact]
    public void Folders_come_first_then_notes_and_parents_hold_their_subnotes() => TestApp.Run(Tree, app =>
    {
        Assert.Equal(["folder:Empty", "folder:Work", "Inbox.md", "Project.md"], app.Rows());
        app.Model.Sidebar.SetExpanded(app.Row("Project.md"), true);
        app.Model.Sidebar.SetExpanded(app.Row("folder:Work"), true);
        Assert.Equal(
            ["folder:Empty", "folder:Work", "  folder:Work/2026", "  Work/Notes.md", "Inbox.md", "Project.md", "  Project/Task.md"],
            app.Rows());
        Assert.True(app.Row("Project.md").IsExpanded);
        Assert.False(app.Row("Inbox.md").HasChildren);
        Assert.Equal("first line", app.Row("Inbox.md").Snippet);
        Assert.Equal("1 minute ago", app.Row("Inbox.md").DateText);
        Assert.Equal("No additional text", app.Row("Project.md").Snippet);

        app.Model.Sidebar.SetExpanded(app.Row("folder:Work"), false);
        Assert.Equal(["folder:Empty", "folder:Work", "Inbox.md", "Project.md", "  Project/Task.md"], app.Rows());
        return Task.CompletedTask;
    });

    [Fact]
    public void Expanded_rows_are_kept_for_the_next_launch() => TestApp.Run(Tree, async app =>
    {
        app.Model.Sidebar.SetExpanded(app.Row("folder:Work"), true);
        app.Model.Sidebar.SetExpanded(app.Row("folder:Work/2026"), true);
        app.Model.Sidebar.AskRenameFolder("Work");
        await Rename(app, "Job");
        await app.Model.SaveBeforeClosingAsync();
        app.Model.Dispose();

        await app.StartAsync();
        Assert.Contains("    Job/2026/Plan.md", app.Rows());
    });

    [Fact]
    public void Rows_stay_the_same_objects_and_only_differences_are_reported() => TestApp.Run(Tree, async app =>
    {
        var before = app.Model.Sidebar.Rows.ToList();
        var changes = new List<NotifyCollectionChangedAction>();
        app.Model.Sidebar.Rows.CollectionChanged += (_, e) => changes.Add(e.Action);
        app.Write("Project.md", "---\ntags: [work, big]\n---\nProject\n\nchanged\n");
        File.SetLastWriteTimeUtc(app.PathOf("Project.md"), app.Time.GetUtcNow().UtcDateTime);
        await app.Model.Notes.RefreshAsync();

        Assert.Equal(["folder:Empty", "folder:Work", "Project.md", "Inbox.md"], app.Rows());
        Assert.Equal([NotifyCollectionChangedAction.Move], changes);
        Assert.Equal(before.ToHashSet(), app.Model.Sidebar.Rows.ToHashSet());
    });

    [Fact]
    public void A_long_list_changes_in_one_step()
    {
        var rows = new RowCollection<string>();
        var changes = new List<NotifyCollectionChangedAction>();
        rows.CollectionChanged += (_, e) => changes.Add(e.Action);
        void Show(IEnumerable<int> numbers) =>
            rows.Update([.. numbers.Select(number => $"{number}")], id => id, row => row, id => id, (_, _) => { }, StringComparer.Ordinal);

        Show(Enumerable.Range(0, 1000));
        Assert.Equal([NotifyCollectionChangedAction.Reset], changes);
        changes.Clear();
        Show(Enumerable.Range(0, 1000).Where(number => number != 500).Prepend(5000));
        Assert.Equal([NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Add], changes);
        Assert.Equal(["5000", "0", "1"], rows.Take(3));
        Assert.Equal(1000, rows.Count);
    }

    [Fact]
    public void Search_shows_a_flat_list_with_folders() => TestApp.Run(Tree, async app =>
    {
        var sidebar = app.Model.Sidebar;
        sidebar.Query = "n";
        sidebar.Query = "plan";
        await sidebar.Filtering;
        Assert.Equal(["Work/2026/Plan.md"], app.Rows());
        Assert.Equal("Work › 2026", app.Row("Work/2026/Plan.md").FolderText);
        Assert.Null(sidebar.EmptyTitle);

        sidebar.Query = "nothing like it";
        await sidebar.Filtering;
        Assert.Equal("No results for “nothing like it”", sidebar.EmptyTitle);
        Assert.Equal("Check the spelling or try a new search.", sidebar.EmptyText);

        sidebar.Query = "";
        Assert.Equal(4, sidebar.Rows.Count);
    });

    [Fact]
    public void Tags_filter_the_list_ignoring_case() => TestApp.Run(Tree, async app =>
    {
        var sidebar = app.Model.Sidebar;
        Assert.Equal(["big", "work"], sidebar.Tags.Select(tag => tag.Tag));
        sidebar.ToggleTag("WORK");
        Assert.Equal(["Project.md", "Work/2026/Plan.md"], app.Rows());
        Assert.True(sidebar.Tags[1].IsActive);
        Assert.Equal("Show all notes", sidebar.Tags[1].ToolTip);

        sidebar.Query = "plan";
        await sidebar.Filtering;
        Assert.Equal(["Work/2026/Plan.md"], app.Rows());
        sidebar.Query = "";
        sidebar.ToggleTag("work");
        Assert.False(sidebar.IsFiltering);

        sidebar.ToggleTag("big");
        await app.Model.Notes.SetTagsAsync("Project.md", []);
        Assert.Null(sidebar.TagFilter); // Nothing has it any more.
    });

    [Fact]
    public void Selecting_a_folder_keeps_the_note_open_and_new_items_go_there() => TestApp.Run(Tree, async app =>
    {
        var sidebar = app.Model.Sidebar;
        await sidebar.SelectAsync(app.Row("folder:Work"));
        Assert.Equal("folder:Work", sidebar.SelectedRow?.Id);
        Assert.Equal("Inbox.md", app.Model.Notes.SelectedId);

        sidebar.Query = "x";
        await app.Model.NewNoteCommand.RunAsync();
        Assert.Equal("", sidebar.Query);
        Assert.Null(sidebar.SelectedFolder);
        Assert.Equal("Work/Untitled.md", sidebar.SelectedRow?.Id); // Its folder was expanded.
    });

    [Fact]
    public void Arrow_keys_leave_the_focus_in_the_list() => TestApp.Run(Tree, async app =>
    {
        await app.Model.Sidebar.SelectAsync(app.Row("Project.md"), focusEditor: false);
        Assert.Equal(0, app.Editor.FocusCount);
        await app.Model.Sidebar.SelectAsync(app.Row("Inbox.md"));
        Assert.Equal(1, app.Editor.FocusCount);
    });

    [Fact]
    public void Menus_offer_what_makes_sense() => TestApp.Run(Tree, app =>
    {
        Assert.Equal(["New note", "New folder…"], Menu(app, null));
        Assert.Equal(
            [
                "New note", "New folder…", "-", "Rename…",
                "Move to [Top level (off), -, Empty, Project]", "-", "Move to Trash…",
            ],
            Menu(app, "folder:Work"));
        Assert.Equal(
            ["New subnote", "Tags…", "Move to [Top level (off), -, Empty, Work, Work › 2026]", "-", "Move to Trash…"],
            Menu(app, "Project.md"));
        app.Model.Sidebar.SetExpanded(app.Row("Project.md"), true);
        Assert.Contains("Move to [Top level, -, Empty, Work, Work › 2026]", Menu(app, "Project/Task.md"));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("Inbox.md", "folder:Work", DropAction.MoveToFolder)]
    [InlineData("Inbox.md", "Project.md", DropAction.MoveUnderNote)]
    [InlineData("Inbox.md", "Inbox.md", DropAction.None)]
    [InlineData("Inbox.md", null, DropAction.None)]
    [InlineData("Work/Notes.md", null, DropAction.MoveToFolder)]
    [InlineData("Work/Notes.md", "folder:Work", DropAction.None)]
    [InlineData("Project/Task.md", "Project.md", DropAction.None)]
    [InlineData("Project.md", "Project/Task.md", DropAction.None)]
    [InlineData("Project.md", "folder:Project", DropAction.None)]
    [InlineData("folder:Work", "folder:Work/2026", DropAction.None)]
    [InlineData("folder:Work", "Work/Notes.md", DropAction.None)]
    [InlineData("folder:Work", "Inbox.md", DropAction.MoveUnderNote)]
    [InlineData("folder:Work/2026", null, DropAction.MoveToFolder)]
    [InlineData("folder:Work", null, DropAction.None)]
    [InlineData("some text from another app", "folder:Work", DropAction.None)]
    [InlineData("folder:Nowhere", "folder:Work", DropAction.None)]
    public void Drops(string item, string? target, DropAction expected) => TestApp.Run(Tree, app =>
    {
        Assert.Equal(expected, app.Model.Sidebar.DropOn(item, target));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_open_note_moves_with_its_cursor_and_keeps_saving() => TestApp.Run(Tree, async app =>
    {
        app.Editor.Type("Inbox\n\ntyping\n");
        await app.Model.Sidebar.DropAsync("Inbox.md", "folder:Work/2026");
        Assert.Equal("Work/2026/Inbox.md", app.Model.Notes.SelectedId);
        Assert.Equal("Work/2026/Inbox.md", app.Model.Sidebar.SelectedRow?.Id);
        Assert.Single(app.Editor.Loaded);

        app.Editor.Type("Inbox\n\nmoved\n");
        await app.AutosaveAsync();
        Assert.Equal("Inbox\n\nmoved\n", app.Read("Work/2026/Inbox.md"));
        Assert.False(app.Exists("Inbox.md"));
    });

    [Fact]
    public void Dropping_a_folder_on_a_note_makes_it_a_parent() => TestApp.Run(Tree, async app =>
    {
        await app.Model.Sidebar.DropAsync("folder:Work", "Inbox.md");
        Assert.True(app.Exists("Inbox/Work/2026/Plan.md"));
        Assert.Contains("  folder:Inbox/Work", app.Rows());
    });

    [Fact]
    public void A_folder_moves_while_its_note_is_open_and_moves_queue_up() => TestApp.Run(Tree, async app =>
    {
        await app.Model.Notes.SelectAsync("Work/2026/Plan.md");
        _ = app.Model.Notes.RenameFolderAsync("Work", "Job");
        // Asked for before the rename happened, with the old paths.
        _ = app.Model.Notes.MoveFolderAsync("Work/2026", "Empty");
        await app.Model.Notes.MoveNoteAsync("Work/Notes.md", "");
        Assert.Null(app.Model.Notes.Message);
        Assert.Equal("Empty/2026/Plan.md", app.Model.Notes.SelectedId);
        Assert.True(app.Exists("Notes.md"));
    });

    [Fact]
    public void A_new_folder_is_selected() => TestApp.Run(Tree, async app =>
    {
        await app.Model.Sidebar.SelectAsync(app.Row("folder:Work"));
        app.Model.Sidebar.AskNewFolder();
        var dialog = Assert.IsType<FolderNameModel>(app.Model.Sidebar.Dialog);
        Assert.Equal(("New folder", "New folder", "Create"), (dialog.Title, dialog.Name, dialog.AcceptText));
        dialog.Name = "  ";
        Assert.False(dialog.CanAccept);
        dialog.Name = " 2027 ";
        await dialog.AcceptAsync();
        Assert.Null(app.Model.Sidebar.Dialog);
        Assert.Equal("folder:Work/2027", app.Model.Sidebar.SelectedRow?.Id);
    });

    [Fact]
    public void Renaming_a_folder_keeps_it_selected_and_expanded() => TestApp.Run(Tree, async app =>
    {
        app.Model.Sidebar.SetExpanded(app.Row("folder:Work"), true);
        await app.Model.Sidebar.SelectAsync(app.Row("folder:Work"));
        app.Model.Sidebar.AskRenameFolder("Work");
        await Rename(app, "Job");
        Assert.Equal("Job", app.Model.Sidebar.SelectedFolder);
        Assert.Contains("  Job/Notes.md", app.Rows());
    });

    [Fact]
    public void A_new_subnote_opens_under_its_parent() => TestApp.Run(Tree, async app =>
    {
        await app.Model.Sidebar.NewSubnoteAsync("Inbox.md");
        Assert.Equal("Inbox/Untitled.md", app.Model.Notes.SelectedId);
        Assert.Contains("  Inbox/Untitled.md", app.Rows());
    });

    [Fact]
    public void The_tag_editor_cleans_and_suggests() => TestApp.Run(Tree, async app =>
    {
        app.Editor.Type("Inbox\n\nbeing typed\n");
        app.Model.Sidebar.AskTags("Inbox.md");
        var dialog = Assert.IsType<TagEditorModel>(app.Model.Sidebar.Dialog);
        dialog.Text = " #ideas, IDEAS,, big";
        Assert.Equal(["ideas", "big"], dialog.Tags);
        Assert.Single(dialog.Suggestions);
        dialog.Add("home");
        Assert.Equal("ideas, big, home", dialog.Text);
        await dialog.AcceptAsync();
        await app.AutosaveAsync();
        Assert.Equal("---\ntags: [ideas, big, home]\n---\nInbox\n\nbeing typed\n", app.Read("Inbox.md"));
        Assert.Equal(["ideas", "big", "home"], app.Row("Inbox.md").Tags);
    });

    [Fact]
    public void The_delete_key_is_about_the_selection() => TestApp.Run(Tree, async app =>
    {
        app.Model.Sidebar.AskTrashSelection();
        Assert.Equal("Move “Inbox” to the Trash?", app.Model.Sidebar.Dialog!.Title);
        app.Model.Sidebar.Dialog = null; // Cancelled.
        Assert.True(app.Exists("Inbox.md"));

        await app.Model.Sidebar.SelectAsync(app.Row("folder:Work"));
        app.Model.Sidebar.AskTrashSelection();
        Assert.StartsWith("Move “Work” and everything", app.Model.Sidebar.Dialog!.Title, StringComparison.Ordinal);
    });

    private static Task Rename(TestApp app, string name)
    {
        var dialog = Assert.IsType<FolderNameModel>(app.Model.Sidebar.Dialog);
        dialog.Name = name;
        return dialog.AcceptAsync();
    }
}
