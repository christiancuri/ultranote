using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.Web.WebView2.Core;
using UltraNote.Desktop.Localization;
using Windows.System.UserProfile;

namespace UltraNote.App.Editing;

/// <summary>
/// The editor's context menu: a native flyout with spelling suggestions and the editing commands of the browser's menu, and
/// none of the rest (reload, save as, print, share…).
/// </summary>
/// <param name="view">Where the menu opens.</param>
/// <param name="strings">The menu's texts.</param>
/// <param name="replaceSelection">Puts a suggestion in the place of the selected word.</param>
/// <param name="log">Debug only: hears of every item the browser offers.</param>
internal sealed class EditorContextMenu(
    WebView2 view, Strings strings, Func<string, Task> replaceSelection, Action<string>? log)
{
    public void Show(CoreWebView2ContextMenuRequestedEventArgs e) => Guarded.Run(async () =>
    {
        try
        {
            await ShowAsync(e);
        }
        catch (Exception exception) when (EditorPage.IsHostFailure(exception))
        {
            log?.Invoke($"context menu: {exception.Message}"); // The page crashed under the open menu.
        }
    });

    private async Task ShowAsync(CoreWebView2ContextMenuRequestedEventArgs e)
    {
        e.Handled = true;
        using var deferral = e.GetDeferral();
        var flyout = new MenuFlyout();
        await AddSpellingAsync(flyout, e);
        int? chosen = null;
        foreach (var item in e.MenuItems)
        {
            log?.Invoke($"context menu item: {item.Name} ({item.Kind}) \"{item.Label}\" {item.IsEnabled}");
            if (item.Kind == CoreWebView2ContextMenuItemKind.Separator)
            {
                AddSeparator(flyout);
            }
            else if (item.Kind == CoreWebView2ContextMenuItemKind.Command && Label(item.Name) is { } label)
            {
                var command = item.CommandId;
                var entry = new MenuFlyoutItem
                {
                    Text = label,
                    IsEnabled = item.IsEnabled,
                    KeyboardAcceleratorTextOverride = item.ShortcutKeyDescription,
                };
                entry.Click += (_, _) => chosen = command;
                flyout.Items.Add(entry);
            }
        }

        while (flyout.Items.Count > 0 && flyout.Items[^1] is MenuFlyoutSeparator)
        {
            flyout.Items.RemoveAt(flyout.Items.Count - 1);
        }

        if (flyout.Items.Count == 0 || view.XamlRoot is not { } root)
        {
            return;
        }

        var closed = new TaskCompletionSource();
        flyout.Closed += (_, _) => closed.SetResult();
        flyout.ShowAt(view, new FlyoutShowOptions
        {
            Position = new Windows.Foundation.Point(e.Location.X / root.RasterizationScale, e.Location.Y / root.RasterizationScale),
            ShowMode = FlyoutShowMode.Standard,
        });
        await closed.Task;
        // Click comes first. Reporting the command lets the browser run it, so paste keeps its own permissions and path.
        if (chosen is { } choice)
        {
            e.SelectedCommandId = choice;
        }
    }

    private static void AddSeparator(MenuFlyout flyout)
    {
        if (flyout.Items.Count > 0 && flyout.Items[^1] is not MenuFlyoutSeparator)
        {
            flyout.Items.Add(new MenuFlyoutSeparator());
        }
    }

    /// <summary>The browser selects an underlined word when it is clicked, and lists "spellcheck" items without a text.</summary>
    private async Task AddSpellingAsync(MenuFlyout flyout, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        if (!e.MenuItems.Any(item => item.Name == "spellcheck") || e.ContextMenuTarget.SelectionText.Trim() is not { Length: > 0 } word)
        {
            return;
        }

        try
        {
            var languages = GlobalizationPreferences.Languages;
            foreach (var suggestion in await SpellingSuggestions.ForAsync(word, languages))
            {
                var entry = new MenuFlyoutItem { Text = suggestion, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
                entry.Click += (_, _) => Guarded.Run(() => replaceSelection(suggestion));
                flyout.Items.Add(entry);
            }

            AddSeparator(flyout);
            var add = new MenuFlyoutItem { Text = strings[StringKey.AddToDictionary] };
            add.Click += (_, _) => Guarded.Run(() => SpellingSuggestions.AddAsync(word, languages));
            flyout.Items.Add(add);
            AddSeparator(flyout);
        }
        catch (COMException exception)
        {
            log?.Invoke($"spelling: {exception.Message}");
        }
#pragma warning disable CA1031 // A menu without suggestions is better than none.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Program.ReportCrash(exception);
        }
    }

    /// <summary>The kept commands, by the browser's own names.</summary>
    private string? Label(string name) => name switch
    {
        "undo" => strings[StringKey.Undo],
        "redo" => strings[StringKey.Redo],
        "cut" => strings[StringKey.Cut],
        "copy" => strings[StringKey.Copy],
        "copyLinkLocation" => strings[StringKey.CopyLink],
        "paste" => strings[StringKey.Paste],
        "pasteAndMatchStyle" => strings[StringKey.PastePlain],
        "selectAll" => strings[StringKey.SelectAll],
        _ => null,
    };
}
