using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Trash;

namespace UltraNote.App.Trash;

/// <summary>The deleted notes and folders: restore, delete for good, empty.</summary>
public sealed partial class TrashPane : UserControl
{
    /// <summary>For the row template, whose bindings only reach static members.</summary>
    private static Strings? _strings;

    internal TrashPane(TrashModel model, Strings strings)
    {
        Model = model;
        T = _strings = strings;
        InitializeComponent();
        model.PropertyChanged += OnModelPropertyChanged;
        strings.Changed += (_, _) =>
        {
            Bindings.Update();
            List.ItemsSource = null; // The rows' buttons read their texts again.
            List.ItemsSource = Model.Rows;
        };
        ShowEmptyState();
    }

    internal TrashModel Model { get; }

    internal Strings T { get; }

    public static string Glyph(bool isFolder) => isFolder ? "\uE8B7" : "\uE8A5";

    /// <param name="title">Not used: it only gives the binding something to follow.</param>
    public static string RestoreText(string title) => _strings?[StringKey.Restore] ?? "";

    /// <param name="title">See <see cref="RestoreText"/>.</param>
    public static string DeleteText(string title) => _strings?[StringKey.DeletePermanentlyMenu] ?? "";

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TrashModel.IsEmpty))
        {
            ShowEmptyState();
        }
    }

    private void ShowEmptyState()
    {
        EmptyState.Visibility = Model.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        List.Visibility = EmptyButton.Visibility = Model.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
    }
}
