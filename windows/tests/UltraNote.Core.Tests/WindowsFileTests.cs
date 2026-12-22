using System.Diagnostics;

namespace UltraNote.Core.Tests;

/// <summary>What only a real NTFS volume can show.</summary>
public class WindowsFileTests
{
    private static FileStream Hold(string path, FileShare share = FileShare.None) => new(path, FileMode.Open, FileAccess.Read, share);

    [WindowsFact]
    public async Task Entries_with_the_hidden_attribute_are_skipped_but_their_names_are_taken()
    {
        using var folder = new TemporaryFolder();
        folder.Write("Plan.md", "# Plan");
        folder.MakeDirectory("Secret");
        folder.Write("Secret/x.md", "# x");
        File.SetAttributes(folder.Path("Plan.md"), FileAttributes.Hidden);
        File.SetAttributes(folder.Path("Secret"), FileAttributes.Hidden | FileAttributes.Directory);
        var store = new NoteStore(folder.Root);
        Assert.Empty(await store.ListAsync());
        Assert.Empty(await store.FoldersAsync());
        Assert.Equal("Plan 2.md", (await store.CreateAsync("# Plan")).Id);
    }

    [WindowsFact]
    public async Task A_save_waits_for_a_file_held_briefly()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# N\nv1");
        foreach (var share in (FileShare[])[FileShare.None, FileShare.Read])
        {
            using var held = Hold(note.Path, share);
            var save = store.SaveAsync(note.Id, "# N\n" + share);
            await Task.Delay(300);
            Assert.False(save.IsCompleted);
            held.Dispose();
            Assert.IsType<NoteSaved>(await save);
            Assert.Equal("# N\n" + share, folder.Read("N.md"));
        }
    }

    [WindowsFact]
    public async Task A_file_held_for_long_is_a_clear_error_and_nothing_is_lost()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# N\nv1");
        using (Hold(note.Path, FileShare.Read))
        {
            var clock = Stopwatch.StartNew();
            var error = await Assert.ThrowsAsync<NoteFileBusyException>(() => store.SaveAsync(note.Id, "# N\nv2"));
            Assert.Equal(note.Path, error.Path);
            Assert.InRange(clock.Elapsed.TotalSeconds, 1, 6);
            Assert.Equal(["N.md"], folder.Names()); // No temporary file left.
        }
        Assert.Equal("# N\nv1", folder.Read("N.md"));
        using (Hold(note.Path))
        {
            Assert.IsType<DiskUnchanged>(await store.GetDiskStateAsync(note.Id));
            await Assert.ThrowsAsync<NoteFileBusyException>(() => store.OpenAsync(note.Id));
        }
        Assert.IsType<NoteSaved>(await store.SaveAsync(note.Id, "# N\nv2"));
        Assert.Equal("# N\nv2", folder.Read("N.md"));
    }

    [WindowsFact]
    public async Task A_reader_that_shares_delete_does_not_block_a_save()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# N\nv1");
        using (Hold(note.Path, FileShare.ReadWrite | FileShare.Delete))
        {
            await store.SaveAsync(note.Id, "# N\nv2");
        }
        Assert.Equal("# N\nv2", folder.Read("N.md"));
    }

    [WindowsFact]
    public async Task A_read_only_file_is_left_alone_at_once()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# N\nv1");
        File.SetAttributes(note.Path, FileAttributes.ReadOnly);
        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.SaveAsync(note.Id, "# N\nv2"));
        Assert.True(clock.Elapsed.TotalSeconds < 1);
        Assert.Equal(["N.md"], folder.Names());
        Assert.Equal("# N\nv1", folder.Read("N.md"));
        // The Trash deletes it all the same.
        await store.TrashAsync(note.Id);
        await store.EmptyTrashAsync();
        Assert.Empty(Directory.GetFileSystemEntries(store.TrashFolder));
    }

    [WindowsFact]
    public async Task A_rename_that_fails_moves_nothing_and_is_tried_again()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# Old");
        var child = await store.CreateChildAsync(note.Id);
        using (Hold(child.Path, FileShare.Read))
        {
            // The text is saved; only the children folder cannot be renamed.
            await Assert.ThrowsAsync<NoteFileBusyException>(() => store.SaveAsync(note.Id, "# New"));
            Assert.Equal(["Old", "Old.md"], folder.Names());
            Assert.Equal("# New", folder.Read("Old.md"));
        }
        Assert.Equal("New.md", Assert.IsType<NoteSaved>(await store.SaveAsync(note.Id, "# New")).Note.Id);
        Assert.Equal(["New", "New.md"], folder.Names());
    }

    [WindowsFact]
    public async Task A_folder_in_use_does_not_go_to_the_trash_by_halves()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# Parent");
        var child = await store.CreateChildAsync(note.Id);
        using (Hold(child.Path, FileShare.Read))
        {
            await Assert.ThrowsAsync<NoteFileBusyException>(() => store.TrashAsync(note.Id));
        }
        Assert.True(folder.Exists("Parent.md") && folder.Exists("Parent/Untitled.md"));
        Assert.Empty(Directory.GetFileSystemEntries(store.TrashFolder));
    }

    [WindowsFact]
    public async Task A_save_keeps_the_creation_date()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# N\nv1");
        var created = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetCreationTimeUtc(note.Path, created);
        await store.SaveAsync(note.Id, "# N\nv2");
        Assert.Equal(created, File.GetCreationTimeUtc(note.Path));
    }

    [WindowsFact]
    public async Task Paths_longer_than_260_work()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var path = "";
        for (var level = 0; level < 4; level++)
        {
            path = await store.CreateFolderAsync(new string((char)('a' + level), 100), path);
        }
        var note = await store.CreateAsync("# Deep\nv1", path);
        Assert.True(note.Path.Length > 400);
        await store.SaveAsync(note.Id, "# Deeper\nv2");
        Assert.Equal(path + "/Deeper.md", Assert.Single(await store.ListAsync()).Id);
        await store.TrashFolderAsync(path.Split('/')[0]);
        await store.EmptyTrashAsync();
        Assert.Equal([".trash"], folder.Names());
    }

    [WindowsFact]
    public async Task Online_only_files_are_listed_without_downloading_them()
    {
        using var folder = new TemporaryFolder();
        using var cloud = new CloudFolder(folder.Root);
        cloud.Add(folder.Root, "Away.md", 1_000);
        cloud.Add(folder.Root, "Work", null);
        cloud.Add(folder.Path("Work"), "Plan.md", 1_000);
        folder.Write("Here.md", "# Here\ntext");
        var store = new NoteStore(folder.Root);

        var notes = (await store.ListAsync()).ToDictionary(note => note.Id);
        Assert.Equal(["Away.md", "Here.md", "Work/Plan.md"], notes.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((true, "Away", ""), (notes["Away.md"].IsOnlineOnly, notes["Away.md"].Title, notes["Away.md"].Body));
        Assert.True(notes["Work/Plan.md"].IsOnlineOnly);
        Assert.False(notes["Here.md"].IsOnlineOnly);
        Assert.Equal(["Work"], await store.FoldersAsync());
        // Opening does need the content, and there is no provider to ask here.
        await Assert.ThrowsAnyAsync<IOException>(() => store.OpenAsync("Away.md"));

        await store.TrashFolderAsync("Work");
        Assert.Equal(1, Assert.Single(await store.TrashedNotesAsync()).ChildCount);
        await store.EmptyTrashAsync();
        await store.TrashAsync("Away.md");
        Assert.Equal("Away", Assert.Single(await store.TrashedNotesAsync()).Title);
        await store.EmptyTrashAsync();
        Assert.Empty(Directory.GetFileSystemEntries(store.TrashFolder));
    }
}
