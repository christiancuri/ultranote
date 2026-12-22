using System.Runtime.InteropServices;

namespace UltraNote.App;

// Messages of the main window that WinUI does not hand over, and its scale.
internal static partial class Native
{
    public const uint WmQueryEndSession = 0x0011;
    public const uint WmEndSession = 0x0016;

    public delegate nint SubclassProc(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(nint window);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowSubclass(nint window, SubclassProc procedure, nuint id, nuint data);

    [LibraryImport("comctl32.dll")]
    public static partial nint DefSubclassProc(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    public static partial nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    /// <summary>What Windows shows for an app that holds up signing out.</summary>
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShutdownBlockReasonCreate(nint window, string reason);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShutdownBlockReasonDestroy(nint window);

    /// <summary>
    /// Handles this thread's messages, the dispatcher's work among them, until something is done or time is up. The dispatcher's
    /// own nested loop is no use here: inside a message sent by another process, nothing ends it.
    /// </summary>
    public static void PumpMessages(Func<bool> until, TimeSpan timeout)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!until() && clock.Elapsed < timeout)
        {
            _ = MsgWaitForMultipleObjectsEx(0, 0, 50, AllInput, InputAvailable);
            while (!until() && clock.Elapsed < timeout && PeekMessage(out var message, 0, 0, 0, Remove))
            {
                _ = TranslateMessage(in message);
                _ = DispatchMessage(in message);
            }
        }
    }

    private const uint AllInput = 0x04FF;
    private const uint InputAvailable = 0x0004;
    private const uint Remove = 0x0001;

    [LibraryImport("user32.dll")]
    private static partial uint MsgWaitForMultipleObjectsEx(uint count, nint handles, uint milliseconds, uint wakeMask, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessage(out Message message, nint window, uint first, uint last, uint remove);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(in Message message);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static partial nint DispatchMessage(in Message message);

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
    }
}
