using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using UltraNote.App.Editing;
using UltraNote.App.Exporting;
using UltraNote.Bridge;
using UltraNote.Bridge.Export;
using UltraNote.Core;

namespace UltraNote.App.SelfTest;

/// <summary>
/// <c>UltraNote.exe --self-test &lt;dir&gt;</c> (Debug builds only): loads the editor, round-trips <see cref="SelfTestFixture"/>
/// through it, kills its web process, exports every format into <c>&lt;dir&gt;</c>, uses the window on a scratch folder, writes <c>report.json</c> there and exits 0 when
/// every check passed, 1 otherwise. The sections have the names of the macOS report.
/// </summary>
internal sealed partial class SelfTestRunner(string directory, MainWindow window, App app)
{
    private const string NoteId = "self-test";
    private static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(3);
    private static readonly JsonSerializerOptions ReportFormat = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly EditorController _editor = window.Editor;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly JsonObject _report = [];
    private readonly JsonArray _failures = [];
    private readonly JsonArray _files = [];
    private readonly JsonArray _pageLogs = [];
    private readonly JsonArray _diagnostics = [];
    private string _step = "start";

    public async Task<bool> RunAsync()
    {
        Directory.CreateDirectory(directory);
        var checks = RunChecksAsync();
        if (await Task.WhenAny(checks, Task.Delay(TimeLimit)) != checks)
        {
            _failures.Add($"timed out after {TimeLimit.TotalSeconds} seconds during \"{_step}\"");
        }

        var success = _failures.Count == 0;
        _report["success"] = success;
        _report["failures"] = _failures;
        _report["app"] = new JsonObject
        {
            ["system"] = Environment.OSVersion.VersionString,
            ["webView2"] = WebViewEnvironment.InstalledVersion,
        };
        _report["durationSeconds"] = Seconds(_clock.Elapsed);
        _report["pageLogs"] = _pageLogs;
        _report["hostDiagnostics"] = _diagnostics;
        _report["files"] = _files;
        await File.WriteAllTextAsync(Path.Combine(directory, "report.json"), _report.ToJsonString(ReportFormat) + "\n");
        return success;
    }

    private async Task RunChecksAsync()
    {
        Write("fixture.md", Encoding.UTF8.GetBytes(SelfTestFixture.Markdown));
        _editor.PageLog += line => _pageLogs.Add(new JsonObject { ["view"] = "edit", ["level"] = line.Level.ToWire(), ["message"] = line.Message });
        _editor.Diagnostic += message => _diagnostics.Add(new JsonObject { ["view"] = "edit", ["message"] = message });
        if (await AttemptAsync("load the editor", LoadAsync))
        {
            await AttemptAsync("round trip", RoundTripAsync);
            await AttemptAsync("focus", FocusAsync);
            await AttemptAsync("find", FindAsync);
            await AttemptAsync("refused requests", RefusalsAsync);
            await AttemptAsync("recovery after a page crash", () => RecoveryAsync("pageCrash", _editor.CrashPageAsync));
            await AttemptAsync("recovery after a browser crash", () => RecoveryAsync("browserCrash", _editor.KillBrowserAsync));
        }

        await AttemptAsync("notes store", NotesStoreAsync);
        using (var renderer = Renderer(new EditorResourceResolver(App.EditorBundle)))
        {
            if (await AttemptAsync("renderExport(fixture)", () => RenderAsync(renderer)))
            {
                await AttemptAsync("paginated PDF", () => PaginatedPdfAsync(renderer));
                await AttemptAsync("continuous PDF", () => ContinuousPdfAsync(renderer));
                await AttemptAsync("PNG", () => PngAsync(renderer));
                await AttemptAsync("TXT and Markdown", () => TextAsync(renderer));
                await AttemptAsync("PNG limits", () => PngLimitsAsync(renderer));
            }
        }

        await AttemptAsync("attachments and short note", AttachmentsAsync);
        await AttemptAsync("window", WindowAsync);
    }

    // Editor

    private async Task LoadAsync()
    {
        var start = _clock.Elapsed;
        _editor.View.IsPageVisible = true; // The model's job, once a note is open.
        await _editor.LoadAsync();
        _report["readyReceived"] = true;
        _report["readySeconds"] = Seconds(_clock.Elapsed - start);
    }

    private async Task RoundTripAsync()
    {
        var fixture = SelfTestFixture.Markdown;
        await _editor.SetNoteAsync(NoteId, fixture);
        var first = await _editor.GetMarkdownAsync();
        Write("roundtrip.md", Encoding.UTF8.GetBytes(first));
        await _editor.SetNoteAsync(NoteId, first);
        var second = await _editor.GetMarkdownAsync();
        Write("roundtrip-2.md", Encoding.UTF8.GetBytes(second));
        _report["roundTrip"] = new JsonObject
        {
            ["byteEqual"] = first == second,
            ["fixtureBytes"] = Encoding.UTF8.GetByteCount(fixture),
            ["firstEqualsFixture"] = first == fixture,
            ["containsSentinel"] = second.Contains(SelfTestFixture.Sentinel, StringComparison.Ordinal),
        };
        _report["editorDebugInfo"] = await _editor.DebugInfoAsync();
        _report["runCommandUndo"] = await _editor.RunCommandAsync(EditorCommand.Undo);
        Check(first == second, "round trip is not stable: roundtrip.md and roundtrip-2.md differ");
        Check(first == fixture, "the first pass changed the fixture");
    }

