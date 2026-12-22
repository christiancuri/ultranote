using System.Text;

namespace UltraNote.Core.Tests;

public class NoteTextTests
{
    [Theory]
    [InlineData("# Groceries\n\nMilk", "Groceries")]
    [InlineData("\n\n  ## Plan for **Monday** ##\n", "Plan for Monday")]
    [InlineData("First line\n# Heading later", "First line")]
    [InlineData("- [ ] buy milk", "buy milk")]
    [InlineData("> a [link](https://example.com) here", "a link here")]
    [InlineData("```swift\nlet x = 1\n```", "let x = 1")]
    [InlineData("", "Untitled")]
    [InlineData("   \n---\n", "Untitled")]
    public void Title(string markdown, string expected) => Assert.Equal(expected, NoteText.Title(markdown));

    [Fact]
    public void Snippet_skips_the_title_and_joins_lines() =>
        Assert.Equal("First *para*. item code", NoteText.Snippet("# Title\n\nFirst *para*.\n\n- item `code`\n"));

    [Fact]
    public void Snippet_is_cut()
    {
        var snippet = NoteText.Snippet("T\n" + string.Concat(Enumerable.Repeat("word ", 100)));
        Assert.True(snippet.Length <= NoteText.SnippetLength + 1);
        Assert.EndsWith("…", snippet, StringComparison.Ordinal);
    }
}

public class NoteFileNameTests
{
    [Theory]
    [InlineData("Groceries", "Groceries")]
    [InlineData("a/b:c\\d", "a-b-c-d")]
    [InlineData("  ..hidden  title ", "hidden title")]
    [InlineData("", "Untitled")]
    [InlineData("Ação é útil", "Ação é útil")]
    public void Base(string title, string expected) => Assert.Equal(expected, NoteFileName.BaseFor(title));

    [Fact]
    public void Base_is_capped() => Assert.Equal(NoteFileName.MaxBaseLength, NoteFileName.BaseFor(new string('x', 300)).Length);

    [Fact]
    public void Base_replaces_unpaired_surrogates() => Assert.Equal("a\uFFFDb", NoteFileName.BaseFor("a\uD83Db"));

    [Fact]
    public void Unique_adds_a_suffix()
    {
        Assert.Equal("A.md", NoteFileName.Unique("A", []));
        Assert.Equal("A 2.md", NoteFileName.Unique("A", ["a.md"]));
        Assert.Equal("A 3.md", NoteFileName.Unique("A", ["a.md", "a 2.md"]));
    }

    [Fact]
    public void Follows()
    {
        Assert.True(NoteFileName.Follows("A.md", "A"));
        Assert.True(NoteFileName.Follows("a 3.md", "A"));
        Assert.False(NoteFileName.Follows("A 1.md", "A"));
        Assert.False(NoteFileName.Follows("A b.md", "A"));
        Assert.False(NoteFileName.Follows("B.md", "A"));
    }

    /// <summary>The rule against the real file system: every base in the vectors makes a file and a folder with that very name.</summary>
    [Fact]
    public async Task Every_name_exists_on_disk_as_written()
    {
        using var folder = new TemporaryFolder();
        var store = new NoteStore(folder.Root);
        foreach (var title in (string[])["What?", "a*b<c>d\"e|f", "Dots...", "CON", "aux.txt", "COM¹", "nul", "tab\tx", new string('字', 150), "CONIN$"])
        {
            var name = NoteFileName.BaseFor(title);
            Assert.Equal(name, await store.CreateFolderAsync(title));
            Assert.Equal(name + "/" + name + ".md", (await store.CreateAsync("# " + title, name)).Id);
            Assert.Contains(name, folder.Names());
            Assert.Equal([name + ".md"], Directory.GetFiles(folder.Path(name)).Select(Path.GetFileName));
        }
    }
}

public class NoteSearchTests
{
    private readonly Note[] _notes =
    [
        new("Ação.md", "/n/Ação.md", "# Ação\n\nPlano da semana", DateTimeOffset.UnixEpoch),
        new("Groceries.md", "/n/Groceries.md", "# Groceries\n\nMILK and eggs", DateTimeOffset.UnixEpoch),
    ];

    private readonly Note[] _tagged =
    [
        new("A.md", "/n/A.md", "---\ntags: [work, Ação]\n---\n# Alpha\n\nnothing", DateTimeOffset.UnixEpoch),
        new("B.md", "/n/B.md", "# Beta\n\nwork in progress", DateTimeOffset.UnixEpoch),
    ];

    private static string[] Titles(Note[] notes, string query) => [.. NoteSearch.Filter(notes, query).Select(note => note.Title)];

    [Fact]
    public void Ignores_case_and_diacritics()
    {
        Assert.Equal(["Ação"], Titles(_notes, "acao"));
        Assert.Equal(["Groceries"], Titles(_notes, "milk"));
        Assert.Equal(["Ação"], Titles(_notes, "PLANO SEMANA"));
    }

