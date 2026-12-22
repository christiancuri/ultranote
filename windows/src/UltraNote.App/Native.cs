using System.Runtime.InteropServices;

namespace UltraNote.App;

/// <summary>The few Win32 calls the app needs: bringing its window forward, and a window that is never shown.</summary>
internal static partial class Native
{
    private const uint WsPopup = 0x80000000;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExNoActivate = 0x08000000;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AllowSetForegroundWindow(uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowEx(
        uint extendedStyle, string className, string? title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyWindow(nint window);

    /// <summary>A top-level window that is never shown: a place for a web view to lay out and print.</summary>
    public static nint CreateHiddenWindow(int width, int height)
    {
        var window = CreateWindowEx(WsExToolWindow | WsExNoActivate, "Static", null, WsPopup, 0, 0, width, height, 0, 0, 0, 0);
        return window != 0 ? window : throw new System.ComponentModel.Win32Exception();
    }
}
