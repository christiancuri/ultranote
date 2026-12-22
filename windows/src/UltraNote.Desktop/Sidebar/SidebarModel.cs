using System.ComponentModel;
using System.Text.Json.Nodes;
using UltraNote.Core;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Notes;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Storage;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Sidebar;

/// <summary>
/// The sidebar: a tree of folders, parent notes and notes as one flat list of visible rows, or the flat results of a search or
/// a tag filter. UI thread only, like <see cref="NotesModel"/>.
/// </summary>
public sealed partial class SidebarModel : ObservableObject, IDisposable
{
    private readonly NotesModel _notes;
    private readonly SettingsStore _settings;
    private readonly Strings _strings;
    private readonly TimeProvider _time;

    /// <summary>Row ids (<see cref="NoteTreeNode.Id"/>) of the expanded folders and parent notes.</summary>
    private HashSet<string> _expanded = new(NotePath.Comparer);

    /// <summary>The search or tag results on screen; <c>null</c> for the tree.</summary>
    private IReadOnlyList<Note>? _results;
    private CancellationTokenSource? _search;
    private string _query = "";
    private string? _tagFilter;
    private string? _selectedFolder;
    private bool _isStoreDue;

    public SidebarModel(NotesModel notes, SettingsStore settings, Strings strings, TimeProvider? time = null)
    {
        _notes = notes;
        _settings = settings;
        _strings = strings;
        _time = time ?? TimeProvider.System;
        notes.ListChanged += OnListChanged;
        notes.ItemMoved += OnItemMoved;
        notes.NoteOpened += OnNoteOpened;
        notes.FolderChanged += OnFolderChanged;
        notes.PropertyChanged += OnNotesPropertyChanged;
        strings.Changed += OnLanguageChanged;
    }

    /// <summary>The user picked or made a note: whatever covers the editor (the Trash, Settings) goes away.</summary>
    public event EventHandler? NoteRequested;

    /// <summary>The visible rows, top to bottom.</summary>
    public RowCollection<SidebarRow> Rows { get; } = [];

    /// <summary>Every tag in use. Empty: no Tags section.</summary>
    public RowCollection<TagRow> Tags { get; } = [];

    /// <summary>The search text. The results follow in the background.</summary>
    public string Query
    {
        get => _query;
        set
        {
            if (Set(ref _query, value))
            {
                FilterChanged();
            }
        }
    }

    /// <summary>The tag the list is limited to, <c>null</c> for none.</summary>
    public string? TagFilter
    {
        get => _tagFilter;
        set
        {
            if (Set(ref _tagFilter, value))
            {
                FilterChanged();
            }
        }
    }

    /// <summary>The list shows flat results instead of the tree.</summary>
    public bool IsFiltering => _query.Length > 0 || _tagFilter is not null;

    /// <summary>The selected folder row: no note opens for it, and new notes and folders go into it.</summary>
    public string? SelectedFolder
    {
        get => _selectedFolder;
        private set
        {
            if (Set(ref _selectedFolder, value))
            {
                Raise(nameof(SelectedRow));
            }
        }
    }

    /// <summary>The row to show as selected; <c>null</c> when it is not visible (its folder is collapsed).</summary>
    public SidebarRow? SelectedRow
    {
        get
        {
            var id = _selectedFolder is { } folder ? NoteTreeNode.FolderId(folder) : _notes.SelectedId;
            return id is null ? null : Rows.FirstOrDefault(row => NotePath.Comparer.Equals(row.Id, id));
        }
    }

    /// <summary>What to say in place of an empty list; <c>null</c> when there is something in it.</summary>
    public string? EmptyTitle
    {
        get
        {
            if (!_notes.IsLoaded || Rows.Count > 0)
            {
                return null;
            }
            return _results is not null && _query.Length > 0
                ? _strings.Format(StringKey.NoResultsFor, _query)
                : _strings[StringKey.NoNotes];
        }
    }

    public string? EmptyText
    {
        get
        {
            if (EmptyTitle is null)
            {
                return null;
            }
            return _results is null
                ? _strings.Format(StringKey.PressToWriteFirstNote, Commands.ShortcutTable.KeysOf(Commands.AppCommand.NewNote)!)
                : _query.Length > 0 ? _strings[StringKey.CheckSpelling] : null;
        }
    }

    /// <summary>The running search, for tests.</summary>
    internal Task Filtering { get; private set; } = Task.CompletedTask;

