using System.ComponentModel;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using UltraNote.Desktop.Commands;
using UltraNote.Desktop.Editing;
using UltraNote.Desktop.Localization;
using Windows.System;
using Windows.UI.Core;

namespace UltraNote.App.Editing;

/// <summary>Find in note: searches while typing; Enter and Shift+Enter move, Esc goes back to the note.</summary>
public sealed partial class FindBar : UserControl
{
    internal FindBar(FindModel model, Strings strings)
    {
        Model = model;
        T = strings;
        InitializeComponent();
        ShowTexts();
        strings.Changed += (_, _) => ShowTexts();
        model.PropertyChanged += OnModelPropertyChanged;
        model.FocusRequested += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            Field.Focus(FocusState.Programmatic);
            Field.SelectAll();
        });
    }

    internal FindModel Model { get; }

    internal Strings T { get; }

    private void ShowTexts()
    {
        Bindings.Update();
        ToolTipService.SetToolTip(PreviousButton, ShortcutTable.ToolTip(StringKey.FindPrevious, AppCommand.FindPrevious, T));
        ToolTipService.SetToolTip(NextButton, ShortcutTable.ToolTip(StringKey.FindNext, AppCommand.FindNext, T));
        ToolTipService.SetToolTip(CloseButton, T.Format(StringKey.TooltipWithKeys, T[StringKey.Done], "Esc"));
        ShowResult();
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FindModel.ShowsNotFound))
        {
            ShowResult();
        }
    }

    private void ShowResult()
    {
        NotFound.Text = Model.ShowsNotFound ? T[StringKey.NotFound] : "";
        if (Model.ShowsNotFound)
        {
            FrameworkElementAutomationPeer.FromElement(NotFound)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e) => Model.Query = Field.Text;

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter:
                var isShift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
                _ = (isShift ? Model.PreviousCommand : Model.NextCommand).RunAsync();
                break;
            case VirtualKey.Escape:
                _ = Model.CloseCommand.RunAsync();
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}
