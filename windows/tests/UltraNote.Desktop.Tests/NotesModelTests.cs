using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests;

/// <summary>Opening, saving and switching notes.</summary>
public sealed class NotesModelTests
{
    private static void TwoNotes(TestApp app)
    {
        app.Write("A.md", "A\n\nfirst\n");
        app.Write("B.md", "B\n\nsecond\n");
    }

    [Fact]
    public void Start_opens_the_most_recent_note_without_writing_it() => TestApp.Run(
        app => app.Write("Old style.md", "\uFEFF# Title\r\n\r\nText\r\n"),
        async app =>
        {
            var bytes = File.ReadAllBytes(app.PathOf("Old style.md"));
            Assert.Equal("Old style.md", app.Model.Notes.SelectedId);
            Assert.True(app.Editor.IsEditable);
            Assert.Equal("Title", app.Model.WindowTitle);

            Assert.True(await app.Model.SaveBeforeClosingAsync());
            Assert.Equal(bytes, File.ReadAllBytes(app.PathOf("Old style.md")));
        });

    [Fact]
    public void Start_opens_the_last_open_note() => TestApp.Run(TwoNotes, async app =>
    {
        await app.Model.Notes.SelectAsync("B.md");
        await app.Model.SaveBeforeClosingAsync();
        app.Model.Dispose();

        await app.StartAsync();
        Assert.Equal("B.md", app.Model.Notes.SelectedId);
        Assert.StartsWith("B", app.Editor.Text, StringComparison.Ordinal);
    });

    [Fact]
    public void Start_with_an_empty_folder_leaves_the_editor_locked() => TestApp.Run(_ => { }, app =>
    {
        Assert.True(app.Model.Notes.IsLoaded);
        Assert.Null(app.Model.Notes.SelectedId);
        Assert.False(app.Editor.IsEditable);
        Assert.Equal("No notes", app.Model.PlaceholderTitle);
        Assert.Equal("Press Ctrl+N to write your first note.", app.Model.PlaceholderText);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_list_does_not_wait_for_the_editor() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        TwoNotes(app);
        var ready = new TaskCompletionSource();
        app.Editor.Ready = ready.Task;
        var starting = app.StartAsync();
        await UiThread.Until(() => app.Model.Notes.IsLoaded);
        Assert.Equal(2, app.Model.Sidebar.Rows.Count);
        Assert.False(app.Editor.IsEditable);

        ready.SetResult();
        await starting;
        Assert.Equal("A.md", app.Model.Notes.SelectedId);
    });

    [Fact]
    public void Typing_is_saved_300_ms_after_the_last_key() => TestApp.Run(TwoNotes, async app =>
    {
        app.Editor.Type("A\n\nfirst!\n");
        app.Time.Advance(TimeSpan.FromMilliseconds(299));
        await app.Model.Notes.WhenIdleAsync();
        Assert.Equal("A\n\nfirst\n", app.Read("A.md"));

        app.Time.Advance(TimeSpan.FromMilliseconds(1));
        await app.Model.Notes.WhenIdleAsync();
        Assert.Equal("A\n\nfirst!\n", app.Read("A.md"));
        Assert.Null(app.Model.Notes.SaveError);
    });

    [Fact]
    public void Switching_saves_without_waiting_for_the_debounce() => TestApp.Run(TwoNotes, async app =>
    {
        app.Editor.Type("A\n\nlast word\n");
        await app.Model.Notes.SelectAsync("B.md");

        Assert.Equal("A\n\nlast word\n", app.Read("A.md"));
        Assert.Equal("B\n\nsecond\n", app.Editor.Text);
        Assert.Equal("B.md", app.Model.Notes.SelectedId);
    });

    [Fact]
    public void Keys_pressed_while_the_next_note_is_read_are_saved_too() => TestApp.Run(TwoNotes, async app =>
    {
        app.Editor.AfterNextGet = () => app.Editor.Type("A\n\ntyped during the switch\n");
        await app.Model.Notes.SelectAsync("B.md");

        Assert.Equal("A\n\ntyped during the switch\n", app.Read("A.md"));
        Assert.Equal("B\n\nsecond\n", app.Read("B.md"));
    });