    [Fact]
    public void Empty_query_and_no_match()
    {
        Assert.Equal(2, NoteSearch.Filter(_notes, "  ").Count);
        Assert.Empty(NoteSearch.Filter(_notes, "milk plano"));
        Assert.Empty(NoteSearch.Filter(_notes, "\u0301"));
    }

    [Fact]
    public void Plain_terms_match_tags_too()
    {
        Assert.Equal(["Alpha"], Titles(_tagged, "acao"));
        Assert.Equal(["Alpha", "Beta"], Titles(_tagged, "work"));
    }

    [Fact]
    public void Hash_terms_match_tags_only()
    {
        Assert.Equal(["Alpha"], Titles(_tagged, "#work"));
        Assert.Empty(Titles(_tagged, "#progress"));
        Assert.Equal(["Alpha"], Titles(_tagged, "#WORK alpha"));
    }

    [Fact]
    public void Front_matter_is_not_searched_as_text() => Assert.Empty(Titles(_tagged, "tags"));

    [Fact]
    public void Can_be_cancelled() =>
        Assert.Throws<OperationCanceledException>(() => NoteSearch.Filter(_notes, "milk", new CancellationToken(canceled: true)));
}

public class FrontMatterTests
{
    [Theory]
    [InlineData("---\ntags: [a, b]\n---\n# Title\n")]
    [InlineData("---\r\ntags: [a, b]\r\n---\r\n# Title\r\n")]
    [InlineData("---\ntitle: x\n---")]
    [InlineData("# No front matter\n---\nlater: rule\n---\n")]
    [InlineData("---\nThis is prose, not YAML\n---\nbody")]
    [InlineData("---\nunclosed: yes\n# Title")]
    [InlineData("")]
    public void Split_is_exact(string markdown)
    {
        var (header, body) = FrontMatter.Split(markdown);
        Assert.Equal(markdown, header + body);
    }

    [Fact]
    public void Split_finds_the_block()
    {
        var (header, body) = FrontMatter.Split("---\ntags: [a]\nauthor: me\n---\n# Title\n\nText");
        Assert.Equal("---\ntags: [a]\nauthor: me\n---\n", header);
        Assert.Equal("# Title\n\nText", body);
    }

    [Fact]
    public void Thematic_breaks_and_prose_are_not_front_matter()
    {
        Assert.Empty(FrontMatter.Split("---\nJust a line of prose here.\n---\n").Header);
        Assert.Empty(FrontMatter.Split("---\nunclosed: 1\nbody").Header);
        Assert.Empty(FrontMatter.Split("--- \n").Header);
    }

    [Theory]
    [InlineData("---\ntags: [work, ideas]\n---\n", "work", "ideas")]
    [InlineData("---\ntags: [\"a, b\", 'it''s', \"#c\"]\n---\n", "a, b", "it's", "c")]
    [InlineData("---\ntags:\n  - one\n  - \"two\"\nother: 1\n---\n", "one", "two")]
    [InlineData("---\ntags:\n- one\n- two\n---\n", "one", "two")]
    [InlineData("---\ntags: solo\n---\n", "solo")]
    [InlineData("---\ntags: a, b, A\n---\n", "a", "b")]
    [InlineData("---\ntags: [broken\n---\n")]
    [InlineData("---\nother: [x]\n---\n")]
    [InlineData("no front matter")]
    public void Tags(string markdown, params string[] expected) => Assert.Equal(expected, FrontMatter.Tags(markdown));

    [Fact]
    public void Setting_tags_keeps_other_keys_verbatim()
    {
        var updated = FrontMatter.WithTags(
            "---\ntitle:   Kept  \ntags: [old]\n# comment\nlist:\n  - x\n---\n# Body\n", ["new", "two words", "a:b"]);
        Assert.Equal("---\ntitle:   Kept  \ntags: [new, two words, \"a:b\"]\n# comment\nlist:\n  - x\n---\n# Body\n", updated);
        Assert.Equal(["new", "two words", "a:b"], FrontMatter.Tags(updated));
    }

    [Fact]
    public void Setting_tags_replaces_a_block_list() => Assert.Equal(
        "---\ntags: [c]\nauthor: me\n---\nbody", FrontMatter.WithTags("---\ntags:\n  - a\n  - b\nauthor: me\n---\nbody", ["c"]));

    [Fact]
    public void Adding_and_removing_the_block()
    {
        var added = FrontMatter.WithTags("# Body\n", ["#x", "x", " y "]);
        Assert.Equal("---\ntags: [x, y]\n---\n# Body\n", added);
        Assert.Equal("# Body\n", FrontMatter.WithTags(added, []));
        // Other keys keep the block alive.
        Assert.Equal("---\nk: v\n---\nb", FrontMatter.WithTags("---\ntags: [a]\nk: v\n---\nb", []));
    }

    [Fact]
    public void Setting_tags_on_a_body_starting_with_a_rule_keeps_the_rule()
    {
        const string text = "---\nNot YAML at all\n---\n";
        Assert.Equal("---\ntags: [t]\n---\n" + text, FrontMatter.WithTags(text, ["t"]));
    }
}
