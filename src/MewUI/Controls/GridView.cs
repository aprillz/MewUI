using Aprillz.MewUI.Input;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A scrollable grid of rows with typed columns: column headers, resizing, sorting and row
/// selection over an <see cref="ItemsView{T}"/>.
/// </summary>
[TemplatePart(PART_ITEMS_HOST, typeof(Border), IsRequired = true)]
public partial class GridView : ScrollableItemsBase, IFocusIntoViewHost, IVirtualizedTabNavigationHost, ISelector, IIndexedSelector, IMultiSelector
{
    static GridView() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<GridView>(DefaultStyles.CreateGridViewStyle);

    /// <summary>
    /// The host part of a template: a <see cref="Border"/> the control puts its header row and scrolling rows into.
    /// They are the control's own working elements, so a template without this part cannot show the grid.
    /// </summary>
    public const string PART_ITEMS_HOST = "PART_ItemsHost";

    private GridArea? _gridArea;
    private Border? _itemsHost;

    public static readonly MewProperty<bool> ZebraStripingProperty =
        MewProperty<bool>.Register<GridView>(nameof(ZebraStriping), true, MewPropertyOptions.AffectsRender,
            static (self, _, _) => self.RefreshRowAlternate());

    public static readonly MewProperty<bool> ShowGridLinesProperty =
        MewProperty<bool>.Register<GridView>(nameof(ShowGridLines), false, MewPropertyOptions.AffectsRender,
            static (self, _, _) => self.InvalidateRowVisuals());

    /// <summary>The items the rows show; null shows none.</summary>
    public static readonly MewProperty<ISelectableItemsView> ItemsSourceProperty =
        MewProperty<ISelectableItemsView>.Register<GridView>(nameof(ItemsSource), ItemsView.EmptySelectable, MewPropertyOptions.None,
            static (self, _, newValue) => self.ChangeItemsSource(newValue));

    /// <summary>How the rows are laid out; null uses rows of the theme's height.</summary>
    public static readonly MewProperty<RowsLayout?> ItemsLayoutProperty =
        MewProperty<RowsLayout?>.Register<GridView>(nameof(ItemsLayout), null, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.ApplyItemsLayout());

    public static readonly MewProperty<double> HeaderHeightProperty =
        MewProperty<double>.Register<GridView>(nameof(HeaderHeight), double.NaN, MewPropertyOptions.AffectsLayout);

    public static readonly MewProperty<Thickness> CellPaddingProperty =
        MewProperty<Thickness>.Register<GridView>(nameof(CellPadding), default, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.OnCellPaddingChanged());

    public static readonly MewProperty<double> MaxAutoViewportHeightProperty =
        MewProperty<double>.Register<GridView>(nameof(MaxAutoViewportHeight), 320.0, MewPropertyOptions.AffectsLayout);

