namespace UltraNote.Agents;

public enum BinarySource
{
    /// <summary>The user's own path from Settings.</summary>
    Override,
    KnownLocation,
    Path,
}

/// <summary>A located CLI and how to start it.</summary>
/// <param name="FoundAt">The file discovery found: the program, or the npm or pnpm shim that points to it.</param>
/// <param name="Executable">What is started: a real program, never a script. For a Node launcher it is Node.</param>
/// <param name="PrefixArguments">Arguments that go before the CLI's own (a Node launcher's script).</param>
/// <param name="PathDirectories">Directories to put first on the child's <c>PATH</c>.</param>
public sealed record ResolvedBinary(
    string FoundAt,
    string Executable,
    IReadOnlyList<string> PrefixArguments,
    IReadOnlyList<string> PathDirectories,
    BinarySource Source)
{
    internal ChildLaunch Launch(IEnumerable<string> arguments, AskWorkspace workspace) => new(
        Executable, [.. PrefixArguments, .. arguments], ChildEnvironment.Make(PathDirectories), workspace.Directory);
}

/// <summary>What a search found.</summary>
/// <param name="IsIncomplete">Nothing usable, but a package whose program was never put in place.</param>
public sealed record BinarySearchResult(ResolvedBinary? Binary, bool IsIncomplete = false)
{
    internal AskError Problem => IsIncomplete ? AskError.InstallationIncomplete : AskError.NotInstalled;
}

/// <summary>Finds a CLI on one kind of system (fake in tests).</summary>
internal interface IBinarySearch
{
    Task<BinarySearchResult> SearchAsync(AskProviderId cli, string? overridePath);
}
