namespace UltraNote.Agents;

/// <summary>
/// Finds the <c>claude</c> and <c>codex</c> programs: the user's path from Settings, then known install folders, then
/// <c>PATH</c>. Results are cached until <see cref="Invalidate"/>.
/// </summary>
public sealed class BinaryLocator
{
    private readonly IBinarySearch _search;
    private readonly Lock _lock = new();
    private readonly Dictionary<AskProviderId, string> _overrides = [];
    private readonly Dictionary<AskProviderId, BinarySearchResult> _cache = [];

    /// <summary>Bumped by every change, so a search that was already running does not cache a stale answer.</summary>
    private int _version;

    public BinaryLocator()
        : this(OperatingSystem.IsWindows() ? new WindowsBinarySearch(WindowsPlaces.Current) : new PortableBinarySearch())
    {
    }

    internal BinaryLocator(IBinarySearch search) => _search = search;

    /// <summary>Sets (or clears, with null or an empty string) the user's path for <paramref name="cli"/>.</summary>
    public void SetOverride(AskProviderId cli, string? path)
    {
        var value = TextRules.Trim(path ?? "");
        lock (_lock)
        {
            if (_overrides.GetValueOrDefault(cli, "") == value)
            {
                return;
            }
            _overrides[cli] = value;
            _cache.Remove(cli);
            _version++;
        }
    }

    /// <summary>Forgets cached results (after the user installs a CLI, say).</summary>
    public void Invalidate()
    {
        lock (_lock)
        {
            _cache.Clear();
            _version++;
        }
    }

    public async Task<BinarySearchResult> LocateAsync(AskProviderId cli)
    {
        string path;
        int version;
        lock (_lock)
        {
            if (_cache.TryGetValue(cli, out var cached))
            {
                return cached;
            }
            path = _overrides.GetValueOrDefault(cli, "");
            version = _version;
        }
        var result = await Task.Run(() => _search.SearchAsync(cli, path.Length == 0 ? null : path)).ConfigureAwait(false);
        lock (_lock)
        {
            if (version == _version)
            {
                _cache[cli] = result;
            }
        }
        AgentLog.Info($"{cli.ToId()} {result.Binary?.Source.ToString() ?? (result.IsIncomplete ? "incomplete" : "not found")}");
        return result;
    }
}
