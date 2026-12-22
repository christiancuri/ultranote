using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace UltraNote.Desktop.ViewModels;

/// <summary>
/// The rows of a virtualized list. An update keeps the row object of every item that is still there and reports only what
/// changed, so the list keeps its scroll position, focus and selection.
/// </summary>
public sealed class RowCollection<TRow> : ObservableCollection<TRow>
    where TRow : class
{
    /// <summary>Above this many added and removed rows a list redraws faster than it follows each change.</summary>
    internal const int ResetThreshold = 200;

    /// <param name="items">The new content, in order. Ids are unique.</param>
    /// <param name="itemId">The id of an item.</param>
    /// <param name="rowId">The id a row stands for now.</param>
    /// <param name="create">An empty row for an item; <paramref name="apply"/> fills it.</param>
    /// <param name="apply">Brings a row up to date.</param>
    public void Update<TItem>(
        IReadOnlyList<TItem> items, Func<TItem, string> itemId, Func<TRow, string> rowId, Func<TItem, TRow> create,
        Action<TRow, TItem> apply, IEqualityComparer<string> comparer)
    {
        var existing = new Dictionary<string, TRow>(comparer);
        foreach (var row in Items)
        {
            existing.TryAdd(rowId(row), row);
        }
        var target = new List<TRow>(items.Count);
        var added = 0;
        foreach (var item in items)
        {
            if (!existing.Remove(itemId(item), out var row))
            {
                row = create(item);
                added++;
            }
            apply(row, item);
            target.Add(row);
        }
        if (added + existing.Count > ResetThreshold)
        {
            Reset(target);
        }
        else
        {
            Follow(target);
        }
    }

    private void Follow(List<TRow> target)
    {
        var kept = target.ToHashSet(ReferenceEqualityComparer.Instance);
        for (var index = Count - 1; index >= 0; index--)
        {
            if (!kept.Contains(this[index]))
            {
                RemoveAt(index);
            }
        }
        for (var index = 0; index < target.Count; index++)
        {
            if (index < Count && ReferenceEquals(this[index], target[index]))
            {
                continue;
            }
            var from = IndexOf(target[index]);
            if (from >= 0)
            {
                Move(from, index);
            }
            else
            {
                Insert(index, target[index]);
            }
        }
    }

    private void Reset(List<TRow> target)
    {
        Items.Clear();
        foreach (var row in target)
        {
            Items.Add(row);
        }
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