    private async Task FocusAsync()
    {
        await _editor.FocusAsync();
        // Informational: it depends on whether the window could come to the front.
        _report["focus"] = new JsonObject
        {
            ["editorHasFocus"] = _editor.HasKeyboardFocus,
            ["document"] = await _editor.EvaluateAsync(
                "({ hasFocus: document.hasFocus(), visibility: document.visibilityState, activeElement: document.activeElement?.className ?? null, platform: document.documentElement.dataset.platform, bodyFont: getComputedStyle(document.body).fontFamily })"),
        };
    }

    private async Task FindAsync()
    {
        var (found, wrapped, missing) =
            (await _editor.FindAsync("snake_case"), await _editor.FindAsync("SNAKE_CASE", backwards: true), await _editor.FindAsync("not in the note"));
        _report["find"] = new JsonObject { ["found"] = found, ["wrapped"] = wrapped, ["missing"] = missing };
        Check(found && wrapped && !missing, "find does not work");
    }

    /// <summary>What the page must not be able to do.</summary>
    private async Task RefusalsAsync()
    {
        var result = await _editor.EvaluateAsync("""
            (async () => {
              const status = async (path) => (await fetch(path)).status;
              const statuses = {
                bundle: await status('index.html'),
                traversal: await status('attachments/%2e%2e%5creport.json'),
                stream: await status('./index.html::$DATA'),
                missing: await status('attachments/none.png'),
              };
              const frame = document.createElement('iframe');
              frame.src = 'attachments/none.html';
              document.body.append(frame);
              const popup = window.open('https://example.com/');
              location.href = 'https://example.com/';
              await new Promise((done) => setTimeout(done, 500));
              frame.remove();
              return { ...statuses, popup: popup !== null, page: location.href, hostObjects: typeof chrome.webview.hostObjects?.sync };
            })()
            """);
        _report["refusals"] = result?.DeepClone();
        Check(
            (int?)result?["bundle"] == 200 && (int?)result["traversal"] == 403 && (int?)result["stream"] == 403 && (int?)result["missing"] == 404,
            "requests of the page are not answered as they should");
        Check((string?)result?["page"] == BridgeContract.EntryUrl(EditorMode.Edit), "the page left the editor");
    }

    /// <summary>Types, waits for the autosave, kills the process: the text must come back by itself.</summary>
    private async Task RecoveryAsync(string name, Func<Task> crash)
    {
        await _editor.SetNoteAsync(NoteId, "# Before\n");
        var changed = new TaskCompletionSource<ContentChangedMessage>();
        void OnChanged(ContentChangedMessage change) => changed.TrySetResult(change);
        _editor.ContentChanged += OnChanged;
        var recovered = new TaskCompletionSource<string>();
        void OnRecovered(string id, string markdown) => recovered.TrySetResult(markdown);
        _editor.Recovered += OnRecovered;
        try
        {
            await _editor.RunCommandAsync(EditorCommand.InsertTable);
            var change = await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var start = _clock.Elapsed;
            await crash();
            var restored = await recovered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var shown = await _editor.GetMarkdownAsync();
            _report[name] = new JsonObject
            {
                ["seconds"] = Seconds(_clock.Elapsed - start),
                ["textKept"] = shown == change.Markdown,
                ["revision"] = change.Revision,
            };
            Check(change.Markdown.Contains('|', StringComparison.Ordinal), "the edit did not arrive");
            Check(restored == change.Markdown && shown == change.Markdown, $"{name}: the text did not come back");
        }
        finally
        {
            _editor.ContentChanged -= OnChanged;
            _editor.Recovered -= OnRecovered;
        }
    }

    private async Task NotesStoreAsync()
    {
        var name = "notes-" + Guid.NewGuid();
        var store = new NoteStore(Path.Combine(directory, name));
        await store.PrepareAsync();
        var note = await store.CreateAsync();
        var outcome = await store.SaveAsync(note.Id, "# Self-test note\n\nSaved by --self-test.\n");
        var files = (await store.ListAsync()).Select(item => item.Id).ToList();
        _report["notesStore"] = new JsonObject { ["folder"] = name, ["files"] = new JsonArray([.. files.Select(id => (JsonNode)id)]) };
        Check(outcome is NoteSaved && files is ["Self-test note.md"], "notes store: expected [Self-test note.md] after a titled save");
    }

    // Helpers

    /// <summary>Runs one independent step; a failure is recorded and the next steps still run.</summary>
    private async Task<bool> AttemptAsync(string step, Func<Task> body)
    {
        _step = step;
        try
        {
            await body();
            return true;
        }
#pragma warning disable CA1031 // Every failure belongs in the report.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            _failures.Add($"{step}: {exception.GetType().Name}: {exception.Message}");
            return false;
        }
    }

    private void Check(bool condition, string failure)
    {
        if (!condition)
        {
            _failures.Add(failure);
        }
    }

    private void Write(string name, byte[] data)
    {
        File.WriteAllBytes(Path.Combine(directory, name), data);
        _files.Add(name);
    }

    private static double Seconds(TimeSpan time) => Math.Round(time.TotalSeconds, 3);
}
