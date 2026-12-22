using System.Text;

namespace UltraNote.Core;

/// <summary>What <see cref="MarkdownExport.Write"/> produced.</summary>
/// <param name="MarkdownFile">The <c>.md</c> file.</param>
/// <param name="Folder">The exported folder; <c>null</c> for a note without attachments, which is a single file.</param>
/// <param name="Copied">The attachments copied, as the note references them.</param>
/// <param name="Missing">The attachments that could not be copied.</param>
public sealed record MarkdownExportResult(
    string MarkdownFile, string? Folder, IReadOnlyList<string> Copied, IReadOnlyList<string> Missing);

/// <summary>
/// Writes a note as Markdown for export. A note without attachments is a single <c>.md</c> file; a note that references
/// <c>attachments/&lt;file&gt;</c> becomes a folder holding the <c>.md</c> and an <c>attachments/</c> folder with copies of those
/// files, so the relative paths keep working.
/// </summary>
public static class MarkdownExport
{
    /// <summary>Whether the export needs a folder (the note references attachments).</summary>
    public static bool NeedsFolder(string markdown) => AttachmentStore.References(markdown).Count > 0;

    /// <summary>
    /// <paramref name="destination"/> is the <c>.md</c> file itself for a single file (replaced if it exists); for a folder
    /// export it is the folder, which must not exist. Blocks: call it off the UI thread.
    /// </summary>
    public static MarkdownExportResult Write(string markdown, string title, string attachmentsFolder, string destination)
    {
        destination = Path.GetFullPath(destination);
        var data = Encoding.UTF8.GetBytes(markdown);
        var references = AttachmentStore.References(markdown);
        if (references.Count == 0)
        {
            NoteFiles.Replace(destination, data);
            return new MarkdownExportResult(destination, null, [], []);
        }
        if (Path.Exists(destination))
        {
            throw new IOException($"{destination} already exists.");
        }
        var target = Path.Combine(destination, AttachmentStore.DirectoryName);
        Directory.CreateDirectory(target);
        var markdownFile = Path.Combine(destination, SafeName(title) + NoteFileName.Extension);
        NoteFiles.Create(markdownFile, data);
        var copied = new List<string>();
        var missing = new List<string>();
        foreach (var reference in references)
        {
            var name = NotePath.Name(reference);
            try
            {
                File.Copy(Path.Combine(attachmentsFolder, name), Path.Combine(target, name));
                copied.Add(reference);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                missing.Add(reference);
            }
        }
        return new MarkdownExportResult(markdownFile, destination, copied, missing);
    }

    /// <summary>A file name for exports, valid on macOS and Windows: the rule of the notes' own files.</summary>
    public static string SafeName(string title) => NoteFileName.BaseFor(title);
}
