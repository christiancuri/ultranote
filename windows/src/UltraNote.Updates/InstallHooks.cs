using Velopack;

namespace UltraNote.Updates;

/// <summary>
/// Setup.exe and the updater start the app with a hook argument and expect it to exit at once. Velopack itself creates and
/// removes the Start menu shortcut (<c>--shortcuts StartMenuRoot</c> in pack.sh), the entry in Settings › Apps and
/// <c>%LOCALAPPDATA%\UltraNote</c>. There is deliberately no uninstall step here: the notes and
/// <c>%LOCALAPPDATA%\UltraNote Data</c> belong to the user and stay.
/// </summary>
public static class InstallHooks
{
    /// <summary>
    /// The first line of a synchronous <c>Main</c>, before the single instance check, is <c>InstallHooks.Build().Run();</c>.
    /// <c>Run</c> does not return when the process was started for a hook. It is not called in here because vpk refuses to
    /// pack a program whose <c>Main</c> does not call it itself. A downloaded update is not applied here either: the user or
    /// a normal exit does that.
    /// </summary>
    public static VelopackApp Build() => VelopackApp.Build().SetAutoApplyOnStartup(false);
}
