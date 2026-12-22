using UltraNote.Desktop.AI;
using UltraNote.Desktop.Editing;
using UltraNote.Desktop.Exporting;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Notes;
using UltraNote.Desktop.Sidebar;
using UltraNote.Desktop.Trash;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Commands;

/// <summary>What each <see cref="AppCommand"/> does, when it is enabled and what it is called.</summary>
public sealed class AppCommands
{
    private readonly Dictionary<AppCommand, (StringKey Text, UiCommand Command)> _commands = [];
    private readonly Strings _strings;

    internal AppCommands(
        NotesModel notes, SidebarModel sidebar, TrashModel trash, ExportModel export, FindModel find, INoteEditor editor, Strings strings,
        AskAIModel? ai, Action showSettings, Action showNote)
    {
        _strings = strings;
        bool IsLoaded() => notes.IsLoaded;
        bool HasNote() => notes.SelectedId is not null;

        Add(AppCommand.NewNote, StringKey.NewNote, () => sidebar.NewNoteAsync(), IsLoaded);
        Add(AppCommand.NewFolder, StringKey.NewFolderMenu, Sync(() => sidebar.AskNewFolder()), IsLoaded);
        Add(AppCommand.MoveToTrash, StringKey.MoveToTrashMenu, Sync(sidebar.AskTrashSelection), () => HasNote() || sidebar.SelectedFolder is not null);
        Add(AppCommand.RenameFolder, StringKey.RenameMenu, Sync(() => sidebar.AskRenameFolder(sidebar.SelectedFolder!)), () => sidebar.SelectedFolder is not null);
        Add(AppCommand.ShowTrash, StringKey.ShowTrash, trash.ShowAsync, IsLoaded);
        Add(AppCommand.Settings, StringKey.SettingsMenu, Sync(showSettings));

        AddExport(AppCommand.ExportPaginatedPdf, StringKey.ExportPdf, ExportKind.PaginatedPdf);
        AddExport(AppCommand.ExportContinuousPdf, StringKey.ExportSinglePagePdf, ExportKind.ContinuousPdf);
        AddExport(AppCommand.ExportPng, StringKey.ExportPng, ExportKind.Png);
        AddExport(AppCommand.ExportText, StringKey.ExportText, ExportKind.Text);
        AddExport(AppCommand.ExportMarkdown, StringKey.ExportMarkdown, ExportKind.Markdown);
        Add(AppCommand.Print, StringKey.Print, export.PrintAsync, () => export.CanExport);
        Add(AppCommand.CopyMarkdown, StringKey.CopyAsMarkdown, export.CopyMarkdownAsync, HasNote);

        Add(AppCommand.Find, StringKey.FindMenu, InNote(Sync(find.Show)), HasNote);
        Add(AppCommand.FindNext, StringKey.FindNext, InNote(find.NextCommand.RunAsync), HasNote);
        Add(AppCommand.FindPrevious, StringKey.FindPrevious, InNote(find.PreviousCommand.RunAsync), HasNote);

        AddEditor(AppCommand.Undo, StringKey.Undo, "undo");
        AddEditor(AppCommand.Redo, StringKey.Redo, "redo");
        AddEditor(AppCommand.Bold, StringKey.Bold, "bold");
        AddEditor(AppCommand.Italic, StringKey.Italic, "italic");
        AddEditor(AppCommand.Strikethrough, StringKey.Strikethrough, "strike");
        AddEditor(AppCommand.InlineCode, StringKey.InlineCode, "code");
        AddEditor(AppCommand.Link, StringKey.Link, "link");
        AddEditor(AppCommand.BodyText, StringKey.BodyText, "paragraph");
        AddEditor(AppCommand.Heading1, StringKey.Heading1, "heading1");
        AddEditor(AppCommand.Heading2, StringKey.Heading2, "heading2");
        AddEditor(AppCommand.Heading3, StringKey.Heading3, "heading3");
        AddEditor(AppCommand.BulletedList, StringKey.BulletedList, "bulletList");
        AddEditor(AppCommand.NumberedList, StringKey.NumberedList, "orderedList");
        AddEditor(AppCommand.TodoList, StringKey.TodoList, "taskList");
        AddEditor(AppCommand.CodeBlock, StringKey.CodeBlock, "codeBlock");
        AddEditor(AppCommand.Quote, StringKey.Quote, "quote");
        AddEditor(AppCommand.Divider, StringKey.Divider, "divider");
        AddEditor(AppCommand.Table, StringKey.Table, "insertTable");
        AddEditor(AppCommand.MermaidDiagram, StringKey.MermaidDiagram, "insertMermaid");
        AddEditor(AppCommand.Image, StringKey.Image, "insertImage");
        AddEditor(AppCommand.AskAI, StringKey.AskAI, "askAI", () => ai is { IsEnabled: true }, () => _ = ai?.Runner.WarmUpAsync());

        void AddExport(AppCommand command, StringKey text, ExportKind kind) =>
            Add(command, text, () => export.ExportAsync(kind), () => export.CanExport);

        void AddEditor(
            AppCommand command, StringKey text, string name, Func<bool>? isOffered = null, Action? prepare = null) => Add(command, text, InNote(async () =>
        {
            prepare?.Invoke();
            try
            {
                await editor.FocusAsync();
                await editor.RunCommandAsync(name);
            }
#pragma warning disable CA1031 // As on the Mac: an editor that is gone says so itself, and there is nothing to format.
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }), () => HasNote() && isOffered?.Invoke() != false);

        // What acts on the note first shows it, when the Trash or Settings cover it.
        Func<Task> InNote(Func<Task> run) => () =>
        {
            showNote();
            return run();
        };

        notes.PropertyChanged += (_, _) => Refresh();
        if (ai is not null)
        {
            ai.EnabledChanged += (_, _) => Refresh();
        }
        sidebar.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SidebarModel.SelectedFolder))
            {
                Refresh();
            }
        };
        export.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ExportModel.CanExport))
            {
                Refresh();
            }
        };
    }

    public UiCommand this[AppCommand command] => _commands[command].Command;

    /// <summary>The menu text, in the language in use.</summary>
    public string TextOf(AppCommand command) => _strings[_commands[command].Text];

    private static Func<Task> Sync(Action action) => () =>
    {
        action();
        return Task.CompletedTask;
    };

    private void Add(AppCommand command, StringKey text, Func<Task> run, Func<bool>? canRun = null) =>
        _commands.Add(command, (text, new UiCommand(run, canRun)));

    private void Refresh()
    {
        foreach (var (_, command) in _commands.Values)
        {
            command.Refresh();
        }
    }
}
