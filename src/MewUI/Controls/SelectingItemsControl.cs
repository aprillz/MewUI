namespace Aprillz.MewUI.Controls;

/// <summary>
/// An items control with a selection, kept in its items source: the selection properties, the selection input, and
/// the selected state of the containers. Derive from it to make a selecting control out of a panel and a container.
/// </summary>
public partial class SelectingItemsControl : ItemsControl, ISelector, IIndexedSelector, IMultiSelector
{
    public static readonly MewProperty<int> SelectedIndexProperty =
        MewProperty<int>.Register<SelectingItemsControl>(nameof(SelectedIndex), -1,
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newVal) => self.OnSelectedIndexPropertyChanged(newVal));

    public static readonly MewProperty<ItemsSelectionMode> SelectionModeProperty =
        MewProperty<ItemsSelectionMode>.Register<SelectingItemsControl>(nameof(SelectionMode), ItemsSelectionMode.Single,
            MewPropertyOptions.None,
            static (self, _, newVal) => self.ItemsSource.SetSelectionMode(newVal));

    public static readonly MewProperty<object?> SelectedItemProperty =
        MewProperty<object?>.Register<SelectingItemsControl>(nameof(SelectedItem), null,
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newVal) => self.OnSelectedItemPropertyChanged(newVal));

    private static readonly MewPropertyKey<IReadOnlyList<object?>> SelectedItemsPropertyKey =
        MewProperty<IReadOnlyList<object?>>.RegisterReadOnly<SelectingItemsControl>(nameof(SelectedItems), Array.Empty<object?>());
    public static readonly MewProperty<IReadOnlyList<object?>> SelectedItemsProperty = SelectedItemsPropertyKey.Property;

    private readonly SelectionSync _selection;
    private bool _suppressItemsSelectionChanged;
    private bool? _preservesSelection;
    private bool _selectingRange;
    // Item a finger pressed, held until the release decides between a tap and a scroll.
    private int _touchPressIndex = -1;

    public SelectingItemsControl()
    {
        _selection = new SelectionSync(this, SelectedIndexProperty, SelectedItemProperty,
            () => ItemsSource,
            value => SetValue(SelectedItemsPropertyKey, value),
            CommitSelectedIndex,
            value => CommitTargetValue(SelectedItemProperty, value),
            item =>
            {
                if (!HotReload.HotReloadState.IsRestoring(this))
                {
                    SelectionChanged?.Invoke(item);
                }
            },
            CanSelect,
            IsSelectionBound,
            ShowBoundSelection);
    }

    /// <summary>
    /// Gets or sets the items source, which holds the selection.
    /// </summary>
    public new ISelectableItemsView ItemsSource
    {
        get => (ISelectableItemsView)base.ItemsSource;
        set => base.ItemsSource = value;
    }

    /// <summary>Whether a new items source takes the selected index over, instead of bringing its own selection.</summary>
    private protected virtual bool KeepsSelectedIndex => true;

    /// <summary>
    /// Returns whether the item at that index can be selected; a selection made through the control leaves out one
    /// that cannot.
    /// </summary>
    protected virtual bool CanSelect(int index) => true;

    internal bool IsSelectable(int index) => CanSelect(index);

    /// <inheritdoc cref="SelectionSync.IsTakingCurrentValue"/>
    internal bool IsTakingCurrentValue => _selection.IsTakingCurrentValue;

    /// <summary>Takes the index that input or the items source selected, and tells the source of it.</summary>
    internal virtual void CommitSelectedIndex(int index) => CommitTargetValue(SelectedIndexProperty, index);

    /// <summary>Whether a binding supplies the selection.</summary>
    private protected virtual bool IsSelectionBound() => _selection.IsBound();

    /// <summary>Selects what the bindings supply, in a list whose items source was given another selection.</summary>
    private protected virtual void ShowBoundSelection() => _selection.ShowBound();

    private void OnSelectedIndexPropertyChanged(int newIndex)
    {
        int index = ItemsView.ClampIndex(newIndex, ItemsSource.Count);
        if (!_selection.Syncing && index >= 0 && !CanSelect(index))
        {
            _selection.SyncFromModel();
        }
        else
        {
            _selection.PushIndex(newIndex);
        }
    }

    private void OnSelectedItemPropertyChanged(object? item)
    {
        int index = _selection.Syncing || item == null ? -1 : IndexOfItem(item);
        if (index >= 0 && !CanSelect(index))
        {
            _selection.SyncFromModel();
        }
        else
        {
            _selection.PushItem(item);
        }
    }

    /// <summary>The index of the first item equal to the given one, or -1.</summary>
    internal int IndexOfItem(object item)
    {
        var view = ItemsSource;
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
    /// Replaces the items source, either carrying the selected index over to it or taking the selection it has.
    /// </summary>
    internal void ApplyItemsSource(ISelectableItemsView? value, bool preserveSelection)
    {
        _preservesSelection = preserveSelection;
        try
        {
            ItemsSource = value ?? ItemsView.EmptySelectable;
        }
        finally
        {
            _preservesSelection = null;
        }
    }

    private protected override void ValidateItemsSource(IItemsView? value)
    {
        if (value is not null and not ISelectableItemsView)
        {
            throw new ArgumentException("The items source must hold a selection.", nameof(value));
        }
    }

    private protected override void OnItemsSourceChanged(IItemsView previous, IItemsView current)
    {
        base.OnItemsSourceChanged(previous, current);
        int oldIndex = SelectedIndex;
        Unsubscribe((ISelectableItemsView)previous);
        var view = (ISelectableItemsView)current;
        Subscribe(view);

        // The selection mode is a control-level setting; re-apply it so it survives a source swap.
        view.SetSelectionMode(SelectionMode);

        if (_selection.HasPending && view.SelectedIndex < 0)
        {
            _selection.TryApplyPending(isFinal: true);
        }
        else if (_preservesSelection ?? KeepsSelectedIndex)
        {
            _suppressItemsSelectionChanged = true;
            try
            {
                int index = ItemsView.ClampIndex(oldIndex, view.Count);
                view.SelectedIndex = index >= 0 && CanSelect(index) ? index : -1;
            }
            finally
            {
                _suppressItemsSelectionChanged = false;
            }

            int newIndex = view.SelectedIndex;
            if (newIndex != oldIndex)
            {
                OnItemsSelectionChanged(newIndex);
            }
            else
            {
                // The same index of another source is another item.
                _selection.SyncFromModel();
            }
        }
        else
        {
            int newIndex = view.SelectedIndex;
            _selection.SyncFromModel();
            if (newIndex >= 0)
            {
                ScrollIntoView(newIndex);
            }
        }

        InvalidateMeasure();
        InvalidateVisual();
    }

    private void Subscribe(ISelectableItemsView view)
    {
        if (view.IsSharedEmpty()) return;
        view.SelectionChanged += OnItemsSelectionChanged;
        if (view is IMultiSelectableItemsView multi)
        {
            multi.SelectedIndicesChanged += OnItemsSelectedIndicesChanged;
        }
    }

    private void Unsubscribe(ISelectableItemsView view)
    {
        if (view.IsSharedEmpty()) return;
        view.SelectionChanged -= OnItemsSelectionChanged;
        if (view is IMultiSelectableItemsView multi)
        {
            multi.SelectedIndicesChanged -= OnItemsSelectedIndicesChanged;
        }
    }

    /// <summary>
    /// Gets or sets the selected item index.
    /// </summary>
    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    /// <summary>
    /// Gets or sets the selected item object.
    /// </summary>
    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    private protected IMultiSelectableItemsView? MultiView => ItemsSource.AsMultiSelectable();

    /// <summary>
    /// Gets or sets the selection mode; multi-selection needs an items source that supports it
    /// (e.g. created from a typed list), otherwise the mode stays
    /// <see cref="ItemsSelectionMode.Single"/>.
    /// </summary>
    public ItemsSelectionMode SelectionMode
    {
        get => GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    /// <summary>Gets the selected item indices in ascending order.</summary>
    public IReadOnlyList<int> SelectedIndices => _selection.SelectedIndices;

    /// <summary>Gets the selected items in ascending index order (read-only, bindable).</summary>
    public IReadOnlyList<object?> SelectedItems => GetValue(SelectedItemsProperty);

    /// <summary>Selects every item (multi-selection modes only; no-op otherwise).</summary>
    public void SelectAll()
    {
        if (MultiView is IMultiSelectableItemsView multi && multi.SelectionMode != ItemsSelectionMode.Single)
        {
            SelectRange(0, multi.Count - 1);
        }
    }

    /// <summary>Clears the entire selection.</summary>
    public void ClearSelection() => _selection.ClearSelection();

    /// <summary>Selects the inclusive range [start, end], replacing the current selection (multi only).</summary>
    public void SelectRange(int start, int end) => SelectItemRange(start, end, clearExisting: true);

    private void SelectItemRange(int anchorIndex, int targetIndex, bool clearExisting)
    {
        var multi = MultiView;
        int count = ItemsSource.Count;
        int target = ItemsView.ClampIndex(targetIndex, count);
        if (multi == null || target < 0)
        {
            return;
        }

        int anchor = ItemsView.ClampIndex(anchorIndex, count);
        if (anchor < 0)
        {
            anchor = target;
        }

        int step = anchor <= target ? 1 : -1;
        int previousPrimary = multi.SelectedIndex;
        _selectingRange = true;
        try
        {
            // The runs go from the anchor on, so the last selectable item before the target becomes the primary.
            int runStart = -1;
            for (int index = anchor; index != target + step; index += step)
            {
                if (CanSelect(index))
                {
                    if (runStart < 0)
                    {
                        runStart = index;
                    }
                }
                else if (runStart >= 0)
                {
                    multi.SelectRange(runStart, index - step, clearExisting);
                    clearExisting = false;
                    runStart = -1;
                }
            }

            if (runStart >= 0)
            {
                multi.SelectRange(runStart, target, clearExisting);
            }
            else if (clearExisting)
            {
                multi.ClearSelection();
            }
        }
        finally
        {
            _selectingRange = false;
        }

        if (multi.SelectedIndex != previousPrimary)
        {
            OnItemsSelectionChanged(multi.SelectedIndex);
        }

        OnItemsSelectedIndicesChanged();
    }

    /// <summary>Occurs when the selected item changes.</summary>
    public event Action<object?>? SelectionChanged;

    /// <summary>Occurs when the set of selected items changes (multi-select).</summary>
    public event Action? SelectedIndicesChanged;

    /// <summary>Returns whether the item at <paramref name="index"/> is selected.</summary>
    public bool IsSelected(int index) => _selection.IsSelected(index);

    protected override bool IsItemSelected(int index) => _selection.IsSelected(index);

    internal override void OnContainerSelectionRequested(ItemContainer container, bool isSelected)
    {
        int index = container.Index;
        if (index < 0 || (isSelected && !CanSelect(index)))
        {
            return;
        }

        var multi = MultiView;
        if (multi != null && multi.SelectionMode != ItemsSelectionMode.Single)
        {
            multi.SetSelected(index, isSelected);
        }
        else if (isSelected)
        {
            CommitSelectedIndex(index);
        }
        else if (SelectedIndex == index)
        {
            CommitSelectedIndex(-1);
        }
    }

    /// <summary>
    /// Finds the item index at the specified position in this control's coordinates.
    /// </summary>
    public bool TryGetItemIndexAt(Point position, out int index)
        => TryGetItemIndexAtCore(position, out index);

    /// <summary>
    /// Finds the item index for a mouse event routed by the window input router.
    /// </summary>
    public bool TryGetItemIndexAt(MouseEventArgs e, out int index)
    {
        ArgumentNullException.ThrowIfNull(e);
        return TryGetItemIndexAtCore(e.GetPosition(this), out index);
    }

    private protected override bool TryGetItemIndexAtCore(Point position, out int index)
    {
        if (ScrollHost.Parent != null && ScrollHost.HitTest(new Point(Bounds.X + position.X, Bounds.Y + position.Y)) is ScrollBar)
        {
            index = -1;
            return false;
        }

        return base.TryGetItemIndexAtCore(position, out index);
    }

    private protected override double? ItemCornerRadiusFor(ItemContainer container)
        => OwnsContainerLook(container) ? _presenter.ItemRadius : null;

    private protected override void PrepareRowState(ItemContainer container, int index)
    {
        container.StyleSource = this;

        container.SetIsHovered(index == _hoverIndex);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Handled || !IsEffectivelyEnabled)
        {
            return;
        }

        if (SelectsOn(e) && TryGetItemIndexAt(e, out int index) && CanSelect(index))
        {
            // A finger press may still turn into a scroll, so touch waits for the release to commit.
            // Mouse keeps committing here, where a drag selection has to start.
            if (e.PointerType == PointerType.Touch)
            {
                _touchPressIndex = index;
                e.Handled = true;
                return;
            }

            SelectFromInput(index, e.Modifiers);
            e.Handled = true;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        int pressed = _touchPressIndex;
        _touchPressIndex = -1;
        if (e.Handled || !IsEffectivelyEnabled || pressed < 0 || e.PointerType != PointerType.Touch)
        {
            return;
        }

        if (SelectsOn(e) && TryGetItemIndexAt(e, out int index) && index == pressed)
        {
            SelectFromInput(index, e.Modifiers);
            e.Handled = true;
        }
    }

    /// <summary>Whether the button of a press selects the item under it.</summary>
    private protected virtual bool SelectsOn(MouseEventArgs e) => true;

    private protected virtual void SelectFromInput(int index, ModifierKeys modifiers)
    {
        var multi = MultiView;
        if (multi != null && multi.SelectionMode != ItemsSelectionMode.Single)
        {
            ItemsSelectionInput.HandleClick(multi, index, modifiers, SelectItemRange);
        }
        else
        {
            CommitSelectedIndex(index);
        }

        OnItemActivated(index);
        InvalidateVisual();
    }

    /// <summary>Called when the user chose an item by a press or Enter, after the selection took it.</summary>
    private protected virtual void OnItemActivated(int index)
    {
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        int count = ItemsSource.Count;
        if (count == 0)
        {
            return;
        }

        var multi = MultiView;

        if (multi != null && multi.SelectionMode != ItemsSelectionMode.Single && IsSelectAllShortcut(e))
        {
            SelectAll();
            e.Handled = true;
            InvalidateVisual();
            return;
        }

        int current = SelectedIndex;
        int target = current;
        bool navigated = false;
        switch (e.Key)
        {
            case Key.Up:
            case Key.Down:
            case Key.Left:
            case Key.Right:
            case Key.Home:
            case Key.End:
                navigated = TryGetNavigationTarget(e.Key, current, count, out target);
                e.Handled = navigated;
                break;
            case Key.Enter:
                if (current >= 0)
                {
                    OnItemActivated(current);
                    e.Handled = true;
                }
                break;
        }

        if (navigated)
        {
            if (multi != null && multi.SelectionMode != ItemsSelectionMode.Single)
            {
                ItemsSelectionInput.HandleKeyboardMove(multi, target, (e.Modifiers & ModifierKeys.Shift) != 0, SelectItemRange);
            }
            else
            {
                CommitSelectedIndex(target);
            }

            ScrollIntoView(target);
            InvalidateVisual();
        }
        else if (e.Handled)
        {
            InvalidateVisual();
        }
    }

    /// <summary>Finds the item a navigation key moves the selection to.</summary>
    private protected virtual bool TryGetNavigationTarget(Key key, int current, int count, out int target)
    {
        int step = key is Key.Up or Key.Left or Key.End ? -1 : 1;
        bool handled;
        if (LayoutPanel is INavigablePanel panel)
        {
            handled = TryGetPanelTarget(panel, key, current, count, out target);
        }
        else
        {
            handled = TryGetListNavigationTarget(key, current, count, pageStep: 1, supportsPaging: false, out target);
        }

        if (!handled)
        {
            return false;
        }

        while (target >= 0 && target < count && !CanSelect(target))
        {
            target += step;
        }

        if (target < 0 || target >= count)
        {
            target = current;
        }

        return true;
    }

    private static bool TryGetPanelTarget(INavigablePanel panel, Key key, int current, int count, out int target)
    {
        target = panel.GetNavigationTarget(ToDirection(key), Math.Max(0, current), count);
        if (target < 0)
        {
            return false;
        }

        // Without a selection there is nothing to move from: an arrow selects the first item.
        if (current < 0 && key is not Key.End)
        {
            target = 0;
        }

        return true;
    }

    private static NavigationDirection ToDirection(Key key) => key switch
    {
        Key.Up => NavigationDirection.Up,
        Key.Down => NavigationDirection.Down,
        Key.Left => NavigationDirection.Left,
        Key.Right => NavigationDirection.Right,
        Key.Home => NavigationDirection.First,
        _ => NavigationDirection.Last,
    };

    private protected override void OnItemsChanged(ItemsChange change)
    {
        // VariableHeightItemsPresenter handles Add/Remove/Replace internally:
        // it remaps realized indices and preserves the scroll anchor.
        // Reset and Move hold the realized containers for the next layout to hand back by key.
        if (change.Kind is ItemsChangeKind.Reset or ItemsChangeKind.Move)
        {
            _presenter.HoldRealizedForReset();
        }

        _hoverIndex = -1;
        base.OnItemsChanged(change);
        _selection.TryApplyPending(isFinal: false);
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void OnItemsSelectionChanged(int index)
    {
        if (_suppressItemsSelectionChanged || _selectingRange)
        {
            return;
        }

        if (_selection.SyncAndReport())
        {
            ScrollIntoView(index);
        }

        RefreshContainerSelection();
        InvalidateVisual();
    }

    private void OnItemsSelectedIndicesChanged()
    {
        if (_selectingRange)
        {
            return;
        }

        _selection.SyncFromModel();
        if (!HotReload.HotReloadState.IsRestoring(this))
        {
            SelectedIndicesChanged?.Invoke();
        }
        RefreshContainerSelection();
        InvalidateVisual();
    }

    protected override void OnDispose()
    {
        Unsubscribe(ItemsSource);
        base.OnDispose();
    }
}
