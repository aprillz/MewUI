namespace Aprillz.MewUI.Controls;

/// <summary>
/// Shared single/multi selection sync between an <see cref="ISelectableItemsView"/> model and a
/// control's bindable SelectedIndex / SelectedItem / SelectedItems properties. Centralizes the
/// reentrancy guard, the "sync properties before the owner raises events" ordering, the SelectedItems
/// projection, and the multi-selection operations that the view-backed selectors otherwise duplicate.
/// The setSelectedItems setter is null for single-selection controls that do not expose SelectedItems.
/// The binding sources of the two properties are told of the selection, and one that keeps another gets that one
/// selected. In a view that is given another item the selection follows the bindings and not the model: what the
/// model selects by itself there belongs to neither item. A selection the application makes while it is told of
/// another takes the place of that one.
/// </summary>
internal sealed class SelectionSync
{
    private readonly MewObject _owner;
    private readonly MewProperty<int> _indexProperty;
    private readonly MewProperty<object?> _itemProperty;
    private readonly Func<ISelectableItemsView> _view;
    private readonly Action<IReadOnlyList<object?>>? _setSelectedItems;
    private readonly Action<int> _commitSelectedIndex;
    private readonly Action<object?> _commitSelectedItem;
    private readonly Action<object?> _reportSelection;
    private readonly Func<int, bool>? _canSelect;
    private readonly Func<bool> _isBound;
    private readonly Action _showBound;
    private bool _syncing;
    private bool _showingBound;

    // The selection on its way, and the one the application is being told of.
    private Exchange? _exchange;
    private Exchange? _reported;
    private int _version;

    // While the selection a source kept replaces the one it was told of, and the selection the properties had last.
    private bool _isTakingAnswer;
    private int _syncedIndex = -1;
    private object? _syncedItem;

    // What was asked of a source with no items yet. The properties keep it until the item is there.
    private int _pendingIndex = -1;
    private object? _pendingItem;

    public SelectionSync(
        MewObject owner,
        MewProperty<int> indexProperty,
        MewProperty<object?> itemProperty,
        Func<ISelectableItemsView> view,
        Action<IReadOnlyList<object?>>? setSelectedItems,
        Action<int> commitSelectedIndex,
        Action<object?> commitSelectedItem,
        Action<object?> reportSelection,
        Func<int, bool>? canSelect = null,
        Func<bool>? isBound = null,
        Action? showBound = null)
    {
        _owner = owner;
        _indexProperty = indexProperty;
        _itemProperty = itemProperty;
        _view = view;
        _setSelectedItems = setSelectedItems;
        _commitSelectedIndex = commitSelectedIndex;
        _commitSelectedItem = commitSelectedItem;
        _reportSelection = reportSelection;
        _canSelect = canSelect;
        _isBound = isBound ?? IsBound;
        _showBound = showBound ?? ShowBound;
    }

    /// <summary>Whether a binding supplies one of the two properties.</summary>
    public bool IsBound() => _owner.HasPropertyBinding(_indexProperty.Id) || _owner.HasPropertyBinding(_itemProperty.Id);

    /// <summary>Shows what the bindings of the two properties supply.</summary>
    public void ShowBound()
    {
        _owner.UpdateTargetFromSource(_indexProperty);
        _owner.UpdateTargetFromSource(_itemProperty);
    }

    /// <summary>True while the properties are brought up to date; their change callbacks should no-op.</summary>
    public bool Syncing => _syncing;

    /// <summary>
    /// Whether the selection the model takes, or the one being reported, was given as a current value, which no source
    /// is told of.
    /// </summary>
    public bool IsTakingCurrentValue
    {
        get
        {
            var exchange = _exchange ?? _reported;
            return exchange != null && exchange.GivenBy != null && !exchange.IsWritten && !exchange.IsSupplied;
        }
    }

    public IReadOnlyList<int> SelectedIndices => _view().GetSelectedIndices();

