using System.Diagnostics;

namespace UltraNote.Agents.Tests.Support;

/// <summary>Recorded protocol logs (redacted), one JSON object per line.</summary>
internal static class Fixture
{
    public static string[] Lines(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>A settable clock for conversation-window tests.</summary>
internal sealed class TestClock
{
    public DateTimeOffset Now { get; private set; } = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    public void Advance(double seconds) => Now = Now.AddSeconds(seconds);
}

internal static class Answers
{
    public static async Task<List<AskEvent>> CollectAsync(this IAsyncEnumerable<AskEvent> stream)
    {
        var events = new List<AskEvent>();
        await foreach (var item in stream)
        {
            events.Add(item);
        }
        return events;
    }

    public static string StreamedText(this IEnumerable<AskEvent> events) =>
        string.Concat(events.OfType<AskEvent.TextDelta>().Select(delta => delta.Text));

    /// <summary>Checks that the stream ended with its only terminal event, and returns it.</summary>
    public static AskEvent Terminal(this IReadOnlyList<AskEvent> events)
    {
        Assert.Single(events, item => item.IsTerminal);
        Assert.True(events[^1].IsTerminal);
        return events[^1];
    }

    public static void AssertFailed(AskError expected, AskEvent actual) => Assert.Equal(new AskEvent.Failed(expected), actual);
}

internal static class Eventually
{
    /// <summary>Polls until <paramref name="condition"/> holds (the fake logs stdin asynchronously).</summary>
    public static async Task HoldsAsync(Func<bool> condition, double seconds = 10)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed.TotalSeconds < seconds, "the condition never held");
            await Task.Delay(20);
        }
    }
}

/// <summary>A test of the Windows process or discovery layer.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Windows only: it exercises CreateProcessW, job objects or Windows paths.";
        }
        else if (NeedsNode && NodePath is null)
        {
            Skip = "Needs node.exe on PATH.";
        }
    }

    public static string? NodePath => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Select(folder => Path.Combine(folder, "node.exe")).FirstOrDefault(File.Exists);

    public bool NeedsNode { get; init; }
}

/// <summary>A test that runs only when an environment variable is <c>1</c>.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class OptInTheoryAttribute : TheoryAttribute
{
    public OptInTheoryAttribute(string variable, string reason)
    {
        if (Environment.GetEnvironmentVariable(variable) != "1")
        {
            Skip = $"Set {variable}=1 to run it: {reason}";
        }
    }
}
