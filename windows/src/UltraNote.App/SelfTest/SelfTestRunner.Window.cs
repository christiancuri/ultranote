using System.Text.Json.Nodes;
using UltraNote.App.Editing;
using UltraNote.Desktop;
using UltraNote.Desktop.Launch;
using UltraNote.Desktop.Notes;
using UltraNote.Desktop.Sidebar;

namespace UltraNote.App.SelfTest;

// The real window on a scratch folder: what a person does with notes, folders, tags and the Trash.
internal sealed partial class SelfTestRunner
{
    private AppModel Model => window.Model;

    private NotesModel Notes => window.Model.Notes;

    private async Task WindowAsync()
    {
        var folder = Path.Combine(directory, "window-" + Guid.NewGuid());
        var steps = new JsonArray();
        _report["window"] = new JsonObject { ["folder"] = Path.GetFileName(folder), ["steps"] = steps };
        _editor.View.IsPageVisible = false; // As at launch.
        Check(await Model.Settings.UseFolderAsync(folder), "the scratch folder did not open");
        Check(!_editor.View.IsPageVisible && Model.PlaceholderTitle is not null, "an empty folder shows no placeholder");

        await Step("create", async () =>
        {
            await Model.NewNoteCommand.RunAsync();
            Check(Notes.SelectedId is not null && _editor.View.IsPageVisible, "a new note is not open");
        });
        await Step("type and switch at once", async () =>
        {
            await TypeAsync("First note", "Typed right before switching.");
            await Model.NewNoteCommand.RunAsync(); // Nothing waits for the page's 300 ms.
            Check(Read("First note.md").Contains("Typed right before switching.", StringComparison.Ordinal), "the text typed before a switch is not on disk");
            await TypeAsync("Second note", "Two.");
            await Notes.FlushAsync();
        });
        await Step("rename by title", async () =>
        {
            await Model.Sidebar.SelectAsync(Row("First note.md"));
            await _editor.EvaluateAsync("document.getSelection().setPosition(document.querySelector('[contenteditable=\"true\"] h1'), 0)");
            await _editor.EvaluateAsync("document.execCommand('insertText', false, 'My ')");
            await Notes.FlushAsync();
            Check(Notes.SelectedId == "My First note.md" && !File.Exists(PathOf("First note.md")), "the file did not follow the title");
        });
        await Step("folder", async () =>
        {
            Model.Sidebar.AskNewFolder();
            Check(await UntilAsync(() => window.Dialogs.IsOpen), "the folder question did not open");
            var question = (FolderNameModel)Model.Sidebar.Dialog!;
            question.Name = "Work";
            await question.AcceptAsync();
            Model.Sidebar.Dialog = null;
            Check(await UntilAsync(() => !window.Dialogs.IsOpen), "the folder question did not close");
            await Model.Sidebar.DropAsync("My First note.md", "folder:Work");
            Check(File.Exists(PathOf("Work/My First note.md")) && Notes.SelectedId == "Work/My First note.md", "the open note did not move into the folder");
        });
        await Step("subnote", async () =>
        {
            await Model.Sidebar.NewSubnoteAsync("Work/My First note.md");
            await TypeAsync("Child", "Below.");
            await Notes.FlushAsync();
            Check(File.Exists(PathOf("Work/My First note/Child.md")), "the subnote is not beside its parent");
        });
        await Step("tag", async () =>
        {
            await Notes.SetTagsAsync("Second note.md", ["ideas"]);
            Check(Read("Second note.md").Contains("ideas", StringComparison.Ordinal), "the tag is not in the file");
            Model.Sidebar.ToggleTag("ideas");
            Check(Model.Sidebar.Rows is [{ Id: "Second note.md" }], "the tag does not filter");
            Model.Sidebar.TagFilter = null;
        });
        await Step("trash and restore", async () =>
        {
            await Model.Sidebar.SelectAsync(Row("Second note.md"));
            await _editor.FocusAsync();
            await _editor.EvaluateAsync("document.getSelection().selectAllChildren(document.querySelector('[contenteditable=\"true\"] p')); document.getSelection().collapseToEnd()");
            await _editor.EvaluateAsync("document.execCommand('insertText', false, ' Last words.')");
            await Notes.TrashNoteAsync("Second note.md"); // With an edit still in the page.
            Check(!File.Exists(PathOf("Second note.md")), "the note is still there");
            await Model.Trash.ShowAsync();
            Check(Model.Page == AppPage.Trash && Model.Trash.Rows.Count == 1, "the Trash does not show the note");
            await Model.Trash.RestoreAsync(Model.Trash.Rows[0]);
            Model.ShowNote();
            Check(File.Exists(PathOf("Second note.md")) && Read("Second note.md").Contains("Last words.", StringComparison.Ordinal), "the restored note lost text");
        });
        await Step("sign out", async () =>
        {
            await Model.Sidebar.SelectAsync(Row("Second note.md"));
            await _editor.EvaluateAsync("document.getSelection().selectAllChildren(document.querySelector('[contenteditable=\"true\"] p')); document.getSelection().collapseToEnd()");
            await _editor.EvaluateAsync("document.execCommand('insertText', false, ' Signed out.')");
            var (handle, clock) = (window.Handle, System.Diagnostics.Stopwatch.StartNew());
            var answer = await Task.Run(() => Native.SendMessage(handle, Native.WmQueryEndSession, 0, 0)); // As Windows does: not from this thread.
            Check(answer == 1 && clock.Elapsed < TimeSpan.FromSeconds(3), $"signing out got {answer} after {clock.ElapsedMilliseconds} ms");
            Check(Read("Second note.md").Contains("Signed out.", StringComparison.Ordinal), "the text typed before signing out is not on disk");
        });
        await Step("close and open again", async () =>
        {
            await Model.Sidebar.SelectAsync(Row("Second note.md"));
            Check(await Model.SaveBeforeClosingAsync(), "not everything was saved");
            var options = new LaunchOptions { NotesDirectory = folder, DataDirectory = Path.Combine(directory, "data") };
            var second = new MainWindow(app, options);
            var closed = new TaskCompletionSource();
            second.Closed += (_, _) => closed.TrySetResult();
            second.Activate();
            await second.StartAsync();
            Check(second.Model.Notes.SelectedId == "Second note.md", "another note is open after starting again");
            Check((await second.Editor.GetMarkdownAsync()).Contains("Last words.", StringComparison.Ordinal), "the note came back with another text");
            await second.CloseAsync();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        });

        async Task Step(string name, Func<Task> body)
        {
            var before = _failures.Count;
            await AttemptAsync("window: " + name, body);
            steps.Add(new JsonObject { ["step"] = name, ["passed"] = _failures.Count == before });
        }

        string PathOf(string id) => Path.Combine(folder, id.Replace('/', Path.DirectorySeparatorChar));

        string Read(string id) => File.ReadAllText(PathOf(id));

        SidebarRow Row(string id) => Model.Sidebar.Rows.Single(row => row.Id == id);
    }

    /// <summary>Title and a paragraph, as keys would write them.</summary>
    private async Task TypeAsync(string title, string text)
    {
        await _editor.FocusAsync();
        await _editor.RunCommandAsync(new UltraNote.Bridge.EditorCommand("heading1"));
        await _editor.EvaluateAsync($"document.execCommand('insertText', false, {JsonValue.Create(title).ToJsonString()})");
        await _editor.EvaluateAsync("document.execCommand('insertParagraph')");
        await _editor.EvaluateAsync($"document.execCommand('insertText', false, {JsonValue.Create(text).ToJsonString()})");
    }

    private static async Task<bool> UntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 50 && !condition(); attempt++)
        {
            await Task.Delay(100);
        }

        return condition();
    }
}
