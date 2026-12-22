using System.Diagnostics;
using System.Runtime.Versioning;
using UltraNote.Agents.Tests.Support;

namespace UltraNote.Agents.Tests;

/// <summary>Discovery over rebuilt install layouts in a scratch profile.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDiscoveryTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("Usuário Ção & 100% ^x! ").FullName;

    private WindowsPlaces Places => new(_home, In("Roaming"), In("Local"), In("Programs"), null, null, null);

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [WindowsFact]
    public void Known_folders_in_order_and_exe_before_cmd()
    {
        Shim(@"Roaming\npm\claude.cmd", ShimTests.NpmProgram, @"node_modules\@anthropic-ai\claude-code\bin\claude.exe");
        var target = Program(@"Roaming\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe");
        var npm = Find(AskProviderId.Claude).Binary!;
        Assert.Equal((In(@"Roaming\npm\claude.cmd"), target, BinarySource.KnownLocation), (npm.FoundAt, npm.Executable, npm.Source));
        Assert.Empty(npm.PrefixArguments);

        var winget = Program(@"Local\Microsoft\WinGet\Links\claude.exe");
        Assert.Equal(winget, Find(AskProviderId.Claude).Binary!.Executable);
        var native = Program(@".local\bin\claude.exe");
        Assert.Equal(native, Find(AskProviderId.Claude).Binary!.Executable);
        var codex = Program(@"Local\Programs\OpenAI\Codex\bin\codex.exe");
        Assert.Equal(codex, Find(AskProviderId.Codex).Binary!.Executable);
    }

    [WindowsFact]
    public void Path_is_the_process_one_then_the_registry_ones()
    {
        var process = Program(@"a\claude.exe");
        var user = Program(@"b\claude.exe");
        var machine = Program(@"c\claude.exe");
        var places = Places with { ProcessPath = $"relative;.;\"{In("a")}\\\"", UserPath = In("b"), MachinePath = In("c") };
        Assert.Equal((process, BinarySource.Path), (Find(AskProviderId.Claude, places).Binary!.Executable, Find(AskProviderId.Claude, places).Binary!.Source));
        Assert.Equal(user, Find(AskProviderId.Claude, places with { ProcessPath = @"C:\Windows\System32" }).Binary!.Executable);
        Assert.Equal(machine, Find(AskProviderId.Claude, places with { ProcessPath = null, UserPath = null }).Binary!.Executable);
        Assert.Equal([In("a"), In("b"), In("c")], WindowsBinarySearch.PathDirectories(places));
    }

    [WindowsFact]
    public void The_desktop_app_in_WindowsApps_is_not_the_cli()
    {
        Program(@"Local\Microsoft\WindowsApps\claude.exe");
        Assert.Equal(new BinarySearchResult(null), Find(AskProviderId.Claude, Places with { ProcessPath = In(@"Local\Microsoft\WindowsApps") + "\\" }));
    }

    [WindowsFact]
    public void A_placeholder_program_is_an_incomplete_installation()
    {
        Shim(@"Roaming\npm\claude.cmd", ShimTests.NpmProgram, @"node_modules\claude.exe");
        Text(@"Roaming\npm\node_modules\claude.exe", "echo \"Error: claude native binary not installed.\" >&2");
        Assert.Equal(new BinarySearchResult(null, IsIncomplete: true), Find(AskProviderId.Claude));
        // A good copy elsewhere wins.
        var good = Program(@"a\claude.exe");
        var found = Find(AskProviderId.Claude, Places with { UserPath = In("a") });
        Assert.Equal((good, false), (found.Binary!.Executable, found.IsIncomplete));
    }

    [WindowsFact]
    public void An_unknown_or_dangling_shim_is_not_found()
    {
        Text(@"Roaming\npm\claude.cmd", "@echo off\r\nstart something %*");
        Shim(@"Roaming\npm\codex.cmd", ShimTests.NpmProgram, @"node_modules\gone.exe");
        Assert.Equal(new BinarySearchResult(null), Find(AskProviderId.Claude));
        Assert.Equal(new BinarySearchResult(null), Find(AskProviderId.Codex));
    }

    [WindowsFact]
    public void The_override_wins_however_it_was_typed()
    {
        Program(@".local\bin\claude.exe");
        var chosen = Program(@"my tools\claude.exe");
        Shim(@"npm\claude.cmd", ShimTests.NpmProgram, @"..\my tools\claude.exe");
        Text(@"npm\claude", "#!/bin/sh");
        Text(@"npm\claude.ps1", "#!/usr/bin/env pwsh");
        foreach (var typed in new[] { chosen, $"\"{chosen}\"", @"~\my tools\claude.exe", In(@"my tools\claude"), In(@"npm\claude.cmd"), In(@"npm\claude"), In(@"npm\claude.ps1") })
        {
            var binary = Find(AskProviderId.Claude, Places, typed).Binary!;
            Assert.Equal((chosen, BinarySource.Override), (binary.Executable, binary.Source));
        }
        Assert.Equal(BinarySource.Override, Find(AskProviderId.Claude, Places, @"%SystemRoot%\System32\whoami.exe").Binary!.Source);
        Assert.Equal(BinarySource.KnownLocation, Find(AskProviderId.Claude, Places, In("nope.exe")).Binary!.Source); // Falls back to the search.
    }

    [WindowsFact]
    public void A_node_shim_uses_the_node_beside_it_then_the_one_on_path()
    {
        Shim(@"Roaming\npm\codex.cmd", ShimTests.NpmNode, @"node_modules\codex.js");
        var script = Text(@"Roaming\npm\node_modules\codex.js", "");
        Assert.Equal(new BinarySearchResult(null), Find(AskProviderId.Codex)); // No Node anywhere.
        var installed = Program(@"Programs\nodejs\node.exe");
        var binary = Find(AskProviderId.Codex).Binary!;
        Assert.Equal((installed, script), (binary.Executable, Assert.Single(binary.PrefixArguments)));
        Assert.Equal([In(@"Roaming\npm"), In(@"Programs\nodejs")], binary.PathDirectories);
        var beside = Program(@"Roaming\npm\node.exe");
        Assert.Equal(beside, Find(AskProviderId.Codex).Binary!.Executable);
    }

    /// <summary>From a folder full of characters <c>cmd.exe</c> would interpret, with arguments that would inject a command.</summary>
    [WindowsFact(NeedsNode = true)]
    public async Task Hostile_arguments_pass_through_npm_and_pnpm_shims()
    {
        const string Script = "process.stdout.write(JSON.stringify(process.argv.slice(2)))";
        Text(@"Roaming\npm\node_modules\args.js", Script);
        var places = Places with { ProcessPath = Path.GetDirectoryName(WindowsFactAttribute.NodePath) };
        foreach (var shim in new[] { ShimTests.NpmNode, ShimTests.Pnpm })
        {
            Shim(@"Roaming\npm\codex.cmd", shim, @"node_modules\args.js");
            var workspace = new AskWorkspace(In("workspace"));
            workspace.Prepare();
            var launch = Find(AskProviderId.Codex, places).Binary!.Launch(ChildProcessTests.HostileArguments, workspace);
            var output = await ChildProcess.RunAsync(launch, TimeSpan.FromSeconds(20));
            Assert.Equal(ChildProcessTests.HostileArguments, JsonValue.Parse(output.Stdout)!.ArrayValue!.Select(argument => argument.StringValue));
            Assert.Empty(Directory.GetFiles(workspace.Directory)); // The injected command did not run.
        }
    }

    [WindowsFact]
    public async Task A_link_to_a_program_is_found_and_runs()
    {
        // As Codex's installer does: the bin folder is a junction to the current release.
        Program(@".codex\releases\1\bin\codex.exe");
        Directory.CreateDirectory(In(@"Local\Programs\OpenAI\Codex"));
        var link = In(@"Local\Programs\OpenAI\Codex\bin");
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{In(@".codex\releases\1\bin")}\"") { RedirectStandardOutput = true })!)
        {
            await mklink.WaitForExitAsync();
        }
        try
        {
            var binary = Find(AskProviderId.Codex).Binary!;
            Assert.Equal(Path.Combine(link, "codex.exe"), binary.Executable);
            Assert.True((await ChildProcess.RunAsync(binary.Launch([], new AskWorkspace(_home)), TimeSpan.FromSeconds(10))).Succeeded);
        }
        finally
        {
            Directory.Delete(link); // The junction alone: a recursive delete fails on it.
        }
    }

    private BinarySearchResult Find(AskProviderId cli, WindowsPlaces? places = null, string? typed = null) =>
        new WindowsBinarySearch(() => places ?? Places).SearchAsync(cli, typed).Result;

    private string In(string relative) => Path.Combine(_home, relative);

    /// <summary>A real program that runs and ends at once.</summary>
    private string Program(string relative)
    {
        var path = Prepare(relative);
        File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), path, overwrite: true);
        return path;
    }

    private void Shim(string relative, string template, string target) =>
        Text(relative, template.Replace("TARGET", target, StringComparison.Ordinal).ReplaceLineEndings("\r\n"));

    private string Text(string relative, string content)
    {
        var path = Prepare(relative);
        File.WriteAllText(path, content);
        return path;
    }

    private string Prepare(string relative)
    {
        var path = In(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }
}
