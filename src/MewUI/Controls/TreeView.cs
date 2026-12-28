using Aprillz.MewUI.Input;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A hierarchical tree view control with expand/collapse functionality.
/// </summary>
[TemplatePart(PART_ITEMS_HOST, typeof(Border), IsRequired = true)]
public partial class TreeView : Control, IOwnerStyleSource, ISubtreeInvalidationHost, IFocusIntoViewHost, IVirtualizedTabNavigationHost, ISelector, IMultiSelector
{
    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<TreeView>(DefaultStyles.CreateTreeViewStyle);

    private IItemsPresenter _presenter;
    private readonly ScrollViewer _scrollViewer;
    private uint _itemBindingGeneration;
    private ITreeItemsView _itemsSource = TreeItemsView.Empty;
    private readonly IDataTemplate _defaultItemTemplate;
    private ItemTextWidths? _itemTextWidths;
    // What was asked of a source with no nodes yet. The properties keep it until the node is there.
    private object? _pendingItem;
    private PrepareContainerHandler<ItemContainer, object?>? _prepareContainer;
    private PrepareContainerHandler<ItemContainer, object?>? _clearContainer;
    // Row a finger pressed, held until the release decides between a tap and a scroll.
    private int _touchPressIndex = -1;
    private bool _touchPressOnGlyph;
    private TreeViewNode? _selectedNode;
    private object? _selectedItem;
    private bool _syncingSelection;

    // While a property gives the selection: whether the sources are told of it, and the property whose source supplied it.
    private bool _tellsSources;
    private MewProperty? _suppliedProperty;

    // While the sources are told of a changed selection, and while the one a source kept replaces it.
    private bool _tellingSelection;
    private bool _isTakingAnswer;

    // Counts the selections, of which a later one takes the place of one still on its way.
    private int _selectionVersion;
    private int _hoverVisibleIndex = -1;
    private bool _hasLastMousePosition;
    private Point _lastMousePosition;
    private ScrollIntoViewRequest _scrollIntoViewRequest;
    private readonly PendingTabFocusHelper _tabFocusHelper;
    private double _observedExtentWidth;
    // Observed widths are DIP values that never shrink, so they must not outlive their scale.
    private uint _observedExtentDpi;

    /// <summary>The hierarchical view that supplies the visible rows; null shows none.</summary>
    public static readonly MewProperty<ITreeItemsView> ItemsSourceProperty =
        MewProperty<ITreeItemsView>.Register<TreeView>(nameof(ItemsSource), TreeItemsView.Empty, MewPropertyOptions.None,
            static (self, _, newValue) => self.ChangeItemsSource(newValue));

    /// <summary>
    /// Gets or sets the items source: the hierarchical view that supplies the visible rows.
    /// </summary>
    public ITreeItemsView ItemsSource
    {
        get => _itemsSource;
        set => SetValue(ItemsSourceProperty, value ?? TreeItemsView.Empty);
    }

    private void UnsubscribeFromItemsSource()
    {
        if (!_itemsSource.IsSharedEmpty())
        {
            _itemsSource.Changed -= OnItemsChanged;
            _itemsSource.SelectionChanged -= OnItemsSelectionChanged;
        }
        if (_itemsSource is IMultiSelectableItemsView multi)
        {
            multi.SelectedIndicesChanged -= OnItemsSelectedIndicesChanged;
        }
    }

    private void ChangeItemsSource(ITreeItemsView value)
    {
        if (ReferenceEquals(_itemsSource, value))
        {
            return;
        }

        UnsubscribeFromItemsSource();
        _itemsSource = value;
        if (!value.IsSharedEmpty())
        {
            value.Changed += OnItemsChanged;
            value.SelectionChanged += OnItemsSelectionChanged;
        }
        if (_itemsSource is IMultiSelectableItemsView newMulti)
        {
            newMulti.SelectedIndicesChanged += OnItemsSelectedIndicesChanged;
        }

        // The selection mode is a control-level setting; re-apply it so it survives a source swap.
        _itemsSource.SetSelectionMode(SelectionMode);

        _presenter.ItemsSource = _itemsSource;
        _presenter.RecycleAll();
        InvalidateItemBindings();

        if (_pendingItem != null && _itemsSource.SelectedItem == null)
        {
            TryApplyPendingItem(isFinal: true);
        }
        else
        {
            // The old source's selection no longer applies; re-sync from the new source
            // rather than leaving stale references to the previous source's item/node.
            _pendingItem = null;
            _selectedNode = _itemsSource.SelectedItem as TreeViewNode;
            _selectedItem = _itemsSource.SelectedItem;
            SyncSelectionProperties(commit: false);
            ShowBoundSelection();
        }
    }

    /// <summary>
    /// In a view that is given another item, shows the selection the bindings supply. What the model selects by
    /// itself there belongs to neither item.
    /// </summary>
    private void ShowBoundSelection()
    {
        if (_syncingSelection || !ProtectsSources() ||
            !(HasPropertyBinding(SelectedNodeProperty.Id) || HasPropertyBinding(SelectedItemProperty.Id)))
        {
            return;
        }

        _syncingSelection = true;
        try
        {
            _itemsSource.SelectedIndex = -1;
            SyncSelectionProperties(commit: false);
        }
        finally { _syncingSelection = false; }

        UpdateTargetFromSource(SelectedNodeProperty);
        UpdateTargetFromSource(SelectedItemProperty);
    }

    /// <summary>
    /// Selects what was asked of the source while it was empty, once that node is there. With
    /// <paramref name="isFinal"/> a source that has nodes but not that one drops the request.
    /// </summary>
    private void TryApplyPendingItem(bool isFinal)
    {
        if (_pendingItem is not object item || _itemsSource.Count == 0)
        {
            return;
        }

        _itemsSource.SelectedItem = item;
        if (_itemsSource.SelectedItem != null)
        {
            _pendingItem = null;
            SyncSelectionProperties(commit: true);
        }
        else if (isFinal)
        {
            _pendingItem = null;
            _selectedNode = null;
            _selectedItem = null;
            SyncSelectionProperties(commit: true);
        }
    }

    private IMultiSelectableItemsView? MultiView => _itemsSource.AsMultiSelectable();

    /// <summary>
    /// Gets or sets the selection mode. Requires a multi-selection-capable items source
    /// (e.g. <see cref="TreeItemsView{T}"/>); otherwise stays <see cref="ItemsSelectionMode.Single"/>.
    /// Range selection follows the flattened visible-row order. Parent/child propagation is not applied.
    /// </summary>
    public static readonly MewProperty<ItemsSelectionMode> SelectionModeProperty =
        MewProperty<ItemsSelectionMode>.Register<TreeView>(nameof(SelectionMode), ItemsSelectionMode.Single,
            MewPropertyOptions.None,
            static (self, _, newVal) => self.OnSelectionModePropertyChanged(newVal));

