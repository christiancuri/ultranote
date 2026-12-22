using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UltraNote.Desktop;
using UltraNote.Desktop.Commands;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.App.Commands;

/// <summary>Native menus for the app's commands and for the menus the models describe.</summary>
internal static class CommandMenus
{
    private static readonly AppCommand[] Exports =
    [
        AppCommand.ExportPaginatedPdf, AppCommand.ExportContinuousPdf, AppCommand.ExportPng, AppCommand.ExportText, AppCommand.ExportMarkdown,
    ];

    /// <summary>Every command of the app with its keys.</summary>
    public static MenuFlyout ForApp(AppModel app, Action showAbout, Action exit)
    {
        var menu = new MenuFlyout();
        Add(menu.Items, app, AppCommand.NewNote, AppCommand.NewFolder);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Submenu(app, StringKey.Edit, "\uE70F",
            [AppCommand.Undo, AppCommand.Redo], [AppCommand.CopyMarkdown], [AppCommand.Find, AppCommand.FindNext, AppCommand.FindPrevious]));
        menu.Items.Add(Submenu(app, StringKey.Format, "\uE8D2",
            [AppCommand.Bold, AppCommand.Italic, AppCommand.Strikethrough, AppCommand.InlineCode, AppCommand.Link],
            [AppCommand.BodyText, AppCommand.Heading1, AppCommand.Heading2, AppCommand.Heading3],
            [AppCommand.BulletedList, AppCommand.NumberedList, AppCommand.TodoList],
            [AppCommand.CodeBlock, AppCommand.Quote]));
        menu.Items.Add(Submenu(app, StringKey.Insert, "\uE710",
            [AppCommand.Image, AppCommand.Table, AppCommand.MermaidDiagram, AppCommand.Divider]));
        if (app.IsAIAvailable)
        {
            Add(menu.Items, app, AppCommand.AskAI);
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Submenu(app, StringKey.Export, "\uEDE1", Exports));
        Add(menu.Items, app, AppCommand.Print);
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu.Items, app, AppCommand.RenameFolder, AppCommand.MoveToTrash, AppCommand.ShowTrash);
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu.Items, app, AppCommand.Settings);
        menu.Items.Add(Item(app.Strings[StringKey.AboutUltraNote], showAbout));
        menu.Items.Add(Item(app.Strings[StringKey.Exit], exit));
        return menu;
    }

    public static MenuFlyout Export(AppModel app)
    {
        var menu = new MenuFlyout();
        Add(menu.Items, app, Exports);
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu.Items, app, AppCommand.Print, AppCommand.CopyMarkdown);
        return menu;
    }

    public static MenuFlyout From(IReadOnlyList<MenuEntry> entries)
    {
        var menu = new MenuFlyout();
        AddEntries(menu.Items, entries);
        return menu;
    }

    private static void AddEntries(IList<MenuFlyoutItemBase> items, IReadOnlyList<MenuEntry> entries)
    {
        foreach (var entry in entries)
        {
            if (entry.IsSeparator)
            {
                items.Add(new MenuFlyoutSeparator());
            }
            else if (entry.Children.Count > 0)
            {
                var submenu = new MenuFlyoutSubItem { Text = entry.Text, IsEnabled = entry.IsEnabled };
                AddEntries(submenu.Items, entry.Children);
                items.Add(submenu);
            }
            else
            {
                items.Add(new MenuFlyoutItem { Text = entry.Text, Command = entry.Command, KeyboardAcceleratorTextOverride = entry.Keys ?? "" });
            }
        }
    }

    private static MenuFlyoutSubItem Submenu(AppModel app, StringKey text, string glyph, params AppCommand[][] groups)
    {
        var submenu = new MenuFlyoutSubItem { Text = app.Strings[text], Icon = new FontIcon { Glyph = glyph } };
        foreach (var group in groups)
        {
            if (submenu.Items.Count > 0)
            {
                submenu.Items.Add(new MenuFlyoutSeparator());
            }

            Add(submenu.Items, app, group);
        }

        return submenu;
    }

    private static void Add(IList<MenuFlyoutItemBase> items, AppModel app, params AppCommand[] commands)
    {
        foreach (var command in commands)
        {
            var item = new MenuFlyoutItem
            {
                Text = app.Commands.TextOf(command),
                Command = app.Commands[command],
                KeyboardAcceleratorTextOverride = ShortcutTable.KeysOf(command) ?? "",
            };
            if (Glyph(command) is { } glyph)
            {
                item.Icon = new FontIcon { Glyph = glyph };
            }

            items.Add(item);
        }
    }

    private static MenuFlyoutItem Item(string text, Action action)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>Icons for the first level only, where they help to find a line.</summary>
    private static string? Glyph(AppCommand command) => command switch
    {
        AppCommand.NewNote => "\uE8A5",
        AppCommand.NewFolder => "\uE8F4",
        AppCommand.Print => "\uE749",
        AppCommand.Settings => "\uE713",
        AppCommand.ShowTrash => "\uE74D",
        AppCommand.AskAI => "\uE945",
        _ => null,
    };
}
