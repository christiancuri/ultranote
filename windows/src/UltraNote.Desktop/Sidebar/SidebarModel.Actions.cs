using UltraNote.Core;
using UltraNote.Desktop.Commands;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Sidebar;

/// <summary>What a drop would do.</summary>
public enum DropAction
{
    /// <summary>Not allowed, or the item is already there.</summary>
    None,
    MoveToFolder,
    MoveUnderNote,
}

/// <summary>The actions of the sidebar: new items, context menus, questions, drag and drop.</summary>
public sealed partial class SidebarModel
{
    private DialogModel? _dialog;

    /// <summary>The note or folder the dialog is about. It follows a rename (an autosave) that happens while it is open.</summary>
    private string? _dialogPath;

    /// <summary>
    /// The question on screen: a <see cref="ConfirmationModel"/>, a <see cref="FolderNameModel"/> or a
    /// <see cref="TagEditorModel"/>.
    /// </summary>
    public DialogModel? Dialog
    {
        get => _dialog;
        set => Set(ref _dialog, value);
    }

    /// <summary>Where a new item goes: the selected folder, else the open note's folder.</summary>
    private string CurrentFolder => _selectedFolder ?? _notes.SelectedNote?.Folder ?? "";

    /// <summary>A new note in <paramref name="folder"/>, by default the current one, opened for typing.</summary>
    public Task NewNoteAsync(string? folder = null)
    {
        folder ??= CurrentFolder;
        StopFiltering();
        return ShowNewAsync(_notes.NewNoteAsync(folder));
    }

    /// <summary>A new note under another one, opened for typing.</summary>
    public Task NewSubnoteAsync(string noteId)
    {
        StopFiltering();
        return ShowNewAsync(_notes.NewSubnoteAsync(noteId));
    }

    /// <summary>Asks for a name, then creates a folder in <paramref name="parent"/>, by default the current one, and selects it.</summary>
    public void AskNewFolder(string? parent = null)
    {
        _dialogPath = parent ?? CurrentFolder;
        Dialog = new FolderNameModel(StringKey.NewFolder, StringKey.Create, _strings[StringKey.NewFolder], _strings, async name =>
        {
            var place = CloseDialog();
            StopFiltering();
            if (await _notes.NewFolderAsync(name, place) is { } path)
            {
                SelectFolder(path);
            }
        });
    }

    public void AskRenameFolder(string path)
    {
        _dialogPath = path;
        Dialog = new FolderNameModel(
            StringKey.RenameFolder, StringKey.Rename, NotePath.Name(path), _strings, name => _notes.RenameFolderAsync(CloseDialog(), name));
    }

    /// <summary>Opens the tag editor for a note.</summary>
    public void AskTags(string noteId)
    {
        if (_notes.Find(noteId) is { } note)
        {
            _dialogPath = note.Id;
            Dialog = new TagEditorModel(note, NoteTree.Tags(_notes.Notes), _strings, tags => _notes.SetTagsAsync(CloseDialog(), tags));
        }
    }

    /// <summary>Asks, then moves a note to the Trash.</summary>
    public void AskTrashNote(string noteId)
    {
        if (_notes.Find(noteId) is { } note)
        {
            _dialogPath = note.Id;
            AskTrash(StringKey.MoveNoteToTrashQuestion, note.Title, () => _notes.TrashNoteAsync(CloseDialog()));
        }
    }

    /// <summary>Asks, then moves a folder and everything in it to the Trash.</summary>
    public void AskTrashFolder(string path)
    {
        _dialogPath = path;
        AskTrash(StringKey.MoveFolderToTrashQuestion, NotePath.Name(path), () => _notes.TrashFolderAsync(CloseDialog()));
    }

    /// <summary>The Delete key: the selected folder, else the open note.</summary>
    public void AskTrashSelection()
    {
        if (_selectedFolder is { } folder)
        {
            AskTrashFolder(folder);
        }
        else if (_notes.SelectedId is { } id)
        {
            AskTrashNote(id);
        }
    }

    // Context menus

    /// <summary>The context menu of a row, or of the empty space for <c>null</c>.</summary>
    public IReadOnlyList<MenuEntry> MenuFor(SidebarRow? row)
    {
        if (row is null)
        {
            return [Entry(StringKey.NewNote, () => NewNoteAsync("")), Entry(StringKey.NewFolderMenu, () => AskNewFolder(""))];
        }
        if (NoteTreeNode.FolderPath(row.Id) is { } folder)
        {
            return
            [
                Entry(StringKey.NewNote, () => NewNoteAsync(folder)),
                Entry(StringKey.NewFolderMenu, () => AskNewFolder(folder)),
                MenuEntry.Separator,
                Entry(StringKey.RenameMenu, () => AskRenameFolder(folder)) with { Keys = ShortcutTable.KeysOf(AppCommand.RenameFolder) },
                MoveMenu(row.Id, folder),
                MenuEntry.Separator,
                Trash(() => AskTrashFolder(folder)),
            ];
        }
        var id = row.Id;
        return
        [
            Entry(StringKey.NewSubnote, () => NewSubnoteAsync(id)),
            Entry(StringKey.TagsMenu, () => AskTags(id)),
            MoveMenu(id, id),
            MenuEntry.Separator,
            Trash(() => AskTrashNote(id)),
        ];

        MenuEntry Trash(Action action) =>
            Entry(StringKey.MoveToTrashMenu, action) with { IsDestructive = true, Keys = ShortcutTable.KeysOf(AppCommand.MoveToTrash) };
    }

