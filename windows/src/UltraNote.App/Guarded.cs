namespace UltraNote.App;

/// <summary>Event handlers that wait for something. An exception out of an <c>async void</c> would end the app.</summary>
internal static class Guarded
{
    /// <summary>
    /// Runs the body of an event handler, whose synchronous part ends before this returns. A failure costs what the user just did,
    /// never the app: it goes to the crash log.
    /// </summary>
    public static async void Run(Func<Task> handler)
    {
        try
        {
            await handler();
        }
#pragma warning disable CA1031 // Any of them would end the process.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Program.ReportCrash(exception);
        }
    }
}