    /// <summary>
    /// Gets or sets the selection mode; multi-selection needs an items source that supports it
    /// (e.g. <see cref="TreeItemsView{T}"/>), otherwise the mode stays
    /// <see cref="ItemsSelectionMode.Single"/>.
    /// </summary>
    /// <remarks>
    /// Range selection follows the flattened visible-row order; parent/child propagation is not
    /// applied.
    /// </remarks>
    public ItemsSelectionMode SelectionMode
    {
        get => GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    private void OnSelectionModePropertyChanged(ItemsSelectionMode mode)
        => _itemsSource.SetSelectionMode(mode);

    /// <summary>Gets the selected visible-row indices in ascending order.</summary>
    public IReadOnlyList<int> SelectedIndices => _itemsSource.GetSelectedIndices();

    /// <summary>Gets the selected items in ascending visible-row order (read-only, bindable).</summary>
    public IReadOnlyList<object?> SelectedItems => GetValue(SelectedItemsProperty);

    /// <summary>Selects every visible item (multi-selection modes only; no-op otherwise).</summary>
    public void SelectAll()
    {
        var multi = _itemsSource.AsMultiSelectable();
        if (multi != null && multi.SelectionMode != ItemsSelectionMode.Single && _itemsSource.Count > 0)
            multi.SelectRange(0, _itemsSource.Count - 1, clearExisting: true);
    }

    /// <summary>Clears the entire selection.</summary>
    public void ClearSelection()
    {
        var multi = _itemsSource.AsMultiSelectable();
        if (multi != null)
            multi.ClearSelection();
        else
            _itemsSource.SelectedIndex = -1;
    }

    /// <summary>Selects the inclusive visible-row range [start, end], replacing the selection (multi only).</summary>
    public void SelectRange(int start, int end)
    {
        _itemsSource.AsMultiSelectable()?.SelectRange(start, end, clearExisting: true);
    }

    /// <summary>Occurs when the set of selected rows changes (multi-select).</summary>
    public event Action? SelectedIndicesChanged;

    /// <summary>Returns whether the item at the given visible-row <paramref name="index"/> is selected.</summary>
    public bool IsSelected(int index) => _itemsSource.IsItemSelected(index);

    private void ApplyKeyboardSelect(int target, ModifierKeys modifiers)
    {
        var multi = MultiView;
        if (multi != null && multi.SelectionMode != ItemsSelectionMode.Single)
        {
            ItemsSelectionInput.HandleKeyboardMove(multi, target, (modifiers & ModifierKeys.Shift) != 0);
        }
        else
        {
            _itemsSource.SelectedIndex = target;
        }
    }

    private void OnItemsSelectedIndicesChanged()
    {
        RefreshSelectedItems();
        Report(static tree => tree.SelectedIndicesChanged?.Invoke());
        RefreshContainerSelection();
        InvalidateVisual();
    }

    public static readonly MewProperty<TreeViewNode?> SelectedNodeProperty =
        MewProperty<TreeViewNode?>.Register<TreeView>(nameof(SelectedNode), null,
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newVal) => self.OnSelectedNodePropertyChanged(newVal));

