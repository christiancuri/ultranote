namespace UltraNote.Bridge.Tests;

public sealed class EditorResourceResolverTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "resolver-" + Guid.NewGuid().ToString("N"));
    private readonly string _editor;
    private readonly string _attachments;
    private readonly EditorResourceResolver _resolver;

    public EditorResourceResolverTests()
    {
        _editor = Path.Combine(_base, "editor");
        _attachments = Path.Combine(_base, "notes", "attachments");
        Directory.CreateDirectory(_editor);
        Directory.CreateDirectory(_attachments);
        _resolver = new EditorResourceResolver(_editor, _attachments);
    }

    public void Dispose() => Directory.Delete(_base, recursive: true);

    private static string Url(string path) => BridgeContract.Origin + path;

    [Fact]
    public void Urls_match_the_shared_vectors()
    {
        var vectors = Vectors.Load("resources");
        foreach (var item in vectors.Items("resolved"))
        {
            var resource = _resolver.Resolve(Vectors.Url(item.Text("url")), out var error);
            Assert.Equal(EditorResourceError.None, error);
            var root = item.Text("root") == "editor" ? _editor : _attachments;
            Assert.Equal(Path.Combine([root, .. item.Text("path").Split('/')]), resource!.FilePath);
        }

        foreach (var item in vectors.Items("refused"))
        {
            var url = Vectors.Url(item.Text("url"));
            var resolver = (bool?)item["withoutAttachments"] == true ? _resolver with { AttachmentsRoot = null } : _resolver;
            Assert.Null(resolver.Resolve(url, out var error));
            Assert.True(error.ToString().Equals(item.Text("error"), StringComparison.OrdinalIgnoreCase), $"{url}: {error}");
        }

        foreach (var item in vectors.Items("types"))
        {
            Assert.Equal(item.Text("contentType"), _resolver.Resolve(Url(item.Text("path")), out _)!.ContentType);
        }
    }

    [Theory]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("assets/C:")]
    [InlineData("assets/a.js::$DATA")]
    [InlineData("attachments/a.png:hidden")]
    [InlineData("attachments/NUL")]
    [InlineData("attachments/con.png")]
    [InlineData("attachments/COM1.png")]
    [InlineData("attachments/a.png.")]
    [InlineData("attachments/a.png%20")]
    [InlineData("attachments/..%20/notes.md")]
    [InlineData("attachments/.../notes.md")]
    [InlineData("attachments/%zz.png")]
    [InlineData("attachments/%f.png")]
    [InlineData("attachments/a%")]
    [InlineData("attachments/%C3.png")]
    public void Windows_tricks_are_forbidden(string path)
    {
        Assert.Null(_resolver.Resolve(Url(path), out var error));
        Assert.Equal(EditorResourceError.Forbidden, error);
    }

    [Theory]
    [InlineData("https://editor.ultranote:444/index.html")]
    [InlineData("https://editor.ultranote@example.com/index.html")]
    [InlineData("http://editor.ultranote/index.html")]
    public void Other_origins_are_unsupported(string url)
    {
        Assert.Null(_resolver.Resolve(url, out var error));
        Assert.Equal(EditorResourceError.UnsupportedUrl, error);
    }

    [Fact]
    public void Names_that_only_look_like_devices_are_served() =>
        Assert.NotNull(_resolver.Resolve(Url("attachments/console.png"), out _));

    // Symbolic links need a privilege on Windows; without it there is nothing to test.
    [Fact]
    public void Links_must_not_lead_outside_their_root()
    {
        var outside = Path.Combine(_base, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.png"), "secret");
        File.WriteAllText(Path.Combine(_attachments, "real.png"), "ok");
        var linkedRoot = Path.Combine(_base, "linked");
        try
        {
            File.CreateSymbolicLink(Path.Combine(_attachments, "link.png"), Path.Combine(outside, "secret.png"));
            File.CreateSymbolicLink(Path.Combine(_attachments, "relative.png"), Path.Combine("..", "..", "outside", "secret.png"));
            Directory.CreateSymbolicLink(Path.Combine(_attachments, "dir"), outside);
            File.CreateSymbolicLink(Path.Combine(_attachments, "alias.png"), Path.Combine(_attachments, "real.png"));
            File.CreateSymbolicLink(Path.Combine(_attachments, "loop.png"), Path.Combine(_attachments, "loop.png"));
            Directory.CreateSymbolicLink(linkedRoot, _attachments);
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (var path in new[] { "link.png", "relative.png", "dir/secret.png", "dir/missing.png", "loop.png" })
        {
            Assert.Null(_resolver.Resolve(Url("attachments/" + path), out var error));
            Assert.Equal(EditorResourceError.Forbidden, error);
        }

        Assert.NotNull(_resolver.Resolve(Url("attachments/alias.png"), out _));
        // A root that is itself reached through a link still serves its files.
        var linked = _resolver with { AttachmentsRoot = linkedRoot };
        Assert.NotNull(linked.Resolve(Url("attachments/real.png"), out _));
        Assert.Null(linked.Resolve(Url("attachments/link.png"), out _));
    }

    [Fact]
    public void Serves_a_file_with_its_headers()
    {
        File.WriteAllBytes(Path.Combine(_attachments, "a b.png"), [1, 2, 3]);
        var response = EditorResponse.Load(Url("attachments/a%20b.png"), "GET", _resolver);
        Assert.Equal(200, response.StatusCode);
        Assert.Equal([1, 2, 3], response.Body.ToArray());
        Assert.Equal(
            "Content-Type: image/png\r\nContent-Length: 3\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff", response.HeaderText);
    }

    [Fact]
    public void Serves_a_file_another_program_is_writing()
    {
        var path = Path.Combine(_attachments, "a.png");
        using var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        Assert.Equal(200, EditorResponse.Load(Url("attachments/a.png"), "GET", _resolver).StatusCode);
    }

    [Fact]
    public void Answers_errors_with_a_status()
    {
        Directory.CreateDirectory(Path.Combine(_attachments, "folder.png"));
        Assert.Equal(404, EditorResponse.Load(Url("missing.js"), "GET", _resolver).StatusCode);
        Assert.Equal(404, EditorResponse.Load(Url("attachments/folder.png"), "GET", _resolver).StatusCode);
        Assert.Equal(400, EditorResponse.Load(Url("index.html"), "POST", _resolver).StatusCode);
        Assert.Equal(403, EditorResponse.Load(Url("%2e%2e/a"), "GET", _resolver).StatusCode);
        Assert.Equal(400, EditorResponse.Load("https://example.com/", "GET", _resolver).StatusCode);
    }

    [Fact]
    public void Only_the_entry_page_loads_as_a_document()
    {
        File.WriteAllText(Path.Combine(_editor, "index.html"), "<p>");
        File.WriteAllText(Path.Combine(_attachments, "index.html"), "<script>");
        File.WriteAllText(Path.Combine(_attachments, "a.svg"), "<svg/>");
        Assert.Equal(200, EditorResponse.Load(Url("index.html?mode=export"), "GET", _resolver, isDocument: true).StatusCode);
        Assert.Equal(403, EditorResponse.Load(Url("attachments/index.html"), "GET", _resolver, isDocument: true).StatusCode);
        Assert.Equal(403, EditorResponse.Load(Url("attachments/a.svg"), "GET", _resolver, isDocument: true).StatusCode);
        Assert.Equal(200, EditorResponse.Load(Url("attachments/a.svg"), "GET", _resolver).StatusCode);
    }
}