    /// <summary>"Move to": the top level and every folder, except where the item is and what is inside it.</summary>
    private MenuEntry MoveMenu(string rowId, string path)
    {
        var top = new MenuEntry(
            _strings[StringKey.TopLevel], new UiCommand(() => DropAsync(rowId, null), () => DropOn(rowId, null) != DropAction.None));
        var folders = _notes.Folders
            .Where(folder => CanMoveInto(path, folder))
            .Select(folder => new MenuEntry(PathText(folder), new UiCommand(() => DropAsync(rowId, NoteTreeNode.FolderId(folder)))))
            .ToList();
        return new MenuEntry(_strings[StringKey.MoveTo])
        {
            Children = folders.Count == 0 ? [top] : [top, MenuEntry.Separator, .. folders],
        };
    }

    private MenuEntry Entry(StringKey text, Func<Task> action) => new(_strings[text], new UiCommand(action));

    private MenuEntry Entry(StringKey text, Action action) => new(_strings[text], new UiCommand(action));

    // Drag and drop

    /// <summary>
    /// What dropping a row (<see cref="SidebarRow.Id"/>) on another one, or on the empty space (<c>null</c>, the top level),
    /// would do. Cheap: call it while the pointer moves.
    /// </summary>
    public DropAction DropOn(string rowId, string? targetRowId)
    {
        ArgumentNullException.ThrowIfNull(rowId);
        var folder = NoteTreeNode.FolderPath(rowId);
        // Also refuses text that comes from another app.
        if (folder is null ? _notes.Find(rowId) is null : !_notes.Folders.Contains(folder, NotePath.Comparer))
        {
            return DropAction.None;
        }
        var path = folder ?? rowId;
        if (targetRowId is null)
        {
            return CanMoveInto(path, "") ? DropAction.MoveToFolder : DropAction.None;
        }
        if (NoteTreeNode.FolderPath(targetRowId) is { } destination)
        {
            return _notes.Folders.Contains(destination, NotePath.Comparer) && CanMoveInto(path, destination)
                ? DropAction.MoveToFolder
                : DropAction.None;
        }
        return _notes.Find(targetRowId) is { } note && CanMoveInto(path, note.ChildrenFolder) ? DropAction.MoveUnderNote : DropAction.None;
    }

    /// <summary>Does what <see cref="DropOn"/> says and shows the item in its new place.</summary>
    public async Task DropAsync(string rowId, string? targetRowId)
    {
        var action = DropOn(rowId, targetRowId);
        if (action == DropAction.None)
        {
            return;
        }
        var folder = NoteTreeNode.FolderPath(rowId);
        string? moved;
        if (action == DropAction.MoveUnderNote)
        {
            moved = await _notes.MoveUnderNoteAsync(folder ?? rowId, folder is not null, targetRowId!);
        }
        else
        {
            var destination = targetRowId is null ? "" : NoteTreeNode.FolderPath(targetRowId)!;
            moved = folder is null ? await _notes.MoveNoteAsync(rowId, destination) : await _notes.MoveFolderAsync(folder, destination);
        }
        if (moved is not null)
        {
            Reveal(moved);
        }
    }

    /// <summary>Not into itself, not into its own children, and not where it already is.</summary>
    private static bool CanMoveInto(string path, string folder) =>
        !NotePath.IsSameOrInside(folder.Length == 0 ? "/" : folder, NotePath.Stem(path)) && !NotePath.Comparer.Equals(NotePath.Parent(path), folder);

    // Steps

    private void AskTrash(StringKey question, string name, Func<Task> trash) => Dialog = new ConfirmationModel(
        _strings.Format(question, name),
        _notes.TrashRetentionDays is { } days ? _strings.Format(StringKey.RestoreWithinDays, days) : _strings[StringKey.RestoreAnyTime],
        _strings[StringKey.MoveToTrash],
        _strings[StringKey.Cancel],
        trash);

    /// <summary>Closes the dialog and returns what it was about, by its name of now.</summary>
    private string CloseDialog()
    {
        Dialog = null;
        return _dialogPath ?? "";
    }

    private async Task ShowNewAsync(Task<string?> creating)
    {
        NoteRequested?.Invoke(this, EventArgs.Empty);
        if (await creating is not null)
        {
            SelectedFolder = null;
        }
    }

    /// <summary>Selects a folder made or restored just now.</summary>
    internal void SelectFolder(string path)
    {
        Reveal(path);
        SelectedFolder = path;
    }

    /// <summary>The open note is the selection again.</summary>
    internal void DeselectFolder() => SelectedFolder = null;

    private void StopFiltering()
    {
        Query = "";
        TagFilter = null;
    }
}
