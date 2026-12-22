using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Editing;

/// <summary>The find bar.</summary>
public sealed class FindModel : ObservableObject
{
    private readonly INoteEditor _editor;
    private bool _isVisible;
    private string _query = "";
    private bool? _isFound;

    public FindModel(INoteEditor editor)
    {
        _editor = editor;
        NextCommand = new UiCommand(() => SearchAsync(backwards: false));
        PreviousCommand = new UiCommand(() => SearchAsync(backwards: true));
        CloseCommand = new UiCommand(CloseAsync);
    }

    /// <summary>Move the keyboard focus to the field and select its text.</summary>
    public event EventHandler? FocusRequested;

    public bool IsVisible
    {
        get => _isVisible;
        private set => Set(ref _isVisible, value);
    }

    /// <summary>Searches while it is typed.</summary>
    public string Query
    {
        get => _query;
        set
        {
            if (Set(ref _query, value))
            {
                IsFound = null;
                _ = value.Length > 0 ? SearchAsync(backwards: false) : _editor.FindAsync("");
            }
        }
    }

    /// <summary>Whether the last search found something; <c>null</c> before the first one of this text.</summary>
    public bool? IsFound
    {
        get => _isFound;
        private set
        {
            if (Set(ref _isFound, value))
            {
                Raise(nameof(ShowsNotFound));
            }
        }
    }

    public bool ShowsNotFound => _isFound == false;

    /// <summary>Without a text, opens the bar.</summary>
    public UiCommand NextCommand { get; }

    public UiCommand PreviousCommand { get; }

    /// <summary>Esc and Done: closes the bar and goes back to the note.</summary>
    public UiCommand CloseCommand { get; }

    public void Show()
    {
        IsVisible = true;
        FocusRequested?.Invoke(this, EventArgs.Empty);
    }

    private async Task SearchAsync(bool backwards)
    {
        if (_query.Length == 0)
        {
            Show();
            return;
        }
        var query = _query;
        var found = await _editor.FindAsync(query, backwards);
        if (query == _query)
        {
            IsFound = found;
        }
    }

    private async Task CloseAsync()
    {
        IsVisible = false;
        IsFound = null;
        await _editor.FindAsync(""); // The mark goes; the match stays selected.
        await _editor.FocusAsync();
    }
}
