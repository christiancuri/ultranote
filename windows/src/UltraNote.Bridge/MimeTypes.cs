using System.Collections.Frozen;

namespace UltraNote.Bridge;

/// <summary>
/// MIME types by file extension for what the editor's origin serves. A fixed table rather than the registry: module scripts
/// are rejected unless the type is exactly a JavaScript one, and the answer must not depend on what the system has registered.
/// </summary>
public static class MimeTypes
{
    public const string Fallback = "application/octet-stream";

    private static readonly FrozenDictionary<string, string> ByExtension = new Dictionary<string, string>
    {
        ["html"] = "text/html",
        ["htm"] = "text/html",
        ["js"] = "text/javascript",
        ["mjs"] = "text/javascript",
        ["css"] = "text/css",
        ["json"] = "application/json",
        ["map"] = "application/json",
        ["txt"] = "text/plain",
        ["md"] = "text/markdown",
        ["svg"] = "image/svg+xml",
        ["png"] = "image/png",
        ["jpg"] = "image/jpeg",
        ["jpeg"] = "image/jpeg",
        ["gif"] = "image/gif",
        ["webp"] = "image/webp",
        ["avif"] = "image/avif",
        ["heic"] = "image/heic",
        ["tif"] = "image/tiff",
        ["tiff"] = "image/tiff",
        ["bmp"] = "image/bmp",
        ["ico"] = "image/x-icon",
        ["woff"] = "font/woff",
        ["woff2"] = "font/woff2",
        ["ttf"] = "font/ttf",
        ["otf"] = "font/otf",
        ["wasm"] = "application/wasm",
        ["pdf"] = "application/pdf",
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>The type for an extension, with or without its dot.</summary>
    public static string ForExtension(string extension)
    {
        ArgumentNullException.ThrowIfNull(extension);
        return ByExtension.GetValueOrDefault(extension.TrimStart('.'), Fallback);
    }

    public static bool IsImage(string mimeType)
    {
        ArgumentNullException.ThrowIfNull(mimeType);
        return mimeType.StartsWith("image/", StringComparison.Ordinal);
    }

    /// <summary>Types served with <c>charset=utf-8</c>.</summary>
    public static bool IsTextual(string mimeType)
    {
        ArgumentNullException.ThrowIfNull(mimeType);
        return mimeType.StartsWith("text/", StringComparison.Ordinal) || mimeType is "application/json" or "image/svg+xml";
    }
}
