namespace UltraNote.Core.Tests;

public class NoteFolderTests
{
    private static async Task<Note> Saved(NoteStore store, string id, string body) =>
        Assert.IsType<NoteSaved>(await store.SaveAsync(id, body)).Note;

    [Fact]
    public async Task List_is_recursive_and_skips_hidden_and_attachments()
    {
        using var folder = new TemporaryFolder();
        folder.MakeDirectory("Work/2026/attachments");
        folder.MakeDirectory(".ultranote");
        folder.MakeDirectory("Empty");
        folder.Write("Root.md", "# Root");
        folder.Write("Work/Plan.md", "# Plan");
        folder.Write("Work/2026/Deep.md", "# Deep");
        folder.Write("Work/2026/attachments/x.md", "# Img");
        folder.Write(".ultranote/h.md", "# Hidden");
        folder.Write("Work/.dot.md", "# Dot");
        var store = new NoteStore(folder.Root);

        var notes = await store.ListAsync();
        Assert.Equal(["Root.md", "Work/2026/Deep.md", "Work/Plan.md"], notes.Select(note => note.Id).Order(StringComparer.Ordinal));
        var deep = notes.Single(note => note.Title == "Deep");
        Assert.Equal(("Work/2026", "Deep.md"), (deep.Folder, deep.FileName));
        Assert.Equal(["Empty", "Work", "Work/2026"], await store.FoldersAsync());
    }

    [Fact]
    public async Task Open_strips_front_matter_and_save_keeps_it()
    {
        using var folder = new TemporaryFolder();
        folder.MakeDirectory("Work");
        const string file = "---\ntags: [a, b]\nauthor: me\n---\n# Plan\n\nv1";
        folder.Write("Work/Plan.md", file);
        var store = new NoteStore(folder.Root);

        var note = await store.OpenAsync("Work/Plan.md");
        Assert.Equal(("# Plan\n\nv1", file, "Plan", "v1"), (note.Body, note.Markdown, note.Title, note.Snippet));
        Assert.Equal(["a", "b"], note.Tags);
        for (var pass = 0; pass < 2; pass++)
        {
            Assert.Equal("Work/Plan.md", (await Saved(store, note.Id, "# Plan\n\nv2")).Id);
            Assert.Equal("---\ntags: [a, b]\nauthor: me\n---\n# Plan\n\nv2", folder.Read("Work/Plan.md"));
        }
    }

    [Fact]
    public async Task Conflict_detection_compares_whole_files()
    {
        using var folder = new TemporaryFolder();
        folder.Write("N.md", "---\ntags: [a]\n---\n# N\nv1");
        var store = new NoteStore(folder.Root);
        await store.OpenAsync("N.md");
        // An external change to the front matter only is still a change.
        folder.Write("N.md", "---\ntags: [b]\n---\n# N\nv1");
        var conflict = Assert.IsType<NoteConflict>(await store.SaveAsync("N.md", "# N\nmine"));
        Assert.Equal("N (conflict).md", conflict.Copy.Id);
        Assert.Equal("---\ntags: [a]\n---\n# N\nmine", folder.Read("N (conflict).md"));
        Assert.Equal("---\ntags: [b]\n---\n# N\nv1", folder.Read("N.md"));
    }

