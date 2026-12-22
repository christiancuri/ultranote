using System.Text.Json;

namespace UltraNote.Core.Tests;

/// <summary>The cases in <c>shared/vectors/notes/</c>, which the macOS app's tests read too.</summary>
public class SharedVectorTests
{
    private static JsonElement Load(string name) =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "vectors", "notes", name + ".json"))).RootElement;

    private static void ForEach(JsonElement vectors, string list, Action<JsonElement> check)
    {
        var items = vectors.GetProperty(list).EnumerateArray().ToList();
        Assert.NotEmpty(items);
        Assert.All(items, check);
    }

    private static string Text(JsonElement item, string name) => item.GetProperty(name).GetString()!;

    private static string[] Texts(JsonElement item, string name) =>
        item.TryGetProperty(name, out var list) ? [.. list.EnumerateArray().Select(value => value.GetString()!)] : [];

    private static List<Note> Notes(JsonElement item) => [.. item.GetProperty("notes").EnumerateArray().Select(note =>
    {
        var markdown = note.TryGetProperty("markdown", out var text) ? text.GetString()! : FrontMatter.WithTags("# N\n", Texts(note, "tags"));
        return new Note(Text(note, "id"), "/n/" + Text(note, "id"), markdown, DateTimeOffset.UnixEpoch);
    })];

    [Fact]
    public void Titles_and_snippets() => ForEach(Load("text"), "cases", item =>
    {
        Assert.Equal(Text(item, "title"), NoteText.Title(Text(item, "markdown")));
        Assert.Equal(Text(item, "snippet"), NoteText.Snippet(Text(item, "markdown")));
    });

    [Fact]
    public void File_names()
    {
        var vectors = Load("file-names");
        ForEach(vectors, "base", item =>
        {
            var expected = Text(item, "base");
            Assert.Equal(expected, NoteFileName.BaseFor(Text(item, "title")));
            Assert.Equal(expected, NoteFileName.BaseFor(expected));
            Assert.InRange(expected.Length, 1, NoteFileName.MaxBaseLength);
        });
        ForEach(vectors, "baseForCurrent", item =>
            Assert.Equal(Text(item, "base"), NoteFileName.BaseFor(Text(item, "title"), Text(item, "current"))));
        ForEach(vectors, "follows", item =>
            Assert.Equal(item.GetProperty("follows").GetBoolean(), NoteFileName.Follows(Text(item, "fileName"), Text(item, "base"))));
        ForEach(vectors, "unique", item =>
            Assert.Equal(Text(item, "fileName"), NoteFileName.Unique(Text(item, "base"), Texts(item, "taken"))));
        ForEach(vectors, "uniqueStem", item =>
            Assert.Equal(Text(item, "stem"), NoteFileName.UniqueStem(Text(item, "base"), Texts(item, "taken"))));
        ForEach(vectors, "paths", item =>
        {
            var path = Text(item, "path");
            Assert.Equal(
                (Text(item, "parent"), Text(item, "name"), Text(item, "stem")), (NotePath.Parent(path), NotePath.Name(path), NotePath.Stem(path)));
        });
    }

    [Fact]
    public void Front_matter()
    {
        var vectors = Load("front-matter");
        ForEach(vectors, "split", item =>
            Assert.Equal((Text(item, "header"), Text(item, "body")), FrontMatter.Split(Text(item, "markdown"))));
        ForEach(vectors, "tags", item => Assert.Equal(Texts(item, "tags"), FrontMatter.Tags(Text(item, "markdown"))));
        ForEach(vectors, "settingTags", item =>
        {
            var result = FrontMatter.WithTags(Text(item, "markdown"), Texts(item, "tags"));
            Assert.Equal(Text(item, "result"), result);
            Assert.Equal(FrontMatter.Normalize(Texts(item, "tags")), FrontMatter.Tags(result));
        });
    }

    [Fact]
    public void Encodings() => ForEach(Load("encodings"), "cases", item =>
    {
        static byte[] Bytes(string hex) => Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal));
        var bytes = Bytes(Text(item, "bytes"));
        Assert.Equal(Text(item, "text"), NoteEncoding.Decode(bytes));
        Assert.Equal(Bytes(Text(item, "edited")), NoteEncoding.Encode(Text(item, "edit"), bytes));
    });

    [Fact]
    public void Search()
    {
        var vectors = Load("search");
        var notes = Notes(vectors);
        ForEach(vectors, "queries", item =>
            Assert.Equal(Texts(item, "ids"), NoteSearch.Filter(notes, Text(item, "query")).Select(note => note.Id)));
    }

    [Fact]
    public void Tree()
    {
        static IEnumerable<string> Rows(IEnumerable<NoteTreeNode> nodes, string indent = "") =>
            nodes.SelectMany(node => Rows(node.Children, indent + "  ").Prepend(indent + node.Id));

        var vectors = Load("tree");
        ForEach(vectors, "trees", item => Assert.Equal(Texts(item, "rows"), Rows(NoteTree.Build(Notes(item), Texts(item, "folders")))));
        ForEach(vectors, "tags", item => Assert.Equal(Texts(item, "tags"), NoteTree.Tags(Notes(item))));
        ForEach(vectors, "tagged", item =>
            Assert.Equal(Texts(item, "ids"), NoteTree.WithTag(Notes(item), Text(item, "tag")).Select(note => note.Id)));
        ForEach(vectors, "remap", item =>
            Assert.Equal(Text(item, "result"), NoteTree.Remap(Text(item, "id"), Text(item, "from"), Text(item, "to"))));
    }

    [Fact]
    public void Trash()
    {
        var vectors = Load("trash");
        ForEach(vectors, "entryNames", item => Assert.Equal(
            Text(item, "name"),
            NoteStore.EntryName(DateTimeOffset.UnixEpoch.AddSeconds(item.GetProperty("deletedAt").GetDouble()), Text(item, "random"))));
        ForEach(vectors, "deletionDates", item =>
        {
            var seconds = item.GetProperty("seconds");
            Assert.Equal(
                seconds.ValueKind == JsonValueKind.Null ? null : DateTimeOffset.FromUnixTimeSeconds(seconds.GetInt64()),
                NoteStore.DeletionDate(Text(item, "name")));
        });
        ForEach(vectors, "origins", item => Assert.Equal(Text(item, "folder"), NoteStore.OriginFolder(Text(item, "text"))));
    }
}
