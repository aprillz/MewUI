namespace Aprillz.MewUI.Controls;

/// <summary>Describes the active sort direction of a <see cref="GridView"/> column.</summary>
public enum GridViewSortDirection
{
    None = 0,
    Ascending = 1,
    Descending = 2,
}

/// <summary>Describes a change to the single-column sort applied by a <see cref="GridView"/>.</summary>
/// <param name="ColumnIndex">The sorted column index, or -1 when sorting was cleared.</param>
/// <param name="Direction">The new sort direction.</param>
public readonly record struct GridViewSortChange(int ColumnIndex, GridViewSortDirection Direction);

internal interface IGridViewSortTarget
{
    void SetGridViewSort(Comparison<object?>? comparison, GridViewSortDirection direction);
}

internal static class GridViewSortPermutation
{
    public static int[] Build(
        IItemsView source,
        Comparison<object?>? comparison,
        GridViewSortDirection direction)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (direction is < GridViewSortDirection.None or > GridViewSortDirection.Descending)
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }
        if (direction != GridViewSortDirection.None && comparison == null)
        {
            throw new ArgumentNullException(nameof(comparison));
        }

        var permutation = new int[source.Count];
        for (int i = 0; i < permutation.Length; i++)
        {
            permutation[i] = i;
        }

        if (direction == GridViewSortDirection.None || permutation.Length < 2)
        {
            return permutation;
        }

        Array.Sort(permutation, (left, right) => Compare(
            source.GetItem(left), left, source.GetItem(right), right, comparison!, direction));
        return permutation;
    }

    /// <summary>Orders two rows by their items, and equal items by their source index in both directions.</summary>
    public static int Compare(
        object? leftItem,
        int leftIndex,
        object? rightItem,
        int rightIndex,
        Comparison<object?> comparison,
        GridViewSortDirection direction)
    {
        // Reverse the comparison arguments for descending order instead of negating the
        // result: a legal comparer may return int.MinValue, which cannot be negated.
        int primary = direction == GridViewSortDirection.Ascending
            ? comparison(leftItem, rightItem)
            : comparison(rightItem, leftItem);
        if (primary != 0)
        {
            return primary < 0 ? -1 : 1;
        }

        return leftIndex.CompareTo(rightIndex);
    }
}

/// <summary>
/// Maps the rows of a sorted view to the source and back, and takes over the change of one item without sorting
/// the others again.
/// </summary>
internal sealed class GridViewSortMap
{
    private int[] _viewToSource;
    private int[] _sourceToView;
    private int _count;

    public GridViewSortMap(int[] viewToSource)
    {
        _viewToSource = viewToSource;
        _count = viewToSource.Length;
        _sourceToView = new int[_count];
        for (int viewIndex = 0; viewIndex < _count; viewIndex++)
        {
            _sourceToView[viewToSource[viewIndex]] = viewIndex;
        }
    }

    public int ToSource(int viewIndex) => (uint)viewIndex < (uint)_count ? _viewToSource[viewIndex] : -1;

    public int ToView(int sourceIndex) => (uint)sourceIndex < (uint)_count ? _sourceToView[sourceIndex] : -1;

