namespace UltraNote.Bridge;

/// <summary>What a request of the page is answered with: an HTTP-style status, headers and body.</summary>
public sealed record EditorResponse(int StatusCode, IReadOnlyList<KeyValuePair<string, string>> Headers, ReadOnlyMemory<byte> Body)
{
    public string ReasonPhrase => StatusCode switch
    {
        200 => "OK",
        400 => "Bad Request",
        403 => "Forbidden",
        404 => "Not Found",
        _ => "Internal Server Error",
    };

    /// <summary><c>Name: value</c> lines, the form WebView2 takes.</summary>
    public string HeaderText => string.Join("\r\n", Headers.Select(header => $"{header.Key}: {header.Value}"));

    /// <summary>
    /// Resolves the URL and reads the file; call it off the UI thread. Never throws for a missing or locked file. With
    /// <paramref name="isDocument"/> (a page rather than a script, style or image), only the editor's own entry page is served:
    /// a file of the notes folder must never run as a page of the editor's origin.
    /// </summary>
    public static EditorResponse Load(string url, string method, EditorResourceResolver resources, bool isDocument = false)
    {
        ArgumentNullException.ThrowIfNull(resources);
        if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
        {
            return Failure(400);
        }

        if (resources.Resolve(url, out var error) is not { } resource)
        {
            return Failure((int)error);
        }

        if (isDocument && !IsEntryPage(resource, resources))
        {
            return Failure(403);
        }

        byte[] body;
        try
        {
            if (!File.Exists(resource.FilePath))
            {
                return Failure(404);
            }

            // Read in full, and without locking out others: an attachment can be replaced while it is being served.
            using var file = new FileStream(resource.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var buffer = new MemoryStream();
            file.CopyTo(buffer);
            body = buffer.ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failure(500);
        }

        return new EditorResponse(
            200,
            [
                new("Content-Type", resource.ContentType),
                new("Content-Length", body.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                // The bundle changes with every build; attachments can change on disk.
                new("Cache-Control", "no-store"),
                new("X-Content-Type-Options", "nosniff"),
            ],
            body);
    }

    public static EditorResponse Failure(int statusCode) => new(
        statusCode,
        [new("Content-Type", "text/plain; charset=utf-8"), new("Content-Length", "0"), new("Cache-Control", "no-store")],
        ReadOnlyMemory<byte>.Empty);

    private static bool IsEntryPage(EditorResource resource, EditorResourceResolver resources) => string.Equals(
        resource.FilePath, Path.Combine(Path.GetFullPath(resources.EditorRoot), BridgeContract.EntryPath), StringComparison.OrdinalIgnoreCase);
}
