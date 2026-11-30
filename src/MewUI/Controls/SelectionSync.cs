namespace Aprillz.MewUI.Controls;

/// <summary>
/// Shared single/multi selection sync between an <see cref="ISelectableItemsView"/> model and a
/// control's bindable SelectedIndex / SelectedItem / SelectedItems properties. Centralizes the
/// reentrancy guard, the "sync properties before the owner raises events" ordering, the SelectedItems
/// projection, and the multi-selection operations that the view-backed selectors otherwise duplicate.
/// The setSelectedItems setter is null for single-selection controls that do not expose SelectedItems.
/// </summary>
internal sealed class SelectionSync
{
    private readonly Func<ISelectableItemsView> _view;
    private readonly Action<int> _setSelectedIndex;
    private readonly Action<object?> _setSelectedItem;
    private readonly Action<IReadOnlyList<object?>>? _setSelectedItems;
    private readonly Action<int> _commitSelectedIndex;
    private readonly Action<object?> _commitSelectedItem;
    private bool _syncing;

    // What was asked of a source with no items yet. The properties keep it until the item is there.
    private int _pendingIndex = -1;
    private object? _pendingItem;

    public SelectionSync(
        Func<ISelectableItemsView> view,
        Action<int> setSelectedIndex,
        Action<object?> setSelectedItem,
        Action<IReadOnlyList<object?>>? setSelectedItems,
        Action<int> commitSelectedIndex,
        Action<object?> commitSelectedItem)
    {
        _view = view;
        _setSelectedIndex = setSelectedIndex;
        _setSelectedItem = setSelectedItem;
        _setSelectedItems = setSelectedItems;
        _commitSelectedIndex = commitSelectedIndex;
        _commitSelectedItem = commitSelectedItem;
    }

    /// <summary>True while a sync is in progress; property change callbacks should no-op.</summary>
    public bool Syncing => _syncing;

    public IReadOnlyList<int> SelectedIndices => _view().GetSelectedIndices();

    public bool IsSelected(int index) => _view().IsItemSelected(index);

    /// <summary>Whether a selection asked of an empty source waits for its item.</summary>
    public bool HasPending => _pendingIndex >= 0 || _pendingItem != null;

    /// <summary>The index of the waiting selection in the view, or -1.</summary>
    public int FindPending()
    {
        var view = _view();
        int count = view.Count;
        if (_pendingItem == null)
        {
            return _pendingIndex < count ? _pendingIndex : -1;
        }

        for (int index = 0; index < count; index++)
        {
            if (Equals(view.GetItem(index), _pendingItem))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// Selects what was asked of the source while it was empty, once its item is there. With
    /// <paramref name="isFinal"/> a source that has items but not that one drops the request.
    /// </summary>
    public void TryApplyPending(bool isFinal, Func<int, bool>? canSelect = null)
    {
        if (_syncing || !HasPending || _view().Count == 0)
        {
            return;
        }

        int index = FindPending();
        if (index < 0 && !isFinal)
        {
            return;
        }

        DropPending();
        if (index >= 0 && (canSelect == null || canSelect(index)))
        {
            _view().SelectedIndex = index;
        }

        SyncFromModel();
    }

    public void DropPending()
    {
        _pendingIndex = -1;
        _pendingItem = null;
    }

    /// <summary>Pushes a selected-index set from the bindable property down to the model.</summary>
    public void PushIndex(int index)
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            DropPending();
            if (index >= 0 && _view().Count == 0)
            {
                _pendingIndex = index;
                _setSelectedItem(null);
                return;
            }

            _view().SelectedIndex = index;
            SyncFromModel();
        }
        finally { _syncing = false; }
    }

    /// <summary>Pushes a selected-item set from the bindable property down to the model.</summary>
    public void PushItem(object? item)
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            DropPending();
            if (item != null && _view().Count == 0)
            {
                _pendingItem = item;
                _setSelectedIndex(-1);
                return;
            }

            _view().SelectedItem = item;
            SyncFromModel();
        }
        finally { _syncing = false; }
    }

    /// <summary>
    /// Mirrors the model selection into the bindable properties. Uses save/restore (not early-return)
    /// so it also runs when nested inside a guarded push, keeping the getters fresh before the owner
    /// raises its change events. The property callbacks keep their own guard against reentry.
    /// </summary>
    public void SyncFromModel()
    {
        var view = _view();
        if (view.SelectedIndex >= 0)
        {
            DropPending();
        }
        else if (HasPending)
        {
            return;
        }

        bool wasSyncing = _syncing;
        _syncing = true;
        try
        {
            if (wasSyncing)
            {
                _setSelectedIndex(view.SelectedIndex);
                _setSelectedItem(view.SelectedItem);
            }
            else
            {
                _commitSelectedIndex(view.SelectedIndex);
                _commitSelectedItem(view.SelectedItem);
            }
        }
        finally { _syncing = wasSyncing; }
        RefreshItems(view);
    }

    private void RefreshItems(ISelectableItemsView view)
    {
        if (_setSelectedItems == null)
        {
            return;
        }
        var indices = view.GetSelectedIndices();
        if (indices.Count == 0)
        {
            _setSelectedItems(Array.Empty<object?>());
            return;
        }
        // Skip indices that are transiently out of range: a collection change fires SelectionChanged
        // before the selected set is remapped, so the set can briefly reference a removed position.
        // A later SelectedIndicesChanged re-runs this with the remapped set.
        int count = view.Count;
        var items = new List<object?>(indices.Count);
        foreach (int index in indices)
        {
            if ((uint)index < (uint)count)
                items.Add(view.GetItem(index));
        }
        _setSelectedItems(items);
    }

    public void SelectAll()
    {
        var view = _view();
        var multi = view.AsMultiSelectable();
        if (multi != null && multi.SelectionMode != ItemsSelectionMode.Single && view.Count > 0)
            multi.SelectRange(0, view.Count - 1, clearExisting: true);
    }

    public void ClearSelection()
    {
        if (HasPending)
        {
            DropPending();
            SyncFromModel();
        }

        var view = _view();
        var multi = view.AsMultiSelectable();
        if (multi != null)
            multi.ClearSelection();
        else
            view.SelectedIndex = -1;
    }

    public void SelectRange(int start, int end)
        => _view().AsMultiSelectable()?.SelectRange(start, end, clearExisting: true);
}