    /// <summary>A click or an arrow key on a row. Selecting a folder leaves the open note in the editor.</summary>
    /// <param name="focusEditor">Whether the editor takes the focus: a click, not the arrow keys.</param>
    public Task SelectAsync(SidebarRow row, bool focusEditor = true)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (NoteTreeNode.FolderPath(row.Id) is { } folder)
        {
            SelectedFolder = folder;
            return Task.CompletedTask;
        }
        SelectedFolder = null;
        NoteRequested?.Invoke(this, EventArgs.Empty);
        return _notes.SelectAsync(row.Id, focusEditor);
    }

    public void SetExpanded(SidebarRow row, bool isExpanded)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (isExpanded ? _expanded.Add(row.Id) : _expanded.Remove(row.Id))
        {
            ExpansionChanged();
        }
    }

    /// <summary>Filters by a tag, or stops filtering when the list already does.</summary>
    public void ToggleTag(string tag) => TagFilter = IsTagFilter(tag) ? null : tag;

    /// <summary>The dates get old while the app is open: call it when the window is activated.</summary>
    public void RefreshDates()
    {
        foreach (var row in Rows.Where(row => !row.IsFolder))
        {
            if (_notes.Find(row.Id) is { } note)
            {
                row.DateText = DateText(note);
            }
        }
    }

    public void Dispose()
    {
        _notes.ListChanged -= OnListChanged;
        _notes.ItemMoved -= OnItemMoved;
        _notes.NoteOpened -= OnNoteOpened;
        _notes.FolderChanged -= OnFolderChanged;
        _notes.PropertyChanged -= OnNotesPropertyChanged;
        _strings.Changed -= OnLanguageChanged;
        _search?.Cancel();
        _search?.Dispose();
        _search = null;
    }

    // Following the notes

    private void OnListChanged(object? sender, EventArgs e)
    {
        if (_tagFilter is { } tag && NoteTree.WithTag(_notes.Notes, tag).Count == 0)
        {
            TagFilter = null; // Nothing has the tag any more. This also refreshes the list.
            return;
        }
        if (_selectedFolder is { } folder && !_notes.Folders.Contains(folder, NotePath.Comparer))
        {
            SelectedFolder = null;
        }
        if (_isStoreDue)
        {
            StoreExpanded();
        }
        Refresh();
    }

    private void OnItemMoved(object? sender, ItemMovedEventArgs move)
    {
        string RowId(string id) => NoteTreeNode.FolderPath(id) is { } folder
            ? NoteTreeNode.FolderId(NoteTree.Remap(folder, move.OldPath, move.NewPath))
            : NoteTree.Remap(id, move.OldPath, move.NewPath);

        _expanded = _expanded.Select(RowId).ToHashSet(NotePath.Comparer);
        foreach (var row in Rows)
        {
            row.Id = RowId(row.Id);
        }
        if (_selectedFolder is { } selected)
        {
            SelectedFolder = NoteTree.Remap(selected, move.OldPath, move.NewPath);
        }
        if (_dialogPath is { } path)
        {
            _dialogPath = NoteTree.Remap(path, move.OldPath, move.NewPath);
        }
        _isStoreDue = true; // With the new list, which knows the new paths.
    }

    private void OnNoteOpened(object? sender, EventArgs e)
    {
        if (_notes.SelectedId is { } id)
        {
            Reveal(id);
        }
    }

    private void OnFolderChanged(object? sender, EventArgs e)
    {
        Dialog = null;
        SelectedFolder = null;
        _query = "";
        _tagFilter = null;
        Raise(nameof(Query));
        Raise(nameof(TagFilter));
        Raise(nameof(IsFiltering));
        var isSameFolder = _settings.GetString(SettingKeys.ExpandedRowsFolder) is { } stored && NotePath.Comparer.Equals(stored, _notes.Folder);
        _expanded = (isSameFolder ? _settings.GetStrings(SettingKeys.ExpandedRows) : []).ToHashSet(NotePath.Comparer);
        Refresh();
    }

    private void OnNotesPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(NotesModel.SelectedId):
                Raise(nameof(SelectedRow));
                break;
            case nameof(NotesModel.IsLoaded):
                RaiseEmptyState();
                break;
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => Refresh();

    // Rows

    private void FilterChanged()
    {
        Raise(nameof(IsFiltering));
        Refresh();
    }

    private void Refresh() => Filtering = RefreshAsync();

    /// <summary>
    /// Rebuilds the rows. A search runs in the background and the previous rows stay meanwhile; a newer one replaces it.
    /// </summary>
    private async Task RefreshAsync()
    {
        _search?.Cancel();
        _search?.Dispose();
        _search = null;
        UpdateTags();
        if (!IsFiltering)
        {
            ShowRows(null);
            return;
        }
        var notes = _tagFilter is { } tag ? NoteTree.WithTag(_notes.Notes, tag) : _notes.Notes;
        if (_query.Length > 0)
        {
            var query = _query;
            var cancellation = _search = new CancellationTokenSource();
            var token = cancellation.Token;
            try
            {
                notes = await Task.Run(() => NoteSearch.Filter(notes, query, token), token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (!ReferenceEquals(cancellation, _search))
            {
                return;
            }
        }
        ShowRows(notes);
    }

    private void ShowRows(IReadOnlyList<Note>? results)
    {
        _results = results;
        var items = new List<Item>();
        if (results is null)
        {
            AddLevel(NoteTree.Build(_notes.Notes, _notes.Folders), 0, items);
        }
        else
        {
            items.AddRange(results.Select(note => new Item(note.Id, note, 0, false)));
        }
        Rows.Update(items, item => item.Id, row => row.Id, item => new SidebarRow(item.Id, item.Note is null), Apply, NotePath.Comparer);
        Raise(nameof(SelectedRow));
        RaiseEmptyState();
    }

    private void AddLevel(IReadOnlyList<NoteTreeNode> nodes, int depth, List<Item> items)
    {
        foreach (var node in nodes)
        {
            var note = (node as NoteNode)?.Note;
            items.Add(new Item(node.Id, note, depth, note is null || node.Children.Count > 0));
            if (_expanded.Contains(node.Id))
            {
                AddLevel(node.Children, depth + 1, items);
            }
        }
    }

    private void Apply(SidebarRow row, Item item)
    {
        row.Id = item.Id;
        row.Depth = item.Depth;
        row.HasChildren = item.HasChildren;
        row.IsExpanded = item.HasChildren && _expanded.Contains(item.Id);
        if (item.Note is not { } note)
        {
            row.Title = NotePath.Name(NoteTreeNode.FolderPath(item.Id)!);
            return;
        }
        row.Title = note.Title;
        row.DateText = DateText(note);
        row.Snippet = note.Snippet.Length == 0 ? _strings[StringKey.NoAdditionalText] : note.Snippet;
        row.ConflictText = note.IsConflictCopy ? _strings[StringKey.ConflictCopy] : "";
        row.FolderText = _results is null ? "" : PathText(note.Folder);
        row.Tags = note.Tags;
    }

    private void UpdateTags() => Tags.Update(
        NoteTree.Tags(_notes.Notes),
        tag => tag,
        row => row.Tag,
        tag => new TagRow(tag),
        (row, tag) =>
        {
            row.Tag = tag;
            row.IsActive = IsTagFilter(tag);
            row.ToolTip = row.IsActive ? _strings[StringKey.ShowAllNotes] : _strings.Format(StringKey.ShowOnlyTagged, tag);
        },
        NotePath.Comparer);

    private bool IsTagFilter(string tag) => _tagFilter is { } active && NotePath.Comparer.Equals(active, tag);

    private string DateText(Note note) => RelativeTime.Format(note.Modified, _time.GetLocalNow(), _strings);

    /// <summary>"Work › 2026".</summary>
    private static string PathText(string folder) => folder.Replace("/", " › ", StringComparison.Ordinal);

    private void RaiseEmptyState()
    {
        Raise(nameof(EmptyTitle));
        Raise(nameof(EmptyText));
    }

    // Expansion

    /// <summary>Expands every row above <paramref name="path"/>.</summary>
    private void Reveal(string path)
    {
        var changed = false;
        for (var folder = NotePath.Parent(path); folder.Length > 0; folder = NotePath.Parent(folder))
        {
            changed |= _expanded.Add(NoteTreeNode.FolderId(folder));
            changed |= _expanded.Add(folder + NoteFileName.Extension); // The same place, when it is a parent note.
        }
        if (changed)
        {
            ExpansionChanged();
        }
    }

    private void Expand(string rowId)
    {
        if (_expanded.Add(rowId))
        {
            ExpansionChanged();
        }
    }

    private void ExpansionChanged()
    {
        StoreExpanded();
        if (_results is null)
        {
            ShowRows(null);
        }
    }

    /// <summary>Keeps the expanded rows for the next launch, without the ones that are gone.</summary>
    private void StoreExpanded()
    {
        _isStoreDue = false;
        var known = _notes.Folders.Select(NoteTreeNode.FolderId).Concat(_notes.Notes.Where(note => note.IsParent).Select(note => note.Id))
            .ToHashSet(NotePath.Comparer);
        var rows = _expanded.Where(known.Contains).Order(StringComparer.Ordinal).Select(id => (JsonNode)id);
        _settings.Set(SettingKeys.ExpandedRowsFolder, _notes.Folder);
        _settings.Set(SettingKeys.ExpandedRows, new JsonArray([.. rows]));
    }

    private readonly record struct Item(string Id, Note? Note, int Depth, bool HasChildren);
}
