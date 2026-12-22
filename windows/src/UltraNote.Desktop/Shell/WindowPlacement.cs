using System.Text.Json.Nodes;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Storage;

namespace UltraNote.Desktop.Shell;

/// <summary>A rectangle of the desktop, in physical pixels.</summary>
public readonly record struct ScreenRect(int X, int Y, int Width, int Height)
{
    public long OverlapWith(ScreenRect other)
    {
        long width = Math.Min((long)X + Width, (long)other.X + other.Width) - Math.Max(X, other.X);
        long height = Math.Min((long)Y + Height, (long)other.Y + other.Height) - Math.Max(Y, other.Y);
        return width > 0 && height > 0 ? width * height : 0;
    }
}

/// <summary>Where the window was, kept between runs.</summary>
/// <param name="Bounds">Of the window when it is not maximized.</param>
public sealed record WindowPlacement(ScreenRect Bounds, bool IsMaximized)
{
    /// <summary><c>null</c> on the first run, or when what is stored makes no sense.</summary>
    public static WindowPlacement? Load(SettingsStore settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.GetNumbers(SettingKeys.WindowBounds) is [var x, var y, var width, var height]
            && new[] { x, y, width, height }.All(number => Math.Abs(number) < 100_000) && width >= 1 && height >= 1
            ? new WindowPlacement(new ScreenRect((int)x, (int)y, (int)width, (int)height), settings.GetFlag(SettingKeys.WindowMaximized) ?? false)
            : null;
    }

    public void Save(SettingsStore settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Set(SettingKeys.WindowBounds, new JsonArray((double)Bounds.X, (double)Bounds.Y, (double)Bounds.Width, (double)Bounds.Height));
        settings.Set(SettingKeys.WindowMaximized, IsMaximized);
    }

    /// <summary>
    /// The bounds moved, and shrunk when needed, into the screen they overlap most; in the middle of the first one when that
    /// screen is gone.
    /// </summary>
    /// <param name="bounds">What is wanted.</param>
    /// <param name="workAreas">The screens without their taskbars, the main one first.</param>
    public static ScreenRect Fit(ScreenRect bounds, IReadOnlyList<ScreenRect> workAreas)
    {
        ArgumentNullException.ThrowIfNull(workAreas);
        if (workAreas.Count == 0)
        {
            return bounds;
        }
        var area = workAreas.MaxBy(bounds.OverlapWith);
        var (width, height) = (Math.Min(bounds.Width, area.Width), Math.Min(bounds.Height, area.Height));
        return bounds.OverlapWith(area) == 0
            ? new ScreenRect(area.X + ((area.Width - width) / 2), area.Y + ((area.Height - height) / 2), width, height)
            : new ScreenRect(
                Math.Clamp(bounds.X, area.X, area.X + area.Width - width), Math.Clamp(bounds.Y, area.Y, area.Y + area.Height - height), width, height);
    }
}
