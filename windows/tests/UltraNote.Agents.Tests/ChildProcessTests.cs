using System.Diagnostics;
using System.Text;
using UltraNote.Agents.Tests.Support;

namespace UltraNote.Agents.Tests;

/// <summary>The process layer of the system the tests run on.</summary>
public sealed class ChildProcessTests : IDisposable
{
    internal static readonly string[] HostileArguments =
    [
        "", "plain", "two words", "say \"hi\"", "a&b", "%PATH%", "%", "^caret^", "!x!", "a|b>c<d", "line1\nline2\r\nline3", "ação çÃ ü 漢字 👩🏽‍💻", "tab\there",
        @"trailing\", @"trailing two\\", "slash quote \\\"", "mcp_servers.\"my server\".enabled=false", "x\" & echo pwned>injected.txt& rem \"",
        "'; $(calc) `calc`", "*.js", "--flag=\"a b\"", new string('é', 9000), SystemPrompt.Text,
    ];

    private readonly FakeCli _fake = new();

    private string Missing => Path.Combine(_fake.Folder, "missing.exe");

    public void Dispose() => _fake.Dispose();

    [Fact]
    public void Line_splitter()
    {
        static string[] Text(IEnumerable<byte[]> lines) => [.. lines.Select(Encoding.UTF8.GetString)];
        var splitter = new LineSplitter();
        Assert.Equal(["{\"a\":1}"], Text(splitter.Append("{\"a\":1}\n{\"b\""u8)));
        Assert.Equal(["{\"b\":2}"], Text(splitter.Append(":2}\r\n\n"u8)));
        Assert.Empty(splitter.Append("tail"u8));
        Assert.Equal("tail"u8.ToArray(), splitter.Finish());
        Assert.Null(splitter.Finish());

        var small = new LineSplitter(maxLineLength: 4);
        Assert.Empty(small.Append("123456"u8));
        Assert.Equal(["ok"], Text(small.Append("78\nok\n"u8))); // An oversized line is dropped whole.
    }

    [Fact]
    public void Line_splitter_never_cuts_a_character()
    {
        var splitter = new LineSplitter();
        var lines = new List<byte[]>();
        foreach (var piece in Encoding.UTF8.GetBytes(FakeCliProgram.HardText + "\n"))
        {
            lines.AddRange(splitter.Append([piece]));
        }
        Assert.Equal(FakeCliProgram.HardText, Encoding.UTF8.GetString(Assert.Single(lines)));
    }

    [Fact]
    public void Tail_buffer_keeps_the_end()
    {
        var tail = new TailBuffer(4);
        tail.Append("abc"u8);
        tail.Append("def"u8);
        Assert.Equal("cdef", tail.Text);
        tail.Append("0123456789"u8);
        Assert.Equal("6789", tail.Text);
    }

    [Fact]
    public async Task Streams_lines_before_exit_and_keeps_stdin_open()
    {
        var child = ChildProcess.Start(Mode(FakeCliProgram.Echo));
        await child.SendAsync("first"u8.ToArray());
        Assert.Equal("first", await NextLineAsync(child)); // It arrives while the process keeps running.
        await child.SendAsync(Encoding.UTF8.GetBytes(FakeCliProgram.HardText));
        Assert.Equal(FakeCliProgram.HardText, await NextLineAsync(child));
        Assert.True(child.IsRunning);
        child.CloseStdin();
        Assert.Equal(new ChildEvent.Exited(0), await child.Events.ReadAsync());
        Assert.False(await child.Events.WaitToReadAsync());
        await Assert.ThrowsAsync<ChildProcessException>(() => child.SendAsync("late"u8.ToArray()));
        Assert.True(await child.TerminateAsync());
    }

    [Fact]
    public async Task Text_cut_mid_character_arrives_whole()
    {
        var output = await ChildProcess.RunAsync(Mode(FakeCliProgram.SplitText), TimeSpan.FromSeconds(20));
        Assert.Equal((0, FakeCliProgram.HardText), (output.Status, output.Stdout));
    }

    [Fact]
    public async Task A_large_line_passes_both_ways()
    {
        var child = ChildProcess.Start(Mode(FakeCliProgram.Echo));
        var text = string.Concat(Enumerable.Repeat("coração 👩🏽‍💻 ", 40_000));
        var sending = child.SendAsync(Encoding.UTF8.GetBytes(text));
        Assert.Equal(text, await NextLineAsync(child));
        await sending;
        await child.TerminateAsync();
    }

    [Fact]
    public async Task Large_stderr_is_drained_and_only_its_tail_kept()
    {
        const int Bytes = 3 << 20;
        var child = ChildProcess.Start(Mode(FakeCliProgram.Flood, $"{Bytes}"));
        Assert.Equal("done", await NextLineAsync(child));
        Assert.IsType<ChildEvent.Exited>(await child.Events.ReadAsync());
        Assert.True(child.StderrBytes >= Bytes);
        Assert.Equal(16 * 1024, child.StderrText.Length);
        Assert.EndsWith("THE END", child.StderrText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_child_that_ignores_stdin_is_killed_after_the_grace()
    {
        var child = ChildProcess.Start(Mode(FakeCliProgram.Hang));
        Assert.Equal("ready", await NextLineAsync(child));
        var clock = Stopwatch.StartNew();
        await child.TerminateAsync(TimeSpan.FromMilliseconds(300));
        Assert.False(child.IsRunning);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task Run_collects_output_and_times_out()
    {
        var output = await ChildProcess.RunAsync(Mode(FakeCliProgram.Print, "out\nção\n", "err\n", "4"), TimeSpan.FromSeconds(20));
        Assert.Equal(new CommandOutput(4, "out\nção", "err\n", false), output);
        Assert.False(output.Succeeded);

        var slow = await ChildProcess.RunAsync(Mode(FakeCliProgram.Hang), TimeSpan.FromMilliseconds(300));
        Assert.Equal((true, -1), (slow.TimedOut, slow.Status));

        var missing = await ChildProcess.RunAsync(Mode() with { Executable = Missing }, TimeSpan.FromSeconds(1));
        Assert.Equal(-1, missing.Status);
    }

    [Fact]
    public void A_missing_program_throws() =>
        Assert.Throws<ChildProcessException>(() => ChildProcess.Start(Mode() with { Executable = Missing }));

    [Fact]
    public async Task Hostile_arguments_arrive_intact()
    {
        var output = await ChildProcess.RunAsync(Mode([FakeCliProgram.EchoArguments, .. HostileArguments]), TimeSpan.FromSeconds(20));
        Assert.Equal(HostileArguments, JsonValue.Parse(output.Stdout)!["arguments"]!.ArrayValue!.Select(argument => argument.StringValue));
    }

    private static async Task<string> NextLineAsync(ChildProcess child) =>
        Encoding.UTF8.GetString(Assert.IsType<ChildEvent.Line>(await child.Events.ReadAsync()).Utf8);

    private ChildLaunch Mode(params string[] arguments) => FakeCli.LaunchMode(_fake.Folder, arguments);
}
