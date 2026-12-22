namespace UltraNote.Core;

/// <summary>
/// One note: a Markdown file in the notes folder or one of its subfolders.
/// <para>The identity is the path relative to the notes folder (<c>Work/Plan.md</c>; a note at the top level is its bare file
/// name, <c>Plan.md</c>). It changes when the title changes and the store renames the file, or when the note moves, so callers
/// that keep a note open follow the id that <see cref="NoteStore"/> returns.</para>
/// </summary>
public sealed class Note : IEquatable<Note>
{
    private readonly Lazy<string> _searchTitle;
    private readonly Lazy<string> _searchBody;

    public Note(string id, string path, string markdown, DateTimeOffset modified, bool isParent = false, bool isOnlineOnly = false)
    {
        Id = id;
        Path = path;
        Markdown = markdown;
        Modified = modified;
        IsParent = isParent;
        IsOnlineOnly = isOnlineOnly;
        Body = FrontMatter.Split(markdown).Body;
        Tags = FrontMatter.Tags(markdown);
        Title = isOnlineOnly ? NotePath.Stem(FileName) : NoteText.Title(Body);
        Snippet = NoteText.Snippet(Body);
        _searchTitle = new(() => NoteSearch.Fold(Title));
        _searchBody = new(() => NoteSearch.Fold(Body));
    }

    /// <summary>The relative path, extension included, always with <c>/</c>.</summary>
    public string Id { get; }

    /// <summary>The full path of the file.</summary>
    public string Path { get; }

    public string Title { get; }

    /// <summary>A short plain-text preview of the text after the title.</summary>
    public string Snippet { get; }

    public DateTimeOffset Modified { get; }

    /// <summary>The whole file, front matter included.</summary>
    public string Markdown { get; }

    /// <summary>The Markdown without its front matter: what the editor shows and <see cref="NoteStore.SaveAsync"/> takes.</summary>
    public string Body { get; }

    /// <summary>The tags in the front matter.</summary>
    public IReadOnlyList<string> Tags { get; }

    /// <summary>
    /// Whether a folder with the same name sits next to the file (<c>Project.md</c> + <c>Project/</c>): the note is a parent and
    /// that folder holds its children.
    /// </summary>
    public bool IsParent { get; }

    /// <summary>
    /// A cloud file (OneDrive) that is not downloaded. A list does not download it: the title is the file name and there is no
    /// text until the note is opened.
    /// </summary>
    public bool IsOnlineOnly { get; }

    /// <summary>The relative folder holding the note, <c>""</c> at the top level.</summary>
    public string Folder => NotePath.Parent(Id);

    /// <summary>The file name, extension included.</summary>
    public string FileName => NotePath.Name(Id);

    /// <summary>Whether this is the copy a save conflict made; its title is normally the same as the original's.</summary>
    public bool IsConflictCopy => NoteFileName.IsConflictCopy(FileName);

    /// <summary>The relative path of the folder that holds (or would hold) this note's children: the id without <c>.md</c>.</summary>
    public string ChildrenFolder => NotePath.Stem(Id);

    internal string SearchTitle => _searchTitle.Value;

    internal string SearchBody => _searchBody.Value;

    public bool Equals(Note? other) =>
        other is not null && Id == other.Id && Path == other.Path && Modified == other.Modified && IsParent == other.IsParent
        && IsOnlineOnly == other.IsOnlineOnly && Markdown == other.Markdown;

    public override bool Equals(object? obj) => Equals(obj as Note);

    public override int GetHashCode() => HashCode.Combine(Id, Modified);

    public override string ToString() => Id;
}
