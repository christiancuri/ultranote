using UltraNote.Desktop.Commands;
using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests;

public sealed class ShortcutTests
{
    /// <summary>
    /// The keymap of the editor on Windows: ProseMirror's and TipTap's (StarterKit, lists, code block) and the ones in
    /// <c>Editor/src</c>. Ctrl+Alt ones are left out: the table has none.
    /// </summary>
    private static readonly string[] EditorKeys =
    [
        "Ctrl+A", "Ctrl+B", "Ctrl+I", "Ctrl+U", "Ctrl+E", "Ctrl+K", "Ctrl+Z", "Ctrl+Y", "Ctrl+Shift+Z", "Ctrl+Shift+S", "Ctrl+Shift+B",
        "Ctrl+Shift+7", "Ctrl+Shift+8", "Ctrl+Shift+9", "Ctrl+Enter", "Shift+Enter", "Shift+Tab", "Ctrl+Backspace", "Ctrl+Delete", "Tab",
        "Enter", "Escape", "Backspace", "Delete", "Ctrl+C", "Ctrl+X", "Ctrl+V", "Ctrl+Shift+V",
    ];

    [Fact]
    public void No_key_has_two_meanings()
    {
        var keys = ShortcutTable.All.SelectMany(shortcut => shortcut.Keys).Select(key => key.ToString()).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.Equal(ShortcutTable.All.Count, ShortcutTable.All.Select(shortcut => shortcut.Command).Distinct().Count());
    }

    [Fact]
    public void The_app_takes_no_key_of_the_editor_and_knows_the_ones_it_shows()
    {
        foreach (var shortcut in ShortcutTable.All)
        {
            foreach (var key in shortcut.Keys.Select(key => key.ToString()))
            {
                switch (shortcut.Owner)
                {
                    case ShortcutOwner.App:
                        Assert.DoesNotContain(key, EditorKeys);
                        break;
                    case ShortcutOwner.Editor:
                        Assert.Contains(key, EditorKeys);
                        break;
                }
            }
        }
    }

    [Fact]
    public void Every_command_has_a_text_and_an_action() => TestApp.Run(app => app.Write("A.md", "A\n"), async app =>
    {
        foreach (var command in Enum.GetValues<AppCommand>())
        {
            Assert.NotEmpty(app.Model.Commands.TextOf(command));
            Assert.NotNull(app.Model.Commands[command]);
        }
        await app.Model.Commands[AppCommand.CodeBlock].RunAsync();
        Assert.Equal(["codeBlock"], app.Editor.Commands);
        Assert.Equal(1, app.Editor.FocusCount);

        app.Editor.IsBroken = true;
        await app.Model.Commands[AppCommand.Bold].RunAsync(); // Never throws.

        await app.Model.Commands[AppCommand.Settings].RunAsync();
        Assert.Equal(AppPage.Settings, app.Model.Page);
    });

    [Fact]
    public void Commands_follow_the_selection() => TestApp.Run(_ => { }, async app =>
    {
        var commands = app.Model.Commands;
        var changes = 0;
        commands[AppCommand.Bold].CanExecuteChanged += (_, _) => changes++;
        Assert.True(commands[AppCommand.NewNote].CanRun);
        Assert.False(commands[AppCommand.Bold].CanRun);
        Assert.False(commands[AppCommand.MoveToTrash].CanRun);
        Assert.False(commands[AppCommand.Print].CanRun);

        await commands[AppCommand.NewNote].RunAsync();
        Assert.True(changes > 0);
        Assert.True(commands[AppCommand.Bold].CanRun);
        Assert.True(commands[AppCommand.Print].CanRun);
        Assert.False(commands[AppCommand.RenameFolder].CanRun);
    });

    [Fact]
    public void The_page_hands_over_every_key_of_the_app_and_no_AltGr()
    {
        var keys = ShortcutTable.ForPage;
        Assert.Contains(new Bridge.AppShortcut("NewFolder", "n", Ctrl: true, Shift: true), keys);
        Assert.Contains(new Bridge.AppShortcut("FindNext", "F3"), keys);
        Assert.DoesNotContain(keys, key => key.Alt || key.Id is "Bold" or "MoveToTrash");
        Assert.All(keys, key => Assert.True(Enum.TryParse<AppCommand>(key.Id, out _)));
    }

    [Fact]
    public void Tooltips_show_the_keys() => Assert.Equal(
        "New note (Ctrl+N)",
        ShortcutTable.ToolTip(Localization.StringKey.NewNote, AppCommand.NewNote, new Localization.Strings(Localization.LanguageChoice.English)));
}
