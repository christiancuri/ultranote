using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using UltraNote.Desktop;
using UltraNote.Desktop.Commands;
using Windows.System;

namespace UltraNote.App;

// Menus and keys.
public sealed partial class MainWindow
{
    /// <summary>Made when it opens: its lines depend on the settings and the language.</summary>
    private static MenuFlyout LazyMenu(Func<MenuFlyout> make)
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            var made = make();
            while (made.Items.Count > 0)
            {
                var item = made.Items[0];
                made.Items.RemoveAt(0);
                menu.Items.Add(item);
            }
        };
        return menu;
    }

    private void AddAccelerators()
    {
        foreach (var shortcut in ShortcutTable.All.Where(shortcut => shortcut.Owner == ShortcutOwner.App))
        {
            foreach (var keys in shortcut.Keys)
            {
                Add(KeyOf(keys.Key), ModifiersOf(keys), () => RunShortcut(shortcut.Command));
            }
        }

        Add(VirtualKey.F6, VirtualKeyModifiers.None, SwitchPane);
        Add(VirtualKey.Left, VirtualKeyModifiers.Menu, GoBack);
        Add(VirtualKey.Escape, VirtualKeyModifiers.None, GoBack);

        void Add(VirtualKey key, VirtualKeyModifiers modifiers, Func<bool> run)
        {
            var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
            accelerator.Invoked += (_, e) => e.Handled = !_dialogs.IsOpen && run();
            Root.KeyboardAccelerators.Add(accelerator);
        }
    }

    private static VirtualKey KeyOf(string key) => key switch
    {
        "," => (VirtualKey)0xBC, // VK_OEM_COMMA
        "F3" => VirtualKey.F3,
        [>= 'A' and <= 'Z' or >= '0' and <= '9'] => (VirtualKey)key[0],
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Add this key."),
    };

    private static VirtualKeyModifiers ModifiersOf(KeyChord keys) =>
        (keys.Ctrl ? VirtualKeyModifiers.Control : 0) | (keys.Shift ? VirtualKeyModifiers.Shift : 0);

    private bool RunShortcut(AppCommand command)
    {
        // Formatting belongs to the note: not while a search or a folder name is typed.
        if (command is AppCommand.BodyText or AppCommand.Heading1 or AppCommand.Heading2 or AppCommand.Heading3 or AppCommand.CodeBlock
            && FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox)
        {
            return false;
        }

        _ = _model.Commands[command].RunAsync();
        return true;
    }

    /// <summary>A shortcut pressed while the page has the focus.</summary>
    private void OnPageShortcut(string id)
    {
        if (_dialogs.IsOpen)
        {
            return;
        }

        if (id == SwitchPaneId)
        {
            SwitchPane();
        }
        else if (Enum.TryParse<AppCommand>(id, out var command))
        {
            _ = _model.Commands[command].RunAsync();
        }
    }

    /// <summary>F6: from the note to the list and back. In the note, Tab belongs to the text.</summary>
    private bool SwitchPane()
    {
        if (IsFocusIn(_sidebar) && _model.Page == AppPage.Note)
        {
            _ = _editor.FocusAsync();
        }
        else
        {
            Split.IsPaneOpen = true;
            _sidebar.FocusList();
        }

        return true;
    }

    private bool IsFocusIn(DependencyObject ancestor)
    {
        for (var element = FocusManager.GetFocusedElement(Root.XamlRoot) as DependencyObject; element is not null;
            element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private bool GoBack()
    {
        if (_model.Page == AppPage.Note)
        {
            return false;
        }

        _model.ShowNote();
        _ = _editor.FocusAsync();
        return true;
    }

    private void OnBackRequested(TitleBar sender, object args) => GoBack();
}
