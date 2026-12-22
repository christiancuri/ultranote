using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Sidebar;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace UltraNote.App.Sidebar;

// Dragging rows onto folders, notes and the empty space.
public sealed partial class SidebarPane
{
    private string? _draggedId;
    private ListViewItem? _target;

    private void OnDragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (e.Items is not [SidebarRow row])
        {
            e.Cancel = true;
            return;
        }

        // A format of our own: only this list understands the drag, and other apps get nothing from it.
        _draggedId = row.Id;
        e.Data.SetData("UltraNote.Row", row.Id);
        e.Data.RequestedOperation = DataPackageOperation.Move;
        e.Data.Properties.Title = row.Title;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.AcceptedOperation = DataPackageOperation.None;
        e.DragUIOverride.IsContentVisible = false; // The dragged row would cover the one it goes to.
        var container = ContainerUnder(e);
        var row = container is null ? null : List.ItemFromContainer(container) as SidebarRow;
        var action = _draggedId is { } dragged ? _model.DropOn(dragged, row?.Id) : DropAction.None;
        MarkTarget(action == DropAction.None ? null : container);
        if (action == DropAction.None)
        {
            return;
        }

        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = row is null
            ? T[StringKey.DropTopLevel]
            : T.Format(action == DropAction.MoveUnderNote ? StringKey.DropUnderNote : StringKey.DropInFolder, row.Title);
    }

    private void OnDragLeave(object sender, DragEventArgs e) => MarkTarget(null);

    private void OnDrop(object sender, DragEventArgs e) => Guarded.Run(async () =>
    {
        e.Handled = true;
        MarkTarget(null);
        if (_draggedId is { } dragged)
        {
            _draggedId = null;
            var row = ContainerUnder(e) is { } container ? List.ItemFromContainer(container) as SidebarRow : null;
            await _model.DropAsync(dragged, row?.Id);
        }
    });

    private void OnDragItemsCompleted(object sender, DragItemsCompletedEventArgs e)
    {
        _draggedId = null;
        MarkTarget(null);
    }

    /// <summary>The row under the pointer: the source of a drag event is the list, whatever it is over.</summary>
    private ListViewItem? ContainerUnder(DragEventArgs e) =>
        VisualTreeHelper.FindElementsInHostCoordinates(e.GetPosition(null), List).OfType<ListViewItem>().FirstOrDefault();

    private void MarkTarget(ListViewItem? container)
    {
        if (ReferenceEquals(container, _target))
        {
            return;
        }

        // The item's presenter does not draw the item's own background: color the row in it.
        (_target?.ContentTemplateRoot as Panel)?.ClearValue(Panel.BackgroundProperty);
        _target = container;
        if (container?.ContentTemplateRoot is Panel row)
        {
            row.Background = new SolidColorBrush((Color)Application.Current.Resources["SystemAccentColor"]) { Opacity = 0.3 };
        }
    }
}
