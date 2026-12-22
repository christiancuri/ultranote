using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using UltraNote.App.Commands;
using UltraNote.Desktop;
using UltraNote.Desktop.Commands;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Sidebar;
using UltraNote.Desktop.Trash;
using UltraNote.Desktop.ViewModels;
using Windows.System;

namespace UltraNote.App.Sidebar;

/// <summary>New note, search, tag filter, the tree and the Trash button.</summary>
public sealed partial class SidebarPane : UserControl
{
    private readonly AppModel _app;
    private readonly SidebarModel _model;
    private bool _isFollowingModel;

    internal SidebarPane(AppModel app)
    {
        _app = app;
        _model = app.Sidebar;
        InitializeComponent();
        List.Model = _model;
        List.Strings = app.Strings;
        List.ItemsSource = _model.Rows;
        List.ContainerContentChanging += (_, e) => e.ItemContainer.IsTabStop = true;
        _model.PropertyChanged += OnModelPropertyChanged;
        _model.Rows.CollectionChanged += (_, _) => DispatcherQueue.TryEnqueue(ShowSelection); // Moving a row drops its selection.
        _model.Tags.CollectionChanged += (_, _) => ShowTags();
        app.Trash.PropertyChanged += OnTrashPropertyChanged;
        app.Strings.Changed += (_, _) => ShowTexts();
        ShowTexts();
        ShowTags();
        ShowEmptyState();
    }

    /// <summary>A note was opened with a click or Enter: a sidebar that covers the note can go away.</summary>
    public event EventHandler? NoteOpened;

    internal Strings T => _app.Strings;

    internal UiCommand NewNote => _app.Commands[AppCommand.NewNote];

    internal UiCommand NewFolder => _app.Commands[AppCommand.NewFolder];

    internal UiCommand ShowTrash => _app.Commands[AppCommand.ShowTrash];

    internal UiCommand ShowSettings => _app.Commands[AppCommand.Settings];

    /// <summary>Puts the keyboard on the selected row.</summary>
    internal void FocusList()
    {
        if (List.SelectedItem is { } row && List.ContainerFromItem(row) is Control container)
        {
            container.Focus(FocusState.Programmatic);
        }
        else
        {
            List.Focus(FocusState.Programmatic);
        }
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SidebarModel.SelectedRow):
                ShowSelection();
                break;
            case nameof(SidebarModel.EmptyTitle) or nameof(SidebarModel.EmptyText):
                ShowEmptyState();
                break;
            case nameof(SidebarModel.Query):
                if (SearchBox.Text != _model.Query)
                {
                    SearchBox.Text = _model.Query;
                }

