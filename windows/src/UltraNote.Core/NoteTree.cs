using System.Globalization;

namespace UltraNote.Core;

/// <summary>One row of the sidebar tree: a plain folder or a note (a parent note has children).</summary>
/// <param name="Id"><c>folder:&lt;path&gt;</c> for a folder, the note id for a note.</param>
/// <param name="Children">Empty for a leaf, and for a folder or parent note with nothing in it.</param>
public abstract record NoteTreeNode(string Id, IReadOnlyList<NoteTreeNode> Children)
{
    public const string FolderPrefix = "folder:";

    public static string FolderId(string path) => FolderPrefix + path;

    /// <summary>The folder path in a <c>folder:&lt;path&gt;</c> id, <c>null</c> for a note id.</summary>
    public static string? FolderPath(string id) =>
        id.StartsWith(FolderPrefix, StringComparison.Ordinal) ? id[FolderPrefix.Length..] : null;
}

/// <summary>A folder with no paired note, by relative path.</summary>
public sealed record FolderNode(string Path, IReadOnlyList<NoteTreeNode> Children) : NoteTreeNode(FolderId(Path), Children);

/// <summary>A note; its children when it is a parent.</summary>
public sealed record NoteNode(Note Note, IReadOnlyList<NoteTreeNode> Children) : NoteTreeNode(Note.Id, Children);

/// <summary>Builds the sidebar tree from the store's lists.</summary>
public static class NoteTree
{
    /// <summary>
    /// Every level: plain folders first (by name), then notes (in the order of <paramref name="notes"/>, most recently modified
    /// first from <see cref="NoteStore.ListAsync"/>). A folder paired with a note of the same name (<c>Project.md</c> +
    /// <c>Project/</c>) is not a row of its own: its content becomes the note's children.
    /// </summary>
    public static IReadOnlyList<NoteTreeNode> Build(IEnumerable<Note> notes, IEnumerable<string> folders)
    {
        var allNotes = notes.ToList();
        var allFolders = folders.ToList();
        var notesByFolder = allNotes.ToLookup(note => NotePath.Key(note.Folder), NotePath.Comparer);
        var foldersByParent = allFolders.ToLookup(folder => NotePath.Key(NotePath.Parent(folder)), NotePath.Comparer);
        var paired = allFolders.Select(NotePath.Key).ToHashSet(NotePath.Comparer);
        paired.IntersectWith(allNotes.Select(note => NotePath.Key(note.ChildrenFolder)));

        List<NoteTreeNode> Level(string path)
        {
            var key = NotePath.Key(path);
            var rows = new List<NoteTreeNode>();
            rows.AddRange(foldersByParent[key]
                .Where(folder => !paired.Contains(NotePath.Key(folder)))
                .OrderBy(NotePath.Name, NameComparer)
                .Select(folder => new FolderNode(folder, Level(folder))));
            rows.AddRange(notesByFolder[key]
                .Select(note => new NoteNode(note, paired.Contains(NotePath.Key(note.ChildrenFolder)) ? Level(note.ChildrenFolder) : [])));
            return rows;
        }
        return Level("");
    }

    /// <summary>Every tag in use, sorted, without case duplicates.</summary>
    public static IReadOnlyList<string> Tags(IEnumerable<Note> notes) =>
        [.. notes.SelectMany(note => note.Tags).DistinctBy(NotePath.Key, NotePath.Comparer).Order(NameComparer)];

    /// <summary>Notes carrying <paramref name="tag"/> (ignoring case).</summary>
    public static IReadOnlyList<Note> WithTag(IEnumerable<Note> notes, string tag) =>
        [.. notes.Where(note => note.Tags.Any(candidate => NotePath.Same(candidate, tag)))];

    /// <summary>
    /// <paramref name="id"/> after the note or folder at <paramref name="oldPath"/> (a relative path, <c>.md</c> or not) moved to
    /// <paramref name="newPath"/>: the item itself, its paired note or folder, and everything inside follow. Other ids are
    /// returned unchanged.
    /// </summary>
    public static string Remap(string id, string oldPath, string newPath)
    {
        var oldStem = NotePath.Stem(oldPath);
        var newStem = NotePath.Stem(newPath);
        if (oldStem.Length == 0 || oldStem == newStem || !id.StartsWith(oldStem, StringComparison.OrdinalIgnoreCase))
        {
            return id;
        }
        var rest = id[oldStem.Length..];
        return rest.Length == 0 || rest[0] == '/' || NotePath.Comparer.Equals(rest, NoteFileName.Extension) ? newStem + rest : id;
    }

    /// <summary>Like the file lists of both systems: by the user's language, ignoring case, numbers by value.</summary>
    internal static IComparer<string> NameComparer { get; } = Comparer<string>.Create((left, right) =>
    {
        var order = CultureInfo.CurrentCulture.CompareInfo.Compare(left, right, CompareOptions.NumericOrdering);
        if (order == 0)
        {
            order = left.Length.CompareTo(right.Length); // `2` and `02` have the same value.
        }
        return order != 0 ? order : string.CompareOrdinal(left, right);
    });
}
