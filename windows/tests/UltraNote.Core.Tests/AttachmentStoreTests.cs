namespace UltraNote.Core.Tests;

public class AttachmentStoreTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public void Saves_into_attachments_and_never_overwrites()
    {
        using var folder = new TemporaryFolder();
        var store = new AttachmentStore(folder.Root);
        Assert.Equal("attachments/Screen-Shot.png", store.Save(Png, "Screen Shot.png", "image/png"));
        Assert.Equal("attachments/Screen-Shot-2.png", store.Save(Png, "Screen Shot.png", "image/png"));
        Assert.Equal(Png, File.ReadAllBytes(folder.Path("attachments/Screen-Shot.png")));
    }

    [Fact]
    public void Decodes_base64_from_the_editor()
    {
        using var folder = new TemporaryFolder();
        var store = new AttachmentStore(folder.Root);
        Assert.Equal("attachments/image.png", store.SaveBase64(Convert.ToBase64String(Png).Insert(4, "\r\n"), "", "image/png"));
        foreach (var broken in (string[])["%%%", "abc", "a=bc"])
        {
            var error = Assert.Throws<AttachmentException>(() => store.SaveBase64(broken, "a.png", "image/png"));
            Assert.Equal(AttachmentErrorKind.InvalidData, error.Kind);
        }
    }

    [Theory]
    [InlineData("../../etc/passwd.png", "image/png", "passwd.png")]
    [InlineData("a/b\\c:d.PNG", "", "b-c-d.png")]
    [InlineData(".hidden.jpg", "", "hidden.jpg")]
    [InlineData("shot", "image/jpeg", "shot.jpg")]
    [InlineData("notes.txt", "image/webp", "notes.txt.webp")]
    [InlineData("x(1)[2].gif", "", "x-1--2.gif")]
    [InlineData("", "image/png", "image.png")]
    [InlineData("aux.png", "", "aux-.png")]
    [InlineData("scan", "IMAGE/TIFF", "scan.tiff")]
    public void Sanitizes_names(string name, string mime, string expected) => Assert.Equal(expected, AttachmentStore.FileName(name, mime));

    [Theory]
    [InlineData("run.sh", "text/x-shellscript")]
    [InlineData("doc.pdf", "")]
    public void Refuses_what_is_not_an_image(string name, string mime)
    {
        var error = Assert.Throws<AttachmentException>(() => AttachmentStore.FileName(name, mime));
        Assert.Equal((AttachmentErrorKind.NotAnImage, name), (error.Kind, error.FileName));
    }

    [Fact]
    public void Refuses_images_over_the_size_cap()
    {
        using var folder = new TemporaryFolder();
        var error = Assert.Throws<AttachmentException>(() => new AttachmentStore(folder.Root, 4).Save(Png, "a.png", "image/png"));
        Assert.Equal((AttachmentErrorKind.TooLarge, 8L, 4L), (error.Kind, error.Bytes, error.Limit));
        Assert.Contains("too large", error.Message, StringComparison.Ordinal);
        Assert.False(folder.Exists("attachments"));
    }

    [Fact]
    public void Imports_a_file_and_refuses_other_types()
    {
        using var folder = new TemporaryFolder();
        File.WriteAllBytes(folder.Path("photo.PNG"), Png);
        folder.Write("readme.txt", "hi");
        var store = new AttachmentStore(folder.Root);
        Assert.Equal("attachments/photo.png", store.ImportFile(folder.Path("photo.PNG")));
        Assert.Equal(
            AttachmentErrorKind.NotAnImage, Assert.Throws<AttachmentException>(() => store.ImportFile(folder.Path("readme.txt"))).Kind);
        Assert.Equal(AttachmentErrorKind.Unreadable, Assert.Throws<AttachmentException>(() => store.ImportFile(folder.Path("no.png"))).Kind);
    }

    [Fact]
    public void Finds_the_attachments_a_note_references()
    {
        const string markdown = """
            ![](attachments/a.png) and ![alt](attachments/b%20c.png "title")
            [link](attachments/a.png) ![x](https://example.com/attachments/z.png) ![](attachments/../etc.png)
            ![](<attachments/d.png>) ![](attachments/50%.png) ![](attachments/..%5C..%5Cx.png)
            """;
        Assert.Equal(
            ["attachments/a.png", "attachments/b c.png", "attachments/d.png", "attachments/50%.png"], AttachmentStore.References(markdown));
        Assert.Empty(AttachmentStore.References("# None\n"));
    }
}

public class MarkdownExportTests
{
    [Fact]
    public void A_note_without_attachments_is_one_file()
    {
        using var folder = new TemporaryFolder();
        folder.Write("Note.md", "older export");
        var result = MarkdownExport.Write("# Note\n", "Note", folder.Root, folder.Path("Note.md"));
        Assert.Equal((folder.Path("Note.md"), null), (result.MarkdownFile, result.Folder));
        Assert.Equal("# Note\n", folder.Read("Note.md"));
        Assert.Equal(["Note.md"], folder.Names());
    }

    [Fact]
    public void A_note_with_attachments_is_a_folder_with_the_note_and_its_attachments()
    {
        using var notes = new TemporaryFolder();
        using var target = new TemporaryFolder();
        notes.MakeDirectory("attachments");
        notes.Write("attachments/a.png", "png");
        notes.Write("attachments/unused.png", "other");
        const string markdown = "# Trip: day 1\n\n![](attachments/a.png)\n\n![](attachments/gone.png)\n";
        Assert.True(MarkdownExport.NeedsFolder(markdown));
        var destination = target.Path("Trip- day 1");
        var result = MarkdownExport.Write(markdown, "Trip: day 1", notes.Path("attachments"), destination);
        Assert.Equal((destination, target.Path("Trip- day 1/Trip- day 1.md")), (result.Folder, result.MarkdownFile));
        Assert.Equal(["attachments/a.png"], result.Copied);
        Assert.Equal(["attachments/gone.png"], result.Missing);
        Assert.Equal(["a.png"], Directory.GetFiles(target.Path("Trip- day 1/attachments")).Select(Path.GetFileName));
        Assert.Throws<IOException>(() => MarkdownExport.Write(markdown, "Trip: day 1", notes.Path("attachments"), destination));
    }
}
