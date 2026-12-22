using System.Text.Json.Nodes;
using UltraNote.Bridge;
using UltraNote.Core;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Notes;
using UltraNote.Desktop.Shell;
using UltraNote.Desktop.Storage;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Settings;

/// <summary>One item of a choice in Settings.</summary>
public sealed record Choice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>What the command line sets instead of the settings, for this run only. It is not stored.</summary>
public sealed record SettingsOverrides(string? NotesFolder = null, EditorTheme? Theme = null, LanguageChoice? Language = null);

/// <summary>Settings › General. Changes apply at once and are stored in the background.</summary>
public sealed class SettingsModel : ObservableObject
{
    public const double MinFontSize = 12;
    public const double MaxFontSize = 24;
    public const double DefaultFontSize = 16;
    public const int DefaultTrashRetentionDays = 30;

    private static readonly int[] RetentionChoices = [7, 30, 60, 90];

    private readonly SettingsStore _store;
    private readonly Strings _strings;
    private readonly NotesModel _notes;
    private readonly IDesktopShell _shell;
    private readonly SettingsOverrides? _overrides;
    private string? _notesFolder;
    private EditorTheme _theme;
    private LanguageChoice _language;
    private double _fontSize;
    private int? _trashRetentionDays;
    private string? _saveError;

    public SettingsModel(
        SettingsStore store, Strings strings, NotesModel notes, IDesktopShell shell, SettingsOverrides? overrides = null)
    {
        _store = store;
        _strings = strings;
        _notes = notes;
        _shell = shell;
        _overrides = overrides;
        ReadStore();
        strings.Changed += (_, _) => Raise(string.Empty);

        var uiThread = SynchronizationContext.Current;
        store.WriteFailed += (_, _) => uiThread?.Post(_ => SaveError = _strings[StringKey.SettingsNotSaved], null);
        ShowFolderCommand = new UiCommand(() => _shell.ShowInFileExplorer(_notesFolder ?? NoteStore.DefaultFolder));
        ChooseFolderCommand = new UiCommand(ChooseFolderAsync);
    }

    /// <summary>
    /// <see cref="Theme"/>, <see cref="FontSize"/> or <see cref="Language"/> changed: the view updates the window and sends the
    /// editor its <see cref="Appearance"/>.
    /// </summary>
    public event EventHandler? AppearanceChanged;

    /// <summary>What the editor is sent.</summary>
    public EditorAppearance Appearance => new(_theme, FontSize: _fontSize, Locale: _strings.LanguageTag);

    /// <summary>
    /// The full path of the notes folder; <c>null</c> while the settings, which name it, cannot be read: another folder would look
    /// as if the notes were gone. Changed with <see cref="UseFolderAsync"/>.
    /// </summary>
    public string? NotesFolder => _notesFolder;

    /// <summary>Why the settings are not the user's own; <c>null</c> when they were read.</summary>
    public string? UnreadableText => _store.State switch
    {
        SettingsFileState.Held => _strings[StringKey.SettingsHeld],
        SettingsFileState.Damaged => _strings.Format(StringKey.SettingsDamaged, SettingsStore.FileName + SettingsStore.DamagedSuffix),
        _ => null,
    };

    public UiCommand ShowFolderCommand { get; }

    public UiCommand ChooseFolderCommand { get; }