    [Fact]
    public void A_key_pressed_while_a_note_opens_is_saved() => TestApp.Run(TwoNotes, async app =>
    {
        app.Editor.AfterNextLoad = () =>
        {
            app.Editor.IsEditable = true;
            app.Editor.Type("B\n\nsecond, early\n");
        };
        await app.Model.Notes.SelectAsync("B.md");
        await app.AutosaveAsync();
        Assert.Equal("B\n\nsecond, early\n", app.Read("B.md"));
    });

    [Fact]
    public void Of_several_fast_clicks_only_the_last_note_opens() => TestApp.Run(
        app =>
        {
            TwoNotes(app);
            app.Write("C.md", "C\n");
            app.Write("D.md", "D\n");
        },
        async app =>
        {
            app.Editor.Type("A\n\nedited\n");
            app.Editor.Loaded.Clear();
            _ = app.Model.Notes.SelectAsync("B.md");
            _ = app.Model.Notes.SelectAsync("C.md");
            var last = app.Model.Notes.SelectAsync("D.md");
            Assert.Equal("D.md", app.Model.Notes.SelectedId);
            await last;

            Assert.Equal(["D\n"], app.Editor.Loaded);
            Assert.Equal("D.md", app.Model.Notes.SelectedId);
            Assert.Equal("A\n\nedited\n", app.Read("A.md"));
        });

    [Fact]
    public void Going_back_to_the_open_note_before_the_other_one_opened_stays_there() => TestApp.Run(TwoNotes, async app =>
    {
        _ = app.Model.Notes.SelectAsync("B.md");
        await app.Model.Notes.SelectAsync("A.md");
        Assert.Equal("A.md", app.Model.Notes.SelectedId);
        Assert.Equal("A\n\nfirst\n", app.Editor.Text);
    });

    [Fact]
    public void A_save_that_ends_after_a_click_keeps_the_clicked_note_selected() => TestApp.Run(TwoNotes, async app =>
    {
        app.Editor.Type("New title\n\nfirst\n");
        app.Time.Advance(TimeSpan.FromMilliseconds(300)); // The save is queued and renames the file.
        var switching = app.Model.Notes.SelectAsync("B.md");
        await switching;

        Assert.Equal("B.md", app.Model.Notes.SelectedId);
        Assert.Equal(["B.md", "New title.md"], app.Files());
        Assert.Equal("New title\n\nfirst\n", app.Read("New title.md"));
    });

    [Fact]
    public void A_late_edit_of_the_previous_note_does_not_touch_the_open_one() => TestApp.Run(TwoNotes, async app =>
    {
        var old = app.Editor.Token;
        await app.Model.Notes.SelectAsync("B.md");
        app.Editor.Send(old, "A\n\nlate\n");
        await app.Model.Notes.WhenIdleAsync();
        app.Editor.IsBroken = true; // Then the message is all there is, and it is about another note.
        app.Editor.Send(old, "A\n\nlater\n");
        await app.Model.Notes.WhenIdleAsync();
        Assert.Equal("A\n\nfirst\n", app.Read("A.md"));
        Assert.Equal("B\n\nsecond\n", app.Read("B.md"));
    });

    [Fact]
    public void A_new_title_renames_the_file_and_the_selection_follows() => TestApp.Run(TwoNotes, async app =>
    {
        var row = app.Row("A.md");
        app.Editor.Type("Plan\n\nfirst\n");
        await app.AutosaveAsync();

        Assert.Equal("Plan.md", app.Model.Notes.SelectedId);
        Assert.Equal("Plan", app.Model.WindowTitle);
        Assert.Same(row, app.Model.Sidebar.SelectedRow); // The list does not flicker.
        Assert.Equal("Plan", row.Title);
        Assert.Single(app.Editor.Loaded);
    });

    [Fact]
    public void Clicking_a_subnote_right_after_renaming_its_parent_finds_it() => TestApp.Run(
        app =>
        {
            app.Write("Project.md", "Project\n");
            app.Write("Project/Task.md", "Task\n");
        },
        async app =>
        {
            Assert.Equal("Project.md", app.Model.Notes.SelectedId);
            app.Editor.Type("Product\n");
            await app.Model.Notes.SelectAsync("Project/Task.md");

            Assert.Null(app.Model.Notes.Message);
            Assert.Equal("Product/Task.md", app.Model.Notes.SelectedId);
            Assert.Equal("Task\n", app.Editor.Text);
        });

