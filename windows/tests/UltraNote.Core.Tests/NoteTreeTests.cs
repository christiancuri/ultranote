namespace UltraNote.Core.Tests;

public class NoteTreeTests
{
    private static Note MakeNote(string id, params string[] tags) =>
        new(id, "/notes/" + id, FrontMatter.WithTags("# " + NotePath.Stem(NotePath.Name(id)), tags), DateTimeOffset.UnixEpoch);

    private static IEnumerable<string> Ids(IEnumerable<NoteTreeNode> nodes) => nodes.Select(node => node.Id);

    [Fact]
    public void Flat_when_nothing_is_organized()
    {
        var tree = NoteTree.Build([MakeNote("B.md"), MakeNote("A.md")], []);
        Assert.Equal(["B.md", "A.md"], Ids(tree));
        Assert.All(tree, node => Assert.Empty(node.Children));
    }

    [Fact]
    public void Folders_first_by_name_then_notes_and_parent_notes_nest()
    {
        Note[] notes = [MakeNote("Top.md"), MakeNote("Project.md"), MakeNote("Project/Child.md"), MakeNote("Work/Plan.md")];
        var tree = NoteTree.Build(notes, ["Project", "Empty", "Work"]);
        Assert.Equal(["folder:Empty", "folder:Work", "Top.md", "Project.md"], Ids(tree));
        Assert.Empty(tree[0].Children);
        Assert.Equal(["Work/Plan.md"], Ids(tree[1].Children));
        Assert.Equal(["Project/Child.md"], Ids(tree[3].Children));
        Assert.IsType<FolderNode>(tree[0]);
        Assert.Same(notes[0], Assert.IsType<NoteNode>(tree[2]).Note);
    }

    [Fact]
    public void Nested_folders()
    {
        var tree = NoteTree.Build([MakeNote("A/B/C.md")], ["A", "A/B"]);
        Assert.Equal(["folder:A"], Ids(tree));
        Assert.Equal(["folder:A/B"], Ids(tree[0].Children));
        Assert.Equal(["A/B/C.md"], Ids(tree[0].Children[0].Children));
    }

    [Fact]
    public void Tags_and_filter()
    {
        Note[] notes = [MakeNote("A.md", "work", "Ideas"), MakeNote("B.md", "Work"), MakeNote("C.md")];
        Assert.Equal(["Ideas", "work"], NoteTree.Tags(notes));
        Assert.Equal(["A.md", "B.md"], NoteTree.WithTag(notes, "WORK").Select(note => note.Id));
    }

    [Fact]
    public void Remap_follows_moves()
    {
        Assert.Equal("Work/Project.md", NoteTree.Remap("Project.md", "Project", "Work/Project"));
        Assert.Equal("Work/Project/Child.md", NoteTree.Remap("Project/Child.md", "Project.md", "Work/Project.md"));
        Assert.Equal("Projects/X.md", NoteTree.Remap("Projects/X.md", "Project", "Other"));
        Assert.Equal("Jobs", NoteTree.Remap("Work", "Work", "Jobs"));
        Assert.Equal("A/B", NoteTreeNode.FolderPath("folder:A/B"));
        Assert.Null(NoteTreeNode.FolderPath("A.md"));
    }

    [Fact]
    public async Task Move_under_a_note_through_its_children_folder()
    {
        using var folder = new TemporaryFolder();
        folder.Write("Project.md", "# Project");
        folder.Write("Loose.md", "# Loose");
        var store = new NoteStore(folder.Root);
        var children = await store.ChildrenFolderAsync("Project.md");
        Assert.Equal("Project", children);
        Assert.Equal("Project/Loose.md", (await store.MoveNoteAsync("Loose.md", children)).Id);
        var tree = NoteTree.Build(await store.ListAsync(), await store.FoldersAsync());
        Assert.Equal(["Project.md"], Ids(tree));
        Assert.Equal(["Project/Loose.md"], Ids(tree[0].Children));
        Assert.Equal("Project", await store.ChildrenFolderAsync("Project.md"));
    }
}
