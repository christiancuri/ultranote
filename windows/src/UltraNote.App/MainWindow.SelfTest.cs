namespace UltraNote.App;

// `--self-test`: only in Debug builds; a Release build closes at once with an error.
public sealed partial class MainWindow
{
#if DEBUG
    private async Task RunSelfTestAsync(string directory)
    {
        var isFine = false;
        try
        {
            isFine = await new SelfTest.SelfTestRunner(directory, this, _app).RunAsync();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Program.ReportCrash(exception);
        }

        Environment.ExitCode = isFine ? 0 : 1;
        ReleaseAndClose();
    }
#else
    private Task RunSelfTestAsync(string directory)
    {
        Environment.ExitCode = 1;
        ReleaseAndClose();
        return Task.CompletedTask;
    }
#endif
}
