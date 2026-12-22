using System.Security.AccessControl;
using System.Text;
using UltraNote.Core;
using UltraNote.Desktop.Exporting;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Shell;
using UltraNote.Desktop.Sidebar;
using UltraNote.Desktop.Storage;

namespace UltraNote.Desktop.Tests.Support;

internal sealed class FakeShell : IDesktopShell
{
    public string? Answer { get; set; }

    public List<string> Questions { get; } = [];

    public string? Copied { get; private set; }

    public string? Shown { get; private set; }

    public Task<string?> PickSaveFileAsync(string suggestedName, string extension) => Ask($"save {suggestedName} {extension}");

    public Task<string?> PickFolderAsync(string title, string acceptText) => Ask($"folder {acceptText}");

    public Task<string?> PickImageAsync(string title, string acceptText, IReadOnlyList<string> extensions) =>
        Ask($"image {string.Join(' ', extensions)}");

    public Task<string?> PickProgramAsync(string title, IReadOnlyList<string> extensions) => Ask($"program {string.Join(' ', extensions)}");

    public void CopyText(string text) => Copied = text;

    public void ShowInFileExplorer(string path) => Shown = path;

    private Task<string?> Ask(string question)
    {
        Questions.Add(question);
        return Task.FromResult(Answer);
    }
}

internal sealed class FakeExporter : INoteExporter
{
    public Func<Task> Work { get; set; } = () => Task.CompletedTask;

    public string? Printed { get; private set; }

    public async Task<byte[]> RenderAsync(ExportKind kind, string markdown)
    {
        await Work();
        return Encoding.UTF8.GetBytes($"{kind}: {markdown}");
    }

    public async Task PrintAsync(string markdown)
    {
        await Work();
        Printed = markdown;
    }
}

/// <summary>
/// The models over a real <see cref="NoteStore"/> in a temporary folder, with a fake editor, shell and clock. Folder watching is
/// off unless a test asks for it: <c>Notes.RefreshAsync</c> does what it would do.
/// </summary>
internal sealed class TestApp : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"UltraNoteDesktopTests-{Guid.NewGuid():N}");
    private int _written;

    public TestApp()
    {
        Directory.CreateDirectory(NotesFolder);
        Editor = new FakeEditor(Time);
    }

    public ManualTime Time { get; } = new();

    public FakeEditor Editor { get; }

    public FakeShell Shell { get; } = new();

    public FakeExporter Exporter { get; } = new();

    public string NotesFolder => Path.Combine(_root, "notes");

    public string OtherFolder => Path.Combine(_root, "other");

    public string SettingsPath => Path.Combine(_root, "data", SettingsStore.FileName);

    public AppModel Model { get; private set; } = null!;

    /// <summary>Runs a test on the "UI thread" with the app started on the notes written by <paramref name="setUp"/>.</summary>
    public static void Run(Action<TestApp> setUp, Func<TestApp, Task> test) => UiThread.Run(async () =>
    {
        using var app = new TestApp();
        setUp(app);
        await app.StartAsync();
        await test(app);
    });

    public async Task StartAsync(LanguageChoice language = LanguageChoice.English)
    {
        Model = NewModel(language);
        await Model.StartAsync();
    }

    public AppModel NewModel(LanguageChoice language = LanguageChoice.English, bool isWatching = false) =>
        new(new AppServices(
            Editor, Exporter, Shell, new SettingsStore(SettingsPath), new Strings(LanguageChoice.System, ["en-US"]), new SettingsOverrides(NotesFolder, Language: language), Time,
            isWatching));

    /// <summary>Lets the page's 300 ms pass and waits for the save.</summary>
    public async Task AutosaveAsync()
    {
        Time.Advance(TimeSpan.FromMilliseconds(300));
        await Model.Notes.WhenIdleAsync();
    }

    /// <summary>Lets time pass and waits for what it started.</summary>
    public async Task WaitAsync(TimeSpan time)
    {
        Time.Advance(time);
        await Task.Yield(); // The end of a delay comes back to this thread first.
        await Task.Yield();
        await Model.Notes.WhenIdleAsync();
    }

    public SidebarRow Row(string id) => Model.Sidebar.Rows.Single(row => row.Id == id);

    /// <summary>The visible rows, two spaces per level.</summary>
    public string[] Rows() => [.. Model.Sidebar.Rows.Select(row => new string(' ', row.Depth * 2) + row.Id)];

    // Files

    public string PathOf(string relative) => Path.Combine(NotesFolder, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Writes a file as another app would. Each one is a minute older than the one before.</summary>
    public void Write(string relative, string text)
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        File.SetLastWriteTimeUtc(path, Time.GetUtcNow().UtcDateTime.AddMinutes(-1 - _written++));
    }

    public string Read(string relative) => File.ReadAllText(PathOf(relative));

    public bool Exists(string relative) => Path.Exists(PathOf(relative));

    /// <summary>The files of the notes folder, the Trash included with its entry names left out.</summary>
    public string[] Files() =>
    [
        .. Directory.EnumerateFiles(NotesFolder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Select(path => Path.GetRelativePath(NotesFolder, path).Replace('\\', '/'))
            .Select(path => path.StartsWith(".trash/", StringComparison.Ordinal) ? ".trash/" + path.Split('/', 3)[2] : path)
            .Where(path => !path.EndsWith(".origin", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>Makes every write to a note fail, or work again.</summary>
    public void Lock(string note, bool isLocked)
    {
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(PathOf(note), isLocked ? FileAttributes.ReadOnly : FileAttributes.Normal);
            return;
        }
        var all = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        File.SetUnixFileMode(Path.GetDirectoryName(PathOf(note))!, isLocked ? all & ~UnixFileMode.UserWrite : all);
    }

    /// <summary>Makes every new file in the notes folder fail, or work again.</summary>
    public void LockFolder(bool isLocked)
    {
        if (!OperatingSystem.IsWindows())
        {
            Lock("any", isLocked);
            return;
        }
        var folder = new DirectoryInfo(NotesFolder);
        var access = folder.GetAccessControl();
        var rule = new FileSystemAccessRule(Environment.UserName, FileSystemRights.CreateFiles, AccessControlType.Deny);
        if (isLocked)
        {
            access.AddAccessRule(rule);
        }
        else
        {
            access.RemoveAccessRule(rule);
        }
        folder.SetAccessControl(access);
    }

    /// <summary>Removes this test's own uniquely named folder.</summary>
    public void Dispose()
    {
        Model?.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A settings write that ends right now.
        }
    }
}