    public static readonly MewProperty<object?> SelectedItemProperty =
        MewProperty<object?>.Register<TreeView>(nameof(SelectedItem), null,
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newVal) => self.OnSelectedItemPropertyChanged(newVal));

    private static readonly MewPropertyKey<IReadOnlyList<object?>> SelectedItemsPropertyKey =
        MewProperty<IReadOnlyList<object?>>.RegisterReadOnly<TreeView>(nameof(SelectedItems), Array.Empty<object?>());
    public static readonly MewProperty<IReadOnlyList<object?>> SelectedItemsProperty = SelectedItemsPropertyKey.Property;

    /// <summary>
    /// Gets or sets the currently selected tree node.
    /// </summary>
    public TreeViewNode? SelectedNode
    {
        get => GetValue(SelectedNodeProperty);
        set => SetValue(SelectedNodeProperty, value);
    }

    /// <summary>
    /// Gets or sets the selected item as an object: the <see cref="SelectedNode"/> for
    /// <see cref="TreeViewNode"/> -based items, or the typed item for a
    /// <see cref="TreeItemsView{T}"/>.
    /// </summary>
    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    private void OnSelectedNodePropertyChanged(TreeViewNode? node)
    {
        // An observer of the property can have made another selection before this one got here.
        if (_syncingSelection || !Equals(SelectedNode, node))
        {
            return;
        }

        SelectFromProperty(SelectedNodeProperty, node, IsWritten(SelectedNodeProperty), IsSupplied(SelectedNodeProperty));
    }

    private void OnSelectedItemPropertyChanged(object? item)
    {
        if (_syncingSelection || !Equals(SelectedItem, item))
        {
            return;
        }

        SelectFromProperty(SelectedItemProperty, item, IsWritten(SelectedItemProperty), IsSupplied(SelectedItemProperty));
    }

    private void SelectFromProperty(MewProperty property, object? item, bool written, bool supplied)
    {
        bool wasSyncing = _syncingSelection;
        bool outerTellsSources = _tellsSources;
        var outerSupplied = _suppliedProperty;
        _syncingSelection = true;
        _tellsSources = written || supplied;
        _suppliedProperty = supplied ? property : null;
        try
        {
            _pendingItem = item != null && _itemsSource.Count == 0 ? item : null;
            if (_pendingItem != null)
            {
                SetCurrentValue(SelectedNodeProperty, item as TreeViewNode);
                SetCurrentValue(SelectedItemProperty, item);
                return;
            }

            int version = _selectionVersion;
            _itemsSource.SelectedItem = item;
            if (version == _selectionVersion)
            {
                // Otherwise the change of the model has brought the properties up to date.
                SyncSelectionProperties(commit: _tellsSources);
            }
        }
        finally
        {
            _syncingSelection = wasSyncing;
            _tellsSources = outerTellsSources;
            _suppliedProperty = outerSupplied;
        }
    }

    // Mirrors the model selection (_selectedNode/_selectedItem) into the bindable properties.
    // Guarded so the property change callbacks do not re-enter the model.
    private void SyncSelectionProperties(bool commit)
    {
        bool wasSyncing = _syncingSelection;
        _syncingSelection = true;
        try
        {
            ShowSelection(SelectedNodeProperty, _selectedNode, commit);
            if (commit && !Equals(SelectedNode, _selectedNode))
            {
                TakeAnswer(SelectedNodeProperty, SelectedNode);
                return;
            }

            ShowSelection(SelectedItemProperty, ModelItem, commit);
            if (commit && !Equals(SelectedItem, ModelItem))
            {
                TakeAnswer(SelectedItemProperty, SelectedItem);
            }
            else if (commit && !Equals(SelectedNode, _selectedNode))
            {
                // The source of the item answered through the other property.
                TakeAnswer(SelectedNodeProperty, SelectedNode);
            }
        }
        finally
        {
            _syncingSelection = wasSyncing;
            RefreshSelectedItems();
        }
    }

    private object? ModelItem => _selectedItem ?? _selectedNode;

    /// <summary>Whether a change the sources are being told of ends with the selection one of them kept, and reports that one.</summary>
    private bool IsSettling => _tellingSelection && _isTakingAnswer;

    private void ShowSelection<T>(MewProperty<T> property, T value, bool commit)
    {
        // The source that supplied the selection is not told what became of it, nor the other one what it has.
        if (commit && (_suppliedProperty == null ||
            (!ReferenceEquals(_suppliedProperty, property) && !Equals(GetValue(property), value))))
        {
            CommitTargetValue(property, value);
        }
        else
        {
            SetCurrentValue(property, value);
        }
    }

    /// <summary>
    /// Selects what the source of a property kept in place of the selection it was told of, as if that source had
    /// supplied it. Sources that insist on different selections leave the one the tree has.
    /// </summary>
    private void TakeAnswer(MewProperty property, object? answer)
    {
        if (!_isTakingAnswer)
        {
            _isTakingAnswer = true;
            try
            {
                SelectFromProperty(property, answer, written: false, supplied: true);
            }
            finally { _isTakingAnswer = false; }
        }

        if (_pendingItem == null)
        {
            SetCurrentValue(SelectedNodeProperty, _selectedNode);
            SetCurrentValue(SelectedItemProperty, ModelItem);
        }
    }

    // Materializes the current selection into the read-only SelectedItems projection.
    private void RefreshSelectedItems()
    {
        var indices = SelectedIndices;
        if (indices.Count == 0)
        {
            SetValue(SelectedItemsPropertyKey, Array.Empty<object?>());
            return;
        }
        // Skip indices that are transiently out of range mid collection-change (see SelectionSync).
        int count = _itemsSource.Count;
        var items = new List<object?>(indices.Count);
        foreach (int index in indices)
        {
            if ((uint)index < (uint)count)
                items.Add(_itemsSource.GetItem(index));
        }
        SetValue(SelectedItemsPropertyKey, items);
    }

    /// <summary>
    /// Occurs when the selected item changes.
    /// </summary>
    public event Action<object?>? SelectionChanged;

    /// <summary>
    /// Occurs when the selected node changes.
    /// </summary>
    public event Action<TreeViewNode?>? SelectedNodeChanged;

    /// <summary>
    /// Occurs immediately before an item is expanded.
    /// </summary>
    public event Action<TreeViewExpansionEventArgs>? Expanding;

    /// <summary>
    /// Occurs immediately before an item is collapsed.
    /// </summary>
    public event Action<TreeViewExpansionEventArgs>? Collapsing;

    /// <summary>How the rows are laid out; null uses rows of the theme's height.</summary>
    public static readonly MewProperty<RowsLayout?> ItemsLayoutProperty =
        MewProperty<RowsLayout?>.Register<TreeView>(nameof(ItemsLayout), null, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.ApplyItemsLayout());

    /// <summary>Gets or sets how the rows are laid out; null uses rows of the theme's height.</summary>
    public RowsLayout? ItemsLayout
    {
        get => GetValue(ItemsLayoutProperty);
        set => SetValue(ItemsLayoutProperty, value);
    }

    private RowsLayout EffectiveLayout => ItemsLayout ?? new RowsLayout { ItemHeight = RowsLayout.DefaultListRowHeight(Theme) };

    private double RowHeight => RowsLayout.HeightOf(ItemsLayout, RowsLayout.DefaultListRowHeight(Theme));

    private void ApplyItemsLayout()
    {
        var layout = EffectiveLayout;
        if (_scrollViewer == null || layout.TryApply(_presenter))
        {
            return;
        }

        double horizontalOffset = _scrollViewer.HorizontalOffset;
        double verticalOffset = _scrollViewer.VerticalOffset;
        _presenter.OffsetCorrectionRequested -= OnPresenterOffsetCorrectionRequested;
        _scrollViewer.Content = null;
        (_presenter as IDisposable)?.Dispose();

        _presenter = layout.CreatePresenter();
        InitializePresenter(_presenter);
        _scrollViewer.Content = (UIElement)_presenter;
        _scrollViewer.SetScrollOffsets(horizontalOffset, verticalOffset);
        _hoverVisibleIndex = -1;
        InvalidateItemBindings();
    }

    private void InitializePresenter(IItemsPresenter presenter)
    {
        presenter.ItemsSource = _itemsSource;
        // The row container draws the expander and the row backgrounds, so the default template is
        // wrapped like any other.
        presenter.ItemTemplate = WrapItemTemplate(ItemTemplate ?? _defaultItemTemplate);
        presenter.ItemBindingGeneration = _itemBindingGeneration;
        presenter.ItemHeightHint = RowHeight;
        presenter.UseHorizontalExtentForLayout = HorizontalScroll != ScrollMode.Disabled;
        presenter.OffsetCorrectionRequested += OnPresenterOffsetCorrectionRequested;
    }

    private void OnPresenterOffsetCorrectionRequested(Point offset)
        => _scrollViewer.SetScrollOffsets(_scrollViewer.HorizontalOffset, offset.Y);

    /// <summary>The named style of each row; null uses the style of the row type.</summary>
    public static readonly MewProperty<string?> ItemContainerStyleNameProperty =
        MewProperty<string?>.Register<TreeView>(nameof(ItemContainerStyleName), null, MewPropertyOptions.None,
            static (self, _, _) => self.ReapplyItemTemplate());

    /// <summary>Gets or sets the name of the style each row takes; null uses the style of the row type.</summary>
    public string? ItemContainerStyleName
    {
        get => GetValue(ItemContainerStyleNameProperty);
        set => SetValue(ItemContainerStyleNameProperty, value);
    }

    private TreeRowContainer CreateStyledContainer()
    {
        var container = CreateContainerForItem();
        if (ItemContainerStyleName is string styleName)
        {
            container.StyleName = styleName;
        }

        return container;
    }

    private void ReapplyItemTemplate()
    {
        _presenter.ItemTemplate = WrapItemTemplate(ItemTemplate ?? _defaultItemTemplate);
        InvalidateItemBindings();
    }

    /// <summary>
    /// Gets or sets the padding around each node's text.
    /// </summary>
    public static readonly MewProperty<Thickness?> ItemPaddingProperty =
        MewProperty<Thickness?>.Register<TreeView>(nameof(ItemPadding), null, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.OnItemPaddingChanged());

    /// <summary>Gets or sets the padding around each node's text, or null to leave each row the padding of its own style.</summary>
    public Thickness? ItemPadding
    {
        get => GetValue(ItemPaddingProperty);
        set => SetValue(ItemPaddingProperty, value);
    }

    private void OnItemPaddingChanged()
    {
        if (_presenter != null)
        {
            InvalidateItemStyles();
            RefreshRowContainerConfiguration();
        }

        InvalidateItemBindings();
    }

    /// <summary>The template of a node; null uses the default template, which shows the node's text.</summary>
    public static readonly MewProperty<IDataTemplate?> ItemTemplateProperty =
        MewProperty<IDataTemplate?>.Register<TreeView>(nameof(ItemTemplate), null, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.ReapplyItemTemplate());

    /// <summary>Gets or sets the node template; null uses the default template, which shows the node's text.</summary>
    public IDataTemplate? ItemTemplate
    {
        get => GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    /// <summary>
    /// Sets the container-prepare hook and rebuilds the rows so it runs for those already on screen.
    /// Use the typed <c>PrepareContainer</c> extension.
    /// </summary>
    internal void SetPrepareContainer(PrepareContainerHandler<ItemContainer, object?>? hook)
    {
        _prepareContainer = hook;
        ReapplyItemTemplate();
    }

    /// <summary>
    /// Sets the container-clear hook and rebuilds the rows. Use the typed <c>ClearContainer</c> extension.
    /// </summary>
    internal void SetClearContainer(PrepareContainerHandler<ItemContainer, object?>? hook)
    {
        _clearContainer = hook;
        ReapplyItemTemplate();
    }

    /// <summary>
    /// Wraps the template in a row-wide <see cref="ItemContainer"/>. The container spans the indent
    /// and the expander too, and pads its content past them, so a menu or tooltip attached to it
    /// covers the whole row.
    /// </summary>
    private IDataTemplate WrapItemTemplate(IDataTemplate template)
        => new ItemContainerTemplate(
            template,
            IsItemSelected,
            CreateStyledContainer,
            (container, item, index) => PrepareContainerForItem((TreeRowContainer)container, item, index),
            (container, item) => ClearContainerForItem((TreeRowContainer)container, item),
            _prepareContainer,
            _clearContainer);

    /// <summary>
    /// Creates a row container. Rows are recycled across nodes, so one is not tied to the node it is created for.
    /// </summary>
    protected virtual TreeRowContainer CreateContainerForItem() => new();

    /// <summary>
    /// Prepares a row for the node it now holds. Called on every bind, and again when the tree refreshes its rows,
    /// before the application's prepare hook, which can still override what this sets.
    /// </summary>
    /// <remarks>
    /// The row keeps what this sets when it is recycled: set the same properties for every node, or put them back in
    /// <see cref="ClearContainerForItem"/>. Call the base implementation, which sets the state the row draws.
    /// </remarks>
    protected virtual void PrepareContainerForItem(TreeRowContainer container, object? item, int index)
    {
        container.StyleSource = this;
        container.SetIsHovered(index == _hoverVisibleIndex);

        container.Indent = Indent;
        container.Depth = _itemsSource.GetDepth(index);
        container.HasChildren = _itemsSource.GetHasChildren(index);
        container.IsExpanded = _itemsSource.GetIsExpanded(index);
    }

    /// <summary>Cleans a row up when it gives its node back, after the application's clear hook.</summary>
    protected virtual void ClearContainerForItem(TreeRowContainer container, object? item)
    {
    }

    /// <summary>Returns whether the visible row at that index is selected, for <see cref="ItemContainer.IsSelected"/>.</summary>
    protected virtual bool IsItemSelected(int index) => IsSelected(index);

    internal void OnContainerSelectionRequested(ItemContainer container, bool isSelected)
    {
        int index = container.Index;
        if (index >= 0)
        {
            var multi = _itemsSource.AsMultiSelectable();
            if (multi != null && multi.SelectionMode != ItemsSelectionMode.Single)
            {
                multi.SetSelected(index, isSelected);
            }
            else if (isSelected)
            {
                _itemsSource.SelectedIndex = index;
            }
            else if (_itemsSource.SelectedIndex == index)
            {
                _itemsSource.SelectedIndex = -1;
            }
        }

        container.SetIsSelected(index >= 0 && IsItemSelected(index));
    }

    /// <summary>
    /// Brings the selection and the prepared state of every realized row up to date without binding it again.
    /// </summary>
    protected void RefreshContainers() => RefreshContainerSelection();

    /// <summary>Binds every realized row again at the next layout.</summary>
    protected void InvalidateContainers() => InvalidateItemBindings();

    /// <summary>
    /// Gets the visible row index a container currently shows, or -1 when it shows none or belongs to another control.
    /// </summary>
    public int IndexFromContainer(ItemContainer container)
    {
        ArgumentNullException.ThrowIfNull(container);
        for (var current = container.Parent; current != null; current = current.Parent)
        {
            if (current is TreeView or ScrollableItemsBase)
            {
                return ReferenceEquals(current, this) ? container.Index : -1;
            }
        }

        return -1;
    }

    /// <summary>
    /// Gets the rows realized now. They are recycled, so use the result at once rather than keeping it.
    /// </summary>
    public IEnumerable<TreeRowContainer> GetRealizedContainers()
    {
        var rows = new List<TreeRowContainer>();
        _presenter.VisitRealized((int _, FrameworkElement element) =>
        {
            if (element is TreeRowContainer row)
            {
                rows.Add(row);
            }
        });
        return rows;
    }

    /// <summary>Moves the hover to one row, repainting only the containers that change.</summary>
    private void SetHoverVisibleIndex(int index)
    {
        if (_hoverVisibleIndex == index)
        {
            return;
        }

        _hoverVisibleIndex = index;
        _presenter.VisitRealized((visibleIndex, element) =>
        {
            if (element is ItemContainer container)
            {
                container.SetIsHovered(visibleIndex == index);
            }
        });
    }

    private void RefreshContainerSelection()
        => _presenter.VisitRealized((index, element) =>
        {
            if (element is TreeRowContainer container)
            {
                container.SetIsSelected(IsItemSelected(index));
                PrepareContainerForItem(container, container.Item, index);
            }
        });

    /// <summary>Re-applies the row state to every realized row container.</summary>
    private void RefreshRowContainerConfiguration()
        => _presenter.VisitRealized((index, element) =>
        {
            if (element is TreeRowContainer container)
            {
                PrepareContainerForItem(container, container.Item, index);
            }
        });

    internal void VisitRealizedContainers(Action<int, FrameworkElement> visitor)
        => _presenter.VisitRealized(visitor);

    /// <summary>
    /// Gets the container currently showing the visible row at <paramref name="index"/>, counted
    /// over the expanded nodes. False when that row is not realized, which is the normal state of
    /// one scrolled out of view.
    /// </summary>
    /// <remarks>
    /// Containers are recycled: use the result at once rather than keeping it, since it may hold
    /// another node after the next layout.
    /// </remarks>
    public bool TryGetContainer(int index, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ItemContainer? container)
        => ScrollableItemsBase.TryFindRealizedContainer(_presenter, index, out container);

    public static readonly MewProperty<double> IndentProperty =
        MewProperty<double>.Register<TreeView>(nameof(Indent), 16.0,
            MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.InvalidateItemBindings());

    public static readonly MewProperty<TreeViewExpandTrigger> ExpandTriggerProperty =
        MewProperty<TreeViewExpandTrigger>.Register<TreeView>(nameof(ExpandTrigger),
            TreeViewExpandTrigger.ClickChevron, MewPropertyOptions.None);

    static TreeView()
    {
        FocusableProperty.OverrideDefaultValue<TreeView>(true);
    }

    /// <summary>
    /// Gets or sets the horizontal indentation per tree level.
    /// </summary>
    public double Indent
    {
        get => GetValue(IndentProperty);
        set => SetValue(IndentProperty, value);
    }

    /// <summary>
    /// Gets or sets which user interactions toggle node expansion.
    /// </summary>
    public TreeViewExpandTrigger ExpandTrigger
    {
        get => GetValue(ExpandTriggerProperty);
        set => SetValue(ExpandTriggerProperty, value);
    }

    /// <summary>
    /// Gets or sets the horizontal scroll mode, Auto by default, so items wider than the viewport
    /// scroll horizontally.
    /// </summary>
    public ScrollMode HorizontalScroll
    {
        get => GetValue(HorizontalScrollProperty);
        set => SetValue(HorizontalScrollProperty, value);
    }

    public static readonly MewProperty<ScrollMode> HorizontalScrollProperty =
        MewProperty<ScrollMode>.Register<TreeView>(nameof(HorizontalScroll), ScrollMode.Auto, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.OnHorizontalScrollChanged());

    private void OnHorizontalScrollChanged()
    {
        // Disabled lays items out at the viewport width so Ellipsis trimming can engage;
        // scrollable modes lay out at the natural extent width instead.
        if (_presenter != null)
        {
            _presenter.UseHorizontalExtentForLayout = HorizontalScroll != ScrollMode.Disabled;
        }
    }

    /// <summary>
    /// Initializes a new instance of the TreeView class.
    /// </summary>
    public TreeView()
    {
        _defaultItemTemplate = CreateDefaultItemTemplate();
        _presenter = EffectiveLayout.CreatePresenter();
        InitializePresenter(_presenter);

        _scrollViewer = new ScrollViewer
        {
            VerticalScroll = ScrollMode.Auto,
            BorderThickness = 0,
            Background = default,
            // The scroller clips its content square: the tree rounds the rows to its own frame.
            CornerRadius = 0,
            Content = (UIElement)_presenter,
        };
        _scrollViewer.SetBinding(ScrollViewer.HorizontalScrollProperty, this, HorizontalScrollProperty);
        _scrollViewer.Parent = this;
        _scrollViewer.SetBinding(PaddingProperty, this, PaddingProperty);
        _scrollViewer.ScrollChanged += OnScrollViewerChanged;

        _tabFocusHelper = new PendingTabFocusHelper(
            getWindow: () => FindVisualRoot() as Window,
            getContainer: idx =>
            {
                FrameworkElement? container = null;
                _presenter.VisitRealized((i, el) => { if (i == idx) container = el; });
                return container;
            });
    }

    protected override void OnDispose()
    {
        UnsubscribeFromItemsSource();
        _itemsHostCorner?.Dispose();
        _itemsHostCorner = null;
        _scrollViewer.ScrollChanged -= OnScrollViewerChanged;
        _presenter.OffsetCorrectionRequested -= OnPresenterOffsetCorrectionRequested;
        try
        {
            (_presenter as IDisposable)?.Dispose();
        }
        finally
        {
            _scrollViewer.Dispose();
            base.OnDispose();
        }
    }

    private void OnItemsChanged(ItemsChange change)
    {
        _observedExtentWidth = 0;
        _presenter.HoldRealizedForReset();
        InvalidateItemBindings();
        _hoverVisibleIndex = -1;
        TryApplyPendingItem(isFinal: false);
        ReevaluateMouseOverAfterScroll();
    }

    private void OnItemsSelectionChanged(int index)
    {
        var item = _itemsSource.SelectedItem;
        var node = item as TreeViewNode;
        if (ReferenceEquals(_selectedNode, node) && ReferenceEquals(_selectedItem, item))
        {
            return;
        }

        var previousNode = _selectedNode;
        var previousItem = _selectedItem;
        _pendingItem = null;
        _selectedNode = node;
        _selectedItem = item;
        if (IsSettling)
        {
            return;
        }

        _selectionVersion++;
        bool wasTelling = _tellingSelection;
        _tellingSelection = true;
        try
        {
            SyncSelectionProperties(commit: !_syncingSelection || _tellsSources);
        }
        finally { _tellingSelection = wasTelling; }

        RefreshContainerSelection();
        InvalidateVisual();
        if (ReferenceEquals(previousNode, _selectedNode) && ReferenceEquals(previousItem, _selectedItem))
        {
            return;
        }

        if (ReportSelection())
        {
            ScrollIntoView(_itemsSource.SelectedIndex);
            ShowBoundSelection();
        }
    }

    /// <summary>Tells the application of the selection. Returns false when it made another one meanwhile.</summary>
    private bool ReportSelection()
    {
        int version = _selectionVersion;
        Report(static tree => tree.SelectedNodeChanged?.Invoke(tree._selectedNode));
        if (version == _selectionVersion)
        {
            Report(static tree => tree.SelectionChanged?.Invoke(tree._selectedItem));
        }

        return version == _selectionVersion;
    }

    /// <summary>Raises an event of the selection, which is settled: one the application makes meanwhile starts anew.</summary>
    private void Report(Action<TreeView> raise)
    {
        var outer = (_syncingSelection, _tellsSources, _suppliedProperty, _tellingSelection, _isTakingAnswer);
        (_syncingSelection, _tellsSources, _suppliedProperty, _tellingSelection, _isTakingAnswer) = (false, false, null, false, false);
        try
        {
            raise(this);
        }
        finally
        {
            (_syncingSelection, _tellsSources, _suppliedProperty, _tellingSelection, _isTakingAnswer) = outer;
        }
    }

    private void InvalidateItemBindings()
    {
        unchecked { _itemBindingGeneration++; }
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>
    /// Scrolls the selected node into view.
    /// </summary>
    public void ScrollIntoViewSelected() => ScrollIntoView(_itemsSource.SelectedIndex);

    /// <summary>
    /// Scrolls the specified visible item index into view.
    /// </summary>
    public void ScrollIntoView(int index)
    {
        int count = _itemsSource.Count;
        if (index < 0 || index >= count)
        {
            return;
        }

        double viewport = GetViewportHeightDip();
        if (viewport <= 0 || double.IsNaN(viewport) || double.IsInfinity(viewport))
        {
            RequestScrollIntoView(ScrollIntoViewRequest.IndexRequest(index));
            return;
        }

        // A row that is not measured yet has an estimated place, which the presenter refines as it scrolls.
        if (_presenter is VariableHeightItemsPresenter || !_presenter.TryGetItemYRange(index, out double top, out double bottom))
        {
            _presenter.RequestScrollIntoView(index);
            InvalidateVisual();
            return;
        }

        double oldOffset = _scrollViewer.VerticalOffset;
        double newOffset = ItemsViewportMath.ComputeOffsetToBringIntoView(top, bottom - top, viewport, oldOffset);
        if (newOffset.Equals(oldOffset))
        {
            return;
        }

        _scrollViewer.SetScrollOffsets(_scrollViewer.HorizontalOffset, newOffset);
        InvalidateVisual();
    }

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

        return TryHitRow(position, out index, out _);
    }

    /// <inheritdoc />
    protected override void OnEnabledChanged()
    {
        base.OnEnabledChanged();
        InvalidateItemBindings();
        InvalidateVisual();
    }

    protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        base.OnThemeChanged(oldTheme, newTheme);

        InvalidateItemBindings();
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
        => _treeArea != null && TemplateVisualRoot is Element root ? visitor(root) : visitor(_scrollViewer);

    /// <summary>
    /// The host part of a template: a <see cref="Border"/> the control puts its scrolling rows into. They are the
    /// control's own working element, so a template without this part cannot show the tree.
    /// </summary>
    public const string PART_ITEMS_HOST = "PART_ItemsHost";

    private TreeArea? _treeArea;

    internal override Element? TemplateLayoutArea => _treeArea;
    private Border? _itemsHost;
    private IDisposable? _itemsHostCorner;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _itemsHost = GetRequiredTemplateChild<Border>(PART_ITEMS_HOST);
        _scrollViewer.Parent = null;
        _treeArea = new TreeArea(this);
        _itemsHost.Child = _treeArea;
        _itemsHostCorner = _itemsHost.ObserveProperty(CornerRadiusProperty, _ => _treeArea?.InvalidateArrange());
    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();
        if (_itemsHost == null || _treeArea == null)
        {
            return;
        }

        _itemsHostCorner?.Dispose();
        _itemsHostCorner = null;
        _scrollViewer.Parent = null;
        if (ReferenceEquals(_itemsHost.Child, _treeArea))
        {
            _itemsHost.Child = null;
        }

        _treeArea = null;
        _itemsHost = null;
        _scrollViewer.Parent = this;
        InvalidateMeasure();
    }

    /// <summary>The rows' box in this control's coordinates: inside the border, or the host part's area under a template.</summary>
    private Rect GetInnerBounds()
    {
        if (_treeArea != null)
        {
            var area = _treeArea.Bounds;
            return new Rect(area.X - Bounds.X, area.Y - Bounds.Y, area.Width, area.Height);
        }

        var bounds = GetSnappedBorderBounds(new Rect(0, 0, Bounds.Width, Bounds.Height));
        return bounds.Deflate(new Thickness(GetBorderVisualInset()));
    }

    /// <summary>Holds the scroll viewer in the host part, laying it out as the control does without a template.</summary>
    private sealed class TreeArea : FrameworkElement, IVisualTreeHost
    {
        private readonly TreeView _owner;

        public TreeArea(TreeView owner)
        {
            _owner = owner;
            owner._scrollViewer.Parent = this;
        }

        protected override Size MeasureContent(Size availableSize) => _owner.MeasureTree(availableSize, 0);

        protected override void ArrangeContent(Rect bounds) => _owner.ArrangeTree(bounds);

        bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor) => visitor(_owner._scrollViewer);
    }

    /// <summary>
    /// Checks whether the specified node is expanded.
    /// </summary>
    /// <param name="node">The node to check.</param>
    /// <returns>True if the node is expanded.</returns>
    public bool IsExpanded(TreeViewNode node)
    {
        if (_itemsSource is TreeViewNodeItemsView nodeView)
        {
            return nodeView.IsExpanded(node);
        }

        int idx = IndexOfNode(node);
        return idx >= 0 && _itemsSource.GetIsExpanded(idx);
    }

    /// <summary>
    /// Expands the specified node to show its children.
    /// </summary>
    /// <param name="node">The node to expand.</param>
    public void Expand(TreeViewNode node)
    {
        int idx = IndexOfNode(node);
        if (idx >= 0)
        {
            TrySetExpanded(idx, true);
        }
        else if (_itemsSource is TreeViewNodeItemsView nodeView)
        {
            nodeView.Expand(node);
        }
    }

    /// <summary>
    /// Collapses the specified node to hide its children.
    /// </summary>
    /// <param name="node">The node to collapse.</param>
    public void Collapse(TreeViewNode node)
    {
        int idx = IndexOfNode(node);
        if (idx >= 0)
        {
            TrySetExpanded(idx, false);
        }
        else if (_itemsSource is TreeViewNodeItemsView nodeView)
        {
            nodeView.Collapse(node);
        }
    }

    /// <summary>
    /// Toggles the expansion state of the specified node.
    /// </summary>
    /// <param name="node">The node to toggle.</param>
    public void Toggle(TreeViewNode node)
    {
        if (IsExpanded(node))
        {
            Collapse(node);
        }
        else
        {
            Expand(node);
        }
    }

    protected override Size MeasureContent(Size availableSize)
        => IsTemplateApplied ? base.MeasureContent(availableSize) : MeasureTree(availableSize, GetBorderVisualInset());

    private Size MeasureTree(Size availableSize, double borderInset)
    {
        var dpi = GetDpi();
        var dpiScale = dpi / 96.0;

        double widthLimit = double.IsPositiveInfinity(availableSize.Width)
            ? double.PositiveInfinity
            : Math.Max(0, availableSize.Width - Padding.HorizontalThickness - borderInset * 2);

        // Measure an estimated horizontal extent so we can provide overlay-style horizontal scrolling.
        // Keep the measure sampling strategy to avoid O(N) on large trees.
        double extentWidth = 0;
        if (_itemsSource.Count > 0)
        {
            var style = GetTextRunStyle();

            int count = _itemsSource.Count;
            int sampleCount = Math.Min(count, 256);
            var widths = _itemTextWidths ??= new ItemTextWidths();
            widths.Begin(GetGraphicsFactory(), dpi, in style, LetterSpacing, sampleCount);

            double padW = MeasuredItemPadding.HorizontalThickness;

            // Sample across the whole flattened list (not just the first N items) to avoid
            // under-estimating horizontal extent when wide items appear later in the tree.
            for (int i = 0; i < sampleCount; i++)
            {
                int idx = count <= sampleCount
                    ? i
                    : (int)Math.Floor(i * (count - 1.0) / (sampleCount - 1.0));

                var text = _itemsSource.GetText(idx);
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                int depth = _itemsSource.GetDepth(idx);
                double indentW = depth * Indent + Indent; // includes glyph column
                double itemW = indentW + widths.Measure(text) + padW;
                extentWidth = Math.Max(extentWidth, itemW);
            }
        }

        // Allow the extent to expand based on realized (templated) content width.
        // Observe realized item natural widths during measure so arrange doesn't
        // need to re-measure or call InvalidateMeasure().
        UpdateObservedExtentWidthFromRealized();
        extentWidth = Math.Max(extentWidth, _observedExtentWidth);

        // Desired width is the natural item width regardless of alignment: stretch is an arrange
        // concern.
        double desiredWidth = double.IsPositiveInfinity(widthLimit)
            ? extentWidth
            : Math.Min(extentWidth, widthLimit);

        _presenter.ItemHeightHint = RowHeight;
        _presenter.ItemBindingGeneration = _itemBindingGeneration;
        _presenter.ExtentWidth = extentWidth;

        // Let ScrollViewer compute bar visibility/metrics for the current slot.
        _scrollViewer.Measure(new Size(
            double.IsPositiveInfinity(availableSize.Width) ? double.PositiveInfinity : Math.Max(0, availableSize.Width - borderInset * 2),
            double.IsPositiveInfinity(availableSize.Height) ? double.PositiveInfinity : Math.Max(0, availableSize.Height - borderInset * 2)));

        double height = _presenter.Extent.Height;
        double desiredHeight = double.IsPositiveInfinity(availableSize.Height)
            ? height
            : Math.Min(height, LayoutRounding.RoundToPixel(Math.Max(0, availableSize.Height - Padding.VerticalThickness - borderInset * 2), dpiScale));

        return new Size(desiredWidth, desiredHeight)
            .Inflate(Padding)
            .Inflate(new Thickness(borderInset));
    }

    protected override void ArrangeContent(Rect bounds)
    {
        base.ArrangeContent(bounds);
        if (!IsTemplateApplied)
        {
            ArrangeTree(GetSnappedBorderBounds(Bounds).Deflate(new Thickness(GetBorderVisualInset())));
        }
    }

    private void ArrangeTree(Rect innerBounds)
    {
        _presenter.ItemBindingGeneration = _itemBindingGeneration;
        UpdateItemCornerRadius();
        _scrollViewer.Arrange(innerBounds);

        if (TryConsumeScrollIntoViewRequest(out var request))
        {
            if (request.Kind == ScrollIntoViewRequestKind.Index)
            {
                ScrollIntoView(request.Index);
            }
            else if (request.Kind == ScrollIntoViewRequestKind.Selected)
            {
                ScrollIntoViewSelected();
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

        DrawFrameBackground(context);
    }

    // The stroke goes over the rows: it covers the edge they are clipped at.
    protected override void OnRenderOverlay(IGraphicsContext context)
    {
        if (!IsTemplateApplied)
        {
            DrawFrameStroke(context);
        }
    }

    // The scroller clips its content square: the tree rounds the rows to its own frame, and under a template the
    // host does when it clips.
    protected override ChildClip? GetChildClip(UIElement child)
        => !IsTemplateApplied && ReferenceEquals(child, _scrollViewer) ? GetFrameChildClip() : null;

    /// <summary>Re-derives the row corner radius from the control's own radius, before the rows bind.</summary>
    private void UpdateItemCornerRadius()
    {
        var dpiScale = GetDpi() / 96.0;
        double radius = CornerRadius;
        double borderInset = GetBorderVisualInset();
        if (_itemsHost != null)
        {
            radius = _itemsHost.CornerRadius;
            borderInset = _itemsHost.BorderThickness <= 0 ? 0 : LayoutRounding.SnapThicknessToPixels(_itemsHost.BorderThickness, dpiScale, 1);
        }

        var clipRadius = Math.Max(0, LayoutRounding.RoundToPixel(radius, dpiScale) - borderInset);
        if (clipRadius == _presenter.ItemRadius)
        {
            return;
        }

        _presenter.ItemRadius = clipRadius;
        InvalidateItemStyles();
        RefreshRowContainerConfiguration();
    }

    private readonly ItemStyleCache _itemStyles = new();

    // A row whose style the application named keeps its own corner.
    string? IOwnerStyleSource.GetStyleName(FrameworkElement element) => null;

    Style? IOwnerStyleSource.GetDefaultStyle(FrameworkElement container, DefaultStyleLayers layers)
        => _itemStyles.Get(container.GetType(), layers, ItemPadding, ItemContainerStyleName == null ? _presenter.ItemRadius : null);

    /// <summary>
    /// The padding of a row, for measuring a node's text without its row: the tree's own, else that of a realized
    /// row, else the theme's, which is what the default row style gives.
    /// </summary>
    private Thickness MeasuredItemPadding
    {
        get
        {
            if (ItemPadding is Thickness padding)
            {
                return padding;
            }

            Thickness? realized = null;
            _presenter.VisitRealized((int _, FrameworkElement element) => realized ??= (element as ItemContainer)?.Padding);
            return realized ?? Theme.Metrics.ItemPadding;
        }
    }

    /// <summary>Drops the row styles after the row radius changed, and restyles the realized rows.</summary>
    private void InvalidateItemStyles()
    {
        _itemStyles.Clear();
        _presenter.VisitRealized((int _, FrameworkElement element) =>
        {
            if (element is ItemContainer container && ReferenceEquals(container.StyleSource, this))
            {
                container.ResolveAndApplyStyle();
            }
        });
    }

    protected override void OnMewPropertyChanged(MewProperty property)
    {
        base.OnMewPropertyChanged(property);

        // CornerRadius only affects render, so nothing re-arranges on its own to pick the row radius up.
        if (property.Id == CornerRadiusProperty.Id)
        {
            InvalidateArrange();
        }
    }

    /// <summary>
    /// Observes realized item widths using their existing DesiredSize/Bounds
    /// (no re-measurement). Called during MeasureContent so that extent width
    /// is settled before arrange, without needing InvalidateMeasure() from arrange.
    /// Only expands _observedExtentWidth; never shrinks it.
    /// </summary>
    private void UpdateObservedExtentWidthFromRealized()
    {
        if (_itemsSource.Count <= 0)
        {
            return;
        }

        uint dpi = GetDpi();
        if (dpi != _observedExtentDpi)
        {
            _observedExtentWidth = 0;
            _observedExtentDpi = dpi;
        }

        double max = _observedExtentWidth;
        _presenter.VisitRealized((index, element) =>
        {
            if (index < 0 || index >= _itemsSource.Count)
            {
                return;
            }

            // Use the element's already-measured DesiredSize and Bounds.
            // No re-measurement - the item was measured during the prior layout pass.
            double w = Math.Max(0, element.DesiredSize.Width);
            if (w <= 0 && element.Bounds.IsEmpty)
            {
                return;
            }

            // A row carries the indent and the item padding in its own padding.
            double rowW = w;

            if (w <= 0)
            {
                // Arranged width is a last resort only: rows stretch to the viewport, so feeding it
                // back would make the extent track the viewport and grow by the snapping error
                // every pass.
                rowW = Math.Max(0, element.Bounds.Width);
            }

            if (rowW > max)
            {
                max = rowW;
            }
        });

        _observedExtentWidth = max;
    }

    private IDataTemplate CreateDefaultItemTemplate()
        => new DelegateTemplate<object?>(
            build: _ =>
                new TextBlock
                {
                    IsHitTestVisible = false,
                    TextWrapping = TextWrapping.NoWrap,
                    // Engages only when items are laid out at the viewport width
                    // (HorizontalScroll = Disabled); scrollable modes get the full extent width.
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            bind: (view, item, index, _) =>
            {
                var tb = (TextBlock)view;

                DefaultItemTemplates.SyncTextAndFont(tb, _itemsSource.GetText(index), this);

                var enabled = IsEffectivelyEnabled;
                if (tb.IsEnabled != enabled)
                {
                    tb.IsEnabled = enabled;
                }
            });

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (!IsEffectivelyEnabled || e.Button != MouseButton.Left)
        {
            return;
        }

        Focus();

        if (!TryHitRow(e.GetPosition(this), out int index, out bool onGlyph))
        {
            return;
        }

        // A finger press may still turn into a scroll, so touch waits for the release to commit.
        // Mouse keeps committing here, where a drag selection has to start.
        if (e.PointerType == PointerType.Touch)
        {
            _touchPressIndex = index;
            _touchPressOnGlyph = onGlyph;
            e.Handled = true;
            return;
        }

        SelectRow(index, onGlyph, e.Modifiers);
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        int pressed = _touchPressIndex;
        bool onGlyph = _touchPressOnGlyph;
        _touchPressIndex = -1;
        if (e.Handled || !IsEffectivelyEnabled || pressed < 0 || e.PointerType != PointerType.Touch)
        {
            return;
        }

        if (TryHitRow(e.GetPosition(this), out int index, out _) && index == pressed)
        {
            SelectRow(index, onGlyph, e.Modifiers);
            e.Handled = true;
        }
    }

    private void SelectRow(int index, bool onGlyph, ModifierKeys modifiers)
    {
        var multi = MultiView;
        if (multi != null && multi.SelectionMode != ItemsSelectionMode.Single)
        {
            ItemsSelectionInput.HandleClick(multi, index, modifiers);
        }
        else
        {
            _itemsSource.SelectedIndex = index;
        }

        bool hasChildren = _itemsSource.GetHasChildren(index);
        if (hasChildren && (onGlyph || ExpandTrigger == TreeViewExpandTrigger.ClickNode))
        {
            TryToggleExpanded(index);
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);

        if (e.Handled || !IsEffectivelyEnabled || e.Button != MouseButton.Left)
        {
            return;
        }

        if (ExpandTrigger != TreeViewExpandTrigger.DoubleClickNode)
        {
            return;
        }

        if (!TryHitRow(e.GetPosition(this), out int index, out bool onGlyph) || onGlyph)
        {
            return;
        }

        if (!_itemsSource.GetHasChildren(index))
        {
            return;
        }

        Focus();
        _itemsSource.SelectedIndex = index;
        TryToggleExpanded(index);
        e.Handled = true;
    }

    private void ReevaluateMouseOverAfterScroll()
    {
        if (FindVisualRoot() is Window window)
        {
            window.ReevaluateMouseOver();
        }
    }

    private void OnScrollViewerChanged()
    {
        SetHoverVisibleIndex(_hasLastMousePosition && TryHitRow(_lastMousePosition, out int hover, out _) ? hover : -1);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (!IsEffectivelyEnabled)
        {
            return;
        }

        _hasLastMousePosition = true;
        _lastMousePosition = e.GetPosition(this);

        int newHover = -1;
        if (TryHitRow(e.GetPosition(this), out int index, out _))
        {
            newHover = index;
        }

        SetHoverVisibleIndex(newHover);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);

        _hasLastMousePosition = false;
        SetHoverVisibleIndex(-1);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled || !IsEffectivelyEnabled)
        {
            return;
        }

        int count = _itemsSource.Count;
        if (count <= 0)
        {
            return;
        }

        int selected = _itemsSource.SelectedIndex;
        int current = selected >= 0 ? selected : 0;

        var multiView = MultiView;
        if (multiView != null && multiView.SelectionMode != ItemsSelectionMode.Single && ScrollableItemsBase.IsSelectAllShortcut(e))
        {
            multiView.SelectRange(0, count - 1, clearExisting: true);
            e.Handled = true;
            InvalidateVisual();
            return;
        }

        switch (e.Key)
        {
            case Key.Up:
            case Key.Down:
            case Key.Home:
            case Key.End:
                if (ScrollableItemsBase.TryGetListNavigationTarget(e.Key, current, count, pageStep: 1, supportsPaging: false, out int target))
                {
                    ApplyKeyboardSelect(target, e.Modifiers);
                    e.Handled = true;
                }
                break;

            case Key.Space:
            {
                int index = _itemsSource.SelectedIndex;
                if (index < 0 || index >= count)
                {
                    _itemsSource.SelectedIndex = 0;
                    e.Handled = true;
                    break;
                }

                if (_itemsSource.GetHasChildren(index))
                {
                    e.Handled = TryToggleExpanded(index);
                }
            }
            break;

            case Key.Right:
            {
                int index = _itemsSource.SelectedIndex;
                if (index < 0 || index >= count)
                {
                    break;
                }

                if (_itemsSource.GetHasChildren(index) && !_itemsSource.GetIsExpanded(index))
                {
                    e.Handled = TrySetExpanded(index, true);
                }
            }
            break;

            case Key.Left:
            {
                int index = _itemsSource.SelectedIndex;
                if (index < 0 || index >= count)
                {
                    break;
                }

                if (_itemsSource.GetHasChildren(index) && _itemsSource.GetIsExpanded(index))
                {
                    e.Handled = TrySetExpanded(index, false);
                }
            }
            break;
        }

        if (e.Handled)
        {
            Focus();
            InvalidateVisual();
        }
    }

    bool IFocusIntoViewHost.OnDescendantFocused(UIElement focusedElement)
    {
        if (focusedElement == this)
        {
            return false;
        }

        if (!ScrollableItemsBase.TryFindRealizedIndex(_presenter, focusedElement, out int found, out _) || found >= _itemsSource.Count)
        {
            return false;
        }

        if (_itemsSource.SelectedIndex != found)
        {
            _itemsSource.SelectedIndex = found;
        }
        else
        {
            ScrollIntoView(found);
        }

        return true;
    }

    bool IVirtualizedTabNavigationHost.TryMoveFocusFromDescendant(UIElement focusedElement, bool moveForward)
    {
        if (!IsEffectivelyEnabled || _itemsSource.Count == 0)
        {
            return false;
        }

        if (!ScrollableItemsBase.TryFindRealizedIndex(_presenter, focusedElement, out int found, out var foundContainer))
        {
            return false;
        }

        var edge = moveForward
            ? FocusManager.FindLastFocusable(foundContainer)
            : FocusManager.FindFirstFocusable(foundContainer);
        if (edge != null && !ReferenceEquals(edge, focusedElement))
        {
            return false;
        }

        int target = moveForward ? found + 1 : found - 1;
        if (target < 0 || target >= _itemsSource.Count)
        {
            return false;
        }

        _itemsSource.SelectedIndex = target;
        ScrollIntoView(target);
        _tabFocusHelper.Schedule(target, moveForward);
        return true;
    }

    private bool TryHitRow(Point position, out int index, out bool onGlyph)
    {
        index = -1;
        onGlyph = false;

        if (_itemsSource.Count == 0)
        {
            return false;
        }

        // Don't treat scrollbar interaction as row hit/activation.
        if (_scrollViewer.HitTest(new Point(Bounds.X + position.X, Bounds.Y + position.Y)) is ScrollBar)
        {
            return false;
        }

        var dpiScale = GetDpi() / 96.0;
        var contentBounds = LayoutRounding.SnapViewportRectToPixels(GetInnerBounds().Deflate(Padding), dpiScale);

        if (position.Y < contentBounds.Y || position.Y >= contentBounds.Bottom ||
            !_presenter.TryGetItemIndexAtY(position.Y - contentBounds.Y + _scrollViewer.VerticalOffset, out index) ||
            !_presenter.TryGetItemYRange(index, out double top, out double bottom))
        {
            index = -1;
            return false;
        }

        double rowY = contentBounds.Y + top - _scrollViewer.VerticalOffset;
        double horizontalOffset = _scrollViewer.HorizontalOffset;
        int depth = _itemsSource.GetDepth(index);
        var glyphRect = new Rect(contentBounds.X - horizontalOffset + depth * Indent, rowY, Indent, bottom - top);
        onGlyph = glyphRect.Contains(position);
        return true;
    }

    private double GetViewportHeightDip()
    {
        if (Bounds.Width > 0 && Bounds.Height > 0)
        {
            var dpiScale = GetDpi() / 96.0;
            return LayoutRounding.RoundToPixel(Math.Max(0, GetInnerBounds().Height - Padding.VerticalThickness), dpiScale);
        }

        return 0;
    }

    private void RequestScrollIntoView(ScrollIntoViewRequest request)
        => _scrollIntoViewRequest = request;

    private bool TryConsumeScrollIntoViewRequest(out ScrollIntoViewRequest request)
    {
        if (_scrollIntoViewRequest.IsNone)
        {
            request = default;
            return false;
        }

        request = _scrollIntoViewRequest;
        _scrollIntoViewRequest.Clear();
        return true;
    }

    private int IndexOfNode(TreeViewNode node)
        => IndexOfItem(node, _itemsSource.KeySelector?.Invoke(node));

    private bool TryToggleExpanded(int index)
    {
        if (index < 0 || index >= _itemsSource.Count)
        {
            return false;
        }

        return TrySetExpanded(index, !_itemsSource.GetIsExpanded(index));
    }

    private bool TrySetExpanded(int index, bool expanded)
    {
        if (index < 0 || index >= _itemsSource.Count)
        {
            return false;
        }

        if (expanded && !_itemsSource.GetHasChildren(index))
        {
            return false;
        }

        if (_itemsSource.GetIsExpanded(index) == expanded)
        {
            return false;
        }

        var item = _itemsSource.GetItem(index);
        var key = _itemsSource.KeySelector?.Invoke(item);
        var args = new TreeViewExpansionEventArgs(item);

        if (expanded)
        {
            Expanding?.Invoke(args);
        }
        else
        {
            Collapsing?.Invoke(args);
        }

        index = IndexOfItem(item, key);
        if (index < 0)
        {
            return false;
        }

        if (expanded && !_itemsSource.GetHasChildren(index))
        {
            return false;
        }

        if (_itemsSource.GetIsExpanded(index) != expanded)
        {
            _itemsSource.SetIsExpanded(index, expanded);
        }

        return true;
    }

    private int IndexOfItem(object? item, object? key)
    {
        int count = _itemsSource.Count;
        for (int i = 0; i < count; i++)
        {
            if (ReferenceEquals(_itemsSource.GetItem(i), item))
            {
                return i;
            }
        }

        var keySelector = _itemsSource.KeySelector;
        if (keySelector == null || key == null)
        {
            return -1;
        }

        for (int i = 0; i < count; i++)
        {
            if (Equals(keySelector(_itemsSource.GetItem(i)), key))
            {
                return i;
            }
        }

        return -1;
    }

    internal static void DrawExpanderGlyph(IGraphicsContext context, Rect glyphRect, bool expanded, Color color)
    {
        var center = new Point(glyphRect.X + glyphRect.Width / 2, glyphRect.Y + glyphRect.Height / 2);
        double size = 4;
        Glyph.Draw(context, center, size, color, expanded ? GlyphKind.ChevronDown : GlyphKind.ChevronRight);
    }
}

