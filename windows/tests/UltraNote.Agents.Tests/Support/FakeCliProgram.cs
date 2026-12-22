using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UltraNote.Agents.Tests.Support;

/// <summary>
/// The child side of <see cref="FakeCli"/>: <c>--fake-cli folder [arguments the provider sent]</c>. It logs its arguments and
/// stdin, and answers stdin lines by the rules in the folder. A few modes exercise the process layer alone.
/// </summary>
internal static partial class FakeCliProgram
{
    public const string Marker = "--fake-cli";
    public const string EchoArguments = "echo-arguments";
    public const string Echo = "echo";
    public const string Print = "print";
    public const string SplitText = "split-text";
    public const string Flood = "flood";
    public const string Hang = "hang";
    public const string Tree = "tree";
    public const string Host = "host";

    /// <summary>Text whose characters take 1 to 4 bytes in UTF-8.</summary>
    public const string HardText = "Ação, coração 👩🏽‍💻🇧🇷 naïve 漢字 fim";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly Lock OutputLock = new();

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length < 2 || args[0] != Marker)
        {
            await Console.Error.WriteLineAsync("This is a test assembly: run it with dotnet test.");
            return 64;
        }
        var folder = args[1];
        var rest = args[2..];
        switch (rest.FirstOrDefault())
        {
            case "--version" or "auth" or "login":
                return OneShot(folder, rest[0]);
            case EchoArguments:
                Write(Console.OpenStandardOutput(), JsonValue.Object(
                    ("arguments", JsonValue.Array(rest[1..].Select(argument => (JsonValue)argument))),
                    ("environment", JsonValue.Array(Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().Select(entry => (JsonValue)(string)entry.Key)))) + "\n");
                return 0;
            case Echo:
                await foreach (var line in ReadLinesAsync())
                {
                    Write(Console.OpenStandardOutput(), line + "\n");
                }
                return 0;
            case Print:
                Write(Console.OpenStandardOutput(), rest[1]);
                Write(Console.OpenStandardError(), rest[2]);
                return int.Parse(rest[3], CultureInfo.InvariantCulture);
            case SplitText:
                await SplitTextAsync();
                return 0;
            case Flood:
                FloodStderr(int.Parse(rest[1], CultureInfo.InvariantCulture));
                Write(Console.OpenStandardOutput(), "done\n");
                return 0;
            case Hang:
                Write(Console.OpenStandardOutput(), "ready\n");
                await Task.Delay(Timeout.Infinite);
                return 0;
            case Tree:
                await GrowTreeAsync(folder, int.Parse(rest[1], CultureInfo.InvariantCulture));
                return 0;
            case Host:
                // Stands in for the app: starts the tree and waits to be killed.
                ChildProcess.Start(FakeCli.LaunchMode(folder, Tree, "1"));
                await Task.Delay(Timeout.Infinite);
                return 0;
            default:
                return await ServeAsync(folder, rest);
        }
    }

    private static int OneShot(string folder, string command)
    {
        string Read(string kind) => File.Exists(Path.Combine(folder, $"{kind}.{command}")) ? File.ReadAllText(Path.Combine(folder, $"{kind}.{command}")) : "";
        Write(Console.OpenStandardOutput(), Read("out"));
        Write(Console.OpenStandardError(), Read("err"));
        return int.TryParse(Read("status"), CultureInfo.InvariantCulture, out var status) ? status : 0;
    }

    private static async Task<int> ServeAsync(string folder, string[] args)
    {
        var spawnsPath = Path.Combine(folder, "spawns");
        var spawn = File.Exists(spawnsPath) ? int.Parse(File.ReadAllText(spawnsPath), CultureInfo.InvariantCulture) + 1 : 1;
        File.WriteAllText(Path.Combine(folder, $"args.{spawn}"), string.Join('\0', args));
        File.WriteAllText(spawnsPath, spawn.ToString(CultureInfo.InvariantCulture));
        var rules = Directory.GetDirectories(Path.Combine(folder, "rules")).Order(StringComparer.Ordinal).ToArray();
        await foreach (var line in ReadLinesAsync())
        {
            Append(Path.Combine(folder, "stdin.log"), line + "\n");
            var id = RequestId().Match(line).Groups[1].Value;
            if (rules.FirstOrDefault(rule => line.Contains(File.ReadAllText(Path.Combine(rule, "pattern")), StringComparison.Ordinal)) is not { } match)
            {
                continue;
            }
            var body = NextBody(match);
            if (body.StartsWith(FakeCli.Exit, StringComparison.Ordinal))
            {
                return 3;
            }
            body = body.Replace("__ID__", id, StringComparison.Ordinal);
            if (body.StartsWith(FakeCli.Delay, StringComparison.Ordinal))
            {
                var end = body.IndexOf('\n', StringComparison.Ordinal);
                var delay = TimeSpan.FromSeconds(double.Parse(body[FakeCli.Delay.Length..end], CultureInfo.InvariantCulture));
                _ = Task.Run(async () =>
                {
                    await Task.Delay(delay);
                    Write(Console.OpenStandardOutput(), body[(end + 1)..]);
                });
                continue;
            }
            Write(Console.OpenStandardOutput(), body);
        }
        return 0;
    }

    /// <summary>The body for this match: the n-th, or the last one again. The count survives a respawn.</summary>
    private static string NextBody(string rule)
    {
        var countPath = Path.Combine(rule, "count");
        var count = File.Exists(countPath) ? int.Parse(File.ReadAllText(countPath), CultureInfo.InvariantCulture) + 1 : 1;
        File.WriteAllText(countPath, count.ToString(CultureInfo.InvariantCulture));
        var last = Directory.GetFiles(rule, "body.*").Length;
        return File.ReadAllText(Path.Combine(rule, $"body.{Math.Min(count, last)}"));
    }

    private static async IAsyncEnumerable<string> ReadLinesAsync()
    {
        using var reader = new StreamReader(Console.OpenStandardInput(), Utf8, detectEncodingFromByteOrderMarks: false);
        while (await reader.ReadLineAsync() is { } line)
        {
            yield return line;
        }
    }

    /// <summary>Writes a line in pieces of 3 bytes with pauses, so accents and emoji are cut between reads.</summary>
    private static async Task SplitTextAsync()
    {
        var output = Console.OpenStandardOutput();
        var bytes = Utf8.GetBytes(HardText + "\n");
        for (var start = 0; start < bytes.Length; start += 3)
        {
            await output.WriteAsync(bytes.AsMemory(start, Math.Min(3, bytes.Length - start)));
            await output.FlushAsync();
            await Task.Delay(3);
        }
    }

    private static void FloodStderr(int bytes)
    {
        var error = Console.OpenStandardError();
        var chunk = Utf8.GetBytes(string.Concat(Enumerable.Repeat("stderr noise\n", 1000)));
        for (var written = 0; written < bytes; written += chunk.Length)
        {
            error.Write(chunk);
        }
        error.Write("THE END"u8);
    }

    /// <summary>Child, grandchild, great-grandchild. Each writes its pid, and all ignore the end of stdin.</summary>
    private static async Task GrowTreeAsync(string folder, int level)
    {
        if (level < 3)
        {
            var launch = FakeCli.LaunchMode(folder, Tree, (level + 1).ToString(CultureInfo.InvariantCulture));
            Process.Start(new ProcessStartInfo(launch.Executable, launch.Arguments) { UseShellExecute = false })!.Dispose();
        }
        File.WriteAllText(Path.Combine(folder, $"pid.{level}"), Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ";");
        await Task.Delay(Timeout.Infinite);
    }

    private static void Write(Stream stream, string text)
    {
        lock (OutputLock)
        {
            stream.Write(Utf8.GetBytes(text));
            stream.Flush();
        }
    }

    /// <summary>The test reads the log while this process writes it.</summary>
    private static void Append(string path, string text)
    {
        using var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        file.Write(Utf8.GetBytes(text));
    }

    [GeneratedRegex("""
        "(?:request_)?id":"?([A-Za-z0-9_-]+)
        """)]
    private static partial Regex RequestId();
}
