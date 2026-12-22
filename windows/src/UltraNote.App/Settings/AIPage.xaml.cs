using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using UltraNote.Desktop.AI;
using UltraNote.Desktop.Localization;
using Windows.System;

namespace UltraNote.App.Settings;

/// <summary>Settings › AI: which CLI answers, whether it can, and how.</summary>
public sealed partial class AIPage : UserControl
{
    private bool _isShown;

    internal AIPage(AISettingsModel model, Strings strings)
    {
        Model = model;
        T = strings;
        InitializeComponent();
        strings.Changed += (_, _) => Bindings.Update();
        model.PropertyChanged += OnModelPropertyChanged;
    }

    internal AISettingsModel Model { get; }

    internal Strings T { get; }

    /// <summary>Showing the page checks the CLI; leaving it stores a path still being typed.</summary>
    internal bool IsShown
    {
        get => _isShown;
        set
        {
            if (_isShown == value)
            {
                return;
            }

            _isShown = value;
            if (value)
            {
                _ = Model.OpenAsync();
            }
            else
            {
                Model.Close();
            }
        }
    }

    public static Visibility IsFine(AIStatusKind kind) => kind == AIStatusKind.Fine ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility IsProblem(AIStatusKind kind) => kind == AIStatusKind.Problem ? Visibility.Visible : Visibility.Collapsed;

    internal string ModelText(bool isLoading, bool isError, string? description) =>
        isLoading ? T[StringKey.AILoadingModels] : isError ? T[StringKey.AIModelListUnreadable] : description ?? "";

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AISettingsModel.StatusText) && _isShown)
        {
            FrameworkElementAutomationPeer.FromElement(StatusLine)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    private void OnPathKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            PathOf(sender).Commit();
            e.Handled = true;
        }
    }

    private void OnPathLostFocus(object sender, RoutedEventArgs e) => PathOf(sender).Commit();

    private AIPathModel PathOf(object box) => (string)((TextBox)box).Tag == "codex" ? Model.CodexPath : Model.ClaudePath;
}
