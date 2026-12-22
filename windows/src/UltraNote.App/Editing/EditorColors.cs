using Microsoft.UI.Xaml;
using UltraNote.Bridge;
using Windows.UI;

namespace UltraNote.App.Editing;

/// <summary>
/// The page's background (<c>--background</c> in <c>Editor/src/styles/editor.css</c>), painted by the host before the page
/// is there so that nothing flashes white.
/// </summary>
public static class EditorColors
{
    public static readonly Color Light = Color.FromArgb(255, 0xFF, 0xFF, 0xFF);
    public static readonly Color Dark = Color.FromArgb(255, 0x1E, 0x1E, 0x20);

    /// <summary>What <see cref="EditorTheme.System"/> means right now, from the element's own theme otherwise.</summary>
    public static bool IsDark(EditorTheme theme, FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return theme == EditorTheme.Dark || (theme == EditorTheme.System && element.ActualTheme == ElementTheme.Dark);
    }

    public static ElementTheme ToElementTheme(this EditorTheme theme) => theme switch
    {
        EditorTheme.Light => ElementTheme.Light,
        EditorTheme.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };
}