/// <summary>
/// Specifies which user interaction(s) toggle node expansion in a <see cref="TreeView"/>.
/// </summary>
public enum TreeViewExpandTrigger
{
    /// <summary>
    /// Expands/collapses when the expander chevron is clicked.
    /// </summary>
    ClickChevron,

    /// <summary>
    /// Expands/collapses when the expander chevron is clicked, or when a node row is double-clicked.
    /// </summary>
    DoubleClickNode,

    /// <summary>
    /// Expands/collapses when the expander chevron is clicked, or when a node row is single-clicked.
    /// </summary>
    ClickNode,
}

/// <summary>
/// Provides the item associated with a tree expansion-state change.
/// </summary>
public sealed class TreeViewExpansionEventArgs
{
    public TreeViewExpansionEventArgs(object? item)
    {
        Item = item;
    }

    /// <summary>Gets the item whose expansion state is changing.</summary>
    public object? Item { get; }
}

/// <summary>
/// Row container of a <see cref="TreeView"/>. It spans the whole row, so it owns the expander
/// chevron and the indent the row draws under its content.
/// </summary>
public partial class TreeRowContainer : ItemContainer
{
    private static readonly MewPropertyKey<Thickness> IndentationPropertyKey =
        MewProperty<Thickness>.RegisterReadOnly<TreeRowContainer>(nameof(Indentation), default, MewPropertyOptions.AffectsLayout);

