using System.Text;

namespace UltraNote.Core;

/// <summary>
/// Relative paths inside the notes folder. They always use <c>/</c>, also on Windows, and compare ignoring case.
/// </summary>
public static class NotePath
{
    /// <summary>Compares ids and folder paths the way the file system does.</summary>
    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    /// <summary>The folder part of <paramref name="path"/>, <c>""</c> at the top level.</summary>
    public static string Parent(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? "" : path[..slash];
    }

    /// <summary>The last component.</summary>
    public static string Name(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary><paramref name="path"/> without a trailing <c>.md</c>.</summary>
    public static string Stem(string path) => HasNoteExtension(path) ? path[..^NoteFileName.Extension.Length] : path;

    /// <summary><c>folder/name</c>, or <c>name</c> when <paramref name="folder"/> is the top level.</summary>
    public static string Join(string folder, string name) => folder.Length == 0 ? name : folder + "/" + name;

    /// <summary>Whether <paramref name="path"/> is <paramref name="ancestor"/> or inside it.</summary>
    public static bool IsSameOrInside(string path, string ancestor) =>
        ancestor.Length == 0 || Same(path, ancestor) || Key(path).StartsWith(Key(ancestor) + "/", StringComparison.OrdinalIgnoreCase);

    internal static bool HasNoteExtension(string path) => path.EndsWith(NoteFileName.Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The composed (NFC) spelling, to compare names with <see cref="Comparer"/>: a folder shared with a Mac can hold
    /// decomposed ones. Only for comparing: NTFS tells both spellings apart, so paths keep the one on disk.
    /// </summary>
    internal static string Key(string path)
    {
        try
        {
            return path.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return path; // An unpaired surrogate, which NTFS allows in a name.
        }
    }

    internal static bool Same(string left, string right) => Comparer.Equals(Key(left), Key(right));
}
