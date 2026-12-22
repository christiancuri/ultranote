using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UltraNote.Desktop.Storage;

public enum SettingsFileState
{
    /// <summary>Read, or not there yet.</summary>
    Ready,

    /// <summary>Another program held it, or access was denied. <see cref="SettingsStore.TryRead"/> tries again.</summary>
    Held,

    /// <summary>Not a JSON object. Only <see cref="SettingsStore.StartOver"/> goes on from here.</summary>
    Damaged,
}

/// <summary>
/// The app's settings and small state: one JSON object in the app data folder.
/// <para>Read once at launch, leniently: a missing file is empty, and a mistyped value reads as absent. A file that cannot be read
/// is another matter (<see cref="State"/>): until it is, changes stay in memory and the file is not touched. A change is
/// visible at once and written in the background: the file is read again, only the changed keys are replaced, and it is swapped
/// in one step, so keys of other versions and other parts of the app survive.</para>
/// </summary>
public sealed class SettingsStore
{
    public const string FileName = "settings.json";

    /// <summary>What a damaged file gets at the end of its name when a new one takes its place.</summary>
    public const string DamagedSuffix = ".bad";

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Lock _lock = new();
    private JsonObject _members = [];
    private Dictionary<string, JsonNode?> _pending = [];
    private Task<bool>? _writing;

    /// <param name="path">The full path of the file. It may not exist yet.</param>
    public SettingsStore(string path)
    {
        FilePath = path;
        State = SettingsFileState.Held;
        TryRead();
    }

    /// <summary>What is known of the file. Values are the defaults (absent) while it is not <see cref="SettingsFileState.Ready"/>.</summary>
    public SettingsFileState State { get; private set; }

    /// <summary>A write failed; the changes are kept and tried again with the next one. Raised on a thread pool thread.</summary>
    public event EventHandler? WriteFailed;

    public string FilePath { get; }

    public string? GetString(string key) => Get<string>(key);

    public double? GetNumber(string key) => Get<double>(key, out var number) && double.IsFinite(number) ? number : null;

    /// <summary><c>null</c> when absent or of another type.</summary>
    public bool? GetFlag(string key) => Get<bool>(key, out var flag) ? flag : null;

    /// <summary>A copy of the value, whatever it is.</summary>
    public JsonNode? GetJson(string key)
    {
        lock (_lock)
        {
            return _members[key]?.DeepClone();
        }
    }

    /// <summary>The numbers of an array; empty when one of them is something else.</summary>
    public IReadOnlyList<double> GetNumbers(string key)
    {
        lock (_lock)
        {
            var numbers = (_members[key] as JsonArray ?? [])
                .Select(item => item is JsonValue value && value.TryGetValue(out double number) ? number : double.NaN).ToList();
            return numbers.TrueForAll(double.IsFinite) ? numbers : [];
        }
    }

    /// <summary>The strings of an array; other elements are skipped.</summary>
    public IReadOnlyList<string> GetStrings(string key)
    {
        lock (_lock)
        {
            return _members[key] is JsonArray array
                ? [.. array.OfType<JsonValue>().Select(item => item.TryGetValue(out string? text) ? text : null).OfType<string>()]
                : [];
        }
    }

    /// <summary>
    /// Reads a file that was held. Changes made meanwhile stay, and are now written. Waits up to half a second for the other
    /// program.
    /// </summary>
    public void TryRead()
    {
        JsonObject? members;
        try
        {
            members = Retry(Read, attempts: 7);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return;
        }
        lock (_lock)
        {
            if (State != SettingsFileState.Held)
            {
                return;
            }
            if (members is null)
            {
                State = SettingsFileState.Damaged;
                return;
            }
            Apply(_pending, members);
            _members = members;
            State = SettingsFileState.Ready;
            WriteSoon();
        }
    }

