using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace UltraNote.Agents;

/// <summary>
/// The child process of the systems the app does not ship on, so the providers can be tested there. Windows uses
/// <see cref="WindowsChildProcess"/>.
/// </summary>
[UnsupportedOSPlatform("windows")]
internal sealed partial class PortableChildProcess : ChildProcess
{
    private const int SigTerm = 15;
    private readonly Process _process;

    public PortableChildProcess(ChildLaunch launch)
    {
        var info = new ProcessStartInfo(launch.Executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = launch.CurrentDirectory ?? "",
        };
        foreach (var argument in launch.Arguments)
        {
            info.ArgumentList.Add(argument);
        }
        info.Environment.Clear();
        foreach (var (key, value) in launch.Environment)
        {
            info.Environment[key] = value;
        }
        try
        {
            _process = Process.Start(info) ?? throw new ChildProcessException("could not start");
        }
        catch (Win32Exception error)
        {
            throw new ChildProcessException("could not start", error);
        }
        Pid = _process.Id;
        // The raw streams: the text wrappers would decode and buffer.
        Attach(_process.StandardInput.BaseStream, _process.StandardOutput.BaseStream, _process.StandardError.BaseStream);
    }

    public override int Pid { get; }

    public override void Kill()
    {
        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            AgentLog.Info($"kill of pid {Pid} skipped: {AgentLog.Label(error)}");
        }
    }

    protected override void AskToStop() => _ = SendSignal(Pid, SigTerm);

    protected override int WaitForExit()
    {
        _process.WaitForExit();
        return _process.ExitCode;
    }

    protected override void Release() => _process.Dispose();

    [LibraryImport("libc", EntryPoint = "kill")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SendSignal(int pid, int signal);
}
