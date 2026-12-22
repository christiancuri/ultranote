using Microsoft.UI.Xaml;

namespace UltraNote.App.Sidebar;

/// <summary>Functions of the row template's bindings.</summary>
public static class RowLook
{
    private const double IndentPerLevel = 16;

    /// <summary>Deeper levels stop moving right: a title must keep some room.</summary>
    private const int MaxIndentedLevels = 8;

    public static Thickness Indent(int depth) => new(Math.Min(depth, MaxIndentedLevels) * IndentPerLevel, 0, 0, 0);

    public static string Chevron(bool isExpanded) => isExpanded ? "\uE70D" : "\uE76C";

    public static string Folder(bool isExpanded) => isExpanded ? "\uE838" : "\uE8B7";

    public static string Tags(IReadOnlyList<string> tags) => string.Join("  ", (tags ?? []).Select(tag => "#" + tag));

    public static Visibility VisibleUnless(bool isHidden) => isHidden ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility VisibleIfAny(string text) => VisibleUnless(string.IsNullOrEmpty(text));

    public static Visibility VisibleIfTags(IReadOnlyList<string> tags) => VisibleUnless(tags is not { Count: > 0 });
}
