using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using UltraNote.Desktop.Diagnostics;
using UltraNote.Desktop.Launch;

namespace UltraNote.App;

/// <summary>
/// Entry point. Single instance per user and data folder: a second launch hands its activation to the running instance and
/// exits. A crash writes a report without personal data to the <c>logs</c> folder of the app data.
/// </summary>
public static class Program
{
    /// <summary>AppInstance keys are per user, so two users on the same machine each get their own instance.</summary>
    private const string InstanceKey = "dev.christiancuri.ultranote.main";

    private static AppPaths _paths = AppPaths.ForCurrentUser();

    [STAThread]
    private static int Main(string[] args)
    {
        // First: started for an install or update hook, the process ends here.
        UltraNote.Updates.InstallHooks.Build().Run();
        var options = LaunchOptions.Parse(args);
        if ((options.DataDirectory ?? SelfTestData(options)) is { } data)
        {
            _paths = new AppPaths(data);
        }

        InstallCrashHandlers();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        // A self-test never hands over to a running app, nor takes its launches.
        if (options.SelfTestDirectory is null && !BecomeTheInstance(options))
        {
            return 0;
        }

        Application.Start(callback =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App(options, _paths);
            GC.KeepAlive(callback);
        });
        return Environment.ExitCode;
    }

    internal static void ReportCrash(Exception? exception)
    {
        if (exception is null)
        {
            return;
        }

        var version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "unknown";
        _ = CrashLog.Write(_paths.Logs, exception, version, DateTimeOffset.UtcNow);
    }

    /// <summary>A self-test never writes to the user's settings.</summary>
    private static string? SelfTestData(LaunchOptions options) =>
        options.SelfTestDirectory is { } directory ? Path.Combine(directory, "data") : null;

    private static bool BecomeTheInstance(LaunchOptions options)
    {
        var instance = AppInstance.FindOrRegisterForKey(Key(options.DataDirectory));
        if (instance.IsCurrent)
        {
            instance.Activated += (_, _) => App.Current?.BringToFront();
            return true;
        }

        // Only the running instance may take the foreground when it handles this launch.
        _ = Native.AllowSetForegroundWindow(instance.ProcessId);
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        // Redirect off the STA thread: waiting on it here would block the COM call it needs.
        Task.Run(() => instance.RedirectActivationToAsync(activation).AsTask()).Wait();
        return false;
    }

    /// <summary>A test with its own data folder runs beside the user's app.</summary>
    private static string Key(string? dataDirectory) => dataDirectory is null
        ? InstanceKey
        : InstanceKey + "." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataDirectory.ToUpperInvariant())))[..16];

    private static void InstallCrashHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportCrash(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ReportCrash(e.Exception);
            e.SetObserved();
        };
    }
}