    public EditorTheme Theme
    {
        get => _theme;
        set
        {
            if (Set(ref _theme, value))
            {
                _store.Set(SettingKeys.Theme, value.ToWire());
                AppearanceChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public LanguageChoice Language
    {
        get => _language;
        set
        {
            if (Set(ref _language, value))
            {
                _store.Set(SettingKeys.Language, value.ToWire());
                _strings.Apply(value);
                AppearanceChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>The editor's, in CSS pixels: whole, from <see cref="MinFontSize"/> to <see cref="MaxFontSize"/>.</summary>
    public double FontSize
    {
        get => _fontSize;
        set
        {
            if (Set(ref _fontSize, ClampFontSize(value)))
            {
                Raise(nameof(FontSizeText));
                _store.Set(SettingKeys.FontSize, _fontSize);
                AppearanceChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public string FontSizeText => _strings.Format(StringKey.FontSizeValue, _fontSize);

    /// <summary>Days a deleted note stays in the Trash; <c>null</c>: never deleted.</summary>
    public int? TrashRetentionDays
    {
        get => _trashRetentionDays;
        set
        {
            if (Set(ref _trashRetentionDays, value is <= 0 ? null : value))
            {
                _store.Set(SettingKeys.TrashRetentionDays, _trashRetentionDays ?? 0);
                _notes.TrashRetentionDays = _store.State == SettingsFileState.Ready ? _trashRetentionDays : null;
            }
        }
    }

    /// <summary>
    /// The settings could not be written: they are used anyway and written with the next change. Or they could not be read:
    /// <see cref="UnreadableText"/>.
    /// </summary>
    public string? SaveError
    {
        get => _saveError;
        set => Set(ref _saveError, value);
    }

    public IReadOnlyList<Choice<EditorTheme>> Themes =>
    [
        new(EditorTheme.System, _strings[StringKey.System]),
        new(EditorTheme.Light, _strings[StringKey.Light]),
        new(EditorTheme.Dark, _strings[StringKey.Dark]),
    ];

    /// <summary>Each language is named in itself.</summary>
    public IReadOnlyList<Choice<LanguageChoice>> Languages =>
    [
        new(LanguageChoice.System, _strings[StringKey.System]),
        new(LanguageChoice.PortugueseBrazil, "Português (Brasil)"),
        new(LanguageChoice.English, "English"),
    ];

    public IReadOnlyList<Choice<int?>> TrashRetentions =>
    [
        .. RetentionChoices.Select(days => new Choice<int?>(days, _strings.Format(StringKey.AfterDays, days))),
        new(null, _strings[StringKey.Never]),
    ];

    /// <summary>Opens another notes folder, and stores the choice when that worked. Returns whether it did.</summary>
    public async Task<bool> UseFolderAsync(string folder)
    {
        if (!await _notes.OpenFolderAsync(folder))
        {
            return false;
        }
        if (_store.State == SettingsFileState.Damaged)
        {
            // The user starts again. What the old file said about the Trash is unknown, so nothing is deleted by itself.
            _store.StartOver();
            _store.Set(SettingKeys.TrashRetentionDays, _trashRetentionDays ?? 0);
            SaveError = null;
        }
        _notesFolder = _notes.Folder ?? folder;
        _store.Set(SettingKeys.NotesFolder, _notesFolder);
        Raise(nameof(NotesFolder));
        return true;
    }

    /// <summary>The settings file could be read only now, or is known to be damaged only now.</summary>
    internal void Reload()
    {
        ReadStore();
        Raise(string.Empty);
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ReadStore()
    {
        var isReadable = _store.State == SettingsFileState.Ready;
        var folder = _store.GetString(SettingKeys.NotesFolder);
        _notesFolder = _overrides?.NotesFolder ?? _notes.Folder
            ?? (!isReadable ? null : string.IsNullOrWhiteSpace(folder) ? NoteStore.DefaultFolder : folder);
        _theme = _overrides?.Theme ?? WireNames.Theme(_store.GetString(SettingKeys.Theme)) ?? EditorTheme.System;
        _language = _overrides?.Language ?? LanguageNames.Parse(_store.GetString(SettingKeys.Language)) ?? LanguageChoice.System;
        _fontSize = ClampFontSize(_store.GetNumber(SettingKeys.FontSize) ?? DefaultFontSize);
        // Defaults could delete what the user chose to keep.
        _trashRetentionDays = _store.GetNumber(SettingKeys.TrashRetentionDays) is null && !isReadable
            ? null
            : ParseRetention(_store.GetNumber(SettingKeys.TrashRetentionDays));
        _strings.Apply(_language);
        _notes.TrashRetentionDays = isReadable ? _trashRetentionDays : null;
        SaveError = UnreadableText;
    }

    private async Task ChooseFolderAsync()
    {
        if (await _shell.PickFolderAsync(_strings[StringKey.ChooseNotesFolder], _strings[StringKey.UseFolder]) is { } folder)
        {
            await UseFolderAsync(folder);
        }
    }

    private static double ClampFontSize(double size) => double.IsFinite(size)
        ? Math.Clamp(Math.Round(size, MidpointRounding.AwayFromZero), MinFontSize, MaxFontSize)
        : DefaultFontSize;

    private static int? ParseRetention(double? stored) => stored switch
    {
        >= 0 and < 1 => null,
        >= 1 and < 3651 => (int)stored,
        _ => DefaultTrashRetentionDays,
    };
}