    /// <summary>
    /// The space before the content of the row: the indent of its node and the expander column. The row leaves it
    /// before its content; a template of the row leaves it where it binds it, the margin of its content for one.
    /// </summary>
    public static readonly MewProperty<Thickness> IndentationProperty = IndentationPropertyKey.Property;

    private static readonly MewPropertyKey<int> DepthPropertyKey =
        MewProperty<int>.RegisterReadOnly<TreeRowContainer>(nameof(Depth), 0, MewPropertyOptions.AffectsRender,
            static (self, _, _) => self.UpdateIndentation());

    /// <summary>The depth of the node in the tree; 0 for a root node.</summary>
    public static readonly MewProperty<int> DepthProperty = DepthPropertyKey.Property;

    private static readonly MewPropertyKey<bool> HasChildrenPropertyKey =
        MewProperty<bool>.RegisterReadOnly<TreeRowContainer>(nameof(HasChildren), false, MewPropertyOptions.AffectsRender);

    /// <summary>Whether the node has children.</summary>
    public static readonly MewProperty<bool> HasChildrenProperty = HasChildrenPropertyKey.Property;

    private static readonly MewPropertyKey<bool> IsExpandedPropertyKey =
        MewProperty<bool>.RegisterReadOnly<TreeRowContainer>(nameof(IsExpanded), false, MewPropertyOptions.AffectsRender);

