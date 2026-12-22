using System.Runtime.Versioning;

namespace UltraNote.Agents;

/// <summary>The folders and <c>PATH</c>s a Windows search starts from.</summary>
[SupportedOSPlatform("windows")]
internal sealed record WindowsPlaces(
    string UserProfile, string AppData, string LocalAppData, string ProgramFiles, string? ProcessPath, string? UserPath, string? MachinePath)
{
    /// <summary>
    /// The user and machine <c>PATH</c> come live from the registry (with <c>%VARS%</c> expanded), so a CLI installed after the
    /// app started is found.
    /// </summary>
    public static WindowsPlaces Current() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetEnvironmentVariable("PATH"),
        Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User),
        Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine));
}

/// <summary>
/// Finds the CLIs on Windows. The known folders come first because the official installer does not add its folder to
/// <c>PATH</c>. In each folder the <c>.exe</c> comes before the <c>.cmd</c> shim.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsBinarySearch(Func<WindowsPlaces> places) : IBinarySearch
{
    public Task<BinarySearchResult> SearchAsync(AskProviderId cli, string? overridePath) =>
        Task.FromResult(new Search(places(), cli).Run(overridePath));

    internal static IEnumerable<string> KnownDirectories(WindowsPlaces places, AskProviderId cli)
    {
        yield return Path.Combine(places.UserProfile, ".local", "bin"); // Claude's native installer
        if (cli == AskProviderId.Codex)
        {
            yield return Path.Combine(places.LocalAppData, "Programs", "OpenAI", "Codex", "bin"); // Codex's installer
        }
        yield return Path.Combine(places.LocalAppData, "Microsoft", "WinGet", "Links");
        yield return Path.Combine(places.AppData, "npm");
        yield return Path.Combine(places.LocalAppData, "pnpm");
        yield return Path.Combine(places.LocalAppData, "Volta", "bin");
        yield return Path.Combine(places.UserProfile, ".bun", "bin");
        yield return Path.Combine(places.UserProfile, "scoop", "shims");
        yield return Path.Combine(places.ProgramFiles, "nodejs");
        if (cli == AskProviderId.Claude)
        {
            yield return Path.Combine(places.UserProfile, ".claude", "local");
        }
    }

    /// <summary>
    /// The process <c>PATH</c>, then the user and machine ones. Relative entries are dropped (anyone could plant a program
    /// there), and so is WindowsApps: older Claude Desktop versions register a GUI <c>Claude.exe</c> in it.
    /// </summary>
    internal static IEnumerable<string> PathDirectories(WindowsPlaces places) =>
        $"{places.ProcessPath};{places.UserPath};{places.MachinePath}".Split(';')
            .Select(directory => directory.Trim().Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .Select(Path.TrimEndingDirectorySeparator)
            .Where(directory => !directory.EndsWith(@"\Microsoft\WindowsApps", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>One search, remembering whether it met a package without its program.</summary>
    private sealed class Search(WindowsPlaces places, AskProviderId cli)
    {
        private bool _incomplete;

        public BinarySearchResult Run(string? overridePath)
        {
            if (overridePath is not null)
            {
                foreach (var path in OverrideCandidates(overridePath))
                {
                    if (Resolve(path, BinarySource.Override) is { } chosen)
                    {
                        return new BinarySearchResult(chosen);
                    }
                }
                AgentLog.Error($"{cli.ToId()} path from Settings is not usable; searching");
            }
            var found = InDirectories(KnownDirectories(places, cli), BinarySource.KnownLocation)
                ?? InDirectories(PathDirectories(places), BinarySource.Path);
            return new BinarySearchResult(found, found is null && _incomplete);
        }

        /// <summary>
        /// The path as typed, without quotes and with <c>~</c> and <c>%VARS%</c> expanded. <c>where claude</c> and PowerShell's
        /// <c>Get-Command</c> answer npm's other shims (no extension, <c>.ps1</c>): the <c>.exe</c> or <c>.cmd</c> beside them
        /// is what we can use.
        /// </summary>
        private IEnumerable<string> OverrideCandidates(string typed)
        {
            var path = Environment.ExpandEnvironmentVariables(typed.Trim().Trim('"'));
            if (path.StartsWith(@"~\", StringComparison.Ordinal) || path.StartsWith("~/", StringComparison.Ordinal))
            {
                path = Path.Combine(places.UserProfile, path[2..]);
            }
            yield return path;
            if (Path.GetExtension(path).ToUpperInvariant() is "" or ".PS1")
            {
                yield return Path.ChangeExtension(path, ".exe");
                yield return Path.ChangeExtension(path, ".cmd");
            }
        }

        private ResolvedBinary? InDirectories(IEnumerable<string> directories, BinarySource source)
        {
            foreach (var directory in directories)
            {
                var name = Path.Combine(directory, cli.ToId());
                if ((Resolve(name + ".exe", source) ?? Resolve(name + ".cmd", source)) is { } found)
                {
                    return found;
                }
            }
            return null;
        }

        private ResolvedBinary? Resolve(string path, BinarySource source)
        {
            if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
            {
                return null;
            }
            var directory = Path.GetDirectoryName(path)!;
            if (CommandShim.IsProgram(path))
            {
                return IsWindowsProgram(path) ? new ResolvedBinary(path, path, [], [directory], source) : null;
            }
            if (!path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || ShimTarget(path, directory) is not { } target)
            {
                return null;
            }
            if (CommandShim.IsProgram(target))
            {
                return IsWindowsProgram(target) ? new ResolvedBinary(path, target, [], [directory], source) : null;
            }
            if (Node(directory) is not { } node)
            {
                AgentLog.Error($"{cli.ToId()} needs Node, which was not found");
                return null;
            }
            return new ResolvedBinary(path, node, [target], [directory, Path.GetDirectoryName(node)!], source);
        }

        /// <summary>The same choice the shim makes: <c>node.exe</c> beside it, else the one on <c>PATH</c>.</summary>
        private string? Node(string directory) =>
            PathDirectories(places).Prepend(directory).Append(Path.Combine(places.ProgramFiles, "nodejs"))
                .Select(candidate => Path.Combine(candidate, "node.exe"))
                .FirstOrDefault(File.Exists);

        private static string? ShimTarget(string shim, string directory)
        {
            try
            {
                var target = CommandShim.Target(File.ReadAllText(shim)) is { } relative ? Path.GetFullPath(Path.Combine(directory, relative)) : null;
                return File.Exists(target) ? target : null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Whether the file is a real program. npm 12 skips install scripts by default, which leaves a small text file named
        /// <c>claude.exe</c>.
        /// </summary>
        private bool IsWindowsProgram(string path)
        {
            try
            {
                using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                Span<byte> start = stackalloc byte[2];
                if (file.ReadAtLeast(start, 2, throwOnEndOfStream: false) == 2 && start.SequenceEqual("MZ"u8))
                {
                    return true;
                }
                _incomplete = true;
                return false;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
