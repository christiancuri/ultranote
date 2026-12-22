using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using UltraNote.Agents.Tests.Support;

namespace UltraNote.Agents.Tests;

/// <summary>What only Windows has: job objects, <c>CreateProcessW</c> and its refusal of batch files.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsProcessTests : IDisposable
{
    private readonly FakeCli _fake = new();

    public void Dispose() => _fake.Dispose();

    [WindowsFact]
    public void Refuses_batch_files_and_relative_paths()
    {
        var launch = FakeCli.LaunchMode(_fake.Folder);
        foreach (var path in new[] { @"C:\x\claude.cmd", @"C:\x\claude.bat", "claude.exe", @"C:\x\claude" })
        {
            Assert.Throws<ChildProcessException>(() => ChildProcess.Start(launch with { Executable = path }));
        }
    }

    [WindowsFact]
    public async Task Killing_takes_the_whole_tree()
    {
        var child = new WindowsChildProcess(FakeCli.LaunchMode(_fake.Folder, FakeCliProgram.Tree, "1"));
        var pids = await TreeAsync();
        Assert.All(pids, pid => Assert.Contains(pid, child.JobProcessIds()));
        child.Kill();
        await GoneAsync(pids);
        Assert.True(await child.WaitForExitAsync(TimeSpan.FromSeconds(3)));
    }

    [WindowsFact]
    public async Task Terminating_a_tree_that_ignores_stdin_kills_it_after_the_grace()
    {
        var child = ChildProcess.Start(FakeCli.LaunchMode(_fake.Folder, FakeCliProgram.Tree, "1"));
        var pids = await TreeAsync();
        Assert.False(await child.TerminateAsync(TimeSpan.FromMilliseconds(300)));
        await GoneAsync(pids);
    }

    [WindowsFact]
    public async Task A_crash_of_the_child_takes_its_orphans_and_is_reported()
    {
        var child = ChildProcess.Start(FakeCli.LaunchMode(_fake.Folder, FakeCliProgram.Tree, "1"));
        var pids = await TreeAsync();
        using (var root = Process.GetProcessById(pids[0]))
        {
            root.Kill();
        }
        Assert.IsType<ChildEvent.Exited>(await child.Events.ReadAsync());
        await GoneAsync(pids);
    }

    /// <summary>The app dies without running any of its code: the kernel closes the job.</summary>
    [WindowsFact]
    public async Task A_hard_killed_app_leaves_nothing_behind()
    {
        var launch = FakeCli.LaunchMode(_fake.Folder, FakeCliProgram.Host);
        using var host = Process.Start(new ProcessStartInfo(launch.Executable, launch.Arguments) { UseShellExecute = false })!;
        var pids = await TreeAsync();
        host.Kill();
        await GoneAsync(pids);
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static Task GoneAsync(int[] pids) => Eventually.HoldsAsync(() => !pids.Any(IsAlive), 5);

    /// <summary>The three pids, once the whole tree runs.</summary>
    private async Task<int[]> TreeAsync()
    {
        var pids = new int[3];
        await Eventually.HoldsAsync(() => Enumerable.Range(1, 3).All(level =>
        {
            try
            {
                var text = File.ReadAllText(Path.Combine(_fake.Folder, $"pid.{level}"));
                return text.EndsWith(';') && int.TryParse(text[..^1], CultureInfo.InvariantCulture, out pids[level - 1]);
            }
            catch (IOException)
            {
                return false;
            }
        }), 20);
        Assert.All(pids, pid => Assert.True(IsAlive(pid)));
        return pids;
    }
}
