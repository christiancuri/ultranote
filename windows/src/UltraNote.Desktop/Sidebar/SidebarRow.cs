using UltraNote.Core;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Sidebar;

/// <summary>
/// One row of the sidebar: a folder or a note. The same object stands for the same item for as long as it is in the list, also
/// when the item is renamed or moves.
/// </summary>
public sealed class SidebarRow : ObservableObject
{
    private string _id;
    private string _title = "";
    private string _dateText = "";
    private string _snippet = "";
    private string _conflictText = "";
    private string _folderText = "";
    private IReadOnlyList<string> _tags = [];
    private int _depth;
    private bool _hasChildren;
    private bool _isExpanded;

    internal SidebarRow(string id, bool isFolder)
    {
        _id = id;
        IsFolder = isFolder;
    }

    /// <summary><see cref="NoteTreeNode.Id"/>. Also what a drag carries.</summary>
    public string Id
    {
        get => _id;
        internal set => Set(ref _id, value);
    }

    public bool IsFolder { get; }

    public string Title
    {
        get => _title;
        internal set => Set(ref _title, value);
    }

    /// <summary>"yesterday"; empty for a folder.</summary>
    public string DateText
    {
        get => _dateText;
        internal set => Set(ref _dateText, value);
    }

    /// <summary>The start of the note's text, or "No additional text"; empty for a folder.</summary>
    public string Snippet
    {
        get => _snippet;
        internal set => Set(ref _snippet, value);
    }

    /// <summary>"Conflict copy" on the copy a save conflict made, which has the same title as the original; else empty.</summary>
    public string ConflictText
    {
        get => _conflictText;
        internal set => Set(ref _conflictText, value);
    }

    /// <summary>"Work › 2026", in search and tag results only.</summary>
    public string FolderText
    {
        get => _folderText;
        internal set => Set(ref _folderText, value);
    }

    public IReadOnlyList<string> Tags
    {
        get => _tags;
        internal set
        {
            if (!_tags.SequenceEqual(value))
            {
                Set(ref _tags, value);
            }
        }
    }

    /// <summary>0 at the top level.</summary>
    public int Depth
    {
        get => _depth;
        internal set => Set(ref _depth, value);
    }

    /// <summary>Whether the row can be expanded: any folder, and a parent note with something in it.</summary>
    public bool HasChildren
    {
        get => _hasChildren;
        internal set => Set(ref _hasChildren, value);
    }

    /// <summary>Changed with <see cref="SidebarModel.SetExpanded"/>.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        internal set => Set(ref _isExpanded, value);
    }
}

/// <summary>A tag in the sidebar's Tags section.</summary>
public sealed class TagRow : ObservableObject
{
    private string _tag;
    private bool _isActive;
    private string _toolTip = "";

    internal TagRow(string tag) => _tag = tag;

    public string Tag
    {
        get => _tag;
        internal set => Set(ref _tag, value);
    }

    /// <summary>The list shows only notes with this tag.</summary>
    public bool IsActive
    {
        get => _isActive;
        internal set => Set(ref _isActive, value);
    }

    public string ToolTip
    {
        get => _toolTip;
        internal set => Set(ref _toolTip, value);
    }
}
