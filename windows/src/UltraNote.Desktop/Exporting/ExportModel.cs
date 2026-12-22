using System.ComponentModel;
using UltraNote.Core;
using UltraNote.Desktop.Editing;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Notes;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Shell;
using UltraNote.Desktop.Storage;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Exporting;

/// <summary>Export, print and Copy as Markdown.</summary>
public sealed class ExportModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan ProgressDelay = TimeSpan.FromMilliseconds(500);

    private readonly NotesModel _notes;
    private readonly INoteEditor _editor;
    private readonly INoteExporter _exporter;
    private readonly IDesktopShell _shell;
    private readonly SettingsStore _settings;
    private readonly Strings _strings;
    private readonly TimeProvider _time;
    private bool _isBusy;
    private bool _showsProgress;
    private string _progressText = "";
    private string? _error;

    public ExportModel(
        NotesModel notes, INoteEditor editor, INoteExporter exporter, IDesktopShell shell, SettingsStore settings, Strings strings,
        TimeProvider? time = null)
    {
        _notes = notes;
        _editor = editor;
        _exporter = exporter;
        _shell = shell;
        _settings = settings;
        _strings = strings;
        _time = time ?? TimeProvider.System;
        notes.PropertyChanged += OnNotesPropertyChanged;
    }

    public bool CanExport => !_isBusy && _notes.SelectedId is not null;

    /// <summary>An export or a print is running, its dialog included.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value))
            {
                Raise(nameof(CanExport));
            }
        }
    }

    /// <summary>The work takes longer than half a second: show <see cref="ProgressText"/>.</summary>
    public bool ShowsProgress
    {
        get => _showsProgress;
        private set => Set(ref _showsProgress, value);
    }

    public string ProgressText
    {
        get => _progressText;
        private set => Set(ref _progressText, value);
    }

    /// <summary>What to tell the user after a failure. The view shows it and sets it to <c>null</c>.</summary>
    public string? Error
    {
        get => _error;
        set => Set(ref _error, value);
    }

    /// <summary>The format of the last export, offered first.</summary>
    public ExportKind LastKind =>
        Enum.TryParse<ExportKind>(_settings.GetString(SettingKeys.LastExportKind), out var kind) && Enum.IsDefined(kind)
            ? kind
            : ExportKind.PaginatedPdf;

    /// <summary>With the dot.</summary>
    public static string ExtensionOf(ExportKind kind) => kind switch
    {
        ExportKind.PaginatedPdf or ExportKind.ContinuousPdf => ".pdf",
        ExportKind.Png => ".png",
        ExportKind.Text => ".txt",
        _ => NoteFileName.Extension,
    };

    /// <summary>Asks where to save the open note, then exports it.</summary>
    public Task ExportAsync(ExportKind kind) => RunAsync(async () =>
    {
        var (markdown, title) = await CurrentNoteAsync();
        var isFolder = kind == ExportKind.Markdown && MarkdownExport.NeedsFolder(markdown);
        var name = MarkdownExport.SafeName(title);
        var extension = ExtensionOf(kind);
        // Images go into a new folder inside the chosen one: nothing there is replaced.
        var place = isFolder
            ? await _shell.PickFolderAsync(_strings[StringKey.ExportAsFolder], _strings[StringKey.ExportFolderPrompt])
            : await _shell.PickSaveFileAsync(name + extension, extension);
        if (place is null)
        {
            return;
        }
        _settings.Set(SettingKeys.LastExportKind, kind.ToString());
        await WithProgressAsync(_strings.Format(StringKey.Exporting, title), async () =>
        {
            if (kind == ExportKind.Markdown)
            {
                var attachments = new AttachmentStore(_notes.Folder!).Directory;
                await Task.Run(() => WriteMarkdown(markdown, title, attachments, isFolder ? FreePath(place, name) : place));
            }
            else
            {
                var data = await _exporter.RenderAsync(kind, markdown);
                await Task.Run(() => Replace(place, temporary => File.WriteAllBytes(temporary, data)));
            }
        });
    });

    public Task PrintAsync() => RunAsync(async () =>
    {
        var (markdown, title) = await CurrentNoteAsync();
        await WithProgressAsync(_strings.Format(StringKey.PreparingToPrint, title), () => _exporter.PrintAsync(markdown));
    });

    /// <summary>Copies the whole open note.</summary>
    public async Task CopyMarkdownAsync()
    {
        if (_notes.SelectedId is not null)
        {
            await ReportingAsync(async () => _shell.CopyText((await CurrentNoteAsync()).Markdown));
        }
    }

    public void Dispose() => _notes.PropertyChanged -= OnNotesPropertyChanged;

    /// <summary>What is on screen, the last keystrokes included, once the editor shows the selected note.</summary>
    private async Task<(string Markdown, string Title)> CurrentNoteAsync()
    {
        await _notes.WhenIdleAsync();
        var markdown = await _editor.GetMarkdownAsync();
        return (markdown, NoteText.Title(markdown));
    }

    private async Task RunAsync(Func<Task> work)
    {
        if (!CanExport)
        {
            return;
        }
        IsBusy = true;
        try
        {
            await ReportingAsync(work);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ReportingAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            // Nothing to say.
        }
#pragma warning disable CA1031 // The editor and the renderer can fail in many ways, and the user has to know.
        catch (Exception error)
#pragma warning restore CA1031
        {
            Error = $"{_strings[StringKey.ExportFailed]} {ErrorText.For(error, _strings)}";
        }
    }

    private async Task WithProgressAsync(string text, Func<Task> work)
    {
        ProgressText = text;
        using var done = new CancellationTokenSource();
        var reveal = RevealAsync(done.Token);
        try
        {
            await work();
        }
        finally
        {
            await done.CancelAsync();
            await reveal;
            ShowsProgress = false;
        }

        async Task RevealAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(ProgressDelay, _time, cancellationToken);
                ShowsProgress = true;
            }
            catch (OperationCanceledException)
            {
                // It was fast.
            }
        }
    }

    private static void WriteMarkdown(string markdown, string title, string attachments, string destination)
    {
        if (!MarkdownExport.NeedsFolder(markdown))
        {
            MarkdownExport.Write(markdown, title, attachments, destination);
            return;
        }
        try
        {
            MarkdownExport.Write(markdown, title, attachments, destination);
        }
        catch when (Directory.Exists(destination))
        {
            Directory.Delete(destination, recursive: true); // Ours, and half written: the name was free.
            throw;
        }
    }

    /// <summary>Writes next to the file first: a failure leaves the old one as it was.</summary>
    private static void Replace(string path, Action<string> write)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            write(temporary);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary); // Nothing to delete when the move worked.
        }
    }

    /// <summary><c>name</c>, or the first <c>name 2</c>, <c>name 3</c>… that is free in a folder.</summary>
    private static string FreePath(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        for (var number = 2; Path.Exists(path); number++)
        {
            path = Path.Combine(folder, $"{name} {number}");
        }
        return path;
    }

    private void OnNotesPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NotesModel.SelectedId))
        {
            Raise(nameof(CanExport));
        }
    }
}