                break;
            case nameof(SidebarModel.TagFilter):
                ShowTags();
                break;
        }
    }

    private void OnTrashPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TrashModel.ButtonText))
        {
            ShowTrashText();
        }
    }

    private void ShowTexts()
    {
        Bindings.Update();
        ToolTipService.SetToolTip(NewNoteButton, ShortcutTable.ToolTip(StringKey.NewNote, AppCommand.NewNote, T));
        ToolTipService.SetToolTip(NewFolderButton, ShortcutTable.ToolTip(StringKey.NewFolder, AppCommand.NewFolder, T));
        ToolTipService.SetToolTip(SettingsButton, ShortcutTable.ToolTip(StringKey.Settings, AppCommand.Settings, T));
        ShowTrashText();
        ShowTags();
    }

    private void ShowTrashText()
    {
        TrashText.Text = _app.Trash.ButtonText;
        AutomationProperties.SetName(TrashButton, _app.Trash.ButtonText);
    }

    private void ShowEmptyState()
    {
        EmptyTitle.Text = _model.EmptyTitle ?? "";
        EmptyText.Text = _model.EmptyText ?? "";
        EmptyState.Visibility = _model.EmptyTitle is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // Tags

    private void ShowTags()
    {
        TagsButton.Visibility = _model.Tags.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FilterBar.Visibility = _model.TagFilter is null ? Visibility.Collapsed : Visibility.Visible;
        FilterText.Text = _model.TagFilter is { } tag ? "#" + tag : "";
    }

    private void OnTagsMenuOpening(object? sender, object e)
    {
        TagsMenu.Items.Clear();
        foreach (var row in _model.Tags)
        {
            var item = new ToggleMenuFlyoutItem { Text = row.Tag, IsChecked = row.IsActive };
            item.Click += (_, _) => _model.ToggleTag(row.Tag);
            TagsMenu.Items.Add(item);
        }
    }

    private void OnClearFilter(object sender, RoutedEventArgs e)
    {
        _model.TagFilter = null;
        FocusList();
    }

    // Search

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => _model.Query = sender.Text;

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape when SearchBox.Text.Length > 0:
                SearchBox.Text = "";
                e.Handled = true;
                break;
            case VirtualKey.Down when _model.Rows.Count > 0:
                if (List.SelectedItem is null)
                {
                    List.SelectedIndex = 0;
                }

                FocusList();
                e.Handled = true;
                break;
        }
    }

    // Selection

    private void ShowSelection()
    {
        var row = _model.SelectedRow;
        if (ReferenceEquals(List.SelectedItem, row))
        {
            return;
        }

        // A row that moves takes the keyboard with it.
        var hadFocus = List.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is ListViewItem or SidebarList;
        _isFollowingModel = true;
        List.SelectedItem = row;
        _isFollowingModel = false;
        if (row is not null)
        {
            List.ScrollIntoView(row);
            if (hadFocus)
            {
                List.UpdateLayout();
                FocusList();
            }
        }
    }

    /// <summary>The arrow keys: the note opens and the keyboard stays here. A click also gets here first.</summary>
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isFollowingModel && List.SelectedItem is SidebarRow row && !ReferenceEquals(row, _model.SelectedRow))
        {
            _ = _model.SelectAsync(row, focusEditor: false);
        }
    }

    /// <summary>A click, or Enter: the note opens for typing.</summary>
    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SidebarRow row)
        {
            Open(row);
        }
    }

    private void Open(SidebarRow row)
    {
        _ = _model.SelectAsync(row);
        if (!row.IsFolder)
        {
            NoteOpened?.Invoke(this, EventArgs.Empty);
        }
    }

    // Expansion

    private void OnChevronClick(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            Toggle(row, !row.IsExpanded);
        }
    }

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (RowOf(e.OriginalSource) is { IsFolder: true } row && !IsInButton(e.OriginalSource))
        {
            Toggle(row, !row.IsExpanded);
        }
    }

    private void Toggle(SidebarRow row, bool isExpanded)
    {
        if (row.HasChildren && row.IsExpanded != isExpanded)
        {
            _model.SetExpanded(row, isExpanded);
            List.AnnounceExpansion(row);
        }
    }

    // Keys

    private void OnListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (List.SelectedItem is not SidebarRow row || FocusManager.GetFocusedElement(XamlRoot) is not (ListViewItem or SidebarList))
        {
            return;
        }

        switch (e.Key)
        {
            case VirtualKey.Right when row is { HasChildren: true, IsExpanded: false }:
                Toggle(row, true);
                break;
            case VirtualKey.Right when row.HasChildren:
                SelectNear(row, 1, next => next.Depth > row.Depth);
                break;
            case VirtualKey.Left when row is { HasChildren: true, IsExpanded: true }:
                Toggle(row, false);
                break;
            case VirtualKey.Left when row.Depth > 0:
                SelectNear(row, -1, parent => parent.Depth < row.Depth);
                break;
            case VirtualKey.Enter when row.IsFolder:
                Toggle(row, !row.IsExpanded);
                break;
            case VirtualKey.Delete:
                _ = _app.Commands[AppCommand.MoveToTrash].RunAsync();
                break;
            case VirtualKey.F2:
                _ = _app.Commands[AppCommand.RenameFolder].RunAsync();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <summary>The nearest row above or below that matches; for a child only the row right below counts.</summary>
    private void SelectNear(SidebarRow row, int step, Func<SidebarRow, bool> matches)
    {
        for (var index = _model.Rows.IndexOf(row) + step; index >= 0 && index < _model.Rows.Count; index += step)
        {
            if (matches(_model.Rows[index]))
            {
                List.SelectedIndex = index;
                List.ScrollIntoView(_model.Rows[index]);
                List.UpdateLayout();
                FocusList();
                return;
            }

            if (step > 0)
            {
                return;
            }
        }
    }

    // Context menu

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var row = RowOf(e.OriginalSource) ?? (e.TryGetPosition(List, out _) ? null : List.SelectedItem as SidebarRow);
        var flyout = CommandMenus.From(_model.MenuFor(row));
        if (e.TryGetPosition(List, out var point))
        {
            flyout.ShowAt(List, new FlyoutShowOptions { Position = point });
        }
        else if (row is not null && List.ContainerFromItem(row) is FrameworkElement container)
        {
            flyout.ShowAt(container);
        }
        else
        {
            flyout.ShowAt(List);
        }

        e.Handled = true;
    }

    // Finding rows

    /// <summary>The row an element belongs to; null for the empty space of the list.</summary>
    private SidebarRow? RowOf(object? source) => ContainerOf(source) is { } container ? List.ItemFromContainer(container) as SidebarRow : null;

    private ListViewItem? ContainerOf(object? source)
    {
        for (var element = source as DependencyObject; element is not null && !ReferenceEquals(element, List); element = VisualTreeHelper.GetParent(element))
        {
            if (element is ListViewItem container)
            {
                return container;
            }
        }

        return null;
    }

    private bool IsInButton(object? source)
    {
        for (var element = source as DependencyObject; element is not null && !ReferenceEquals(element, List); element = VisualTreeHelper.GetParent(element))
        {
            if (element is ButtonBase)
            {
                return true;
            }
        }

        return false;
    }
}
