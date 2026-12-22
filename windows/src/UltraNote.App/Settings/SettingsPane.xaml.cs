using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using UltraNote.Bridge;
using UltraNote.Desktop;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Updating;

namespace UltraNote.App.Settings;

/// <summary>Settings: General, AI and About. Every change applies at once.</summary>
public sealed partial class SettingsPane : UserControl
{
    private readonly AppModel _app;
    private readonly AIPage? _aiPage;
    private bool _isFilling;
    private bool _isShown;

    internal SettingsPane(AppModel app)
    {
        _app = app;
        InitializeComponent();
        if (app.AI is { } ai)
        {
            AIScroller.Content = _aiPage = new AIPage(ai.Settings, app.Strings);
        }
        else
        {
            Tabs.Items.Remove(AITab);
        }

        FillBoxes();
        ShowTab();
        app.PropertyChanged += OnAppPropertyChanged;
        app.Strings.Changed += (_, _) =>
        {
            Bindings.Update();
            FillBoxes();
        };
        Updates.PropertyChanged += (_, _) => AnnounceUpdate();
    }

    internal Strings T => _app.Strings;

    internal SettingsModel Model => _app.Settings;

    internal UpdatesModel Updates => _app.Updates;

    /// <summary>The window shows the pane, or something else.</summary>
    internal bool IsShown
    {
        get => _isShown;
        set
        {
            if (_isShown != value)
            {
                _isShown = value;
                ShowTab();
            }
        }
    }

    public static Visibility Not(bool isHidden) => isHidden ? Visibility.Collapsed : Visibility.Visible;

    internal void FocusTabs() => (Tabs.SelectedItem ?? GeneralTab).Focus(FocusState.Programmatic);

    private void OnAppPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppModel.SettingsTab))
        {
            ShowTab();
        }
    }

    private void OnTabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem is { } item)
        {
            _app.SettingsTab = ReferenceEquals(item, AITab) ? SettingsTab.AI : ReferenceEquals(item, AboutTab) ? SettingsTab.About : SettingsTab.General;
        }
    }

    private void ShowTab()
    {
        var tab = _app.SettingsTab == SettingsTab.AI && _aiPage is null ? SettingsTab.General : _app.SettingsTab;
        Tabs.SelectedItem = tab switch { SettingsTab.AI => AITab, SettingsTab.About => AboutTab, _ => GeneralTab };
        GeneralPage.Visibility = Not(tab != SettingsTab.General);
        AIScroller.Visibility = Not(tab != SettingsTab.AI);
        AboutPage.Visibility = Not(tab != SettingsTab.About);
        if (_aiPage is not null)
        {
            _aiPage.IsShown = _isShown && tab == SettingsTab.AI;
        }
    }

    // The boxes hold generic records, which a two-way binding cannot name.

    private void FillBoxes()
    {
        _isFilling = true;
        Fill(ThemeBox, Model.Themes, Model.Theme);
        Fill(LanguageBox, Model.Languages, Model.Language);
        Fill(RetentionBox, Model.TrashRetentions, Model.TrashRetentionDays);
        _isFilling = false;

        static void Fill<T>(ComboBox box, IReadOnlyList<Choice<T>> choices, T value)
        {
            box.ItemsSource = choices;
            box.SelectedIndex = choices.ToList().FindIndex(choice => EqualityComparer<T>.Default.Equals(choice.Value, value));
        }
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e) => Take<EditorTheme>(ThemeBox, value => Model.Theme = value);

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e) => Take<LanguageChoice>(LanguageBox, value => Model.Language = value);

    private void OnRetentionChanged(object sender, SelectionChangedEventArgs e) => Take<int?>(RetentionBox, value => Model.TrashRetentionDays = value);

    private void Take<T>(ComboBox box, Action<T> set)
    {
        if (!_isFilling && box.SelectedItem is Choice<T> choice)
        {
            // Later: a new language fills the box again, which it does not like in the middle of its own event.
            DispatcherQueue.TryEnqueue(() => set(choice.Value));
        }
    }

    private void AnnounceUpdate()
    {
        if (_isShown && !Updates.IsDownloading)
        {
            FrameworkElementAutomationPeer.FromElement(UpdateText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
