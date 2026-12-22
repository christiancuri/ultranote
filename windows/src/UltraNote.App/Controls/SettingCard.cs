using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace UltraNote.App.Controls;

/// <summary>One setting: title and explanation at the left, the control at the right. It also names the control.</summary>
[ContentProperty(Name = nameof(Setting))]
public sealed partial class SettingCard : Grid
{
    private readonly TextBlock _title = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _description = new() { Visibility = Visibility.Collapsed };
    private FrameworkElement? _setting;

    public SettingCard()
    {
        Style = (Style)Application.Current.Resources["SettingCardStyle"];
        _description.Style = (Style)Application.Current.Resources["SettingDescriptionStyle"];
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { _title, _description } });
    }

    public string Title
    {
        get => _title.Text;
        set
        {
            _title.Text = value ?? "";
            NameSetting();
        }
    }

    public string Description
    {
        get => _description.Text;
        set
        {
            _description.Text = value ?? "";
            _description.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
            NameSetting();
        }
    }

    public FrameworkElement? Setting
    {
        get => _setting;
        set
        {
            if (_setting is not null)
            {
                Children.Remove(_setting);
            }

            _setting = value;
            if (value is not null)
            {
                SetColumn(value, 1);
                value.VerticalAlignment = VerticalAlignment.Center;
                Children.Add(value);
                NameSetting();
            }
        }
    }

    private void NameSetting()
    {
        // A group of buttons names its own.
        if (_setting is Control control)
        {
            AutomationProperties.SetName(control, Title);
            AutomationProperties.SetHelpText(control, Description);
        }
    }
}