    public bool IsSelected(int index) => _view().IsItemSelected(index);

    /// <summary>Whether a selection asked of an empty source waits for its item.</summary>
    public bool HasPending => _pendingIndex >= 0 || _pendingItem != null;

    /// <summary>The index of the waiting selection in the view, or -1.</summary>
    public int FindPending()
    {
        var view = _view();
        return _pendingItem != null ? IndexOf(view, _pendingItem)
            : _pendingIndex < view.Count ? _pendingIndex
            : -1;
    }

    private static int IndexOf(ISelectableItemsView view, object item)
    {
        int count = view.Count;
        for (int index = 0; index < count; index++)
        {
            if (Equals(view.GetItem(index), item))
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
    public void TryApplyPending(bool isFinal)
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
        if (index >= 0 && (_canSelect == null || _canSelect(index)))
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

    /// <summary>
    /// Pushes a changed selected index from the bindable property down to the model. The resulting selection is
    /// written to the binding sources of both properties when input or an assignment wrote the index, and to the
    /// source of the item when the source of the index supplied it.
    /// </summary>
    public void PushIndex(int index)
    {
        // An observer of the property can have made another selection before this one got here.
        if (_syncing || _owner.GetValue(_indexProperty) != index)
        {
            return;
        }

        GiveToModel(new Exchange
        {
            GivenBy = _indexProperty,
            IsWritten = _owner.IsWritten(_indexProperty),
            IsSupplied = _owner.IsSupplied(_indexProperty),
            HasIndex = true,
            Index = index,
        });
    }

    /// <summary>
    /// Pushes a changed selected item from the bindable property down to the model, and tells the binding sources
    /// as <see cref="PushIndex"/> does.
    /// </summary>
    public void PushItem(object? item)
    {
        if (_syncing || !Equals(_owner.GetValue(_itemProperty), item))
        {
            return;
        }

        GiveToModel(new Exchange
        {
            GivenBy = _itemProperty,
            IsWritten = _owner.IsWritten(_itemProperty),
            IsSupplied = _owner.IsSupplied(_itemProperty),
            HasItem = true,
            Item = item,
        });
    }

    private void GiveToModel(Exchange exchange)
    {
        var outer = _exchange;
        _exchange = exchange;
        exchange.Version = ++_version;
        try
        {
            DropPending();
            var view = _view();
            if (exchange.HasIndex)
            {
                if (exchange.Index >= 0 && view.Count == 0)
                {
                    _pendingIndex = exchange.Index;
                    ShowNoSelection(_itemProperty, null);
                    return;
                }

                view.SelectedIndex = exchange.Index;
            }
            else
            {
                if (exchange.Item != null && view.Count == 0)
                {
                    _pendingItem = exchange.Item;
                    ShowNoSelection(_indexProperty, -1);
                    return;
                }

                view.SelectedItem = exchange.Item;
            }

            if (!exchange.IsSynced)
            {
                // The model has this selection already, or refuses it.
                SyncFromModel();
            }
        }
        finally { _exchange = outer; }
    }

    private void ShowNoSelection<T>(MewProperty<T> property, T value)
    {
        bool wasSyncing = _syncing;
        _syncing = true;
        try
        {
            _owner.SetCurrentValue(property, value);
        }
        finally { _syncing = wasSyncing; }
    }

    /// <summary>
    /// Brings the bindable properties up to date with a selection the model changed to, and then reports it to the
    /// application.
    /// </summary>
    /// <returns>Whether the selection was reported and the application made no other one meanwhile.</returns>
    public bool SyncAndReport()
    {
        if (!SyncFromModel())
        {
            return false;
        }

        // This selection is settled: one the application makes while it is told of it starts anew.
        var outer = (_exchange, _reported, _syncing, _isTakingAnswer);
        int version = _version;
        (_exchange, _reported, _syncing, _isTakingAnswer) = (null, _exchange, false, false);
        try
        {
            _reportSelection(_view().SelectedItem);
        }
        finally { (_exchange, _reported, _syncing, _isTakingAnswer) = outer; }

        return version == _version;
    }

    /// <summary>
    /// Mirrors the model selection into the bindable properties, as part of the push that changed the model or on
    /// its own. The property callbacks keep their own guard against reentry.
    /// </summary>
    /// <returns>
    /// Whether the selection is to be reported as changed. False when a binding source kept another one: that is the
    /// selection shown already, or the change of the model to it was reported meanwhile.
    /// </returns>
    public bool SyncFromModel()
    {
        var view = _view();
        var outer = _exchange;
        if (outer != null && outer.Version != _version)
        {
            // Another selection was made since, which has brought the properties up to date.
            RefreshItems(view);
            return false;
        }

        if (view.SelectedIndex >= 0)
        {
            DropPending();
        }
        else if (HasPending)
        {
            return true;
        }

        int index = view.SelectedIndex;
        object? item = view.SelectedItem;
        bool isShown = _isTakingAnswer && index == _syncedIndex && Equals(item, _syncedItem);
        bool wasSyncing = _syncing;
        bool isReceivingItem = outer == null && _owner.ProtectsSources();
        var exchange = outer ?? new Exchange { IsWritten = !isReceivingItem, Version = ++_version };
        exchange.IsSynced = true;
        _exchange = exchange;
        _syncing = true;
        try
        {
            SyncPair(view, exchange);
        }
        finally
        {
            _syncing = wasSyncing;
            _exchange = outer;
        }

        RefreshItems(view);

        if (isReceivingItem)
        {
            ShowBoundSelection(view);
            return true;
        }

        return !isShown && index == view.SelectedIndex && Equals(item, view.SelectedItem);
    }

    private void ShowBoundSelection(ISelectableItemsView view)
    {
        if (_showingBound || !_isBound())
        {
            return;
        }

        _showingBound = true;
        try
        {
            // An item the new source lacks selects nothing, rather than leaving what the previous item had.
            var outer = _exchange;
            _exchange = new Exchange { Version = ++_version };
            _syncing = true;
            try
            {
                view.SelectedIndex = -1;
                SyncPair(view, _exchange);
            }
            finally
            {
                _syncing = false;
                _exchange = outer;
            }

            _showBound();
        }
        finally { _showingBound = false; }
    }

    private void SyncPair(ISelectableItemsView view, Exchange exchange)
    {
        int index = view.SelectedIndex;
        // Attaching an unselected source must not manufacture Local -1/null slots
        // before the first style pass. Explicit clears and bindings still synchronize.
        if (exchange.GivenBy == null && index == -1 && _syncedIndex == -1 && _syncedItem == null &&
            view.SelectedItem == null && !_isBound() &&
            !_owner.PropertyStore.HasOwnValue(_indexProperty.Id) && !_owner.PropertyStore.HasOwnValue(_itemProperty.Id) &&
            _owner.GetValue(_indexProperty) == -1 && _owner.GetValue(_itemProperty) == null)
        {
            return;
        }

        if (TellsIndex(exchange, index))
        {
            exchange.HasIndex = true;
            exchange.Index = index;
            _commitSelectedIndex(index);
            if (_owner.GetValue(_indexProperty) != view.SelectedIndex)
            {
                TakeAnswer(view, exchange, _indexProperty);
                return;
            }
        }
        else if (!IsTakingCurrentValue || exchange.GivenBy != _indexProperty || _owner.GetValue(_indexProperty) != index)
        {
            // Echoing a setter, trigger or animation frame into its own slot would
            // promote it to a local value. Still reflect a correction by the model.
            _owner.SetCurrentValue(_indexProperty, index);
        }

        object? item = view.SelectedItem;
        if (TellsItem(exchange, item))
        {
            exchange.HasItem = true;
            exchange.Item = item;
            _commitSelectedItem(item);
            if (!Equals(_owner.GetValue(_itemProperty), view.SelectedItem))
            {
                TakeAnswer(view, exchange, _itemProperty);
                return;
            }

            if (_owner.GetValue(_indexProperty) != view.SelectedIndex)
            {
                // The source of the item answered through the other property.
                TakeAnswer(view, exchange, _indexProperty);
                return;
            }
        }
        else if (!IsTakingCurrentValue || exchange.GivenBy != _itemProperty || !Equals(_owner.GetValue(_itemProperty), item))
        {
            _owner.SetCurrentValue(_itemProperty, item);
        }

        _syncedIndex = view.SelectedIndex;
        _syncedItem = view.SelectedItem;
    }

    private bool TellsIndex(Exchange exchange, int index)
    {
        if (exchange.IsWritten)
        {
            return !exchange.HasIndex || exchange.Index != index;
        }

        return exchange.IsSupplied && !ReferenceEquals(exchange.GivenBy, _indexProperty) &&
            _owner.GetValue(_indexProperty) != index;
    }

    private bool TellsItem(Exchange exchange, object? item)
    {
        if (exchange.IsWritten)
        {
            return !exchange.HasItem || !Equals(exchange.Item, item);
        }

        return exchange.IsSupplied && !ReferenceEquals(exchange.GivenBy, _itemProperty) &&
            !Equals(_owner.GetValue(_itemProperty), item);
    }

    /// <summary>
    /// Selects what the source of a property kept in place of the selection it was told of, as if that source had
    /// supplied it. Sources that insist on different selections leave the one the model has.
    /// </summary>
    private void TakeAnswer(ISelectableItemsView view, Exchange exchange, MewProperty property)
    {
        if (!_isTakingAnswer)
        {
            var answer = new Exchange { GivenBy = property, IsSupplied = true };
            if (ReferenceEquals(property, _indexProperty))
            {
                answer.HasIndex = true;
                answer.Index = _owner.GetValue(_indexProperty);
            }
            else
            {
                answer.HasItem = true;
                answer.Item = _owner.GetValue(_itemProperty);
            }

            if (CanSelect(view, answer))
            {
                _isTakingAnswer = true;
                try
                {
                    GiveToModel(answer);
                }
                finally { _isTakingAnswer = false; }
            }
        }

        exchange.HasIndex = true;
        exchange.Index = view.SelectedIndex;
        exchange.HasItem = true;
        exchange.Item = view.SelectedItem;
        if (!HasPending)
        {
            _owner.SetCurrentValue(_indexProperty, view.SelectedIndex);
            _owner.SetCurrentValue(_itemProperty, view.SelectedItem);
        }

        _syncedIndex = view.SelectedIndex;
        _syncedItem = view.SelectedItem;
    }

    private bool CanSelect(ISelectableItemsView view, Exchange answer)
    {
        if (_canSelect == null)
        {
            return true;
        }

        int index = answer.HasIndex ? ItemsView.ClampIndex(answer.Index, view.Count)
            : answer.Item != null ? IndexOf(view, answer.Item)
            : -1;
        return index < 0 || _canSelect(index);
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

    /// <summary>
    /// A selection on its way between the properties and the model. What input, an assignment or the model selects is
    /// told to the binding sources of both properties; what a source supplies, to the one of the other property when
    /// that shows another selection; a current value, to none.
    /// </summary>
    private sealed class Exchange
    {
        /// <summary>The property that gives the selection, or null when the model does.</summary>
        public MewProperty? GivenBy;
        public bool IsWritten;
        public bool IsSupplied;

        /// <summary>The number of this selection; a later one takes its place.</summary>
        public int Version;

        /// <summary>Whether the properties have been brought up to date with what the model made of it.</summary>
        public bool IsSynced;

        /// <summary>Whether the source of the index has been told, and of which one.</summary>
        public bool HasIndex;
        public int Index;

        /// <summary>Whether the source of the item has been told, and of which one.</summary>
        public bool HasItem;
        public object? Item;
    }
}