    /// <summary>The user goes on without a damaged file. It is kept under another name, and the changes so far are written.</summary>
    public void StartOver()
    {
        lock (_lock)
        {
            if (State == SettingsFileState.Damaged)
            {
                State = SettingsFileState.Ready;
                WriteSoon();
            }
        }
    }

    /// <summary>Changes a value; <c>null</c> removes the key.</summary>
    public void Set(string key, JsonNode? value)
    {
        lock (_lock)
        {
            if (JsonNode.DeepEquals(_members[key], value))
            {
                return;
            }
            _members[key] = value?.DeepClone();
            if (value is null)
            {
                _members.Remove(key);
            }
            _pending[key] = value?.DeepClone();
            WriteSoon();
        }
    }

    /// <summary>Waits until every change so far is on disk. Returns whether it is.</summary>
    public async Task<bool> FlushAsync()
    {
        Task<bool>? writing;
        lock (_lock)
        {
            if (State != SettingsFileState.Ready)
            {
                return _pending.Count == 0;
            }
            WriteSoon();
            writing = _writing;
        }
        return writing is null || await writing;
    }

    /// <summary>Inside the lock.</summary>
    private void WriteSoon()
    {
        if (State == SettingsFileState.Ready && _pending.Count > 0)
        {
            _writing ??= Task.Run(WritePending);
        }
    }

    private T? Get<T>(string key)
        where T : class => Get<T>(key, out var value) ? value : null;

    private bool Get<T>(string key, out T? value)
    {
        lock (_lock)
        {
            value = default;
            return _members[key] is JsonValue stored && stored.TryGetValue(out value);
        }
    }

    private bool WritePending()
    {
        while (true)
        {
            Dictionary<string, JsonNode?> changes;
            lock (_lock)
            {
                if (_pending.Count == 0)
                {
                    _writing = null;
                    return true;
                }
                changes = _pending;
                _pending = [];
            }
            try
            {
                Write(changes);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                lock (_lock)
                {
                    foreach (var (key, value) in changes)
                    {
                        _pending.TryAdd(key, value); // A newer value wins.
                    }
                    _writing = null;
                }
                WriteFailed?.Invoke(this, EventArgs.Empty);
                return false;
            }
        }
    }

    private void Write(Dictionary<string, JsonNode?> changes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
        var members = Retry(Read);
        if (members is null)
        {
            File.Copy(FilePath, FilePath + DamagedSuffix, overwrite: true); // Not JSON: kept aside, not lost.
            lock (_lock)
            {
                members = _members.DeepClone().AsObject(); // All that is known, when it was damaged after launch.
            }
        }
        Apply(changes, members);
        var temporary = $"{FilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(Encoding.UTF8.GetBytes(members.ToJsonString(Indented) + "\n"));
                stream.Flush(flushToDisk: true);
            }
            Retry(() =>
            {
                File.Move(temporary, FilePath, overwrite: true);
                return true;
            });
        }
        finally
        {
            File.Delete(temporary); // Nothing to delete when the move worked.
        }
    }

    private static void Apply(Dictionary<string, JsonNode?> changes, JsonObject members)
    {
        foreach (var (key, value) in changes)
        {
            members.Remove(key);
            if (value is not null)
            {
                members[key] = value.DeepClone();
            }
        }
    }

    /// <summary>The members in the file: empty when there is no file, <c>null</c> when it is not a JSON object.</summary>
    private JsonObject? Read()
    {
        try
        {
            var options = new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
            var members = JsonNode.Parse(ReadText(), documentOptions: options) as JsonObject;
            _ = members?.Count; // Duplicate keys are only reported on first use.
            return members;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Shares everything: a program that is only reading or replacing the file is no reason to fail.</summary>
    private string ReadText()
    {
        using var reader = new StreamReader(new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    /// <summary>An antivirus or a backup can hold a new file for a moment.</summary>
    private static T Retry<T>(Func<T> operation, int attempts = 5)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return operation();
            }
            catch (Exception error) when (attempt < attempts && error is (IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(20 * attempt);
            }
        }
    }
}