    /// <summary>
    /// Applies a change of one item and returns it in view indices, or false when the rows have to be sorted again.
    /// </summary>
    public bool TryApply(
        ItemsChange change,
        IItemsView source,
        Comparison<object?> comparison,
        GridViewSortDirection direction,
        out ItemsChange viewChange)
    {
        viewChange = default;
        int growth = change.Kind switch
        {
            ItemsChangeKind.Add => 1,
            ItemsChangeKind.Remove => -1,
            _ => 0,
        };
        int limit = change.Kind == ItemsChangeKind.Add ? _count + 1 : _count;
        if (change.Count != 1 || (uint)change.Index >= (uint)limit || source.Count != _count + growth)
        {
            return false;
        }

        switch (change.Kind)
        {
            case ItemsChangeKind.Add:
                int added = FindPlace(change.Index, skipped: -1, shift: 1, source, comparison, direction);
                Insert(change.Index, added);
                viewChange = new ItemsChange(ItemsChangeKind.Add, added, 1);
                return true;

            case ItemsChangeKind.Remove:
                int removed = _sourceToView[change.Index];
                Remove(change.Index, removed);
                viewChange = new ItemsChange(ItemsChangeKind.Remove, removed, 1);
                return true;

            case ItemsChangeKind.Replace:
                int previous = _sourceToView[change.Index];
                int place = FindPlace(change.Index, skipped: previous, shift: 0, source, comparison, direction);
                if (place == previous)
                {
                    viewChange = new ItemsChange(ItemsChangeKind.Replace, place, 1);
                }
                else
                {
                    Remove(change.Index, previous);
                    Insert(change.Index, place);
                    viewChange = new ItemsChange(ItemsChangeKind.Reset, 0, _count);
                }
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// Finds the view index of the item at <paramref name="sourceIndex"/> among the mapped rows without
    /// <paramref name="skipped"/>. Rows from that source index on are <paramref name="shift"/> further in the source.
    /// </summary>
    private int FindPlace(
        int sourceIndex,
        int skipped,
        int shift,
        IItemsView source,
        Comparison<object?> comparison,
        GridViewSortDirection direction)
    {
        object? item = source.GetItem(sourceIndex);
        int low = 0;
        int high = skipped >= 0 ? _count - 1 : _count;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            int other = _viewToSource[skipped >= 0 && middle >= skipped ? middle + 1 : middle];
            if (other >= sourceIndex)
            {
                other += shift;
            }

            if (GridViewSortPermutation.Compare(item, sourceIndex, source.GetItem(other), other, comparison, direction) > 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private void Insert(int sourceIndex, int viewIndex)
    {
        if (_count == _viewToSource.Length)
        {
            int capacity = Math.Max(4, _count * 2);
            Array.Resize(ref _viewToSource, capacity);
            Array.Resize(ref _sourceToView, capacity);
        }

        InsertIndex(_viewToSource, viewIndex, sourceIndex);
        InsertIndex(_sourceToView, sourceIndex, viewIndex);
        _count++;
    }

    private void Remove(int sourceIndex, int viewIndex)
    {
        RemoveIndex(_viewToSource, viewIndex, sourceIndex);
        RemoveIndex(_sourceToView, sourceIndex, viewIndex);
        _count--;
    }

    private void InsertIndex(int[] indices, int position, int value)
    {
        foreach (ref int index in indices.AsSpan(0, _count))
        {
            index += index >= value ? 1 : 0;
        }

        Array.Copy(indices, position, indices, position + 1, _count - position);
        indices[position] = value;
    }

    private void RemoveIndex(int[] indices, int position, int value)
    {
        Array.Copy(indices, position + 1, indices, position, _count - position - 1);
        foreach (ref int index in indices.AsSpan(0, _count - 1))
        {
            index -= index > value ? 1 : 0;
        }
    }
}

internal abstract class GridViewSortedItemsView : ISelectableItemsView, IDisposable
{
    // Null while no sort is active: a view index is then the source index.
    private GridViewSortMap? _map;
    private int _mappedChangeCount;
    private ItemsChange? _unannouncedChange;
    private Comparison<object?>? _comparison;
    private GridViewSortDirection _direction;
    private bool _disposed;

    protected GridViewSortedItemsView(
        ISelectableItemsView source,
        Comparison<object?>? comparison,
        GridViewSortDirection direction)
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        AssignSort(comparison, direction);

        if (!Source.IsSharedEmpty())
        {
            Source.Changed += OnSourceChanged;
            Source.SelectionChanged += OnSourceSelectionChanged;
        }
    }

    public static GridViewSortedItemsView Create(
        ISelectableItemsView source,
        Comparison<object?>? comparison,
        GridViewSortDirection direction)
        => source is IMultiSelectableItemsView multi
            ? new Multi(multi, comparison, direction)
            : new Single(source, comparison, direction);

    protected ISelectableItemsView Source { get; }

    public int Count => Source.Count;

    public Func<object?, object?>? KeySelector => Source.KeySelector;

    public int SelectedIndex
    {
        get => ToViewIndex(Source.SelectedIndex);
        set
        {
            int clamped = Count == 0 ? -1 : Math.Clamp(value, -1, Count - 1);
            Source.SelectedIndex = ToSourceIndex(clamped);
        }
    }

    public object? SelectedItem
    {
        get => Source.SelectedItem;
        set => Source.SelectedItem = value;
    }

    public event Action<ItemsChange>? Changed;

    public event Action<int>? SelectionChanged;

    public object? GetItem(int index) => Source.GetItem(CheckedSourceIndex(index));

    public string GetText(int index) => Source.GetText(CheckedSourceIndex(index));

    public void Invalidate() => Source.Invalidate();

    public void SetSort(Comparison<object?>? comparison, GridViewSortDirection direction)
    {
        var previousSelection = CaptureMappedSelection();
        AssignSort(comparison, direction);
        _unannouncedChange = null;

        NotifyMappedSelectionIfChanged(previousSelection);
        Changed?.Invoke(new ItemsChange(ItemsChangeKind.Reset, 0, Count));
    }

    protected int ToSourceIndex(int viewIndex)
        => _map != null ? _map.ToSource(viewIndex) : (uint)viewIndex < (uint)Count ? viewIndex : -1;

    protected int ToViewIndex(int sourceIndex)
        => _map != null ? _map.ToView(sourceIndex) : (uint)sourceIndex < (uint)Count ? sourceIndex : -1;

    protected virtual object? CaptureMappedSelection() => null;

    protected virtual void NotifyMappedSelectionIfChanged(object? previousSelection)
    {
    }

    /// <summary>
    /// Brings the map up to date before a selection notification: the source updates its items and its selection
    /// before it raises <see cref="IItemsView.Changed"/>, and an index must not go through a stale map.
    /// </summary>
    protected void SyncForSelectionEvent()
    {
        if (_map == null)
        {
            return;
        }

        if (Source is not IItemsChangeLog log)
        {
            RebuildMap();
        }
        else if (log.ChangeCount != _mappedChangeCount)
        {
            ApplyToMap(log.LastChange, log);
        }
    }

    protected virtual void OnSourceChanged(ItemsChange change)
    {
        if (_map == null)
        {
            Changed?.Invoke(change);
            return;
        }

        var previousSelection = CaptureMappedSelection();
        var log = Source as IItemsChangeLog;
        if (log == null || log.ChangeCount != _mappedChangeCount)
        {
            ApplyToMap(change, log);
        }

        var announced = _unannouncedChange ?? new ItemsChange(ItemsChangeKind.Reset, 0, Count);
        _unannouncedChange = null;
        NotifyMappedSelectionIfChanged(previousSelection);
        Changed?.Invoke(announced);
    }

    private void ApplyToMap(ItemsChange change, IItemsChangeLog? log)
    {
        bool missedChange = _unannouncedChange != null || (log != null && log.ChangeCount != _mappedChangeCount + 1);
        if (!missedChange && _map!.TryApply(change, Source, _comparison!, _direction, out var viewChange))
        {
            _unannouncedChange = viewChange;
            _mappedChangeCount = log?.ChangeCount ?? 0;
        }
        else
        {
            RebuildMap();
        }
    }

    private void RebuildMap()
    {
        AssignSort(_comparison, _direction);
        _unannouncedChange = new ItemsChange(ItemsChangeKind.Reset, 0, Count);
    }

    protected virtual void OnSourceSelectionChanged(int _)
    {
        SyncForSelectionEvent();
        SelectionChanged?.Invoke(SelectedIndex);
    }

    private int CheckedSourceIndex(int viewIndex)
    {
        int sourceIndex = ToSourceIndex(viewIndex);
        if (sourceIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(viewIndex));
        }
        return sourceIndex;
    }

    private void AssignSort(Comparison<object?>? comparison, GridViewSortDirection direction)
    {
        // Built first, so that a comparer that throws leaves the sort as it was.
        var map = direction == GridViewSortDirection.None
            ? null
            : new GridViewSortMap(GridViewSortPermutation.Build(Source, comparison, direction));
        _map = map;
        _comparison = comparison;
        _direction = direction;
        _mappedChangeCount = (Source as IItemsChangeLog)?.ChangeCount ?? 0;
    }

    public virtual void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        if (!Source.IsSharedEmpty())
        {
            Source.Changed -= OnSourceChanged;
            Source.SelectionChanged -= OnSourceSelectionChanged;
        }
    }

    private sealed class Single : GridViewSortedItemsView
    {
        public Single(
            ISelectableItemsView source,
            Comparison<object?>? comparison,
            GridViewSortDirection direction)
            : base(source, comparison, direction)
        {
        }
    }

    private sealed class Multi : GridViewSortedItemsView, IMultiSelectableItemsView
    {
        private readonly IMultiSelectableItemsView _source;

        public Multi(
            IMultiSelectableItemsView source,
            Comparison<object?>? comparison,
            GridViewSortDirection direction)
            : base(source, comparison, direction)
        {
            _source = source;
            _source.SelectedIndicesChanged += OnSourceSelectedIndicesChanged;
        }

        public ItemsSelectionMode SelectionMode
        {
            get => _source.SelectionMode;
            set => _source.SelectionMode = value;
        }

        public IReadOnlyList<int> SelectedIndices
        {
            get
            {
                var sourceIndices = _source.SelectedIndices;
                if (sourceIndices.Count == 0)
                {
                    return Array.Empty<int>();
                }

                var result = new int[sourceIndices.Count];
                int count = 0;
                for (int i = 0; i < sourceIndices.Count; i++)
                {
                    int index = ToViewIndex(sourceIndices[i]);
                    if (index >= 0)
                    {
                        result[count++] = index;
                    }
                }
                if (count != result.Length)
                {
                    Array.Resize(ref result, count);
                }
                Array.Sort(result);
                return result;
            }
        }

        public int AnchorIndex => ToViewIndex(_source.AnchorIndex);

        public event Action? SelectedIndicesChanged;

        public bool IsSelected(int index)
        {
            int sourceIndex = ToSourceIndex(index);
            return sourceIndex >= 0 && _source.IsSelected(sourceIndex);
        }

        public void SelectSingle(int index)
        {
            int sourceIndex = ToSourceIndex(index);
            if (sourceIndex >= 0)
            {
                _source.SelectSingle(sourceIndex);
            }
            else
            {
                _source.ClearSelection();
            }
        }

        public void ToggleSelected(int index)
        {
            int sourceIndex = ToSourceIndex(index);
            if (sourceIndex >= 0)
            {
                _source.ToggleSelected(sourceIndex);
            }
        }

        public void SetSelected(int index, bool selected)
        {
            int sourceIndex = ToSourceIndex(index);
            if (sourceIndex >= 0)
            {
                _source.SetSelected(sourceIndex, selected);
            }
        }

        public void SelectRange(int anchorIndex, int targetIndex, bool clearExisting)
        {
            if (Count == 0)
            {
                return;
            }

            anchorIndex = Math.Clamp(anchorIndex, 0, Count - 1);
            targetIndex = Math.Clamp(targetIndex, 0, Count - 1);
            int anchorSource = ToSourceIndex(anchorIndex);
            if (clearExisting)
            {
                _source.SelectSingle(anchorSource);
            }

            int low = Math.Min(anchorIndex, targetIndex);
            int high = Math.Max(anchorIndex, targetIndex);
            for (int viewIndex = low; viewIndex <= high; viewIndex++)
            {
                if (viewIndex != targetIndex)
                {
                    _source.SetSelected(ToSourceIndex(viewIndex), true);
                }
            }
            _source.SetSelected(ToSourceIndex(targetIndex), true);
        }

        public void ClearSelection() => _source.ClearSelection();

        protected override object CaptureMappedSelection() => SelectedIndices.ToArray();

        protected override void NotifyMappedSelectionIfChanged(object? previousSelection)
        {
            var previous = (int[]?)previousSelection ?? [];
            var current = SelectedIndices;
            if (!previous.AsSpan().SequenceEqual(current is int[] array ? array : current.ToArray()))
            {
                SelectedIndicesChanged?.Invoke();
            }
        }

        private void OnSourceSelectedIndicesChanged()
        {
            SyncForSelectionEvent();
            SelectedIndicesChanged?.Invoke();
        }

        public override void Dispose()
        {
            _source.SelectedIndicesChanged -= OnSourceSelectedIndicesChanged;
            base.Dispose();
        }
    }
}
