using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace UltraNote.Agents.Tests.Support;

/// <summary>
/// A stand-in CLI (see <see cref="FakeCliProgram"/>) that lets the providers run end to end against recorded protocol
/// fixtures without a real CLI or model call.
/// </summary>
internal sealed class FakeCli : IDisposable
{
    public const string Exit = "__EXIT__";
    public const string Delay = "__DELAY__ ";
    private int _ruleCount;

    public FakeCli()
    {
        Folder = Directory.CreateTempSubdirectory("ultranote-fake-").FullName;
        Directory.CreateDirectory(Path.Combine(Folder, "rules"));
        Binary = new ResolvedBinary("fake", DotnetHost, [typeof(FakeCli).Assembly.Location, FakeCliProgram.Marker, Folder], [], BinarySource.Override);
    }

    public string Folder { get; }
    public ResolvedBinary Binary { get; }
    public AskWorkspace Workspace => new(Path.Combine(Folder, "workspace"));

    /// <summary>Every stdin line received, across spawns.</summary>
    public IReadOnlyList<JsonValue> Stdin
    {
        get
        {
            var path = Path.Combine(Folder, "stdin.log");
            if (!File.Exists(path))
            {
                return [];
            }
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
            return [.. reader.ReadToEnd().Split('\n').Select(JsonValue.Parse).OfType<JsonValue>()];
        }
    }

    /// <summary>How many long-lived processes were started (one-shot subcommands excluded).</summary>
    public int SpawnCount => Directory.GetFiles(Folder, "args.*").Length;

    /// <summary>The <c>dotnet</c> running this test: the child's environment has no PATH to find another.</summary>
    private static string DotnetHost => Path.GetFullPath(Path.Combine(
        RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));

    /// <summary>A launch of one of <see cref="FakeCliProgram"/>'s modes.</summary>
    public static ChildLaunch LaunchMode(string folder, params string[] arguments) => new(
        DotnetHost, [typeof(FakeCli).Assembly.Location, FakeCliProgram.Marker, folder, .. arguments], ChildEnvironment.Make([]));

    /// <summary><paramref name="body"/>, printed some time after the matching line arrives, while stdin is still read.</summary>
    public static string[] Delayed(double seconds, IEnumerable<string> body) =>
        [Delay + seconds.ToString(CultureInfo.InvariantCulture), .. body];

    public BinaryLocator Locator() => new(new FixedSearch(Binary));

    /// <summary>
    /// Answers stdin lines containing <paramref name="pattern"/> with the n-th body on the n-th match (the last one repeats).
    /// A body of <see cref="Exit"/> makes the program exit with status 3; an empty body prints nothing.
    /// </summary>
    public void Rule(string pattern, params IReadOnlyList<string>[] bodies)
    {
        var rule = Directory.CreateDirectory(Path.Combine(Folder, "rules", (++_ruleCount).ToString("D3", CultureInfo.InvariantCulture))).FullName;
        File.WriteAllText(Path.Combine(rule, "pattern"), pattern);
        if (bodies.Length == 0) // What Rule(pattern, []) means to the compiler: the CLI stays silent.
        {
            bodies = [[]];
        }
        for (var index = 0; index < bodies.Length; index++)
        {
            File.WriteAllText(Path.Combine(rule, $"body.{index + 1}"), string.Concat(bodies[index].Select(line => line + "\n")));
        }
    }

    /// <summary>Output of a one-shot subcommand (<c>--version</c>, <c>auth</c>, <c>login</c>).</summary>
    public void Command(string first, string stdout = "", string stderr = "", int status = 0)
    {
        File.WriteAllText(Path.Combine(Folder, $"out.{first}"), stdout);
        File.WriteAllText(Path.Combine(Folder, $"err.{first}"), stderr);
        File.WriteAllText(Path.Combine(Folder, $"status.{first}"), status.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The arguments of the n-th spawn (from 1).</summary>
    public string[] ArgumentsOfSpawn(int number) => File.ReadAllText(Path.Combine(Folder, $"args.{number}")).Split('\0');

    public void Dispose()
    {
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A child that is still ending holds a file; the system cleans its temporary folder.
        }
    }
}

/// <summary>A search with a known answer.</summary>
internal sealed class FixedSearch(ResolvedBinary? binary, bool isIncomplete = false, TimeSpan delay = default) : IBinarySearch
{
    private int _count;

    public int Count => _count;
    public string? LastOverride { get; private set; }

    public async Task<BinarySearchResult> SearchAsync(AskProviderId cli, string? overridePath)
    {
        Interlocked.Increment(ref _count);
        LastOverride = overridePath;
        await Task.Delay(delay);
        return new BinarySearchResult(binary, isIncomplete);
    }
}
