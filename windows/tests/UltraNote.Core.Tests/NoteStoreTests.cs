using System.Text;

namespace UltraNote.Core.Tests;

public class NoteStoreTests
{
    private static async Task<Note> Saved(NoteStore store, string id, string body) =>
        Assert.IsType<NoteSaved>(await store.SaveAsync(id, body)).Note;

    private static async Task<IEnumerable<string>> Ids(NoteStore store) => (await store.ListAsync()).Select(note => note.Id);

    [Fact]
    public async Task Create_list_open_save()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# Hello\n\nWorld");
        Assert.Equal(("Hello.md", "Hello", "World"), (note.Id, note.Title, note.Snippet));
        Assert.Equal("# Hello\n\nWorld", (await store.OpenAsync(note.Id)).Markdown);
        Assert.Equal("Hello.md", (await Saved(store, note.Id, "# Hello\n\nThere")).Id);
        Assert.Equal("# Hello\n\nThere", folder.Read("Hello.md"));
        Assert.Equal(["Hello.md"], await Ids(store));
        Assert.Equal(["Hello.md"], folder.Names());
    }

    [Fact]
    public async Task Prepare_creates_the_folder()
    {
        using var parent = new TemporaryFolder();
        var store = new NoteStore(parent.Path("Nested/UltraNote"));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => store.ListAsync());
        await store.PrepareAsync();
        Assert.Empty(await store.ListAsync());
    }

    [Fact]
    public void The_default_folder_is_in_documents()
    {
        Assert.Equal("UltraNote", Path.GetFileName(NoteStore.DefaultFolder));
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Path.GetDirectoryName(NoteStore.DefaultFolder));
    }

    [Fact]
    public async Task Empty_notes_are_untitled_with_a_suffix()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        Assert.Equal("Untitled.md", (await store.CreateAsync()).Id);
        Assert.Equal("Untitled 2.md", (await store.CreateAsync()).Id);
    }

    [Fact]
    public async Task List_ignores_hidden_attachments_and_other_files()
    {
        using var folder = new TemporaryFolder();
        folder.Write("Visible.md", "# Visible");
        folder.Write(".hidden.md", "# Hidden");
        folder.Write("readme.txt", "text");
        folder.MakeDirectory("attachments");
        folder.Write("attachments/inside.md", "# Inside");
        Assert.Equal(["Visible.md"], await Ids(new NoteStore(folder.Root)));
    }

    [Fact]
    public async Task List_is_sorted_by_modified_date()
    {
        using var folder = new TemporaryFolder();
        foreach (var (name, seconds) in ((string, int)[])[("Old", 1_000), ("New", 3_000), ("Middle", 2_000), ("Also", 2_000)])
        {
            folder.Write(name + ".md", "# " + name);
            File.SetLastWriteTimeUtc(folder.Path(name + ".md"), DateTime.UnixEpoch.AddSeconds(seconds));
        }
        Assert.Equal(["New.md", "Also.md", "Middle.md", "Old.md"], await Ids(new NoteStore(folder.Root)));
    }

    [Fact]
    public async Task Save_renames_when_the_title_changes()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync();
        await store.OpenAsync(note.Id);
        var renamed = await Saved(store, note.Id, "# Trip: Lisbon/Porto\n");
        Assert.Equal("Trip- Lisbon-Porto.md", renamed.Id);
        Assert.Equal(["Trip- Lisbon-Porto.md"], folder.Names());
        // The renamed note is tracked: an external edit to it is detected.
        folder.Write(renamed.Id, "external");
        Assert.IsType<DiskChanged>(await store.GetDiskStateAsync(renamed.Id));
    }

    [Fact]
    public async Task Rename_on_collision_gets_a_suffix_and_is_stable()
    {
        using var folder = new TemporaryFolder();
        folder.Write("Ideas.md", "# Ideas");
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("draft");
        Assert.Equal("Ideas 2.md", (await Saved(store, note.Id, "# Ideas\nmore")).Id);
        // Saving again with the same title keeps the suffixed name.
        Assert.Equal("Ideas 2.md", (await Saved(store, "Ideas 2.md", "# Ideas\nmore and more")).Id);
    }

    [Fact]
    public async Task Explicit_rename()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# hello");
        Assert.Equal("Hello World.md", (await store.RenameAsync(note.Id, "Hello World")).Id);
        Assert.Equal(["Hello World.md"], folder.Names());
    }

    [Fact]
    public async Task External_change_is_reported_and_reloads()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# Note\nv1");
        await store.OpenAsync(note.Id);
        Assert.IsType<DiskUnchanged>(await store.GetDiskStateAsync(note.Id));

        folder.Write(note.Id, "# Note\nv2");
        Assert.Equal("# Note\nv2", Assert.IsType<DiskChanged>(await store.GetDiskStateAsync(note.Id)).Note.Markdown);
        await store.OpenAsync(note.Id);
        Assert.IsType<DiskUnchanged>(await store.GetDiskStateAsync(note.Id));

        File.Delete(note.Path);
        Assert.IsType<DiskMissing>(await store.GetDiskStateAsync(note.Id));
    }

    [Fact]
    public async Task Conflict_writes_a_copy_and_keeps_the_disk_version()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# Note\nv1");
        await store.OpenAsync(note.Id);
        folder.Write(note.Id, "# Note\nexternal");

        var conflict = Assert.IsType<NoteConflict>(await store.SaveAsync(note.Id, "# Note\nmine"));
        Assert.Equal("# Note\nexternal", conflict.Original.Markdown);
        Assert.Equal("Note (conflict).md", conflict.Copy.Id);
        Assert.Equal("# Note\nexternal", folder.Read("Note.md"));
        Assert.Equal("# Note\nmine", folder.Read("Note (conflict).md"));

        // The copy keeps its marker when saved again, even after a title change.
        Assert.Equal("Renamed (conflict).md", (await Saved(store, conflict.Copy.Id, "# Renamed\nmine")).Id);
        // After the conflict the store tracks the external version: the next save is plain.
        await Saved(store, note.Id, "# Note\nmerged");
        Assert.Equal("# Note\nmerged", folder.Read("Note.md"));
    }

    [Fact]
    public async Task Same_content_on_disk_is_no_conflict()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("a");
        await store.OpenAsync(note.Id);
        folder.Write(note.Id, "b");
        await Saved(store, note.Id, "b");
    }

    [Theory]
    [InlineData("Nope.md")]
    [InlineData("../escape.md")]
    [InlineData("/etc/x.md")]
    [InlineData("a\\b.md")]
    [InlineData("a:b.md")]
    [InlineData("Work./x.md")]
    [InlineData("attachments/x.md")]
    [InlineData("notes.txt")]
    public async Task Opening_what_is_not_a_note_throws(string id)
    {
        using var folder = new TemporaryFolder();
        var error = await Assert.ThrowsAsync<NoteNotFoundException>(() => new NoteStore(folder.Root).OpenAsync(id));
        Assert.Equal(id, error.Path);
    }

    [Fact]
    public async Task A_deleted_note_is_written_again_on_save()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# N\nv1");
        File.Delete(note.Path);
        Assert.Equal("N.md", (await Saved(store, note.Id, "# N\nv2")).Id);
        Assert.Equal("# N\nv2", folder.Read("N.md"));
    }

    [Fact]
    public async Task Operations_run_in_the_order_they_were_called()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        var note = await store.CreateAsync("# N\n");
        var saves = Enumerable.Range(0, 100).Select(number => store.SaveAsync(note.Id, $"# N\n{number}")).ToList();
        using var cancelled = new CancellationTokenSource();
        var never = store.SaveAsync(note.Id, "# N\nnever", cancelled.Token);
        await cancelled.CancelAsync();
        var last = store.OpenAsync(note.Id);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => never);
        Assert.Equal("# N\n99", (await last).Body);
        Assert.All(await Task.WhenAll(saves), outcome => Assert.IsType<NoteSaved>(outcome));
    }

    [Fact]
    public async Task A_name_from_the_old_rule_stays_until_the_title_changes()
    {
        // Windows cannot hold `What?.md`; a name with doubled spaces is as foreign to the rule there.
        var old = OperatingSystem.IsWindows() ? "What  now" : "What?";
        using var folder = new TemporaryFolder();
        folder.Write(old + ".md", $"# {old}\n\nv1");
        var store = new NoteStore(folder.Root);

        var note = await store.OpenAsync(old + ".md");
        Assert.Equal(note.Id, (await Saved(store, note.Id, $"# {old}\n\nv2")).Id);
        Assert.Equal(note.Id, (await store.SetTagsAsync(note.Id, ["a"])).Id);
        Assert.Equal(old + "/Untitled.md", (await store.CreateChildAsync(note.Id)).Id);
        Assert.Equal(old, await store.RenameFolderAsync(old, old));
        Assert.Equal([old, old + ".md"], folder.Names());
        Assert.Equal("Later-.md", (await Saved(store, note.Id, "# Later?\n\nv2")).Id);
        Assert.Equal(["Later-", "Later-.md"], folder.Names());
    }

    [Fact]
    public async Task A_file_named_by_hand_stays_until_the_title_changes()
    {
        using var folder = new TemporaryFolder();
        folder.Write("2026-01-05.md", "# Meeting notes\n\nv1");
        var store = new NoteStore(folder.Root);
        // Saved without opening first, too.
        Assert.Equal("2026-01-05.md", (await Saved(store, "2026-01-05.md", "# Meeting notes\n\nv2")).Id);
        Assert.Equal("Meeting.md", (await Saved(store, "2026-01-05.md", "# Meeting\n\nv2")).Id);
    }

    public static TheoryData<byte[]> ForeignBytes() =>
    [
        Encoding.UTF8.GetBytes("---\r\ntags: [a]\r\n---\r\n# Title\r\n\r\nText\r\n"),
        [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("# Title\n\nText\n")],
        [.. Encoding.UTF8.GetBytes("# Title\n\ncaf"), 0xE9],
    ];

    [Theory]
    [MemberData(nameof(ForeignBytes))]
    public async Task An_unchanged_body_keeps_the_original_bytes(byte[] bytes)
    {
        using var folder = new TemporaryFolder();
        var file = folder.Path("Title.md");
        File.WriteAllBytes(file, bytes);
        File.SetLastWriteTimeUtc(file, DateTime.UnixEpoch.AddDays(1));
        var store = new NoteStore(folder.Root);
        await store.ListAsync();
        var note = await store.OpenAsync("Title.md");
        Assert.Equal("Title", note.Title);
        await Saved(store, note.Id, note.Body);
        await Saved(store, note.Id, note.Body.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Equal(DateTime.UnixEpoch.AddDays(1), File.GetLastWriteTimeUtc(file));
    }

    [Fact]
    public async Task An_edit_keeps_the_mark_and_the_header()
    {
        using var folder = new TemporaryFolder();
        folder.Write("T.md", "\uFEFF---\r\ntags: [a]\r\n---\r\n# T\r\nv1");
        var store = new NoteStore(folder.Root);
        var note = await store.OpenAsync("T.md");
        Assert.Equal(["a"], note.Tags);
        Assert.Equal("# T\r\nv1", note.Body);
        await Saved(store, note.Id, "# T\nv2");
        Assert.Equal("\uFEFF---\r\ntags: [a]\r\n---\r\n# T\nv2", folder.Read("T.md"));
        await store.SetTagsAsync(note.Id, ["b"]);
        Assert.Equal("\uFEFF---\r\ntags: [b]\r\n---\r\n# T\nv2", folder.Read("T.md"));
    }

    [Fact]
    public async Task Decomposed_names_from_a_mac_work()
    {
        using var folder = new TemporaryFolder();
        var decomposed = "Ação".Normalize(NormalizationForm.FormD);
        folder.Write(decomposed + ".md", "# Ação\nv1");
        var store = new NoteStore(folder.Root);
        var note = Assert.Single(await store.ListAsync());
        Assert.Equal(note.Id, (await Saved(store, note.Id, "# Ação\nv2")).Id);
        Assert.Equal("Ação 2.md", (await store.CreateAsync("# Ação")).Id);
        Assert.Equal("Ação 3", await store.CreateFolderAsync(decomposed));
    }

    [Fact]
    public async Task Links_are_not_followed()
    {
        using var folder = new TemporaryFolder();
        using var outside = new TemporaryFolder();
        outside.Write("Secret.md", "# Secret");
        folder.Write("Real.md", "# Real");
        TestLinks.Create(folder.Path("Linked"), outside.Root);
        var store = new NoteStore(folder.Root);
        Assert.Equal(["Real.md"], await Ids(store));
        Assert.Empty(await store.FoldersAsync());
    }
}
