using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using UltraNote.App.Controls;
using UltraNote.Desktop.Sidebar;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.App.Shell;

/// <summary>
/// Shows the models' questions one at a time: a window can only have one <see cref="ContentDialog"/> open, and a second one
/// throws. The others wait for their turn, and one whose question went away meanwhile is not shown.
/// </summary>
/// <param name="root">The element whose window, theme and language the dialogs take.</param>
internal sealed class DialogHost(FrameworkElement root)
{
    private Task _last = Task.CompletedTask;
    private (DialogModel Model, ContentDialog Dialog)? _shown;

    /// <summary>The user accepted a question, and what it asked for is done.</summary>
    public event Action<DialogModel>? Accepted;

    public bool IsOpen => _shown is not null;

    /// <summary>The dialog on screen, for the self-test.</summary>
    internal ContentDialog? Current => _shown?.Dialog;

    /// <summary>Follows a model's <c>Dialog</c> property.</summary>
    /// <param name="owner">The model with the property.</param>
    /// <param name="property">Its name.</param>
    /// <param name="get">Reads it.</param>
    /// <param name="cancel">Sets it to null.</param>
    public void Follow(INotifyPropertyChanged owner, string property, Func<DialogModel?> get, Action cancel) => owner.PropertyChanged += (_, e) =>
    {
        if (e.PropertyName != property)
        {
            return;
        }

        var model = get();
        if (_shown is { } shown && !ReferenceEquals(shown.Model, model))
        {
            shown.Dialog.Hide();
        }

        if (model is not null)
        {
            _ = ShowNextAsync(model, () => ReferenceEquals(get(), model), cancel);
        }
    };

    /// <summary>Asks one question in place of the one on screen, if any. Returns whether the user accepted.</summary>
    public Task<bool> AskNowAsync(DialogModel model)
    {
        _shown?.Dialog.Hide();
        return ShowNextAsync(model, () => true, () => { });
    }

    private async Task<bool> ShowNextAsync(DialogModel model, Func<bool> isCurrent, Action cancel)
    {
        var turn = new TaskCompletionSource();
        var previous = _last;
        _last = turn.Task;
        await previous;
        try
        {
            if (!isCurrent() || root.XamlRoot is null)
            {
                return false;
            }

            var dialog = Create(model);
            void OnChanged(object? sender, PropertyChangedEventArgs e) => dialog.IsPrimaryButtonEnabled = model.CanAccept;
            model.PropertyChanged += OnChanged;
            ContentDialogResult result;
            try
            {
                _shown = (model, dialog);
                result = await dialog.ShowAsync();
            }
            finally
            {
                _shown = null;
                model.PropertyChanged -= OnChanged;
            }

            if (result != ContentDialogResult.Primary)
            {
                if (isCurrent())
                {
                    cancel();
                }

                return false;
            }
        }
        finally
        {
            turn.SetResult();
        }

        await model.AcceptAsync();
        Accepted?.Invoke(model);
        return true;
    }

    private ContentDialog Create(DialogModel model)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root.XamlRoot,
            RequestedTheme = root.ActualTheme,
            Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
            // A long note title must not push the buttons away.
            Title = new TextBlock { Text = model.Title, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis },
            PrimaryButtonText = model.AcceptText,
            CloseButtonText = model.CancelText,
            IsPrimaryButtonEnabled = model.CanAccept,
            DefaultButton = model is ConfirmationModel ? ContentDialogButton.Close : ContentDialogButton.Primary,
            Content = model switch
            {
                ConfirmationModel confirmation => new TextBlock { Text = confirmation.Text, TextWrapping = TextWrapping.Wrap },
                FolderNameModel folder => FolderName(folder),
                TagEditorModel tags => TagEditor(tags),
                _ => null,
            },
        };
        AutomationProperties.SetName(dialog, model.Title);
        return dialog;
    }

    private static TextBox FolderName(FolderNameModel model)
    {
        var box = new TextBox { Header = model.Label, Text = model.Name, MaxLength = 200 };
        AutomationProperties.SetAutomationId(box, "FolderName");
        box.TextChanged += (_, _) => model.Name = box.Text;
        box.Loaded += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        return box;
    }

    private static StackPanel TagEditor(TagEditorModel model)
    {
        var box = new TextBox { Header = model.Label, PlaceholderText = model.Placeholder, Text = model.Text, Description = model.Help };
        AutomationProperties.SetAutomationId(box, "TagText");
        var suggestions = new WrapPanel { Spacing = 6 };
        var title = new TextBlock
        {
            Text = model.SuggestionsLabel,
            Margin = new Thickness(0, 16, 0, 8),
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
        };
        var scroller = new ScrollViewer { Content = suggestions, MaxHeight = 140 };
        box.TextChanged += (_, _) => model.Text = box.Text;
        box.Loaded += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.Select(box.Text.Length, 0);
        };
        ShowSuggestions();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TagEditorModel.Suggestions))
            {
                ShowSuggestions();
            }
        };
        return new StackPanel { MinWidth = 320, Children = { box, title, scroller } };

        void ShowSuggestions()
        {
            suggestions.Children.Clear();
            foreach (var tag in model.Suggestions)
            {
                var button = new Button { Content = tag, Padding = new Thickness(10, 3, 10, 4), CornerRadius = new CornerRadius(12) };
                button.Click += (_, _) =>
                {
                    model.Add(tag);
                    box.Text = model.Text;
                    box.Focus(FocusState.Programmatic);
                    box.Select(box.Text.Length, 0);
                };
                suggestions.Children.Add(button);
            }

            title.Visibility = scroller.Visibility = suggestions.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
