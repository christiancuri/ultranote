namespace UltraNote.Core.Tests;

public class NoteTrashTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);

    [Fact]
    public async Task Trash_moves_into_the_hidden_trash_folder()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        await store.TrashAsync((await store.CreateAsync("# Trash me\n\nBody")).Id, Now);

        Assert.Equal([".trash"], folder.Names());
        Assert.True(File.GetAttributes(store.TrashFolder).HasFlag(FileAttributes.Hidden));
        Assert.Empty(await store.ListAsync());
        var trashed = Assert.Single(await store.TrashedNotesAsync());
        Assert.Matches("^1700000000-[0-9a-f]{8}$", trashed.Id);
        Assert.Equal(("Trash me.md", "Trash me", "Body", Now), (trashed.FileName, trashed.Title, trashed.Snippet, trashed.DeletedAt));
        Assert.Equal(Now.AddDays(30), trashed.Expiry(30));
        Assert.False(folder.Exists($".trash/{trashed.Id}/.origin"));
    }

    [Fact]
    public async Task Trashing_a_missing_note_fails()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        await Assert.ThrowsAsync<NoteNotFoundException>(() => store.TrashAsync("Nope.md"));
        Assert.Empty(await store.TrashedNotesAsync());
    }

    [Fact]
    public async Task Same_name_twice_keeps_both()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        await store.TrashAsync((await store.CreateAsync("# Same\n\none")).Id, DateTimeOffset.FromUnixTimeSeconds(100));
        await store.TrashAsync((await store.CreateAsync("# Same\n\ntwo")).Id, DateTimeOffset.FromUnixTimeSeconds(200));
        Assert.Equal(["two", "one"], (await store.TrashedNotesAsync()).Select(note => note.Snippet));
    }

    [Fact]
    public async Task Restore_puts_it_back_under_a_free_name()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        await store.TrashAsync((await store.CreateAsync("# Plan\n\nold")).Id);
        await store.CreateAsync("# Plan\n\nnew");
        var restored = await store.RestoreAsync((await store.TrashedNotesAsync())[0].Id);
        Assert.Equal("Plan 2.md", restored?.Id);
        Assert.Equal("# Plan\n\nold", folder.Read("Plan 2.md"));
        Assert.Empty(Directory.GetFileSystemEntries(store.TrashFolder));
    }

    [Fact]
    public async Task Delete_permanently_and_empty()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        foreach (var name in (string[])["A", "B", "C"])
        {
            await store.TrashAsync((await store.CreateAsync("# " + name)).Id);
        }
        await store.DeletePermanentlyAsync((await store.TrashedNotesAsync())[0].Id);
        Assert.Equal(2, (await store.TrashedNotesAsync()).Count);
        foreach (var id in (string[])["..", ".", "", "a/b", "..\\x", "missing"])
        {
            await Assert.ThrowsAsync<NoteNotFoundException>(() => store.DeletePermanentlyAsync(id));
        }
        await store.EmptyTrashAsync();
        Assert.Empty(await store.TrashedNotesAsync());
        Assert.Equal([".trash"], folder.Names()); // The notes folder itself is untouched.
    }

    [Fact]
    public async Task Purge_removes_only_expired_entries()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        foreach (var (name, days) in ((string, int)[])[("Old", 31), ("Edge", 30), ("Fresh", 29)])
        {
            await store.TrashAsync((await store.CreateAsync("# " + name)).Id, Now.AddDays(-days));
        }
        Assert.Equal(2, await store.PurgeTrashAsync(30, Now));
        Assert.Equal(["Fresh"], (await store.TrashedNotesAsync()).Select(note => note.Title));
    }

    [Fact]
    public async Task Foreign_entries_are_skipped_or_kept()
    {
        using var folder = new TemporaryFolder();
        folder.MakeDirectory(".trash/junk");
        folder.Write(".trash/junk/readme.txt", "x");
        folder.MakeDirectory(".trash/manual/More");
        folder.Write(".trash/manual/Manual.md", "# Manual");
        folder.Write(".trash/manual/Other.md", "# Other");
        var store = new NoteStore(folder.Root);
        // No timestamp: falls back to the folder's date.
        var trashed = Assert.Single(await store.TrashedNotesAsync());
        Assert.InRange(trashed.DeletedAt, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
        await store.RestoreAsync("manual");
        await store.RestoreAsync("manual"); // The rest was not thrown away.
        Assert.Equal(2, (await store.ListAsync()).Count);
        Assert.False(folder.Exists(".trash/manual"));
    }

    [Fact]
    public async Task Note_in_a_folder_restores_to_its_folder()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var inner = await store.CreateFolderAsync("Inner", await store.CreateFolderAsync("Work"));
        await store.TrashAsync((await store.CreateAsync("# Deep\n\nx", inner)).Id);
        var trashed = Assert.Single(await store.TrashedNotesAsync());
        Assert.Equal(("Work/Inner", false, 0), (trashed.OriginalFolder, trashed.IsFolder, trashed.ChildCount));
        Assert.Equal("Work/Inner", folder.Read($".trash/{trashed.Id}/.origin"));
        // The folder is gone meanwhile: restore recreates it.
        Directory.Delete(folder.Path("Work"), recursive: true);
        Assert.Equal("Work/Inner/Deep.md", (await store.RestoreAsync(trashed.Id))?.Id);
        Assert.Empty(await store.TrashedNotesAsync());
    }

    [Fact]
    public async Task Restore_falls_back_to_the_top_level()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        await store.TrashAsync((await store.CreateAsync("# N", await store.CreateFolderAsync("Work"))).Id);
        // A file now sits where the folder was: it cannot be recreated.
        Directory.Delete(folder.Path("Work"));
        folder.Write("Work", "blocker");
        Assert.Equal("N.md", (await store.RestoreAsync((await store.TrashedNotesAsync())[0].Id))?.Id);
    }

    [Fact]
    public async Task Parent_note_trashes_with_its_children()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var parent = await store.CreateAsync("# Project\n\nabout");
        var child = await store.CreateChildAsync(parent.Id);
        await store.CreateChildAsync(parent.Id);
        await store.OpenAsync(child.Id);
        await store.TrashAsync(parent.Id);

        Assert.Equal([".trash"], folder.Names());
        var trashed = Assert.Single(await store.TrashedNotesAsync());
        Assert.Equal(("Project", false, 2), (trashed.Title, trashed.IsFolder, trashed.ChildCount));
        Assert.IsType<DiskMissing>(await store.GetDiskStateAsync(child.Id));

        var restored = await store.RestoreAsync(trashed.Id);
        Assert.Equal(("Project.md", true), (restored?.Id, restored?.IsParent));
        Assert.True(folder.Exists("Project/Untitled.md") && folder.Exists("Project/Untitled 2.md"));
    }

    [Fact]
    public async Task Folder_trashes_as_one_entry()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var work = await store.CreateFolderAsync("Work");
        var inner = await store.CreateFolderAsync("Inner", work);
        await store.CreateAsync("# A", inner);
        await store.CreateAsync("# B", inner);
        await store.TrashFolderAsync(inner, Now);

        Assert.Equal(["Work"], await store.FoldersAsync());
        var trashed = Assert.Single(await store.TrashedNotesAsync());
        Assert.Equal((true, "Inner", 2, "Work", Now), (trashed.IsFolder, trashed.Title, trashed.ChildCount, trashed.OriginalFolder, trashed.DeletedAt));

        // A new folder took the name meanwhile: the restored one gets a suffix.
        await store.CreateFolderAsync("Inner", work);
        Assert.Null(await store.RestoreAsync(trashed.Id));
        Assert.Equal(["Work", "Work/Inner", "Work/Inner 2"], await store.FoldersAsync());
        Assert.True(folder.Exists("Work/Inner 2/A.md"));
    }

    [Fact]
    public async Task Trashing_a_parent_folder_takes_its_note()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        await store.CreateChildAsync((await store.CreateAsync("# Project")).Id);
        await store.TrashFolderAsync("Project");
        Assert.Equal([".trash"], folder.Names());
        var trashed = Assert.Single(await store.TrashedNotesAsync());
        Assert.Equal(("Project.md", 1), (trashed.FileName, trashed.ChildCount));
        await Assert.ThrowsAsync<InvalidNotePathException>(() => store.TrashFolderAsync(""));
    }

    [Fact]
    public async Task Deleting_a_folder_with_a_link_leaves_the_target_alone()
    {
        using var folder = new TemporaryFolder();
        using var outside = new TemporaryFolder();
        outside.MakeDirectory("Deep");
        outside.Write("Deep/Keep.md", "# Keep");
        var store = new NoteStore(folder.Root);
        foreach (var name in (string[])["One", "Two"])
        {
            await store.CreateAsync("# N", await store.CreateFolderAsync(name));
            folder.MakeDirectory(name + "/Sub");
            TestLinks.Create(folder.Path(name + "/Sub/Link"), outside.Root);
            await store.TrashFolderAsync(name);
        }
        var trashed = await store.TrashedNotesAsync();
        Assert.All(trashed, entry => Assert.Equal(1, entry.ChildCount));
        await store.DeletePermanentlyAsync(trashed[0].Id);
        await store.EmptyTrashAsync();
        Assert.Empty(Directory.GetFileSystemEntries(store.TrashFolder));
        Assert.Equal("# Keep", outside.Read("Deep/Keep.md"));
    }
}