    public static readonly MewProperty<int> SelectedIndexProperty =
        MewProperty<int>.Register<GridView>(nameof(SelectedIndex), -1,
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newVal) => self.OnSelectedIndexPropertyChanged(newVal));

    public static readonly MewProperty<ItemsSelectionMode> SelectionModeProperty =
        MewProperty<ItemsSelectionMode>.Register<GridView>(nameof(SelectionMode), ItemsSelectionMode.Single,
            MewPropertyOptions.None,
            static (self, _, newVal) => self.OnSelectionModePropertyChanged(newVal));

    public static readonly MewProperty<object?> SelectedItemProperty =
        MewProperty<object?>.Register<GridView>(nameof(SelectedItem), null,
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newVal) => self.OnSelectedItemPropertyChanged(newVal));

    // Published once the rows are in the new order; the CLR getters read the live sort.
    private static readonly MewPropertyKey<int> SortColumnIndexPropertyKey =
        MewProperty<int>.RegisterReadOnly<GridView>(nameof(SortColumnIndex), -1);

    /// <summary>The active sorted column index, or -1 when source order is displayed.</summary>
    public static readonly MewProperty<int> SortColumnIndexProperty = SortColumnIndexPropertyKey.Property;

    private static readonly MewPropertyKey<GridViewSortDirection> SortDirectionPropertyKey =
        MewProperty<GridViewSortDirection>.RegisterReadOnly<GridView>(nameof(SortDirection), GridViewSortDirection.None);

    /// <summary>The active single-column sort direction.</summary>
    public static readonly MewProperty<GridViewSortDirection> SortDirectionProperty = SortDirectionPropertyKey.Property;

    private static readonly MewPropertyKey<IReadOnlyList<object?>> SelectedItemsPropertyKey =
        MewProperty<IReadOnlyList<object?>>.RegisterReadOnly<GridView>(nameof(SelectedItems), Array.Empty<object?>());
    public static readonly MewProperty<IReadOnlyList<object?>> SelectedItemsProperty = SelectedItemsPropertyKey.Property;

    internal readonly GridViewCore _core = new();
    private readonly SelectionSync _selection;

    private readonly HeaderRow _header;
    private IItemsPresenter _presenter;
    private IDataTemplate _rowTemplate;
    private readonly GridViewColumnCollection _columns;

    private double _rowsExtentHeight;
    private double _columnsExtentWidth;
    private double _rowsViewportHeight;
    private double _rowsViewportWidth;

    public GridView()
    {
        _selection = new SelectionSync(this, SelectedIndexProperty, SelectedItemProperty,
            () => _core.ItemsSource,
            value => SetValue(SelectedItemsPropertyKey, value),
            value => CommitTargetValue(SelectedIndexProperty, value),
            value => CommitTargetValue(SelectedItemProperty, value),
            item =>
            {
                if (!HotReload.HotReloadState.IsRestoring(this))
                {
                    SelectionChanged?.Invoke(item);
                }
            });


        // Rows sit inside the list inset; the header spans the full width and starts its columns where the rows do.
        ScrollHost.Padding = Theme.Metrics.ItemsContainerPadding;
        ScrollHost.CornerRadius = 0;

        _header = new HeaderRow(this);
        RecordTemplatedParent(_header, this);
        _header.Parent = this;

        _columns = new GridViewColumnCollection(this);
        _rowTemplate = CreateRowTemplate();

        _presenter = EffectiveLayout.CreatePresenter();
        InitializePresenter(_presenter);

        ScrollHost.Content = (UIElement)_presenter;
        ScrollHost.ScrollChanged += () =>
        {
            _header.HorizontalOffset = ScrollHost.HorizontalOffset;
        };

        _core.ItemsChanged += OnItemsChanged;
        _core.SelectionChanged += _ => OnItemsSelectionChanged();
        _core.SelectedIndicesChanged += () =>
        {
            _selection.SyncFromModel();
            if (!HotReload.HotReloadState.IsRestoring(this))
            {
                SelectedIndicesChanged?.Invoke();
            }
            RefreshRowSelection();
            InvalidateVisual();
        };
        _core.SortChanged += change =>
        {
            _header.UpdateSortState();
            _header.InvalidateMeasure();
            _header.InvalidateVisual();
            SetValue(SortColumnIndexPropertyKey, _core.SortColumnIndex);
            SetValue(SortDirectionPropertyKey, _core.SortDirection);
            SortChanged?.Invoke(change);
        };
        _core.ColumnsChanged += () =>
        {
            _header.SetColumns(_core.Columns);
            _presenter.RecycleAll();
            InvalidateItemBindings();
            InvalidateMeasure();
            InvalidateArrange();
            InvalidateVisual();
        };

        _tabFocusHelper = new PendingTabFocusHelper(
            getWindow: () => FindVisualRoot() as Window,
            getContainer: idx =>
            {
                FrameworkElement? container = null;
                _presenter.VisitRealized((i, el) => { if (i == idx) container = el; });
                return container;
            });
    }

    /// <summary>Occurs when the selected row changes.</summary>
    public event Action<object?>? SelectionChanged;

    /// <summary>Occurs when a row is double-clicked with the primary mouse button.</summary>
    public event Action<object?>? ItemDoubleClicked;

    /// <summary>Occurs when the active single-column sort changes.</summary>
    public event Action<GridViewSortChange>? SortChanged;

    /// <summary>Gets or sets whether alternating rows use a second background color (zebra striping).</summary>
    public bool ZebraStriping
    {
        get => GetValue(ZebraStripingProperty);
        set => SetValue(ZebraStripingProperty, value);
    }

    /// <summary>Gets or sets whether lines are drawn between rows and columns.</summary>
    public bool ShowGridLines
    {
        get => GetValue(ShowGridLinesProperty);
        set => SetValue(ShowGridLinesProperty, value);
    }

    /// <summary>Gets or sets how the rows are laid out; null uses rows of the theme's height.</summary>
    public RowsLayout? ItemsLayout
    {
        get => GetValue(ItemsLayoutProperty);
        set => SetValue(ItemsLayoutProperty, value);
    }

    /// <summary>
    /// Gets the columns. A column is in one grid at a time, and a change to one shows while it is.
    /// </summary>
    public IList<GridViewColumn> Columns => _columns;

    private RowsLayout EffectiveLayout => ItemsLayout ?? new RowsLayout { ItemHeight = DefaultRowHeight };

    private double DefaultRowHeight => Math.Max(Theme.Metrics.BaseControlHeight, 24);

    private void ApplyItemsLayout()
    {
        var layout = EffectiveLayout;
        if (_presenter != null && !layout.TryApply(_presenter))
        {
            SetPresenter(layout.CreatePresenter());
        }
    }

    /// <summary>Gets or sets the header row height in DIPs; NaN uses the theme default.</summary>
    public double HeaderHeight
    {
        get => GetValue(HeaderHeightProperty);
        set => SetValue(HeaderHeightProperty, value);
    }

    /// <summary>Gets or sets the padding applied to each cell.</summary>
    public Thickness CellPadding
    {
        get => GetValue(CellPaddingProperty);
        set => SetValue(CellPaddingProperty, value);
    }

    /// <summary>
    /// Gets or sets the maximum height, in DIPs, the rows viewport grows to when the grid sizes to
    /// its content.
    /// </summary>
    public double MaxAutoViewportHeight
    {
        get => GetValue(MaxAutoViewportHeightProperty);
        set => SetValue(MaxAutoViewportHeightProperty, value);
    }

    /// <summary>Gets or sets the selected row index, or -1 when nothing is selected.</summary>
    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    /// <summary>Gets or sets the selected item, or null when nothing is selected.</summary>
    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    /// <summary>
    /// Gets or sets the selection mode; multi-selection needs an items source that supports it
    /// (e.g. from
    /// <see cref="ItemsView.Create{T}(IReadOnlyList{T}, System.Func{T, string}, System.Func{T, object})"/>
    /// ), otherwise the mode stays <see cref="ItemsSelectionMode.Single"/>.
    /// </summary>
    public ItemsSelectionMode SelectionMode
    {
        get => GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    private void OnSelectionModePropertyChanged(ItemsSelectionMode mode)
        => _core.SelectionMode = mode;

    /// <summary>Gets the selected row indices in ascending order.</summary>
    public IReadOnlyList<int> SelectedIndices => _selection.SelectedIndices;

    /// <summary>Gets the selected items in ascending index order (read-only, bindable).</summary>
    public IReadOnlyList<object?> SelectedItems => GetValue(SelectedItemsProperty);

    /// <summary>Returns whether the row at <paramref name="index"/> is selected.</summary>
    public bool IsSelected(int index) => _selection.IsSelected(index);

    /// <summary>Selects every row (multi-selection modes only; no-op otherwise).</summary>
    public void SelectAll() => _selection.SelectAll();

    /// <summary>Clears the entire selection.</summary>
    public void ClearSelection() => _selection.ClearSelection();

    /// <summary>Selects the inclusive range [start, end], replacing the current selection (multi only).</summary>
    public void SelectRange(int start, int end) => _selection.SelectRange(start, end);

    /// <summary>Occurs when the set of selected rows changes (multi-select).</summary>
    public event Action? SelectedIndicesChanged;

    // The pointer-down event that already applied selection. Row and cell handlers both funnel
    // here with the same args instance; comparing it deduplicates without marking the event
    // Handled, which would suppress interactive cell content (e.g. a ComboBox opening its popup).
    private MouseEventArgs? _lastSelectionAppliedEvent;
    // Row a finger pressed, held until the release decides between a tap and a scroll.
    private int _touchPressRow = -1;

    // Shared selection entry for row/cell pointer-down. Selection observes the click, it does not consume it.
    internal void HandleRowPointerDown(int rowIndex, MouseEventArgs e)
    {
        if (!IsEffectivelyEnabled)
        {
            return;
        }

        if (ReferenceEquals(_lastSelectionAppliedEvent, e))
        {
            return;
        }
        _lastSelectionAppliedEvent = e;

        // A finger press may still turn into a scroll, so touch waits for the release to commit.
        // Mouse keeps committing here, where a drag selection has to start.
        if (e.PointerType == PointerType.Touch)
        {
            _touchPressRow = rowIndex;
            return;
        }

        SelectRow(rowIndex, e);
    }

    internal void HandleRowPointerUp(int rowIndex, MouseEventArgs e)
    {
        int pressed = _touchPressRow;
        _touchPressRow = -1;
        if (!IsEffectivelyEnabled || pressed != rowIndex || e.PointerType != PointerType.Touch)
        {
            return;
        }

        SelectRow(rowIndex, e);
    }

    private void SelectRow(int rowIndex, MouseEventArgs e)
    {
        var multi = _core.MultiView;
        if (multi != null && multi.SelectionMode != ItemsSelectionMode.Single)
        {
            ItemsSelectionInput.HandleClick(multi, rowIndex, e.Modifiers);
        }
        else
        {
            CommitTargetValue(SelectedIndexProperty, rowIndex);
        }

        if (e.ClickCount >= 2)
        {
            ItemDoubleClicked?.Invoke(_core.ItemsSource.GetItem(rowIndex));
        }
    }

    protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        base.OnThemeChanged(oldTheme, newTheme);
        _core.ResetAutoDesiredWidths();
        ScrollHost.Padding = newTheme.Metrics.ItemsContainerPadding;
        InvalidateItemBindings();
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled || !IsEffectivelyEnabled)
        {
            return;
        }

        int count = _core.ItemsSource.Count;
        if (count <= 0)
        {
            return;
        }

        int current = SelectedIndex >= 0 ? SelectedIndex : 0;
        var multi = _core.MultiView;

        if (multi != null && multi.SelectionMode != ItemsSelectionMode.Single && IsSelectAllShortcut(e))
        {
            multi.SelectRange(0, count - 1, clearExisting: true);
            e.Handled = true;
            Focus();
            InvalidateVisual();
            return;
        }

        int target = current;
        switch (e.Key)
        {
            case Key.Up:
            case Key.Down:
            case Key.Home:
            case Key.End:
            case Key.PageUp:
            case Key.PageDown:
                e.Handled = TryGetListNavigationTarget(e.Key, current, count, ResolvePageStep(count), supportsPaging: true, out target);
                break;
        }

        if (e.Handled)
        {
            if (multi != null && multi.SelectionMode != ItemsSelectionMode.Single)
            {
                ItemsSelectionInput.HandleKeyboardMove(multi, target, (e.Modifiers & ModifierKeys.Shift) != 0);
            }
            else
            {
                CommitTargetValue(SelectedIndexProperty, target);
            }

            Focus();
            InvalidateVisual();
        }
    }

    private void OnCellPaddingChanged()
    {
        _core.ResetAutoDesiredWidths();
        InvalidateItemBindings();
    }

    private void InvalidateGridItemBindings() => InvalidateItemBindings();

    private int ResolvePageStep(int count)
    {
        double rowH = GetPixelAlignedRowHeight();
        if (rowH <= 0)
        {
            return 1;
        }

        double viewport = _rowsViewportHeight;
        if (viewport <= 0 || double.IsNaN(viewport) || double.IsInfinity(viewport))
        {
            return 1;
        }

        int step = (int)Math.Floor(viewport / rowH);
        return Math.Clamp(step, 1, Math.Max(1, count));
    }

    bool IFocusIntoViewHost.OnDescendantFocused(UIElement focusedElement)
    {
        if (focusedElement == this)
        {
            return false;
        }

        EnsureHorizontalIntoView(focusedElement);

        if (!TryFindRealizedIndex(_presenter, focusedElement, out int found, out _) || found >= _core.ItemsSource.Count)
        {
            return false;
        }

        if (SelectedIndex != found)
        {
            CommitTargetValue(SelectedIndexProperty, found);
        }
        else
        {
            ScrollIntoView(found);
        }

        return true;
    }

    private void EnsureHorizontalIntoView(UIElement focusedElement)
    {
        if (_core.Columns.Count == 0)
        {
            return;
        }

        if (!TryGetContentBounds(out var contentLocal, out double headerH))
        {
            return;
        }

        double viewportW = Math.Max(0, contentLocal.Width);
        if (viewportW <= 0 || double.IsNaN(viewportW) || double.IsInfinity(viewportW))
        {
            return;
        }

        double extentW = _columnsExtentWidth;
        if (extentW <= 0 || double.IsNaN(extentW) || double.IsInfinity(extentW))
        {
            extentW = ComputeColumnsExtentWidth();
        }

        if (extentW <= viewportW + 0.5)
        {
            return;
        }

        var size = focusedElement.RenderSize;
        var localRect = new Rect(0, 0, size.Width, size.Height);

        Rect rectInGrid;
        try
        {
            rectInGrid = focusedElement.TranslateRect(localRect, this);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        // Both rectInGrid and contentLocal are in this GridView's coordinate space.
        double movement = ItemsViewportMath.ComputeOffsetToBringIntoView(
            rectInGrid.Left - contentLocal.X, rectInGrid.Width, viewportW, currentOffset: 0);
        if (movement == 0)
        {
            return;
        }

        double oldOffset = ScrollHost.HorizontalOffset;
        double newOffset = Math.Clamp(oldOffset + movement, 0, Math.Max(0, extentW - viewportW));

        if (!newOffset.Equals(oldOffset))
        {
            ScrollHost.SetScrollOffsets(newOffset, ScrollHost.VerticalOffset);
        }
    }

    bool IVirtualizedTabNavigationHost.TryMoveFocusFromDescendant(UIElement focusedElement, bool moveForward)
    {
        if (!IsEffectivelyEnabled || _core.ItemsSource.Count == 0)
        {
            return false;
        }

        if (!TryFindRealizedIndex(_presenter, focusedElement, out int found, out var foundContainer))
        {
            return false;
        }

        // Check whether there are more focusable elements in this container.
        var edge = moveForward
            ? FocusManager.FindLastFocusable(foundContainer)
            : FocusManager.FindFirstFocusable(foundContainer);
        bool hasMoreFocusable = edge != null && !ReferenceEquals(edge, focusedElement);

        if (hasMoreFocusable)
        {
            if (IsItemInViewport(found))
            {
                // Item is on-screen - let normal Tab navigation handle intra-item movement.
                return false;
            }

            // Item is off-screen (focus-pinned). We can't return false here because
            // FocusManager's flat-list Tab would move focus within the same container,
            // then ScrollViewer.OnDescendantFocused fires first (before GridView) and
            // uses the element's stale Bounds - resulting in no vertical scroll.
            // Instead, scroll this item into view and move focus ourselves.
            ScrollIntoView(found);
            var next = FindNextFocusableInContainer(foundContainer, focusedElement, moveForward);
            if (next != null && FindVisualRoot() is Window window)
            {
                window.FocusManager.SetFocus(next);
                return true;
            }

            return false;
        }

        int targetIndex = moveForward ? found + 1 : found - 1;
        if (targetIndex < 0 || targetIndex >= _core.ItemsSource.Count)
        {
            return false;
        }

        CommitTargetValue(SelectedIndexProperty, targetIndex);
        ScrollIntoView(targetIndex);
        _tabFocusHelper.Schedule(targetIndex, moveForward);
        return true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);

        if (e.Handled)
        {
            return;
        }

        bool canVScroll = _rowsExtentHeight > _rowsViewportHeight + 0.5;
        bool canHScroll = _columnsExtentWidth > _rowsViewportWidth + 0.5;
        bool handled = false;

        if (canVScroll && e.Delta.Y != 0)
        {
            ScrollHost.ScrollBy(-e.Delta.Y);
            handled = true;
        }
        if (canHScroll && e.Delta.X != 0)
        {
            ScrollHost.ScrollByHorizontal(-e.Delta.X);
            handled = true;
        }
        if (handled)
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// Gets or sets the items source; assign an <see cref="ItemsView{T}"/> (e.g. from
    /// <see cref="ItemsView.Create{T}(IReadOnlyList{T}, System.Func{T, string}, System.Func{T, object})"/>
    /// ) to display typed rows alongside typed columns.
    /// </summary>
    [FluentExcluded("Configured through the Items builder")]
    public ISelectableItemsView ItemsSource
    {
        get => _core.SourceItemsView;
        set => SetValue(ItemsSourceProperty, value ?? ItemsView.EmptySelectable);
    }

    // Selection indices address the displayed order, which can differ from ItemsSource after sorting.
    internal ISelectableItemsView DisplayedItems => _core.ItemsSource;

    private void ChangeItemsSource(ISelectableItemsView value)
    {
        _core.SetItems(value);
        _selection.TryApplyPending(isFinal: true);
    }

    /// <summary>Gets the active sorted column index, or -1 when source order is displayed.</summary>
    public int SortColumnIndex => _core.SortColumnIndex;

    /// <summary>Gets the active single-column sort direction.</summary>
    public GridViewSortDirection SortDirection => _core.SortDirection;

    /// <summary>Applies a local sort using the comparer registered on the specified column.</summary>
    public void SortByColumn(int columnIndex, GridViewSortDirection direction)
        => _core.SortByColumn(columnIndex, direction);

    /// <summary>Clears the active sort and restores current source order.</summary>
    public void ClearSort() => _core.ClearSort();

    /// <summary>
    /// Attempts to find the item (row) index at the specified position in this control's coordinates.
    /// </summary>
    public bool TryGetItemIndexAt(Point position, out int index)
        => TryGetItemIndexAtCore(position, out index);

    /// <summary>
    /// Attempts to find the item (row) index for a mouse event routed by the window input router.
    /// </summary>
    public bool TryGetItemIndexAt(MouseEventArgs e, out int index)
    {
        ArgumentNullException.ThrowIfNull(e);
        return TryGetItemIndexAtCore(e.GetPosition(this), out index);
    }

    private bool TryGetItemIndexAtCore(Point position, out int index)
    {
        index = -1;

        // Don't treat scrollbar interaction as item hit/activation.
        var windowPoint = new Point(Bounds.X + position.X, Bounds.Y + position.Y);
        if (ScrollHost.HitTest(windowPoint) is ScrollBar)
        {
            return false;
        }

        if (!TryGetContentBounds(out var contentBounds, out double headerH))
        {
            return false;
        }

        var rowsInset = ScrollHost.Padding;
        double rowsHeight = Math.Max(0, contentBounds.Height - headerH - rowsInset.VerticalThickness);
        double rowsY = contentBounds.Y + headerH + rowsInset.Top;
        if (rowsHeight <= 0)
        {
            return false;
        }

        if (position.Y < rowsY || position.Y >= rowsY + rowsHeight)
        {
            return false;
        }

        return _presenter.TryGetItemIndexAtY(position.Y - rowsY + ScrollHost.VerticalOffset, out index);
    }

    /// <summary>
    /// Attempts to find the column index at the specified position in this control's coordinates.
    /// Returns <see langword="true"/> only when the position is over the header or a row area.
    /// </summary>
    public bool TryGetColumnIndexAt(Point position, out int columnIndex)
        => TryGetColumnIndexAtCore(position, out columnIndex);

    /// <summary>
    /// Attempts to find the column index for a mouse event routed by the window input router.
    /// </summary>
    public bool TryGetColumnIndexAt(MouseEventArgs e, out int columnIndex)
    {
        ArgumentNullException.ThrowIfNull(e);
        return TryGetColumnIndexAtCore(e.GetPosition(this), out columnIndex);
    }

    private bool TryGetColumnIndexAtCore(Point position, out int columnIndex)
    {
        columnIndex = -1;

        // Don't treat scrollbar interaction as column hit.
        var windowPoint = new Point(Bounds.X + position.X, Bounds.Y + position.Y);
        if (ScrollHost.HitTest(windowPoint) is ScrollBar)
        {
            return false;
        }

        if (!TryGetContentBounds(out var contentBounds, out double headerH))
        {
            return false;
        }

        double y0 = contentBounds.Y;
        double y1 = contentBounds.Y + contentBounds.Height;
        if (position.Y < y0 || position.Y >= y1)
        {
            return false;
        }

        return TryGetColumnIndexAtX(position.X, contentBounds, out columnIndex);
    }

    /// <summary>
    /// Attempts to find the cell (row/column) indices at the specified position in this control's coordinates.
    /// When the position is over the header, returns <see langword="true"/> with <paramref name="isHeader"/> set
    /// and <paramref name="rowIndex"/> set to -1.
    /// </summary>
    public bool TryGetCellIndexAt(Point position, out int rowIndex, out int columnIndex, out bool isHeader)
        => TryGetCellIndexAtCore(position, out rowIndex, out columnIndex, out isHeader);

    /// <summary>
    /// Attempts to find the cell (row/column) indices for a mouse event routed by the window input router.
    /// </summary>
    public bool TryGetCellIndexAt(MouseEventArgs e, out int rowIndex, out int columnIndex, out bool isHeader)
    {
        ArgumentNullException.ThrowIfNull(e);
        return TryGetCellIndexAtCore(e.GetPosition(this), out rowIndex, out columnIndex, out isHeader);
    }

    private bool TryGetCellIndexAtCore(Point position, out int rowIndex, out int columnIndex, out bool isHeader)
    {
        rowIndex = -1;
        columnIndex = -1;
        isHeader = false;

        // Don't treat scrollbar interaction as cell hit.
        var windowPoint = new Point(Bounds.X + position.X, Bounds.Y + position.Y);
        if (ScrollHost.HitTest(windowPoint) is ScrollBar)
        {
            return false;
        }

        if (!TryGetContentBounds(out var contentBounds, out double headerH))
        {
            return false;
        }

        double headerY0 = contentBounds.Y;
        double headerY1 = contentBounds.Y + headerH;
        if (position.Y >= headerY0 && position.Y < headerY1)
        {
            if (!TryGetColumnIndexAtX(position.X, contentBounds, out columnIndex))
            {
                return false;
            }

            isHeader = true;
            rowIndex = -1;
            return true;
        }

        if (!TryGetItemIndexAtCore(position, out rowIndex))
        {
            return false;
        }

        if (!TryGetColumnIndexAtX(position.X, contentBounds, out columnIndex))
        {
            return false;
        }

        isHeader = false;
        return true;
    }

    private bool TryGetContentBounds(out Rect contentBounds, out double headerHeight)
    {
        contentBounds = default;
        headerHeight = 0;

        var dpiScale = GetDpi() / 96.0;
        Rect innerBounds;
        if (_gridArea != null)
        {
            var area = _gridArea.Bounds;
            innerBounds = new Rect(area.X - Bounds.X, area.Y - Bounds.Y, area.Width, area.Height);
        }
        else
        {
            var bounds = GetSnappedBorderBounds(new Rect(0, 0, Bounds.Width, Bounds.Height));
            innerBounds = bounds.Deflate(new Thickness(GetBorderVisualInset()));
        }

        var viewportBounds = innerBounds;
        // Viewport/clip rect should not shrink due to edge rounding; snap outward.
        contentBounds = LayoutRounding.SnapViewportRectToPixels(viewportBounds.Deflate(Padding), dpiScale);
        headerHeight = ResolveHeaderHeight();

        if (contentBounds.Width <= 0 || contentBounds.Height <= 0 || headerHeight < 0 ||
            double.IsNaN(contentBounds.Width) || double.IsNaN(contentBounds.Height) ||
            double.IsInfinity(contentBounds.Width) || double.IsInfinity(contentBounds.Height))
        {
            return false;
        }

        return true;
    }

    private bool TryGetColumnIndexAtX(double x, Rect contentBounds, out int columnIndex)
    {
        columnIndex = -1;
        double contentX = contentBounds.X + ScrollHost.Padding.Left;
        double contentWidth = Math.Max(0, contentBounds.Width - ScrollHost.Padding.HorizontalThickness);

        if (x < contentX || x >= contentX + contentWidth)
        {
            return false;
        }

        // Account for horizontal scroll: columns are laid out starting at (contentX - offset).
        x += ScrollHost.HorizontalOffset;

        // Hit-test column by accumulated widths.
        double cur = contentX;
        for (int i = 0; i < _core.Columns.Count; i++)
        {
            double w = Math.Max(0, _core.Columns[i].ActualWidth);
            double next = cur + w;
            if (x >= cur && x < next)
            {
                columnIndex = i;
                return true;
            }
            cur = next;
        }

        return false;
    }

    internal void AddColumnRange(IReadOnlyList<GridViewColumn> columns) => _columns.AddRange(columns);

    /// <summary>Called after the column collection changed.</summary>
    internal void OnColumnsChanged() => _core.SetColumns(_columns);

    internal void OnColumnHeaderChanged()
    {
        _header.SetColumns(_core.Columns);
        _header.InvalidateMeasure();
        _header.InvalidateVisual();
        InvalidateMeasure();
    }

    internal void OnColumnTemplateChanged() => _core.InvalidateColumns();

    internal void OnColumnSortComparerChanged(GridViewColumn column)
    {
        _core.OnSortComparerChanged(column);
        OnColumnHeaderChanged();
    }

    internal void OnColumnSizeChanged(GridViewColumn column)
    {
        if (column.Width.IsAuto)
        {
            MeasureRealizedAutoColumn(_core.IndexOf(column));
        }

        InvalidateColumnSizing();
        _header.InvalidateArrange();
        _header.InvalidateVisual();
    }

    // Drawing order: the scroll viewer is painted over the header row.
    protected override bool VisitScrollChildren(Func<Element, bool> visitor)
    {
        if (_gridArea != null && TemplateVisualRoot is Element root)
        {
            return visitor(root);
        }

        return visitor(_header) && visitor(ScrollHost);
    }

    private protected override Element? TemplateItemsArea => _gridArea;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _itemsHost = GetRequiredTemplateChild<Border>(PART_ITEMS_HOST);
        _header.Parent = null;
        ScrollHost.Parent = null;
        _gridArea = new GridArea(this);
        _itemsHost.Child = _gridArea;
    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();
        if (_itemsHost == null || _gridArea == null)
        {
            return;
        }

        _gridArea.Release();
        if (ReferenceEquals(_itemsHost.Child, _gridArea))
        {
            _itemsHost.Child = null;
        }

        _gridArea = null;
        _itemsHost = null;
        _header.Parent = this;
        ScrollHost.Parent = this;
        InvalidateMeasure();
    }

    /// <summary>Holds the header row and the scroll viewer in the host part, laying them out as the control does without a template.</summary>
    private sealed class GridArea : FrameworkElement, IVisualTreeHost
    {
        private readonly GridView _owner;

        public GridArea(GridView owner)
        {
            _owner = owner;
            owner._header.Parent = this;
            owner.ScrollHost.Parent = this;
        }

        public void Release()
        {
            _owner._header.Parent = null;
            _owner.ScrollHost.Parent = null;
        }

        protected override Size MeasureContent(Size availableSize) => _owner.MeasureGrid(availableSize, 0);

        protected override void ArrangeContent(Rect bounds) => _owner.ArrangeGrid(bounds);

        protected override ChildClip? GetChildClip(UIElement child)
            => ChildClip.Rounded(LayoutRounding.MakeClipRect(Bounds.Deflate(_owner.Padding), GetDpi() / 96.0), 0);

        bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
            => visitor(_owner._header) && visitor(_owner.ScrollHost);
    }

    protected override ChildClip? GetChildClip(UIElement child)
    {
        if (_gridArea != null)
        {
            return base.GetChildClip(child);
        }

        var bounds = GetSnappedBorderBounds(Bounds);
        double dpiScale = GetDpi() / 96.0;
        double borderInset = GetBorderVisualInset();
        var clipRect = LayoutRounding.MakeClipRect(
            bounds.Deflate(new Thickness(borderInset)).Deflate(Padding), dpiScale);
        double clipRadius = Math.Max(0, LayoutRounding.RoundToPixel(CornerRadius, dpiScale) - borderInset);
        clipRadius = Math.Min(clipRadius, Math.Min(clipRect.Width, clipRect.Height) / 2);
        return ChildClip.Rounded(clipRect, clipRadius);
    }

    protected override Size MeasureContent(Size availableSize)
        => IsTemplateApplied ? base.MeasureContent(availableSize) : MeasureGrid(availableSize, GetBorderVisualInset());

    private Size MeasureGrid(Size availableSize, double borderInset)
    {
        var rowsInset = ScrollHost.Padding;

        double widthLimit = double.IsPositiveInfinity(availableSize.Width)
            ? double.PositiveInfinity
            : Math.Max(0, availableSize.Width - Padding.HorizontalThickness - borderInset * 2 - rowsInset.HorizontalThickness);

        double headerH = ResolveHeaderHeight();
        _header.MeasureAutoColumns(headerH);
        _columnsExtentWidth = _core.ResolveColumnWidths(widthLimit, out bool columnsChanged);
        if (columnsChanged)
        {
            // Measure can resolve new Auto widths after rows were realized in the previous
            // arrange round. The outer GridView bounds may be unchanged, but its header and
            // rows still need another arrange with the new column geometry.
            InvalidateArrangeForCurrentLayoutPass();
        }

        // Star columns claim their share of the final width in arrange, so neither the desired width
        // nor the scroll extent may grow with whatever width the container happened to offer.
        double unstretchedWidth = _core.ProbeColumnsExtent(double.PositiveInfinity);

        double contentWidth = double.IsPositiveInfinity(widthLimit)
            ? _columnsExtentWidth
            : Math.Min(_columnsExtentWidth, widthLimit);

        _presenter.ItemHeightHint = ResolveRowHeight();
        _rowsExtentHeight = _presenter is FixedHeightItemsPresenter
            ? _core.ItemsSource.Count * GetPixelAlignedRowHeight()
            : _presenter.Extent.Height;

        double desiredRowsHeight;
        if (double.IsPositiveInfinity(availableSize.Height))
        {
            desiredRowsHeight = _rowsExtentHeight <= 0 ? 0 : Math.Min(_rowsExtentHeight, MaxAutoViewportHeight);
        }
        else
        {
            desiredRowsHeight = Math.Max(0, availableSize.Height - headerH - Padding.VerticalThickness - borderInset * 2 - rowsInset.VerticalThickness);
        }

        _presenter.ExtentWidth = unstretchedWidth;

        _header.HorizontalOffset = ScrollHost.HorizontalOffset;
        _header.Measure(new Size(Math.Max(0, contentWidth + rowsInset.HorizontalThickness), headerH));

        ScrollHost.Measure(new Size(
            double.IsPositiveInfinity(contentWidth) ? double.PositiveInfinity : Math.Max(0, contentWidth + rowsInset.HorizontalThickness),
            double.IsPositiveInfinity(desiredRowsHeight) ? double.PositiveInfinity : Math.Max(0, desiredRowsHeight + rowsInset.VerticalThickness)));

        double desiredWidth = double.IsPositiveInfinity(widthLimit)
            ? unstretchedWidth
            : Math.Min(unstretchedWidth, widthLimit);

        var desired = new Size(
            Math.Max(0, desiredWidth + rowsInset.HorizontalThickness),
            Math.Max(0, headerH + desiredRowsHeight + rowsInset.VerticalThickness));
        return desired
            .Inflate(Padding)
            .Inflate(new Thickness(borderInset));
    }

    protected override void ArrangeContent(Rect bounds)
    {
        if (IsTemplateApplied)
        {
            base.ArrangeContent(bounds);
            return;
        }

        ArrangeGrid(GetSnappedBorderBounds(bounds).Deflate(new Thickness(GetBorderVisualInset())));
    }

    private void ArrangeGrid(Rect innerBounds)
    {
        var dpiScale = GetDpi() / 96.0;
        var contentBounds = innerBounds.Deflate(Padding);

        double headerH = ResolveHeaderHeight();

        // Measure owns the presenter's scroll extent. Arrange may legitimately resolve Star
        // columns to a different final width: for example, a WrapPanel measures its children
        // with infinite width to obtain their natural size and then arranges them into a finite
        // slot. Feeding that final width back into measure makes the columns (and presenter
        // extent) alternate between their natural minimum and the arranged viewport forever.
        //
        // Rows are measured by the presenter against the final layout width below, so updating
        // ActualWidth here is sufficient; it must not invalidate measure or rewrite the measured
        // scroll extent.
        var rowsInset = ScrollHost.Padding;
        _columnsExtentWidth = _core.ResolveColumnWidths(Math.Max(0, contentBounds.Width - rowsInset.HorizontalThickness), out _);

        _rowsViewportWidth = LayoutRounding.RoundToPixel(Math.Max(0, contentBounds.Width - rowsInset.HorizontalThickness), dpiScale);
        _rowsViewportHeight = LayoutRounding.RoundToPixel(Math.Max(0, contentBounds.Height - headerH - rowsInset.VerticalThickness), dpiScale);

        var rowsViewport = new Rect(
            contentBounds.X,
            contentBounds.Y + headerH,
            Math.Max(0, contentBounds.Width),
            Math.Max(0, contentBounds.Height - headerH));

        // Apply the rebind hint BEFORE the scroll viewer arranges the presenter so this
        // frame's arrange picks it up. Setting it after ScrollHost.Arrange would defer
        // the rebind to the next frame, producing a one-frame flicker where the row's
        // stale index disagrees with the just-shifted SelectedIndex (visible as the
        // selection appearing to release then reattach right after a prepend/remove).
        _presenter.ItemBindingGeneration = ItemBindingGeneration;

        ScrollHost.Arrange(rowsViewport);

        // ScrollViewer clamps its offsets while arranging against the latest extent. Auto-fit
        // can shrink that extent, so arrange the header only after the clamp; otherwise its text
        // keeps the old offset for this frame while separators render with the new offset.
        _header.HorizontalOffset = ScrollHost.HorizontalOffset;
        _header.ColumnInset = rowsInset;
        _header.Arrange(new Rect(contentBounds.X, contentBounds.Y, Math.Max(0, contentBounds.Width), headerH));

        if (TryConsumeScrollIntoViewRequest(out var request))
        {
            if (request.Kind == ScrollIntoViewRequestKind.Selected)
            {
                ScrollSelectedIntoView();
            }
            else if (request.Kind == ScrollIntoViewRequestKind.Index)
            {
                ScrollIntoView(request.Index);
            }
        }
    }

    protected override void OnRender(IGraphicsContext context)
    {
        // A template owns the control's entire visuals.
        if (IsTemplateApplied)
        {
            return;
        }

        var bounds = GetSnappedBorderBounds(Bounds);
        var bg = GetValue(BackgroundProperty);
        var borderColor = GetValue(BorderBrushProperty);
        DrawBackgroundAndBorder(context, bounds, bg, borderColor, BorderThickness, CornerRadius);
    }

    // Rows draw the grid lines, so they are told when the grid stops or starts showing them.
    private void InvalidateRowVisuals()
        => VisualTree.Visit(this, static element =>
        {
            if (element is GridViewRow row)
            {
                row.InvalidateVisual();
            }
        });

    private double ComputeColumnsExtentWidth()
    {
        double total = 0;
        for (int i = 0; i < _core.Columns.Count; i++)
        {
            total += Math.Max(0, _core.Columns[i].ActualWidth);
        }
        return total;
    }

    internal void ReportAutoDesiredWidth(int columnIndex, double desiredWidth)
    {
        if (!_core.ReportAutoDesiredWidth(columnIndex, desiredWidth))
        {
            return;
        }

        if (_presenter is VariableHeightItemsPresenter variableHeightPresenter)
        {
            variableHeightPresenter.InvalidateHeights();
        }
        InvalidateMeasure();
    }

    private void MeasureRealizedAutoColumn(int columnIndex)
    {
        _presenter.VisitRealized((_, element) =>
        {
            if (element is GridViewRow row)
            {
                row.MeasureAutoColumn(columnIndex);
            }
        });
    }

    private void InvalidateColumnSizing()
    {
        InvalidateGridItemBindings();
        if (_presenter is VariableHeightItemsPresenter variableHeightPresenter)
        {
            variableHeightPresenter.InvalidateHeights();
        }
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void BindRowTemplate(FrameworkElement element, object? item, int index, TemplateContext context)
    {
        var row = (GridViewRow)element;
        row.EnsureColumns(_core.Columns, _core.ColumnsVersion);
        row.ResetForItem();
        row.Bind(item, index);
        row.SetIsSelected(_core.IsItemSelected(index));
        ConfigureRowAlternate(row, index);
        PrepareRowForItem(row, item, index);
        if (_prepareRow != null)
        {
            row.BeginHook();
            try
            {
                _prepareRow(row, item, index, context);
            }
            finally
            {
                row.EndHook();
            }
        }
    }

    private IDataTemplate CreateRowTemplate()
        => new DelegateTemplate<object?>(
            build: _ => CreateStyledRow(),
            bind: BindRowTemplate,
            unbind: UnbindRowTemplate);

    private GridViewRow CreateStyledRow()
    {
        var row = CreateRowForItem();
        if (ItemContainerStyleName is string styleName)
        {
            row.StyleName = styleName;
        }

        return row;
    }

    private protected override void ReapplyItemTemplate()
    {
        _rowTemplate = CreateRowTemplate();
        _presenter.ItemTemplate = _rowTemplate;
    }

    private void UnbindRowTemplate(FrameworkElement element, object? item, int index, TemplateContext context)
    {
        var row = (GridViewRow)element;
        _clearRow?.Invoke(row, item, index, context);
        ClearRowForItem(row, item);
        row.Recycle();
        row.SetIsSelected(false);
    }

    /// <summary>
    /// Creates a row. Rows are recycled across items, so one is not tied to the item it is created for.
    /// </summary>
    protected virtual GridViewRow CreateRowForItem() => new(this);

    /// <summary>
    /// Prepares a row for the item it now holds, after its cells are bound and before the application's prepare hook.
    /// </summary>
    /// <remarks>
    /// The row keeps what this sets when it is recycled: set the same properties for every item, or put them back in
    /// <see cref="ClearRowForItem"/>.
    /// </remarks>
    protected virtual void PrepareRowForItem(GridViewRow row, object? item, int index)
    {
    }

    /// <summary>Cleans a row up when it gives its item back, after the application's clear hook.</summary>
    protected virtual void ClearRowForItem(GridViewRow row, object? item)
    {
    }

    private PrepareContainerHandler<GridViewRow, object?>? _prepareRow;
    private PrepareContainerHandler<GridViewRow, object?>? _clearRow;

    /// <summary>
    /// Sets the row-prepare hook, invoked after a row's cells are bound. Use the typed
    /// <c>PrepareContainer</c> extension.
    /// </summary>
    internal void SetPrepareRow(PrepareContainerHandler<GridViewRow, object?>? hook)
    {
        _prepareRow = hook;
        InvalidateItemBindings();
    }

    /// <summary>
    /// Sets the row-clear hook, invoked before a row takes another item. Use the typed
    /// <c>ClearContainer</c> extension.
    /// </summary>
    internal void SetClearRow(PrepareContainerHandler<GridViewRow, object?>? hook)
    {
        _clearRow = hook;
        InvalidateItemBindings();
    }

    /// <summary>
    /// Gets the row currently showing the item at <paramref name="index"/>. False when that item
    /// is not realized, which is the normal state of one scrolled out of view.
    /// </summary>
    /// <remarks>
    /// Rows are recycled: use the result at once rather than keeping it, since it may hold another
    /// item after the next layout.
    /// </remarks>
    public bool TryGetContainer(int index, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out GridViewRow? row)
        => TryFindRealizedContainer(_presenter, index, out row);

    /// <summary>Visits the rows currently realized, with their item index.</summary>
    internal void VisitRealizedRows(Action<int, GridViewRow> visitor)
        => _presenter.VisitRealized((index, element) =>
        {
            if (element is GridViewRow row)
            {
                visitor(index, row);
            }
        });

    /// <summary>Gives a row the alternating-row state and color it draws with.</summary>
    private void ConfigureRowAlternate(GridViewRow row, int index)
    {
        var background = ZebraStriping ? ThemeColors.AlternateRow(Theme) : Color.Transparent;
        row.SetAlternate((index & 1) == 1, background);
    }

    private void RefreshRowAlternate()
    {
        _presenter.VisitRealized((index, element) =>
        {
            if (element is GridViewRow row)
            {
                ConfigureRowAlternate(row, index);
            }
        });
    }

    private void RefreshRowSelection()
    {
        _presenter.VisitRealized((index, element) =>
        {
            if (element is GridViewRow row)
            {
                row.SetIsSelected(_core.IsItemSelected(index));
            }
        });
    }

    private void OnItemsChanged(ItemsChange change)
    {
        _presenter.ItemsSource = _core.ItemsSource;
        // Presenters handle Add/Remove/Replace internally (remapping realized indices,
        // updating height caches and offsets). A Reset is a wholesale change: the realized rows are
        // held and handed back to their items by key at the next layout.
        if (change.Kind == ItemsChangeKind.Reset)
        {
            _core.ResetAutoDesiredWidths();
            _presenter.HoldRealizedForReset();
            if (_presenter is VariableHeightItemsPresenter variableHeightPresenter)
            {
                variableHeightPresenter.InvalidateHeights();
            }
            // A wholesale swap resets the underlying view's mode; re-apply the control-level setting.
            _core.SelectionMode = SelectionMode;
        }

        // Force rebind of visible rows only when the change can shift their indices or
        // their backing data. Pure append-at-end (Insert with Index == previous count)
        // doesn't affect any existing realized row, so triggering a rebind there causes
        // unnecessary cell-context resets - visually that flashes selection/hover off+on
        // for every appended item.
        int newCount = _core.ItemsSource.Count;
        int oldCount = newCount - (change.Kind == ItemsChangeKind.Add ? change.Count
                                  : change.Kind == ItemsChangeKind.Remove ? -change.Count
                                  : 0);
        bool needsRebind = change.Kind switch
        {
            ItemsChangeKind.Reset => true,
            ItemsChangeKind.Move => true,
            ItemsChangeKind.Replace => true,
            ItemsChangeKind.Remove => true,
            ItemsChangeKind.Add => change.Index < oldCount,  // false when appending at end
            _ => true
        };
        if (needsRebind)
        {
            InvalidateItemBindings();
        }
        // A collection change can clear/shift the selection without firing SelectionChanged
        // (e.g. SetItems resetting to -1 on a view already at -1); re-sync so the bindable
        // property never diverges from the core.
        _selection.SyncFromModel();
        _selection.TryApplyPending(isFinal: false);
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
    }

    private void InitializePresenter(IItemsPresenter presenter)
    {
        presenter.ItemTemplate = _rowTemplate;
        presenter.ItemsSource = _core.ItemsSource;
        presenter.UseHorizontalExtentForLayout = true;
        // Variable-height virtualization requests scroll offset corrections during INCC bursts
        // (insert/remove above the anchor) and after re-measurement refines heights. Without
        // this subscription the events are dropped and the ScrollViewer's stale offset gets
        // pushed back into the presenter on the next arrange, causing visible jumps.
        presenter.OffsetCorrectionRequested += OnPresenterOffsetCorrectionRequested;
    }

    private void OnPresenterOffsetCorrectionRequested(Point offset)
        => ScrollHost.SetScrollOffsets(ScrollHost.HorizontalOffset, offset.Y);

    protected override void OnDispose()
    {
        _core.ReleaseItemsView();
        _presenter.OffsetCorrectionRequested -= OnPresenterOffsetCorrectionRequested;
        try
        {
            (_presenter as IDisposable)?.Dispose();
        }
        finally
        {
            base.OnDispose();
        }
    }

    private void SetPresenter(IItemsPresenter presenter)
    {
        double horizontalOffset = ScrollHost.HorizontalOffset;
        double verticalOffset = ScrollHost.VerticalOffset;
        _presenter.OffsetCorrectionRequested -= OnPresenterOffsetCorrectionRequested;
        ScrollHost.Content = null;
        (_presenter as IDisposable)?.Dispose();

        InitializePresenter(presenter);
        _presenter = presenter;
        ScrollHost.Content = (UIElement)_presenter;
        ScrollHost.SetScrollOffsets(horizontalOffset, verticalOffset);
        InvalidateItemBindings();
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
    }

    private void OnItemsSelectionChanged()
    {
        if (_selection.SyncAndReport())
        {
            ScrollSelectedIntoView();
        }

        RefreshRowSelection();
        InvalidateVisual();
    }

    private void OnSelectedIndexPropertyChanged(int newIndex) => _selection.PushIndex(newIndex);

    private void OnSelectedItemPropertyChanged(object? item) => _selection.PushItem(item);

    private void ScrollSelectedIntoView()
        => ScrollIntoView(SelectedIndex);

    public void ScrollIntoView(int index)
    {
        int count = _core.ItemsSource.Count;
        if (index < 0 || index >= count)
        {
            return;
        }

        double viewport = _rowsViewportHeight;
        if (viewport <= 0 || double.IsNaN(viewport) || double.IsInfinity(viewport))
        {
            RequestScrollIntoView(ScrollIntoViewRequest.IndexRequest(index));
            return;
        }

        // Prefer the presenter's own y-range when it knows real (measured) item bounds ??        // e.g. VariableHeightItemsPresenter's prefix sum. Falls back to fixed-height math
        // only when the presenter can't supply a range (e.g. unmeasured items in variable
        // mode that the presenter hasn't realized yet).
        double oldOffset = ScrollHost.VerticalOffset;
        if (_presenter.TryGetItemYRange(index, out double itemTop, out double itemBottom))
        {
            double itemH = Math.Max(1, itemBottom - itemTop);
            double newOffset = ItemsViewportMath.ComputeOffsetToBringIntoView(itemTop, itemH, viewport, oldOffset);
            if (!newOffset.Equals(oldOffset))
            {
                ScrollHost.SetScrollOffsets(ScrollHost.HorizontalOffset, newOffset);
            }
            return;
        }

        // Unmeasured item - defer to the presenter so it can estimate, scroll, then refine
        // after the item realizes. (Same path used when viewport isn't laid out yet.)
        _presenter.RequestScrollIntoView(index);
    }

    private static UIElement? FindNextFocusableInContainer(FrameworkElement container, UIElement current, bool forward)
    {
        var focusable = new List<UIElement>();
        CollectFocusableIn(container, focusable);
        int idx = focusable.IndexOf(current);
        if (idx < 0)
        {
            return null;
        }

        int next = forward ? idx + 1 : idx - 1;
        return next >= 0 && next < focusable.Count ? focusable[next] : null;
    }

    private static void CollectFocusableIn(Element? element, List<UIElement> result)
    {
        if (element is UIElement ui && ui.Focusable && ui.IsEffectivelyEnabled && ui.IsVisible)
        {
            result.Add(ui);
        }

        if (element is IVisualTreeHost host)
        {
            host.VisitChildren(child =>
            {
                CollectFocusableIn(child, result);
                return true;
            });
        }
    }

    private bool IsItemInViewport(int index)
    {
        if (_rowsViewportHeight <= 0 || !_presenter.TryGetItemYRange(index, out double itemTop, out double itemBottom))
        {
            return false;
        }

        double offset = ScrollHost.VerticalOffset;
        return itemBottom > offset && itemTop < offset + _rowsViewportHeight;
    }

    internal double ResolveRowHeight() => RowsLayout.HeightOf(ItemsLayout, DefaultRowHeight);

    private double GetPixelAlignedRowHeight() => ItemsViewportMath.AlignItemSize(ResolveRowHeight(), GetDpi() / 96.0);

    private double ResolveHeaderHeight()
    {
        if (!double.IsNaN(HeaderHeight) && HeaderHeight > 0)
        {
            return HeaderHeight;
        }

        return Math.Max(Theme.Metrics.BaseControlHeight, 24);
    }

    private sealed class HeaderRow : Panel
    {
        private const double SeparatorHitWidth = 6;
        private const double SortIndicatorSlotWidth = GridViewColumnHeader.SORT_INDICATOR_SLOT_WIDTH;

        private readonly GridView _owner;
        private readonly List<GridViewColumnHeader> _cells = new();

        // Lies under the column headers and fills the row where no column is.
        private readonly GridViewColumnHeader _filler = new();
        private double _horizontalOffset;
        private Thickness _columnInset;

        // Column resize drag state
        private int _resizeColumnIndex = -1;

        private double _resizeDragStartX;
        private double _resizeDragStartWidth;
        private GridViewCore.ColumnResizeSession? _resizeSession;
        private int _pressedSortColumnIndex = -1;

        public HeaderRow(GridView owner)
        {
            _owner = owner;
            IsHitTestVisible = true;
            Add(_filler);
        }

        public double HorizontalOffset
        {
            get => _horizontalOffset;
            set
            {
                if (SetDouble(ref _horizontalOffset, value))
                {
                    InvalidateArrange();
                    InvalidateVisual();
                }
            }
        }

        /// <summary>The rows' inset; header columns start and stop where the rows' columns do.</summary>
        public Thickness ColumnInset
        {
            get => _columnInset;
            set
            {
                if (_columnInset != value)
                {
                    _columnInset = value;
                    InvalidateArrange();
                    InvalidateVisual();
                }
            }
        }

        private double ColumnOrigin => _columnInset.Left - HorizontalOffset;

        private Rect ColumnsArea(Rect bounds)
            => new(bounds.X + _columnInset.Left, bounds.Y, Math.Max(0, bounds.Width - _columnInset.HorizontalThickness), bounds.Height);

        public void SetColumns(IReadOnlyList<GridViewColumn> columns)
        {
            while (_cells.Count < columns.Count)
            {
                var cell = new GridViewColumnHeader();
                RecordTemplatedParent(cell, _owner);
                _cells.Add(cell);
                Add(cell);
            }

            while (_cells.Count > columns.Count)
            {
                Remove(_cells[_cells.Count - 1]);
                _cells.RemoveAt(_cells.Count - 1);
            }

            for (int i = 0; i < columns.Count; i++)
            {
                var column = columns[i];
                var cell = _cells[i];
                cell.Column = column;
                cell.Content = ResolveContent(cell.Content, column);
            }

            UpdateSortState();
        }

        /// <summary>Tells each header whether the rows are sorted by its column.</summary>
        public void UpdateSortState()
        {
            for (int i = 0; i < _cells.Count; i++)
            {
                _cells[i].SortDirection = _owner._core.SortColumnIndex == i
                    ? _owner._core.SortDirection
                    : GridViewSortDirection.None;
            }
        }

        private Element ResolveContent(Element? current, GridViewColumn column)
        {
            // A sortable column keeps the sort mark's slot clear of its content.
            var margin = column.IsSortable
                ? new Thickness(0, 0, SortIndicatorSlotWidth - 6, 0)
                : Thickness.Zero;

            var template = column.HeaderTemplate;
            if (template != null)
            {
                var presenter = current as ContentPresenter ?? new ContentPresenter();
                presenter.Content = column.Header;
                presenter.ContentTemplate = template;
                presenter.Margin = margin;
                RecordTemplatedParent(presenter, _owner);
                return presenter;
            }

            var text = current as TextBlock ?? new TextBlock();
            text.Text = column.Header;
            text.TextAlignment = column.HeaderTextAlignment;
            text.Margin = margin;
            RecordTemplatedParent(text, _owner);
            return text;
        }

        protected override Size MeasureContent(Size availableSize)
        {
            for (int i = 0; i < _cells.Count; i++)
            {
                // Use actual column width as constraint so TextTrimming/Ellipsis works
                double colWidth = i < _owner._core.Columns.Count
                    ? Math.Max(0, _owner._core.Columns[i].ActualWidth)
                    : double.PositiveInfinity;
                _cells[i].Measure(new Size(colWidth, availableSize.Height));
            }

            _filler.Measure(availableSize);
            return new Size(availableSize.Width, availableSize.Height);
        }

        public void MeasureAutoColumns(double availableHeight)
        {
            for (int i = 0; i < _cells.Count && i < _owner._core.Columns.Count; i++)
            {
                if (!_owner._core.Columns[i].Width.IsAuto)
                {
                    continue;
                }

                _cells[i].Measure(new Size(double.PositiveInfinity, Math.Max(0, availableHeight)));
                _owner._core.ReportAutoDesiredWidth(i, _cells[i].DesiredSize.Width);
            }
        }

        protected override void ArrangeContent(Rect bounds)
        {
            _filler.Arrange(bounds);

            double x = bounds.X + ColumnOrigin;
            for (int i = 0; i < _cells.Count; i++)
            {
                double w = Math.Max(0, _owner._core.Columns[i].ActualWidth);
                _cells[i].Arrange(new Rect(x, bounds.Y, w, bounds.Height));
                x += w;
            }

            // A resize or auto-fit can move a separator under a stationary pointer. No native
            // mouse-move is generated in that case, so refresh the separator cursor from the
            // window's last pointer position after the new column bounds have been applied.
            if (_resizeColumnIndex < 0 && _pressedSortColumnIndex < 0 && IsMouseOver &&
                FindVisualRoot() is Window window)
            {
                var pointer = window.TranslatePoint(window.LastMousePositionDip, this);
                UpdateSeparatorCursor(pointer);
            }
        }

        protected override void OnRenderOverlay(IGraphicsContext context)
        {
            // The rule between two headers lies on their shared edge, so it is drawn over both, in the
            // border colour of the header it ends. A header with a template draws its own.
            var bounds = GetSnappedBorderBounds(Bounds);
            var columns = ColumnsArea(bounds);
            double x = columns.X - HorizontalOffset;
            double inset = Math.Min(6, Math.Max(0, (bounds.Height - 2) / 2));
            for (int i = 0; i < _owner._core.Columns.Count && i < _cells.Count; i++)
            {
                x += Math.Max(0, _owner._core.Columns[i].ActualWidth);
                if (x >= columns.Right - 0.5)
                {
                    break;
                }

                if (x <= columns.Left || _cells[i].IsTemplateApplied)
                {
                    continue;
                }

                context.DrawLine(
                    new Point(x, bounds.Y + inset),
                    new Point(x, bounds.Bottom - inset),
                    _cells[i].BorderBrush,
                    1,
                    pixelSnap: true);
            }
        }

        /// <summary>Cells scrolled past the rows' inset stay hidden, as the rows under them do.</summary>
        protected override ChildClip? GetChildClip(UIElement child)
            => ReferenceEquals(child, _filler) ? null : new ChildClip(ColumnsArea(Bounds));

        private int HitTestColumn(double localX)
        {
            double x = ColumnOrigin;
            for (int i = 0; i < _owner._core.Columns.Count; i++)
            {
                double right = x + Math.Max(0, _owner._core.Columns[i].ActualWidth);
                if (localX >= x && localX < right)
                {
                    return i;
                }
                x = right;
            }
            return -1;
        }

        /// <summary>
        /// Returns the column index whose right-edge separator is near the given X position,
        /// or -1 if no resizable separator is hit.
        /// </summary>
        private int HitTestSeparator(double localX)
        {
            var columns = _owner._core.Columns;
            double x = ColumnOrigin;
            double nearestDistance = double.PositiveInfinity;
            double nearestBoundary = double.NaN;
            int nearestColumn = -1;
            int collapsedColumn = -1;
            for (int i = 0; i < columns.Count; i++)
            {
                double width = Math.Max(0, columns[i].ActualWidth);
                x += width;
                if (!_owner._core.CanResizeColumn(i))
                {
                    continue;
                }

                double distance = Math.Abs(localX - x);
                if (distance > SeparatorHitWidth / 2)
                {
                    continue;
                }

                if (distance < nearestDistance - 0.01)
                {
                    nearestDistance = distance;
                    nearestBoundary = x;
                    nearestColumn = i;
                    collapsedColumn = width <= 0.01 ? i : -1;
                }
                else if (Math.Abs(x - nearestBoundary) <= 0.01 &&
                    collapsedColumn < 0 && width <= 0.01)
                {
                    // A zero-width column shares its right boundary with the preceding column.
                    // Prefer the collapsed column so pointer resizing can make it visible again.
                    collapsedColumn = i;
                }
            }
            return collapsedColumn >= 0 ? collapsedColumn : nearestColumn;
        }

        private void UpdateSeparatorCursor(Point position)
        {
            bool inside = position.X >= 0 && position.X < Bounds.Width &&
                position.Y >= 0 && position.Y < Bounds.Height;
            Cursor = inside && HitTestSeparator(position.X) >= 0
                ? CursorType.SizeWE
                : null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Handled || e.Button != MouseButton.Left) return;

            var pos = e.GetPosition(this);
            bool autoSize = e.ClickCount >= 2;
            int col = HitTestSeparator(pos.X);
            UpdateSeparatorCursor(pos);
            if (col >= 0 && autoSize)
            {
                if (_owner._core.ResetColumnToAuto(col))
                {
                    // Auto-fit is an explicit snapshot of the content currently on screen.
                    // Presenter measure does not walk realized rows, so collect their intrinsic
                    // cell widths before resolving the new column width.
                    _owner.MeasureRealizedAutoColumn(col);
                    _owner.InvalidateColumnSizing();
                    InvalidateArrange();
                    InvalidateVisual();
                }
                e.Handled = true;
                return;
            }

            if (col >= 0)
            {
                _resizeColumnIndex = col;
                _resizeDragStartX = pos.X;
                _resizeDragStartWidth = _owner._core.Columns[col].ActualWidth;
                _resizeSession = _owner._core.BeginColumnResize(col);
                if (_resizeSession == null)
                {
                    _resizeColumnIndex = -1;
                    return;
                }
                Cursor = CursorType.SizeWE;

                if (_owner.FindVisualRoot() is Window resizeWindow)
                    resizeWindow.CaptureMouse(this);

                e.Handled = true;
                return;
            }

            int sortColumn = HitTestColumn(pos.X);
            if (sortColumn < 0 || !_owner._core.Columns[sortColumn].IsSortable)
            {
                return;
            }

            _pressedSortColumnIndex = sortColumn;
            if (_owner.FindVisualRoot() is Window sortWindow)
                sortWindow.CaptureMouse(this);

            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            var pos = e.GetPosition(this);

            if (_resizeColumnIndex >= 0)
            {
                double delta = pos.X - _resizeDragStartX;
                double newWidth = _resizeDragStartWidth + delta;

                if (!_owner._core.ResizeColumn(_resizeSession!, newWidth))
                {
                    e.Handled = true;
                    return;
                }
                _owner.InvalidateColumnSizing();
                InvalidateArrange();
                InvalidateVisual();
                e.Handled = true;
                return;
            }

            if (_pressedSortColumnIndex >= 0)
            {
                if (!e.LeftButton || !IsMouseCaptured)
                {
                    _pressedSortColumnIndex = -1;
                }
                e.Handled = true;
                return;
            }

            UpdateSeparatorCursor(pos);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (_resizeColumnIndex < 0)
            {
                Cursor = null;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (_resizeColumnIndex >= 0)
            {
                _resizeColumnIndex = -1;
                _resizeSession = null;
                Cursor = null;

                if (_owner.FindVisualRoot() is Window resizeWindow)
                    resizeWindow.ReleaseMouseCapture();

                e.Handled = true;
                return;
            }

            if (_pressedSortColumnIndex >= 0)
            {
                int pressed = _pressedSortColumnIndex;
                _pressedSortColumnIndex = -1;
                if (_owner.FindVisualRoot() is Window sortWindow)
                    sortWindow.ReleaseMouseCapture();

                var pos = e.GetPosition(this);
                if (HitTestColumn(pos.X) == pressed && HitTestSeparator(pos.X) < 0)
                {
                    _owner._core.CycleSort(pressed);
                }
                e.Handled = true;
            }
        }
    }


    internal sealed class GridViewCore
    {
        internal sealed class ColumnResizeSession
        {
            public required int TargetIndex { get; init; }

            public required int ColumnCount { get; init; }

            public required double StartWidth { get; init; }

            public required bool IsStar { get; init; }

            public required bool IsAuto { get; init; }

            public required double[] InitialWidths { get; init; }

            public required double[] InitialWeights { get; init; }

            public required int[] PeerIndices { get; init; }

            public double[] WorkingWidths { get; init; } = [];
        }

        private ISelectableItemsView _sourceItemsView = ItemsView.EmptySelectable;
        private GridViewSortedItemsView _itemsView = GridViewSortedItemsView.Create(
            ItemsView.EmptySelectable,
            null,
            GridViewSortDirection.None);
        private readonly List<GridViewColumn> _columns = new();
        private readonly List<GridViewColumnWidthRequest> _widthRequests = new();
        private double[] _resolvedWidths = [];
        // Separate scratch: the measure pass must not disturb the widths arrange committed.
        private double[] _probedWidths = [];
        private int _columnsVersion;

        public IReadOnlyList<GridViewColumn> Columns => _columns;

        public int ColumnsVersion => _columnsVersion;

        public ISelectableItemsView ItemsSource => _itemsView;

        public ISelectableItemsView SourceItemsView => _sourceItemsView;

        public int SortColumnIndex { get; private set; } = -1;

        public GridViewSortDirection SortDirection { get; private set; }

        public int SelectedIndex
        {
            get => _itemsView.SelectedIndex;
            set
            {
                int next;
                if (_itemsView.Count == 0)
                {
                    next = -1;
                }
                else
                {
                    next = Math.Clamp(value, -1, _itemsView.Count - 1);
                }

                if (_itemsView.SelectedIndex == next)
                {
                    return;
                }

                _itemsView.SelectedIndex = next;
            }
        }

        public object? SelectedItem => _itemsView.SelectedItem;

        /// <summary>The current items view as a multi-selection view, or null when it does not support multi-select.</summary>
        public IMultiSelectableItemsView? MultiView => _itemsView.AsMultiSelectable();

        public ItemsSelectionMode SelectionMode
        {
            get => _itemsView.GetSelectionMode();
            set => _itemsView.SetSelectionMode(value);
        }

        public IReadOnlyList<int> SelectedIndices => _itemsView.GetSelectedIndices();

        public bool IsItemSelected(int index) => _itemsView.IsItemSelected(index);

        public event Action? SelectedIndicesChanged;

        public event Action<ItemsChange>? ItemsChanged;

        public event Action<object?>? SelectionChanged;

        public event Action? ColumnsChanged;

        public event Action<GridViewSortChange>? SortChanged;

        public void SetItems(ISelectableItemsView itemsView)
        {
            ArgumentNullException.ThrowIfNull(itemsView);

            var old = _itemsView;
            int previousSelectedIndex = old.SelectedIndex;
            object? previousSelectedItem = previousSelectedIndex >= 0 && previousSelectedIndex < old.Count
                ? old.GetItem(previousSelectedIndex)
                : null;

            Comparison<object?>? comparison = SortColumnIndex >= 0
                ? _columns[SortColumnIndex].SortComparison
                : null;
            if (itemsView is IGridViewSortTarget sortTarget)
                sortTarget.SetGridViewSort(comparison, SortDirection);
            var next = GridViewSortedItemsView.Create(
                itemsView,
                itemsView is IGridViewSortTarget ? null : comparison,
                itemsView is IGridViewSortTarget ? GridViewSortDirection.None : SortDirection);
            if (itemsView is IMultiSelectableItemsView newMulti)
            {
                newMulti.ClearSelection();
            }
            if (previousSelectedItem != null)
            {
                next.SelectedItem = previousSelectedItem;
            }

            ReleaseItemsView();
            _sourceItemsView = itemsView;
            _itemsView = next;
            HookItemsView(_itemsView);

            ItemsChanged?.Invoke(new ItemsChange(ItemsChangeKind.Reset, 0, _itemsView.Count));
        }

        public void SetColumns(IReadOnlyList<GridViewColumn> columns)
        {
            ArgumentNullException.ThrowIfNull(columns);

            var sorted = SortColumnIndex >= 0 ? _columns[SortColumnIndex] : null;
            int sortedIndex = -1;
            _columns.Clear();
            for (int i = 0; i < columns.Count; i++)
            {
                _columns.Add(columns[i]);
                if (ReferenceEquals(columns[i], sorted))
                {
                    sortedIndex = i;
                }
            }

            if (sorted != null && sortedIndex < 0)
            {
                ClearSort();
            }
            else if (sortedIndex != SortColumnIndex)
            {
                SortColumnIndex = sortedIndex;
                SortChanged?.Invoke(new GridViewSortChange(sortedIndex, SortDirection));
            }

            InvalidateColumns();
        }

        /// <summary>Builds the cells of every row again.</summary>
        public void InvalidateColumns()
        {
            _columnsVersion++;
            ColumnsChanged?.Invoke();
        }

        public int IndexOf(GridViewColumn column) => _columns.IndexOf(column);

        /// <summary>Sorts again by a column that is sorted by, or stops where it can no longer be.</summary>
        public void OnSortComparerChanged(GridViewColumn column)
        {
            if (SortColumnIndex < 0 || !ReferenceEquals(_columns[SortColumnIndex], column))
            {
                return;
            }

            if (column.SortComparison is not Comparison<object?> comparison)
            {
                ClearSort();
            }
            else if (_sourceItemsView is IGridViewSortTarget sortTarget)
            {
                sortTarget.SetGridViewSort(comparison, SortDirection);
            }
            else
            {
                _itemsView.SetSort(comparison, SortDirection);
            }
        }

        public void SortByColumn(int columnIndex, GridViewSortDirection direction)
        {
            if (direction is < GridViewSortDirection.None or > GridViewSortDirection.Descending)
            {
                throw new ArgumentOutOfRangeException(nameof(direction));
            }
            if (direction == GridViewSortDirection.None)
            {
                ClearSort();
                return;
            }
            if ((uint)columnIndex >= (uint)_columns.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(columnIndex));
            }

            var comparison = _columns[columnIndex].SortComparison
                ?? throw new InvalidOperationException($"GridView column {columnIndex} does not define a sort comparer.");
            if (SortColumnIndex == columnIndex && SortDirection == direction)
            {
                return;
            }

            int previousColumn = SortColumnIndex;
            var previousDirection = SortDirection;
            SortColumnIndex = columnIndex;
            SortDirection = direction;
            try
            {
                if (_sourceItemsView is IGridViewSortTarget sortTarget)
                    sortTarget.SetGridViewSort(comparison, direction);
                else
                    _itemsView.SetSort(comparison, direction);
            }
            catch
            {
                SortColumnIndex = previousColumn;
                SortDirection = previousDirection;
                throw;
            }

            SortChanged?.Invoke(new GridViewSortChange(columnIndex, direction));
        }

        public void ClearSort()
        {
            if (SortDirection == GridViewSortDirection.None)
            {
                return;
            }

            SortColumnIndex = -1;
            SortDirection = GridViewSortDirection.None;
            if (_sourceItemsView is IGridViewSortTarget sortTarget)
                sortTarget.SetGridViewSort(null, GridViewSortDirection.None);
            else
                _itemsView.SetSort(null, GridViewSortDirection.None);
            SortChanged?.Invoke(new GridViewSortChange(-1, GridViewSortDirection.None));
        }

        public void CycleSort(int columnIndex)
        {
            if ((uint)columnIndex >= (uint)_columns.Count || !_columns[columnIndex].IsSortable)
            {
                return;
            }

            var next = SortColumnIndex != columnIndex
                ? GridViewSortDirection.Ascending
                : SortDirection switch
                {
                    GridViewSortDirection.Ascending => GridViewSortDirection.Descending,
                    GridViewSortDirection.Descending => GridViewSortDirection.None,
                    _ => GridViewSortDirection.Ascending,
                };
            SortByColumn(columnIndex, next);
        }

        private void FillWidthRequests()
        {
            _widthRequests.Clear();
            for (int i = 0; i < _columns.Count; i++)
            {
                var column = _columns[i];
                _widthRequests.Add(new GridViewColumnWidthRequest(
                    column.Width,
                    column.AutoDesiredWidth,
                    column.MinWidth,
                    column.MaxWidth));
            }
        }

        /// <summary>Column extent for <paramref name="availableWidth"/> without committing ActualWidth.</summary>
        public double ProbeColumnsExtent(double availableWidth)
        {
            FillWidthRequests();
            if (_probedWidths.Length < _columns.Count)
            {
                _probedWidths = new double[_columns.Count];
            }
            return GridViewColumnWidthResolver.Resolve(_widthRequests, availableWidth, _probedWidths);
        }

        public double ResolveColumnWidths(double availableWidth, out bool changed)
        {
            FillWidthRequests();
            if (_resolvedWidths.Length < _columns.Count)
            {
                _resolvedWidths = new double[_columns.Count];
            }

            double extent = GridViewColumnWidthResolver.Resolve(_widthRequests, availableWidth, _resolvedWidths);
            changed = false;
            for (int i = 0; i < _columns.Count; i++)
            {
                double actual = _resolvedWidths[i];
                if (!_columns[i].ActualWidth.Equals(actual))
                {
                    _columns[i].ActualWidth = actual;
                    changed = true;
                }
            }

            return extent;
        }

        public bool ReportAutoDesiredWidth(int index, double desiredWidth)
        {
            if ((uint)index >= (uint)_columns.Count || double.IsNaN(desiredWidth) || desiredWidth <= 0)
            {
                return false;
            }

            var column = _columns[index];
            if (!column.Width.IsAuto)
            {
                return false;
            }

            desiredWidth = Math.Min(Math.Max(desiredWidth, column.MinWidth), column.MaxWidth);
            if (desiredWidth <= column.AutoDesiredWidth + 0.01)
            {
                return false;
            }

            column.AutoDesiredWidth = desiredWidth;
            return true;
        }

        public void ResetAutoDesiredWidths()
        {
            for (int i = 0; i < _columns.Count; i++)
            {
                _columns[i].AutoDesiredWidth = 0;
            }
        }

        public bool CanResizeColumn(int index)
            => (uint)index < (uint)_columns.Count && _columns[index].IsResizable;

        public bool CanAutoSizeColumn(int index)
            => (uint)index < (uint)_columns.Count && _columns[index].IsResizable;

        public bool ResetColumnToAuto(int index)
        {
            if (!CanAutoSizeColumn(index))
            {
                return false;
            }

            var column = _columns[index];
            column.CommitWidth(GridLength.Auto);
            // Auto observations are monotonic during normal virtualization. An explicit
            // auto-fit gesture is also the escape hatch that allows a previously wider
            // observation to shrink to the currently realized header/cell content.
            column.AutoDesiredWidth = 0;
            return true;
        }

        public ColumnResizeSession? BeginColumnResize(int index)
        {
            if (!CanResizeColumn(index))
            {
                return null;
            }

            var target = _columns[index];

            var initialWidths = new double[_columns.Count];
            var initialWeights = new double[_columns.Count];
            for (int i = 0; i < _columns.Count; i++)
            {
                initialWidths[i] = _columns[i].ActualWidth;
                initialWeights[i] = _columns[i].Width.IsStar ? _columns[i].Width.Value : 0;
            }

            var peers = new List<int>();
            if (target.Width.IsStar)
            {
                // Prefer columns to the right, matching the separator being dragged. If there
                // are none, compensate with Star columns on the left.
                for (int i = index + 1; i < _columns.Count; i++)
                {
                    if (_columns[i].IsResizable && _columns[i].Width.IsStar)
                    {
                        peers.Add(i);
                    }
                }
                if (peers.Count == 0)
                {
                    for (int i = index - 1; i >= 0; i--)
                    {
                        if (_columns[i].IsResizable && _columns[i].Width.IsStar)
                        {
                            peers.Add(i);
                        }
                    }
                }
            }

            return new ColumnResizeSession
            {
                TargetIndex = index,
                ColumnCount = _columns.Count,
                StartWidth = target.ActualWidth,
                IsStar = target.Width.IsStar,
                IsAuto = target.Width.IsAuto,
                InitialWidths = initialWidths,
                InitialWeights = initialWeights,
                PeerIndices = peers.ToArray(),
                WorkingWidths = new double[_columns.Count],
            };
        }

        public bool ResizeColumn(ColumnResizeSession session, double requestedWidth)
        {
            ArgumentNullException.ThrowIfNull(session);
            if (session.ColumnCount != _columns.Count || (uint)session.TargetIndex >= (uint)_columns.Count)
            {
                return false;
            }

            var target = _columns[session.TargetIndex];
            requestedWidth = Math.Min(Math.Max(requestedWidth, target.MinWidth), target.MaxWidth);

            if (!session.IsStar)
            {
                if (target.ActualWidth.Equals(requestedWidth) && target.Width.IsAbsolute && target.Width.Value.Equals(requestedWidth))
                {
                    return false;
                }

                target.CommitWidth(GridLength.Pixels(requestedWidth));
                if (session.IsAuto)
                {
                    target.AutoDesiredWidth = 0;
                }
                target.ActualWidth = requestedWidth;
                return true;
            }

            Array.Copy(session.InitialWidths, session.WorkingWidths, session.ColumnCount);
            double requestedDelta = requestedWidth - session.StartWidth;
            if (Math.Abs(requestedDelta) <= 0.001)
            {
                return false;
            }

            if (session.PeerIndices.Length == 0)
            {
                // A lone Star has no relative weight that can express a manual width. Once the
                // user actually drags it, materialize the requested width as Pixel so the last
                // column remains resizable and may intentionally create or remove overflow.
                target.CommitWidth(GridLength.Pixels(requestedWidth));
                target.ActualWidth = requestedWidth;
                return true;
            }

            bool targetExpands = requestedDelta > 0;
            double capacity = 0;
            for (int i = 0; i < session.PeerIndices.Length; i++)
            {
                int peerIndex = session.PeerIndices[i];
                var peer = _columns[peerIndex];
                double peerCapacity = targetExpands
                    ? Math.Max(0, session.InitialWidths[peerIndex] - peer.MinWidth)
                    : Math.Max(0, peer.MaxWidth - session.InitialWidths[peerIndex]);
                capacity += peerCapacity;
            }

            double appliedMagnitude = Math.Min(Math.Abs(requestedDelta), capacity);
            if (appliedMagnitude <= 0.001)
            {
                if (targetExpands && session.StartWidth <= 0.001)
                {
                    // No Star peer can surrender space when every flexible column is already
                    // collapsed. Materialize the dragged column as Pixel so the gesture can
                    // intentionally create horizontal overflow and recover the column.
                    target.CommitWidth(GridLength.Pixels(requestedWidth));
                    target.ActualWidth = requestedWidth;
                    return true;
                }
                return false;
            }

            double appliedDelta = targetExpands ? appliedMagnitude : -appliedMagnitude;
            session.WorkingWidths[session.TargetIndex] = session.StartWidth + appliedDelta;
            DistributeResizeCompensation(session, appliedMagnitude, targetExpands);

            // Re-express every Star width in a common scale. Using only the changed pair would
            // mix pixel-like weights with the untouched original weights and distort the next
            // viewport resolve.
            const double minimumWeight = 0.000001;
            for (int i = 0; i < _columns.Count; i++)
            {
                if (!_columns[i].Width.IsStar)
                {
                    continue;
                }

                double actual = session.WorkingWidths[i];
                _columns[i].ActualWidth = actual;
                _columns[i].CommitWidth(GridLength.Stars(Math.Max(minimumWeight, actual)));
            }

            return true;
        }

        private void DistributeResizeCompensation(ColumnResizeSession session, double amount, bool targetExpands)
        {
            var unresolved = new List<int>(session.PeerIndices);
            double remaining = amount;

            while (unresolved.Count > 0 && remaining > 0.001)
            {
                double totalWeight = 0;
                for (int i = 0; i < unresolved.Count; i++)
                {
                    totalWeight += Math.Max(0.000001, session.InitialWeights[unresolved[i]]);
                }

                bool constrained = false;
                for (int i = unresolved.Count - 1; i >= 0; i--)
                {
                    int peerIndex = unresolved[i];
                    var peer = _columns[peerIndex];
                    double capacity = targetExpands
                        ? Math.Max(0, session.InitialWidths[peerIndex] - peer.MinWidth)
                        : Math.Max(0, peer.MaxWidth - session.InitialWidths[peerIndex]);
                    double share = remaining * Math.Max(0.000001, session.InitialWeights[peerIndex]) / totalWeight;
                    if (share >= capacity - 0.001)
                    {
                        session.WorkingWidths[peerIndex] = targetExpands
                            ? session.InitialWidths[peerIndex] - capacity
                            : session.InitialWidths[peerIndex] + capacity;
                        remaining = Math.Max(0, remaining - capacity);
                        unresolved.RemoveAt(i);
                        constrained = true;
                    }
                }

                if (constrained)
                {
                    continue;
                }

                for (int i = 0; i < unresolved.Count; i++)
                {
                    int peerIndex = unresolved[i];
                    double share = remaining * Math.Max(0.000001, session.InitialWeights[peerIndex]) / totalWeight;
                    session.WorkingWidths[peerIndex] = targetExpands
                        ? session.InitialWidths[peerIndex] - share
                        : session.InitialWidths[peerIndex] + share;
                }
                remaining = 0;
            }
        }

        private void HookItemsView(ISelectableItemsView view)
        {
            view.Changed += OnItemsChanged;
            view.SelectionChanged += OnItemsSelectionChanged;
            if (view is IMultiSelectableItemsView multi)
            {
                multi.SelectedIndicesChanged += OnSelectedIndicesChanged;
            }
        }

        internal void ReleaseItemsView()
        {
            _itemsView.Changed -= OnItemsChanged;
            _itemsView.SelectionChanged -= OnItemsSelectionChanged;
            if (_itemsView is IMultiSelectableItemsView multi)
            {
                multi.SelectedIndicesChanged -= OnSelectedIndicesChanged;
            }
            _itemsView.Dispose();
        }

        private void OnItemsChanged(ItemsChange change) => ItemsChanged?.Invoke(change);

        private void OnItemsSelectionChanged(int _) => SelectionChanged?.Invoke(SelectedItem);

        private void OnSelectedIndicesChanged() => SelectedIndicesChanged?.Invoke();
    }
}
