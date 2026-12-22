namespace UltraNote.Agents;

/// <summary>The path from Settings, then <c>PATH</c>. Only for systems the app does not ship on.</summary>
internal sealed class PortableBinarySearch : IBinarySearch
{
    public Task<BinarySearchResult> SearchAsync(AskProviderId cli, string? overridePath)
    {
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var candidates = directories.Select(directory => (Path: Path.Combine(directory, cli.ToId()), Source: BinarySource.Path));
        if (overridePath is not null)
        {
            candidates = candidates.Prepend((overridePath, BinarySource.Override));
        }
        foreach (var (path, source) in candidates)
        {
            if (File.Exists(path))
            {
                // A Node launcher finds node beside itself or where the user's PATH has it.
                return Task.FromResult(new BinarySearchResult(new ResolvedBinary(path, path, [], [Path.GetDirectoryName(path)!, .. directories], source)));
            }
        }
        return Task.FromResult(new BinarySearchResult(null));
    }
}
