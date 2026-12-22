using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Sidebar;

namespace UltraNote.App.Sidebar;

/// <summary>
/// The virtualized list of the sidebar, which tells assistive technology that it is a tree: every row has a level, and folders
/// and parent notes can be expanded.
/// </summary>
public sealed partial class SidebarList : ListView
{
    internal SidebarModel? Model { get; set; }

    internal Strings? Strings { get; set; }

    /// <summary>Tells a screen reader that a row was expanded or collapsed.</summary>
    internal void AnnounceExpansion(SidebarRow row)
    {
        if (ContainerFromItem(row) is ListViewItem container
            && FrameworkElementAutomationPeer.FromElement(container)?.EventsSource is RowPeer peer)
        {
            var (now, before) = row.IsExpanded
                ? (ExpandCollapseState.Expanded, ExpandCollapseState.Collapsed)
                : (ExpandCollapseState.Collapsed, ExpandCollapseState.Expanded);
            peer.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, before, now);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new TreePeer(this);

    private string NameOf(SidebarRow row)
    {
        if (Strings is not { } strings)
        {
            return row.Title;
        }

        return row.IsFolder
            ? strings.Format(StringKey.FolderNamed, row.Title)
            : string.Join(", ", new[] { row.Title, row.ConflictText, row.DateText, row.Snippet, row.FolderText, string.Join(", ", row.Tags) }.Where(part => part.Length > 0));
    }

    private sealed partial class TreePeer(SidebarList owner) : ListViewAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tree;

        protected override ItemAutomationPeer OnCreateItemAutomationPeer(object item) => new RowPeer(item, this, owner);
    }

    private sealed partial class RowPeer(object item, TreePeer parent, SidebarList owner)
        : ListViewItemDataAutomationPeer(item, parent), IExpandCollapseProvider
    {
        private SidebarRow? Row => Item as SidebarRow;

        public ExpandCollapseState ExpandCollapseState => Row switch
        {
            { HasChildren: true, IsExpanded: true } => ExpandCollapseState.Expanded,
            { HasChildren: true } => ExpandCollapseState.Collapsed,
            _ => ExpandCollapseState.LeafNode,
        };

        public void Expand() => SetExpanded(true);

        public void Collapse() => SetExpanded(false);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TreeItem;

        protected override string GetNameCore() => Row is { } row ? owner.NameOf(row) : base.GetNameCore();

        protected override int GetLevelCore() => (Row?.Depth ?? 0) + 1;

        protected override object GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.ExpandCollapse && Row is { HasChildren: true } ? this : base.GetPatternCore(patternInterface);

        private void SetExpanded(bool isExpanded)
        {
            if (Row is { HasChildren: true } row)
            {
                owner.Model?.SetExpanded(row, isExpanded);
            }
        }
    }
}
