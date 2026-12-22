using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace UltraNote.Agents;

/// <summary>
/// <c>CreateProcessW</c> with two attributes <see cref="System.Diagnostics.Process"/> does not offer: the child is born inside
/// a kill-on-close job, so nothing it starts can outlive it or a crashed app, and it inherits its three pipe ends and
/// nothing else. It gets no console window.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class WindowsChildProcess : ChildProcess
{
    private static readonly Lock SpawnLock = new();
    private readonly SafeFileHandle _job;
    private readonly SafeFileHandle _process;

    public WindowsChildProcess(ChildLaunch launch)
    {
        // Never let CreateProcess see a .cmd or .bat: it would run cmd.exe, which reparses the arguments.
        if (!launch.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !Path.IsPathFullyQualified(launch.Executable))
        {
            throw new ChildProcessException("only a fully qualified .exe can be started");
        }
        var commandLine = WindowsCommandLine.Build([launch.Executable, .. launch.Arguments]) + "\0";
        var environment = WindowsCommandLine.EnvironmentBlock(launch.Environment);
        SafeFileHandle? job = null;
        Pipes? pipes = null;
        try
        {
            job = CreateJob();
            // One at a time: two spawns must not see each other's inheritable ends.
            lock (SpawnLock)
            {
                pipes = new Pipes();
                (_process, Pid) = Spawn(launch, commandLine, environment, job, pipes);
                // The child has its own copies; close ours so the end of each stream propagates.
                pipes.CloseChildEnds();
            }
        }
        catch (Win32Exception error)
        {
            job?.Dispose();
            pipes?.CloseAll();
            throw new ChildProcessException("could not start", error);
        }
        _job = job;
        Attach(
            new FileStream(pipes.StdinWrite, FileAccess.Write, 0),
            new FileStream(pipes.StdoutRead, FileAccess.Read, 0),
            new FileStream(pipes.StderrRead, FileAccess.Read, 0));
    }

    public override int Pid { get; }

    /// <summary>Process ids currently in this child's job.</summary>
    public int[] JobProcessIds()
    {
        const int Capacity = 64;
        // JOBOBJECT_BASIC_PROCESS_ID_LIST: two 32-bit counts, then the ids.
        var buffer = stackalloc nint[Capacity + 1];
        if (!Win32.QueryInformationJobObject(_job, Win32.JobObjectBasicProcessIdList, buffer, (Capacity + 1) * sizeof(nint), 0))
        {
            throw new Win32Exception();
        }
        var ids = new int[((int*)buffer)[1]];
        for (var index = 0; index < ids.Length; index++)
        {
            ids[index] = (int)buffer[index + 1];
        }
        return ids;
    }

    public override void Kill()
    {
        try
        {
            if (!Win32.TerminateJobObject(_job, 1))
            {
                AgentLog.Error($"job of pid {Pid} could not be terminated: {Marshal.GetLastPInvokeError()}");
            }
        }
        catch (ObjectDisposedException)
        {
            // It exited and was released meanwhile.
        }
    }

    protected override int WaitForExit()
    {
        _ = Win32.WaitForSingleObject(_process, Win32.Infinite);
        _ = Win32.GetExitCodeProcess(_process, out var status);
        // The CLI is gone: whatever it left behind must not live on or hold the pipes open.
        Kill();
        return status;
    }

    protected override void Release()
    {
        _process.Dispose();
        _job.Dispose();
    }

    private static SafeFileHandle CreateJob()
    {
        var job = Win32.CreateJobObjectW(0, 0);
        if (job.IsInvalid)
        {
            throw new Win32Exception();
        }
        var limits = new Win32.JobExtendedLimits();
        limits.Basic.LimitFlags = Win32.JobObjectLimitKillOnJobClose;
        if (!Win32.SetInformationJobObject(job, Win32.JobObjectExtendedLimitInformation, &limits, sizeof(Win32.JobExtendedLimits)))
        {
            var error = new Win32Exception();
            job.Dispose();
            throw error;
        }
        return job;
    }

    private static (SafeFileHandle Process, int Pid) Spawn(
        ChildLaunch launch, string commandLine, string environment, SafeFileHandle job, Pipes pipes)
    {
        nint size = 0;
        _ = Win32.InitializeProcThreadAttributeList(0, 2, 0, ref size); // Fails by design: it answers the size.
        var attributes = Marshal.AllocHGlobal(size);
        var initialized = false;
        try
        {
            Check(Win32.InitializeProcThreadAttributeList(attributes, 2, 0, ref size));
            initialized = true;
            var handles = stackalloc nint[]
            {
                pipes.StdinRead.DangerousGetHandle(), pipes.StdoutWrite.DangerousGetHandle(), pipes.StderrWrite.DangerousGetHandle(),
            };
            var jobs = stackalloc nint[] { job.DangerousGetHandle() };
            Check(Win32.UpdateProcThreadAttribute(attributes, 0, Win32.ProcThreadAttributeHandleList, handles, 3 * sizeof(nint), 0, 0));
            Check(Win32.UpdateProcThreadAttribute(attributes, 0, Win32.ProcThreadAttributeJobList, jobs, sizeof(nint), 0, 0));
            var startup = new Win32.StartupInfoEx { AttributeList = attributes };
            startup.Info.Size = sizeof(Win32.StartupInfoEx);
            startup.Info.Flags = Win32.StartfUseStdHandles;
            startup.Info.StdInput = handles[0];
            startup.Info.StdOutput = handles[1];
            startup.Info.StdError = handles[2];
            Win32.ProcessInformation created;
            // CreateProcessW may write to the command line, so it gets a copy.
            fixed (char* line = commandLine.ToCharArray(), block = environment)
            {
                Check(Win32.CreateProcessW(
                    launch.Executable, line, 0, 0, true,
                    Win32.ExtendedStartupInfoPresent | Win32.CreateUnicodeEnvironment | Win32.CreateNoWindow,
                    block, launch.CurrentDirectory, &startup, &created));
            }
            _ = Win32.CloseHandle(created.Thread);
            return (new SafeFileHandle(created.Process, ownsHandle: true), created.ProcessId);
        }
        finally
        {
            if (initialized)
            {
                Win32.DeleteProcThreadAttributeList(attributes);
            }
            Marshal.FreeHGlobal(attributes);
        }
    }

    private static void Check(bool succeeded)
    {
        if (!succeeded)
        {
            throw new Win32Exception();
        }
    }

    /// <summary>The three pipes. Only the child's ends are inheritable.</summary>
    private sealed class Pipes
    {
        public readonly SafeFileHandle StdinRead, StdinWrite, StdoutRead, StdoutWrite, StderrRead, StderrWrite;

        public Pipes()
        {
            Check(Win32.CreatePipe(out StdinRead, out StdinWrite, 0, 0));
            Check(Win32.CreatePipe(out StdoutRead, out StdoutWrite, 0, 0));
            Check(Win32.CreatePipe(out StderrRead, out StderrWrite, 0, 0));
            foreach (var childEnd in new[] { StdinRead, StdoutWrite, StderrWrite })
            {
                Check(Win32.SetHandleInformation(childEnd, Win32.HandleFlagInherit, Win32.HandleFlagInherit));
            }
        }

        public void CloseChildEnds()
        {
            StdinRead.Dispose();
            StdoutWrite.Dispose();
            StderrWrite.Dispose();
        }

        public void CloseAll()
        {
            CloseChildEnds();
            StdinWrite.Dispose();
            StdoutRead.Dispose();
            StderrRead.Dispose();
        }
    }
}
