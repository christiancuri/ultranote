using System.ComponentModel;
using UltraNote.Core;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Notes;
using UltraNote.Desktop.Sidebar;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Trash;

/// <summary>One item of the Trash.</summary>
public sealed class TrashRow : ObservableObject
{
    private string _detail = "";

    internal TrashRow(TrashedNote item, TrashModel owner)
    {
        Item = item;
        RestoreCommand = new UiCommand(() => owner.RestoreAsync(this));
        DeleteCommand = new UiCommand(() => owner.AskDelete(this));
    }

    public string Title => Item.Title;

    /// <summary>"3 notes · Deleted yesterday · 29 days left".</summary>
    public string Detail
    {
        get => _detail;
        internal set => Set(ref _detail, value);
    }

    public bool IsFolder => Item.IsFolder;

    /// <summary>A folder or a parent note: shown with an icon.</summary>
    public bool HasContents => Item.IsFolder || Item.ChildCount > 0;

    public UiCommand RestoreCommand { get; }

    /// <summary>Asks first.</summary>
    public UiCommand DeleteCommand { get; }

    internal TrashedNote Item { get; }
}

/// <summary>The Trash view.</summary>
public sealed class TrashModel : ObservableObject, IDisposable
{
    private readonly NotesModel _notes;
    private readonly SidebarModel _sidebar;
    private readonly Strings _strings;
    private readonly TimeProvider _time;
    private bool _isVisible;
    private DialogModel? _dialog;

    public TrashModel(NotesModel notes, SidebarModel sidebar, Strings strings, TimeProvider? time = null)
    {
        _notes = notes;
        _sidebar = sidebar;
        _strings = strings;
        _time = time ?? TimeProvider.System;
        EmptyCommand = new UiCommand(AskEmpty, () => _notes.TrashedNotes.Count > 0);
        notes.PropertyChanged += OnNotesPropertyChanged;
        strings.Changed += OnLanguageChanged;
        Refresh();
    }

    /// <summary>Most recently deleted first.</summary>
    public RowCollection<TrashRow> Rows { get; } = [];

    public bool IsVisible
    {
        get => _isVisible;
        set => Set(ref _isVisible, value);
    }

    /// <summary>The question on screen, always a <see cref="ConfirmationModel"/>.</summary>
    public DialogModel? Dialog
    {
        get => _dialog;
        set => Set(ref _dialog, value);
    }

    public bool IsEmpty => Rows.Count == 0;

    /// <summary>The sidebar's button: "Trash (3)".</summary>
    public string ButtonText => IsEmpty ? _strings[StringKey.Trash] : _strings.Format(StringKey.TrashCount, Rows.Count);

    /// <summary>How long notes stay.</summary>
    public string RetentionText => _notes.TrashRetentionDays is { } days
        ? _strings.Format(StringKey.KeptForDays, days)
        : _strings[StringKey.KeptUntilEmptied];

    /// <summary>Asks first.</summary>
    public UiCommand EmptyCommand { get; }

    /// <summary>Shows the Trash with what is in it now.</summary>
    public async Task ShowAsync()
    {
        IsVisible = true;
        await _notes.RefreshTrashAsync();
        Refresh(); // The dates too.
    }

    /// <summary>Puts an item back: a note opens, a folder is selected in the sidebar.</summary>
    public async Task RestoreAsync(TrashRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (await _notes.RestoreAsync(row.Item.Id) is { } folder)
        {
            _sidebar.SelectFolder(folder);
        }
        else if (!row.IsFolder)
        {
            _sidebar.DeselectFolder();
        }
    }

    public void Dispose()
    {
        _notes.PropertyChanged -= OnNotesPropertyChanged;
        _strings.Changed -= OnLanguageChanged;
    }

    internal void AskDelete(TrashRow row) => Ask(
        _strings.Format(StringKey.DeletePermanentlyQuestion, row.Title),
        StringKey.DeletePermanently,
        () => _notes.DeletePermanentlyAsync(row.Item.Id));

    private void AskEmpty() => Ask(_strings[StringKey.EmptyTrashQuestion], StringKey.EmptyTrash, _notes.EmptyTrashAsync);

    private void Ask(string question, StringKey accept, Func<Task> action) => Dialog = new ConfirmationModel(
        question,
        _strings[StringKey.CannotUndo],
        _strings[accept],
        _strings[StringKey.Cancel],
        () =>
        {
            Dialog = null;
            return action();
        });

    private void OnNotesPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NotesModel.TrashedNotes) or nameof(NotesModel.TrashRetentionDays))
        {
            Refresh();
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        Rows.Update(
            _notes.TrashedNotes,
            item => item.Id,
            row => row.Item.Id,
            item => new TrashRow(item, this),
            (row, _) => row.Detail = Detail(row.Item),
            StringComparer.Ordinal);
        Raise(nameof(IsEmpty));
        Raise(nameof(ButtonText));
        Raise(nameof(RetentionText));
        EmptyCommand.Refresh();
    }

    private string Detail(TrashedNote item)
    {
        var now = _time.GetLocalNow();
        var date = RelativeTime.Format(item.DeletedAt, now, _strings);
        var text = _strings.Format(StringKey.Deleted, date);
        if (_notes.TrashRetentionDays is { } retention)
        {
            // Rounded up: a note deleted just now has the full retention left.
            var left = Math.Max(0, (int)Math.Ceiling((item.Expiry(retention) - now).TotalDays));
            text = left == 1 ? _strings.Format(StringKey.DeletedOneDayLeft, date) : _strings.Format(StringKey.DeletedDaysLeft, date, left);
        }
        if (!item.IsFolder && item.ChildCount == 0)
        {
            return text;
        }
        var count = item.ChildCount == 1 ? _strings[StringKey.OneNote] : _strings.Format(StringKey.NoteCount, item.ChildCount);
        return $"{count} · {text}";
    }
}
