using System.Text;

namespace UltraNote.Core.Tests;

/// <summary>Notes that other programs wrote in another encoding, and what an edit writes back.</summary>
public sealed class NoteEncodingTests
{
    private static async Task<(string Body, byte[] Untouched, byte[] Edited)> OpenAndEditAsync(byte[] bytes)
    {
        using var folder = new TemporaryFolder();
        var file = folder.Path("T.md");
        await File.WriteAllBytesAsync(file, bytes);
        var store = new NoteStore(folder.Root);
        var note = await store.OpenAsync("T.md");
        await store.SaveAsync("T.md", note.Body);
        var untouched = await File.ReadAllBytesAsync(file);
        await store.SaveAsync("T.md", note.Body + "x");
        return (note.Body, untouched, await File.ReadAllBytesAsync(file));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Utf16_with_a_mark_stays_utf16(bool isBigEndian)
    {
        var encoding = new UnicodeEncoding(isBigEndian, byteOrderMark: true);
        byte[] Bytes(string text) => [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];
        var (body, untouched, edited) = await OpenAndEditAsync(Bytes("T\r\n\r\nHéllo 😀\r\n"));
        Assert.Equal("T\r\n\r\nHéllo 😀\r\n", body);
        Assert.Equal(Bytes("T\r\n\r\nHéllo 😀\r\n"), untouched);
        Assert.Equal(Bytes("T\r\n\r\nHéllo 😀\r\nx"), edited);
    }

    [Fact]
    public async Task Bytes_that_are_not_utf8_are_windows_1252_until_an_edit()
    {
        byte[] bytes = [.. "T\n\n"u8, 0x80, 0x35, 0x20, 0x93, 0x61, 0x94, 0xE9, 0x81, 0x8D, 0x8F, 0x90, 0x9D, 0xA0, 0xFF];
        var (body, untouched, edited) = await OpenAndEditAsync(bytes);
        const string text = "T\n\n\u20AC5 \u201Ca\u201D\u00E9\u0081\u008D\u008F\u0090\u009D\u00A0\u00FF";
        Assert.Equal(text, body);
        Assert.Equal(bytes, untouched);
        Assert.Equal(Encoding.UTF8.GetBytes(text + "x"), edited);
    }

    [Fact]
    public void Windows_1252_gives_every_byte_its_own_character()
    {
        var text = NoteEncoding.Decode([.. Enumerable.Range(0, 256).Select(number => (byte)number)]);
        Assert.Equal(256, text.Distinct().Count());
        Assert.Equal("\u20AC\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u017D", text[0x80] + text[0x82..0x8D] + text[0x8E]);
        Assert.Equal("\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u009D\u017E\u0178", text[0x91..0xA0]);
    }

    [Fact]
    public async Task Tags_keep_the_encoding()
    {
        using var folder = new TemporaryFolder();
        await File.WriteAllTextAsync(folder.Path("T.md"), "T\n", Encoding.Unicode);
        await new NoteStore(folder.Root).SetTagsAsync("T.md", ["é"]);
        Assert.Equal([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("---\ntags: [é]\n---\nT\n")], await File.ReadAllBytesAsync(folder.Path("T.md")));
    }

    [Fact]
    public async Task A_renamed_note_that_cannot_be_read_back_is_still_renamed()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // The read is made to fail with Unix permissions.
        }
        using var folder = new TemporaryFolder();
        folder.Write("Old.md", "---\ntags: [keep]\n---\nOld\n");
        var store = new NoteStore(folder.Root);
        await store.OpenAsync("Old.md");
        File.SetUnixFileMode(folder.Path("Old.md"), UnixFileMode.None);
        var renamed = await store.RenameAsync("Old.md", "New");
        Assert.Equal(("New.md", "Old\n", "keep"), (renamed.Id, renamed.Body, Assert.Single(renamed.Tags)));

        File.SetUnixFileMode(folder.Path("New.md"), UnixFileMode.UserRead | UnixFileMode.UserWrite);
        await store.SaveAsync("New.md", "New\n\nmore\n");
        Assert.Equal("---\ntags: [keep]\n---\nNew\n\nmore\n", folder.Read("New.md"));
        Assert.Single(Directory.GetFiles(folder.Root));
    }

    [Theory]
    [InlineData("---\n\nNote: important\n\n---\n\nrest\n")]
    [InlineData("---\n# Heading\n---\nb")]
    [InlineData("---\n# Heading\n\ntext: x\n---\nb")]
    [InlineData("---\n- item\n---\nb")]
    [InlineData("---\n  key: x\n---\nb")]
    public void A_divider_is_not_front_matter(string text)
    {
        foreach (var markdown in new[] { text, text.Replace("\n", "\r\n", StringComparison.Ordinal) })
        {
            Assert.Equal(("", markdown), FrontMatter.Split(markdown));
            var tagged = FrontMatter.WithTags(markdown, ["t"]);
            Assert.EndsWith(markdown, tagged, StringComparison.Ordinal);
            Assert.Equal(["t"], FrontMatter.Tags(tagged));
            Assert.Equal(markdown, FrontMatter.WithTags(tagged, []));
        }
    }

    [Theory]
    [InlineData("---\n---\nb", "---\n---\n")]
    [InlineData("---\n# comment\nk: v\n\n---\nb", "---\n# comment\nk: v\n\n---\n")]
    public void Front_matter_may_be_empty_or_start_with_comments(string markdown, string header) =>
        Assert.Equal((header, "b"), FrontMatter.Split(markdown));

    [Theory]
    [InlineData("---\ntags: [a]\n\nauthor: me\n---\nb", "---\ntags: []\n\nauthor: me\n---\nb")]
    [InlineData("---\n# c\ntags: [a]\n---\nb", "---\n# c\ntags: []\n---\nb")]
    public void Removing_the_tags_never_turns_the_rest_into_text(string markdown, string expected)
    {
        var result = FrontMatter.WithTags(markdown, []);
        Assert.Equal(expected, result);
        Assert.Equal("b", FrontMatter.Split(result).Body);
        Assert.Equal(result, FrontMatter.WithTags(result, []));
    }
}