    [Fact]
    public void A_new_note_goes_to_the_folder_and_takes_the_focus() => TestApp.Run(TwoNotes, async app =>
    {
        app.Editor.Type("A\n\nbefore\n");
        var id = await app.Model.Notes.NewNoteAsync("Work");
        Assert.Equal("Work/Untitled.md", id);
        Assert.Equal(id, app.Model.Notes.SelectedId);
        Assert.Equal("", app.Editor.Text);
        Assert.Equal(1, app.Editor.FocusCount);
        Assert.Equal("A\n\nbefore\n", app.Read("A.md"));
    });

    [Fact]
    public void Front_matter_never_reaches_the_editor_and_survives_a_save() => TestApp.Run(
        app => app.Write("A.md", "---\ntags: [work]\n---\nA\n"),
        async app =>
        {
            Assert.Equal("A\n", app.Editor.Text);
            app.Editor.Type("A\n\nmore\n");
            await app.AutosaveAsync();
            Assert.Equal("---\ntags: [work]\n---\nA\n\nmore\n", app.Read("A.md"));
        });

    [Fact]
    public void A_note_the_editor_writes_differently_is_not_an_edit() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        app.Write("A.md", "* one\n* two\n");
        app.Write("B.md", "B\n");
        app.Editor.Normalize = text => text.Replace('*', '-');
        await app.StartAsync();
        await app.Model.Notes.SelectAsync("B.md");
        Assert.Equal("* one\n* two\n", app.Read("A.md"));
    });

    [Fact]
    public void A_note_that_is_gone_says_so_and_the_selection_goes_back() => TestApp.Run(TwoNotes, async app =>
    {
        File.Delete(app.PathOf("B.md"));
        await app.Model.Notes.SelectAsync("B.md");
        Assert.Equal("The note “B” is no longer in the notes folder.", app.Model.Notes.Message);
        Assert.Equal("A.md", app.Model.Notes.SelectedId);
        Assert.Equal(["A.md"], app.Rows());
    });

    [Fact]
    public void An_editor_that_cannot_load_a_note_is_locked() => TestApp.Run(TwoNotes, async app =>
    {
        app.Editor.AfterNextGet = () => app.Editor.AfterNextGet = () => app.Editor.IsBroken = true;
        await app.Model.Notes.SelectAsync("B.md");
        Assert.False(app.Editor.IsEditable);
        Assert.Null(app.Model.Notes.SelectedId);
        Assert.NotNull(app.Model.Notes.Message);

        app.Editor.IsBroken = false;
        await app.Model.Notes.SelectAsync("B.md");
        Assert.Equal("B.md", app.Model.Notes.SelectedId);
        Assert.True(app.Editor.IsEditable);
    });

    [Fact]
    public void An_edit_is_saved_from_its_message_when_the_editor_stops_answering() => TestApp.Run(TwoNotes, async app =>
    {
        app.Editor.IsBroken = true;
        app.Editor.Send(app.Editor.Token, "A\n\nfrom the message\n");
        await app.Model.Notes.WhenIdleAsync();
        Assert.Equal("A\n\nfrom the message\n", app.Read("A.md"));
    });

    [Fact]
    public void The_models_refuse_other_threads() => TestApp.Run(TwoNotes, app => Assert.ThrowsAsync<InvalidOperationException>(
        () => Task.Run(() => app.Model.Notes.SetTagsAsync("A.md", []))));

    // Save errors

    [Fact]
    public void A_failed_save_stays_visible_and_keeps_the_text() => TestApp.Run(TwoNotes, async app =>
    {
        app.Lock("A.md", true);
        try
        {
            app.Editor.Type("A\n\nunsaved\n");
            await app.AutosaveAsync();
            Assert.Equal(
                "Your last changes are not saved yet. Windows denied access to the file or folder.", app.Model.Notes.SaveError);
            Assert.Null(app.Model.Notes.Message); // One place says it, not two.

            await app.Model.Notes.SelectAsync("B.md");
            Assert.Equal("A.md", app.Model.Notes.SelectedId);
            Assert.Equal("A\n\nunsaved\n", app.Editor.Text);
            Assert.False(await app.Model.SaveBeforeClosingAsync());
        }
        finally
        {
            app.Lock("A.md", false);
        }
        await app.Model.Notes.RetrySaveAsync();
        Assert.Null(app.Model.Notes.SaveError);
        Assert.Equal("A\n\nunsaved\n", app.Read("A.md"));
        Assert.True(await app.Model.SaveBeforeClosingAsync());
    });

    [Fact]
    public void Undoing_the_change_that_could_not_be_saved_ends_the_error() => TestApp.Run(TwoNotes, async app =>
    {
        app.Lock("A.md", true);
        try
        {
            app.Editor.Type("A\n\nunsaved\n");
            await app.AutosaveAsync();
            app.Editor.Type("A\n\nfirst\n");
            await app.Model.Notes.SelectAsync("B.md");
            Assert.Null(app.Model.Notes.SaveError);
            Assert.Equal("B.md", app.Model.Notes.SelectedId);
        }
        finally
        {
            app.Lock("A.md", false);
        }
    });

    [Fact]
    public void Text_that_cannot_be_saved_can_go_to_a_new_note() => TestApp.Run(
        app => app.Write("A.md", "---\ntags: [x]\n---\nA\n"),
        async app =>
        {
            app.Editor.Type("A\n\nmine\n");
            await app.Model.Notes.SaveAsNewNoteAsync();
            Assert.Equal("A 2.md", app.Model.Notes.SelectedId);
            Assert.Equal("---\ntags: [x]\n---\nA\n", app.Read("A.md"));
            Assert.Equal("---\ntags: [x]\n---\nA\n\nmine\n", app.Read("A 2.md"));

            app.Editor.Type("A\n\nmine too\n");
            await app.AutosaveAsync();
            Assert.Equal("---\ntags: [x]\n---\nA\n\nmine too\n", app.Read("A 2.md"));
        });

    // Notes folder

    [Fact]
    public void Another_folder_opens_after_the_open_note_is_saved() => TestApp.Run(TwoNotes, async app =>
    {
        Directory.CreateDirectory(app.OtherFolder);
        await File.WriteAllTextAsync(Path.Combine(app.OtherFolder, "A.md"), "Other A\n");
        app.Editor.Type("A\n\nbefore leaving\n");
        var folders = new List<string?>();
        app.Model.Notes.FolderChanged += (_, _) => folders.Add(app.Model.Notes.Folder);

        var opening = app.Model.Settings.UseFolderAsync(app.OtherFolder);
        var trashing = app.Model.Notes.TrashNoteAsync("A.md"); // Asked for while the old folder was on screen.
        Assert.True(await opening);
        await trashing;

        Assert.Equal([app.OtherFolder], folders);
        Assert.Equal("A\n\nbefore leaving\n", app.Read("A.md"));
        Assert.Equal("Other A\n", app.Editor.Text);
        Assert.True(File.Exists(Path.Combine(app.OtherFolder, "A.md")));
        Assert.Equal(app.OtherFolder, app.Model.Settings.NotesFolder);
    });

    [Fact]
    public void A_folder_that_cannot_open_changes_nothing() => TestApp.Run(TwoNotes, async app =>
    {
        await File.WriteAllTextAsync(app.OtherFolder, "a file, not a folder");
        Assert.False(await app.Model.Settings.UseFolderAsync(app.OtherFolder));
        Assert.StartsWith("The notes folder could not be opened.", app.Model.Notes.Message, StringComparison.Ordinal);
        Assert.Equal(app.NotesFolder, app.Model.Settings.NotesFolder);
        Assert.Equal("A.md", app.Model.Notes.SelectedId);
    });

    [Fact]
    public void Unsaved_text_keeps_the_current_folder_open() => TestApp.Run(TwoNotes, async app =>
    {
        app.Lock("A.md", true);
        try
        {
            app.Editor.Type("A\n\nunsaved\n");
            Assert.False(await app.Model.Settings.UseFolderAsync(app.OtherFolder));
            Assert.Equal(app.NotesFolder, app.Model.Notes.Folder);
            Assert.Equal("A\n\nunsaved\n", app.Editor.Text);
        }
        finally
        {
            app.Lock("A.md", false);
        }
    });

    [Fact]
    public void A_missing_folder_at_launch_is_an_error_until_another_one_opens() => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        Directory.Delete(app.NotesFolder);
        await File.WriteAllTextAsync(app.NotesFolder, "a file, not a folder");
        await app.StartAsync();
        Assert.NotNull(app.Model.Notes.LoadError);
        Assert.False(app.Model.Notes.IsLoaded);

        Assert.True(await app.Model.Settings.UseFolderAsync(app.OtherFolder));
        Assert.Null(app.Model.Notes.LoadError);
        Assert.True(app.Model.Notes.IsLoaded);
    });
}