    [Fact]
    public async Task Set_tags_rewrites_only_the_front_matter()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# Hello\n\nBody");
        await store.OpenAsync(note.Id);
        var tagged = await store.SetTagsAsync(note.Id, ["work", "#Ideas"]);
        Assert.Equal(["work", "Ideas"], tagged.Tags);
        Assert.Equal("# Hello\n\nBody", tagged.Body);
        Assert.Equal("---\ntags: [work, Ideas]\n---\n# Hello\n\nBody", folder.Read("Hello.md"));
        Assert.IsType<DiskUnchanged>(await store.GetDiskStateAsync(note.Id)); // The conflict base follows.
        // A following save of the body keeps the tags.
        await store.SaveAsync(note.Id, "# Hello\n\nMore");
        Assert.Equal("---\ntags: [work, Ideas]\n---\n# Hello\n\nMore", folder.Read("Hello.md"));
        await store.SetTagsAsync(note.Id, []);
        Assert.Equal("# Hello\n\nMore", folder.Read("Hello.md"));
    }

    [Fact]
    public async Task Save_rename_keeps_the_folder()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# Draft", await store.CreateFolderAsync("Work"));
        Assert.Equal(("Work/Draft.md", "Work"), (note.Id, note.Folder));
        Assert.Equal("Work/Final.md", (await Saved(store, note.Id, "# Final")).Id);
        Assert.True(folder.Exists("Work/Final.md") && !folder.Exists("Work/Draft.md"));
    }

    [Fact]
    public async Task Create_folder_is_unique_and_never_pairs_with_a_note()
    {
        using var folder = new TemporaryFolder();
        folder.Write("Ideas.md", "# Ideas");
        var store = new NoteStore(folder.Root);
        Assert.Equal("Ideas 2", await store.CreateFolderAsync("Ideas")); // Ideas/ would make Ideas.md a parent.
        Assert.Equal("a-b", await store.CreateFolderAsync("a/b"));
        Assert.Equal("a-b/Sub", await store.CreateFolderAsync("Sub", "a-b"));
        await Assert.ThrowsAsync<FolderNotFoundException>(() => store.CreateFolderAsync("X", "Nope"));
        foreach (var path in (string[])["../out", ".trash", "a\\b", "C:", "a-b.", "a-b /x", "a//b", "Attachments"])
        {
            Assert.Equal(path, (await Assert.ThrowsAsync<InvalidNotePathException>(() => store.CreateFolderAsync("X", path))).Path);
            await Assert.ThrowsAsync<InvalidNotePathException>(() => store.CreateAsync("", path));
        }
    }

    [Fact]
    public async Task New_note_avoids_an_unrelated_folder_name()
    {
        using var folder = new TemporaryFolder();
        folder.MakeDirectory("Trip");
        var note = await new NoteStore(folder.Root).CreateAsync("# Trip");
        Assert.Equal(("Trip 2.md", false), (note.Id, note.IsParent));
    }

    [Fact]
    public async Task Create_child_makes_a_parent()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var parent = await store.CreateAsync("# Project");
        Assert.False(parent.IsParent);
        var child = await store.CreateChildAsync(parent.Id);
        Assert.Equal(("Project/Untitled.md", "Project"), (child.Id, child.Folder));
        Assert.Equal("Project/Untitled 2.md", (await store.CreateChildAsync(parent.Id)).Id);
        var reread = await store.OpenAsync(parent.Id);
        Assert.Equal((true, "Project"), (reread.IsParent, reread.ChildrenFolder));
        Assert.Equal("Project.md", await store.ParentNoteIdAsync("Project"));
        Assert.Null(await store.ParentNoteIdAsync("Other"));
    }

    [Fact]
    public async Task Renaming_a_parent_renames_its_folder()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var parent = await store.CreateAsync("# Project");
        await store.OpenAsync((await store.CreateChildAsync(parent.Id)).Id);
        var renamed = await Saved(store, parent.Id, "# Launch");
        Assert.Equal(("Launch.md", true), (renamed.Id, renamed.IsParent));
        Assert.Equal(["Launch", "Launch.md"], folder.Names());
        // The open child follows the move: its conflict base moved with it.
        Assert.IsType<DiskUnchanged>(await store.GetDiskStateAsync("Launch/Untitled.md"));
    }

    [Fact]
    public async Task Parent_rename_avoids_a_taken_folder_name()
    {
        using var folder = new TemporaryFolder();
        folder.MakeDirectory("Launch");
        var store = new NoteStore(folder.Root);
        var parent = await store.CreateAsync("# Project");
        await store.CreateChildAsync(parent.Id);
        var renamed = await store.RenameAsync(parent.Id, "Launch");
        Assert.Equal(("Launch 2.md", true), (renamed.Id, renamed.IsParent));
        Assert.True(folder.Exists("Launch 2/Untitled.md"));
    }

    [Fact]
    public async Task Move_note_and_parent()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var archive = await store.CreateFolderAsync("Archive");
        var plain = await store.CreateAsync("# Plain");
        Assert.Equal("Archive/Plain.md", (await store.MoveNoteAsync(plain.Id, archive)).Id);
        Assert.Equal("Plain.md", (await store.MoveNoteAsync("Archive/Plain.md", "")).Id);

        var parent = await store.CreateAsync("# Project");
        await store.CreateChildAsync(parent.Id);
        var moved = await store.MoveNoteAsync(parent.Id, archive);
        Assert.Equal(("Archive/Project.md", true), (moved.Id, moved.IsParent));
        Assert.True(folder.Exists("Archive/Project/Untitled.md") && !folder.Exists("Project"));
        await Assert.ThrowsAsync<InvalidMoveException>(() => store.MoveNoteAsync("Archive/Project.md", "Archive/Project"));

        // A name collision in the destination gets a suffix.
        await store.MoveNoteAsync("Plain.md", archive);
        var other = await store.CreateAsync("# Plain");
        Assert.Equal("Archive/Plain 2.md", (await store.MoveNoteAsync(other.Id, archive)).Id);
    }

    [Fact]
    public async Task Rename_and_move_folders()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var work = await store.CreateFolderAsync("Work");
        var inner = await store.CreateFolderAsync("Inner", work);
        await store.OpenAsync((await store.CreateAsync("# Deep", inner)).Id);

        Assert.Equal("Job", await store.RenameFolderAsync(work, "Job"));
        Assert.Equal(["Job/Inner/Deep.md"], (await store.ListAsync()).Select(note => note.Id));
        Assert.IsType<DiskUnchanged>(await store.GetDiskStateAsync("Job/Inner/Deep.md"));

        await Assert.ThrowsAsync<InvalidMoveException>(() => store.MoveFolderAsync("Job", "Job/Inner"));
        await Assert.ThrowsAsync<InvalidMoveException>(() => store.MoveFolderAsync("Job", "Job"));
        Assert.Equal("Inner", await store.MoveFolderAsync("Job/Inner", ""));
        Assert.Equal(["Inner", "Job"], await store.FoldersAsync());
        Assert.Equal("Job/Inner", await store.MoveFolderAsync("Inner", "Job"));
        await Assert.ThrowsAsync<InvalidNotePathException>(() => store.RenameFolderAsync("", "X"));
    }

    [Fact]
    public async Task A_folder_can_change_only_its_case()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        await store.CreateFolderAsync("work");
        Assert.Equal("Work", await store.RenameFolderAsync("work", "Work"));
        Assert.Equal(["Work"], folder.Names());
    }

    [Fact]
    public async Task Renaming_a_parent_folder_renames_its_note()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var parent = await store.CreateAsync("# Project");
        await store.CreateChildAsync(parent.Id);
        var destination = await store.CreateFolderAsync("Dest");
        Assert.Equal("Renamed", await store.RenameFolderAsync("Project", "Renamed"));
        Assert.True(folder.Exists("Renamed.md") && folder.Exists("Renamed/Untitled.md"));
        Assert.Equal("Dest/Renamed", await store.MoveFolderAsync("Renamed", destination));
        Assert.True(folder.Exists("Dest/Renamed.md") && folder.Exists("Dest/Renamed/Untitled.md"));
    }
}