    /// <summary>Whether the node is expanded.</summary>
    public static readonly MewProperty<bool> IsExpandedProperty = IsExpandedPropertyKey.Property;

    private double _indent;

    internal double Indent
    {
        get => _indent;
        set
        {
            if (_indent == value)
            {
                return;
            }

            _indent = value;
            UpdateIndentation();
            InvalidateVisual();
        }
    }

    /// <summary>Gets the depth of the node in the tree; 0 for a root node.</summary>
    public int Depth
    {
        get => GetValue(DepthProperty);
        internal set => SetValue(DepthPropertyKey, value);
    }

    /// <summary>Gets the space before the content of the row: the indent of its node and the expander column.</summary>
    public Thickness Indentation => GetValue(IndentationProperty);

    private void UpdateIndentation() => SetValue(IndentationPropertyKey, new Thickness((Depth + 1) * _indent, 0, 0, 0));

    // A template leaves the indentation where it binds it; without one the row leaves it before its padding.
    protected override Size MeasureContent(Size availableSize)
    {
        if (IsTemplateApplied)
        {
            return base.MeasureContent(availableSize);
        }

        var indentation = Indentation;
        return base.MeasureContent(availableSize.Deflate(indentation)).Inflate(indentation);
    }

    protected override void ArrangeContent(Rect bounds)
        => base.ArrangeContent(IsTemplateApplied ? bounds : bounds.Deflate(Indentation));

    /// <summary>Gets whether the node has children, which shows the expander.</summary>
    public bool HasChildren
    {
        get => GetValue(HasChildrenProperty);
        internal set => SetValue(HasChildrenPropertyKey, value);
    }

    /// <summary>Gets whether the node is expanded.</summary>
    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        internal set => SetValue(IsExpandedPropertyKey, value);
    }

    protected override void OnRender(IGraphicsContext context)
    {
        base.OnRender(context);

        if (!HasChildren || _indent <= 0)
        {
            return;
        }

        var row = Bounds;
        var glyphRect = new Rect(row.X + Depth * _indent, row.Y, _indent, row.Height);
        TreeView.DrawExpanderGlyph(context, glyphRect, IsExpanded, Foreground);
    }
}
