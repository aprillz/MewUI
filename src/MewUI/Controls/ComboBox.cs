using Aprillz.MewUI.Input;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A drop-down selection control with text header and popup list.
/// </summary>
[TemplatePart(PART_CONTENT, typeof(ContentPresenter))]
public partial class ComboBox : DropDownBase, ISelector, IIndexedSelector
{
    static ComboBox() { }

    /// <summary>Name of the style the drop-down list wears, which an application style sheet can redefine.</summary>
    public static readonly string PopupStyleName =
        FrameworkNamedStyles.RegisterName("combobox-popup", BuiltInStyles.CreateComboBoxPopupStyle);

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ComboBox>(DefaultStyles.CreateComboBoxStyle);

    /// <summary>The optional template part that presents the selected item.</summary>
    public const string PART_CONTENT = "PART_Content";

    private static readonly MewPropertyKey<object?> SelectionBoxItemPropertyKey =
        MewProperty<object?>.RegisterReadOnly<ComboBox>(nameof(SelectionBoxItem), null);

    /// <summary>What the header presents: the selected item, its text when no template presents it, or null with no selection.</summary>
    public static readonly MewProperty<object?> SelectionBoxItemProperty = SelectionBoxItemPropertyKey.Property;

    private static readonly MewPropertyKey<IDataTemplate?> SelectionBoxItemTemplatePropertyKey =
        MewProperty<IDataTemplate?>.RegisterReadOnly<ComboBox>(nameof(SelectionBoxItemTemplate), null);

    /// <summary>The template the header presents the selection with: <see cref="SelectedItemTemplate"/>, else <see cref="ItemTemplate"/>.</summary>
    public static readonly MewProperty<IDataTemplate?> SelectionBoxItemTemplateProperty = SelectionBoxItemTemplatePropertyKey.Property;

    public static readonly MewProperty<int> SelectedIndexProperty =
        MewProperty<int>.Register<ComboBox>(nameof(SelectedIndex), -1,
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newVal) => self.OnSelectedIndexPropertyChanged(newVal));

    public static readonly MewProperty<object?> SelectedItemProperty =
        MewProperty<object?>.Register<ComboBox>(nameof(SelectedItem), null,
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newVal) => self.OnSelectedItemPropertyChanged(newVal));

    public static readonly MewProperty<bool> ZebraStripingProperty =
        MewProperty<bool>.Register<ComboBox>(nameof(ZebraStriping), true, MewPropertyOptions.None);

    public static readonly MewProperty<string> PlaceholderProperty =
        MewProperty<string>.Register<ComboBox>(nameof(Placeholder), string.Empty,
            MewPropertyOptions.AffectsLayout | MewPropertyOptions.AffectsRender,
            static (self, _, _) => self.SyncSelectionBox());

    private ListBox? _popupList;
    private readonly SelectionSync _selection;
    private ItemTextWidths? _itemTextWidths;
    private bool _suppressItemsSelectionChanged;
    private ISelectableItemsView _itemsSource = ItemsView.EmptySelectable;
    private WheelNotchAccumulator _wheelAccumulator;

    /// <summary>
    /// Gets or sets whether alternating drop-down items use a second background color (zebra
    /// striping).
    /// </summary>
    public bool ZebraStriping
    {
        get => GetValue(ZebraStripingProperty);
        set => SetValue(ZebraStripingProperty, value);
    }

    /// <summary>The items the control offers; null offers none.</summary>
    public static readonly MewProperty<ISelectableItemsView> ItemsSourceProperty =
        MewProperty<ISelectableItemsView>.Register<ComboBox>(nameof(ItemsSource), ItemsView.EmptySelectable, MewPropertyOptions.None,
            static (self, _, newValue) => self.ChangeItemsSource(newValue));

    /// <summary>
    /// Gets or sets the items source.
    /// </summary>
    public ISelectableItemsView ItemsSource
    {
        get => _itemsSource;
        set => SetValue(ItemsSourceProperty, value ?? ItemsView.EmptySelectable);
    }

    private void ChangeItemsSource(ISelectableItemsView value)
    {
        if (ReferenceEquals(_itemsSource, value))
        {
            return;
        }

        int oldIndex = SelectedIndex;

        if (!_itemsSource.IsSharedEmpty())
        {
            _itemsSource.Changed -= OnItemsChanged;
            _itemsSource.SelectionChanged -= OnItemsSelectionChanged;
        }

        _itemsSource = value;
        if (!value.IsSharedEmpty())
        {
            value.SelectionChanged += OnItemsSelectionChanged;
            value.Changed += OnItemsChanged;
        }

        bool pending = _selection.HasPending && value.SelectedIndex < 0;
        if (!pending)
        {
            _suppressItemsSelectionChanged = true;
            try
            {
                _itemsSource.SelectedIndex = oldIndex;
            }
            finally
            {
                _suppressItemsSelectionChanged = false;
            }
        }

        if (_popupList != null)
        {
            SyncPopupContent(_popupList);
        }

        if (pending)
        {
            _selection.TryApplyPending(isFinal: true);
        }
        else
        {
            int newIndex = _itemsSource.SelectedIndex;
            if (newIndex != oldIndex)
            {
                OnItemsSelectionChanged(newIndex);
            }

            _selection.SyncFromModel();
        }

        // Same index in a new source is a different item, so the header rebinds regardless.
        RefreshItemsHeader();
        InvalidateVisual();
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
    /// Gets the currently selected item object.
    /// </summary>
    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    /// <summary>
    /// Gets the currently selected item text.
    /// </summary>
    public string? SelectedText => SelectedIndex >= 0 && SelectedIndex < ItemsSource.Count ? ItemsSource.GetText(SelectedIndex) : null;

    public static readonly MewProperty<bool> ChangeOnWheelProperty =
        MewProperty<bool>.Register<ComboBox>(nameof(ChangeOnWheel), true, MewPropertyOptions.None);

    /// <summary>
    /// Gets or sets whether the mouse wheel changes the selection to the previous or next item
    /// while the pointer is over the combo box.
    /// </summary>
    public bool ChangeOnWheel
    {
        get => GetValue(ChangeOnWheelProperty);
        set => SetValue(ChangeOnWheelProperty, value);
    }

    /// <summary>
    /// Gets or sets the placeholder text shown when no item is selected.
    /// </summary>
    public string Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value ?? string.Empty);
    }

    /// <summary>How the drop-down list lays its items out; null uses the list's own layout.</summary>
    public static readonly MewProperty<ItemsLayout?> ItemsLayoutProperty =
        MewProperty<ItemsLayout?>.Register<ComboBox>(nameof(ItemsLayout), null, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.SyncPopupList(),
            validate: static (_, value) => value?.Validate());

    /// <summary>
    /// Gets or sets how the drop-down list lays its items out; null uses the list's own layout. The drop-down is as tall
    /// as the layout, up to <see cref="PopupOwnerBase.MaxDropDownHeight"/>.
    /// </summary>
    public ItemsLayout? ItemsLayout
    {
        get => GetValue(ItemsLayoutProperty);
        set => SetValue(ItemsLayoutProperty, value);
    }

    /// <summary>The named style of each container of the drop-down list; null leaves the style to the list.</summary>
    public static readonly MewProperty<string?> ItemContainerStyleNameProperty =
        MewProperty<string?>.Register<ComboBox>(nameof(ItemContainerStyleName), null, MewPropertyOptions.None,
            static (self, _, _) => self.SyncPopupList());

    /// <summary>
    /// Gets or sets the name of the style each container of the drop-down list takes; null leaves the style to the list.
    /// </summary>
    public string? ItemContainerStyleName
    {
        get => GetValue(ItemContainerStyleNameProperty);
        set => SetValue(ItemContainerStyleNameProperty, value);
    }

    private void SyncPopupList()
    {
        if (_popupList != null)
        {
            SyncPopupContent(_popupList);
        }
    }

    /// <summary>The template of an item in the drop-down list; null uses the list's default template.</summary>
    public static readonly MewProperty<IDataTemplate?> ItemTemplateProperty =
        MewProperty<IDataTemplate?>.Register<ComboBox>(nameof(ItemTemplate), null, MewPropertyOptions.None,
            static (self, _, _) => self.OnItemTemplateChanged());

    /// <summary>The template of the selected item in the header; null falls back to the item template.</summary>
    public static readonly MewProperty<IDataTemplate?> SelectedItemTemplateProperty =
        MewProperty<IDataTemplate?>.Register<ComboBox>(nameof(SelectedItemTemplate), null, MewPropertyOptions.None,
            static (self, _, _) => self.SyncSelectionBox());

    private void OnItemTemplateChanged()
    {
        SyncPopupList();
        SyncSelectionBox();
    }

    /// <summary>
    /// Gets or sets the item template for the drop-down list; null uses the list's default
    /// template.
    /// </summary>
    public IDataTemplate? ItemTemplate
    {
        get => GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    /// <summary>
    /// Gets or sets the template that presents the selected item in the header; null falls back to
    /// <see cref="ItemTemplate"/>, and with neither set the header shows the item text.
    /// </summary>
    /// <remarks>
    /// The header keeps its own size: the built view is clipped to the text area and never grows the
    /// control, so a template larger than the header needs Width / MinWidth / Height / MinHeight on the
    /// ComboBox. The view is not hit-testable; clicks reach the ComboBox and open the drop-down.
    /// </remarks>
    public IDataTemplate? SelectedItemTemplate
    {
        get => GetValue(SelectedItemTemplateProperty);
        set => SetValue(SelectedItemTemplateProperty, value);
    }

    /// <summary>
    /// Occurs when the selected item changes.
    /// </summary>
    public event Action<object?>? SelectionChanged;

    /// <summary>
    /// Initializes a new instance of the ComboBox class.
    /// </summary>
    public ComboBox()
    {
        _selection = new SelectionSync(this, SelectedIndexProperty, SelectedItemProperty,
            () => _itemsSource,
            null,
            value => CommitTargetValue(SelectedIndexProperty, value),
            value => CommitTargetValue(SelectedItemProperty, value),
            item =>
            {
                if (!HotReload.HotReloadState.IsRestoring(this))
                {
                    SelectionChanged?.Invoke(item);
                }
            });
    }

    private void OnItemsChanged(ItemsChange change)
    {
        if (_popupList != null)
        {
            SyncPopupContent(_popupList);
        }

        _selection.TryApplyPending(isFinal: false);
        RefreshItemsHeader();
    }

    private void RefreshItemsHeader()
    {
        // A fixed header skips the measurement pass that would prune removed texts.
        if (_itemTextWidths != null && double.IsFinite(Width))
        {
            _itemTextWidths = null;
        }

        SyncSelectionBox();
        InvalidateHeaderMeasure();
    }

    private void OnSelectedIndexPropertyChanged(int newIndex) => _selection.PushIndex(newIndex);

    private void OnSelectedItemPropertyChanged(object? item) => _selection.PushItem(item);

    private void OnItemsSelectionChanged(int index)
    {
        if (_suppressItemsSelectionChanged)
        {
            return;
        }

        _selection.SyncAndReport();
        SyncSelectionBox();

        if (_popupList != null)
        {
            // A source that refused the index, or the application, has moved the selection on.
            _popupList.SelectedIndex = _itemsSource.SelectedIndex;
        }
    }

    private bool HasSelectedItem => SelectedIndex >= 0 && SelectedIndex < ItemsSource.Count;

    /// <summary>Publishes the selection the header presents and whether the placeholder shows in its place.</summary>
    private void SyncSelectionBox()
    {
        var template = SelectedItemTemplate ?? ItemTemplate;
        object? item = null;
        if (HasSelectedItem)
        {
            item = template != null ? ItemsSource.GetItem(SelectedIndex) : SelectedText ?? string.Empty;
        }

        SetValue(SelectionBoxItemTemplatePropertyKey, template);
        SetValue(SelectionBoxItemPropertyKey, item);
        UpdatePlaceholderVisibility(template != null ? item != null : !string.IsNullOrEmpty(item as string), Placeholder);
    }

    /// <summary>
    /// Gets what the header presents: the selected item when a template presents it, its text otherwise,
    /// or null with no selection.
    /// </summary>
    public object? SelectionBoxItem => GetValue(SelectionBoxItemProperty);

    /// <summary>Gets the template the header presents the selection with.</summary>
    public IDataTemplate? SelectionBoxItemTemplate => GetValue(SelectionBoxItemTemplateProperty);

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        if (GetTemplateChild<ContentPresenter>(PART_CONTENT) is ContentPresenter presenter)
        {
            var context = AppliedTemplateContext!;
            context.Bind(presenter, ContentPresenter.ContentProperty, SelectionBoxItemProperty);
            context.Bind(presenter, ContentPresenter.ContentTemplateProperty, SelectionBoxItemTemplateProperty);
        }
    }

    internal override double MeasureHeaderContentWidth()
    {
        var dpi = GetDpi();
        var factory = GetGraphicsFactory();
        var style = GetTextRunStyle();

        double maxWidth = 0;
        int count = ItemsSource.Count;
        if (count > 0)
        {
            var widths = _itemTextWidths ??= new ItemTextWidths();
            widths.Begin(factory, dpi, in style, LetterSpacing, count);
            for (int index = 0; index < count; index++)
            {
                var text = ItemsSource.GetText(index);
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                maxWidth = Math.Max(maxWidth, widths.Measure(text));
            }
        }
        else
        {
            _itemTextWidths = null;
        }

        if (!string.IsNullOrEmpty(Placeholder))
        {
            maxWidth = Math.Max(maxWidth, TextLayoutOperations.Measure(factory, Placeholder, dpi, in style, letterSpacing: LetterSpacing).Width);
        }

        return maxWidth;
    }

    protected override Rect CalculatePopupBounds(Window window, UIElement popup)
    {
        if (_popupList == null)
        {
            return base.CalculatePopupBounds(window, popup);
        }

        var bounds = GetBoundsInRoot();
        double width = Math.Max(0, bounds.Width);
        if (width <= 0)
        {
            width = 120;
        }

        var region = window.GetPopupPlacementRegion(bounds, this);
        double x = PopupPlacement.ClampHorizontal(bounds.X, width, region, floorToLeftEdge: true);

        // Do not measure the popup ListBox with infinite height; it can reset its scroll state.
        // The layout counts in whole device pixels, and the total is rounded up: an unrounded one falls short at a
        // fractional scale and brings a scroll bar up.
        double dpiScale = GetDpi() / 96.0;
        double maxHeight = Math.Max(0, MaxDropDownHeight);
        double border = _popupList.BorderThickness * 2;
        var chrome = PopupHostChrome;
        double itemsWidth = Math.Max(0, width - _popupList.Padding.HorizontalThickness - border - chrome.Width);
        double itemsHeight = _popupList.MeasureItemsHeight(itemsWidth, maxHeight);
        double desiredHeight = Math.Ceiling((itemsHeight + _popupList.Padding.VerticalThickness + border + chrome.Height) * dpiScale) / dpiScale;
        double desiredClamped = Math.Min(desiredHeight, maxHeight);

        // Open downward when the dropdown fits below the box (standard combo behavior), only flipping
        // up when it does not fit below. Preferring the side with more raw space would open upward for a
        // box low in the window, because the native work-area region extends far above it.
        double belowY = bounds.Bottom;
        var (y, height) = PopupPlacement.ResolveVerticalPreferBelowIfFits(bounds.Y, belowY, region, desiredClamped);

        return new Rect(x, y, width, height);
    }

    protected override UIElement CreatePopupContent()
    {
        _popupList = new ListBox();
        _popupList.StyleName = PopupStyleName;
        _popupList.SetBinding(ListBox.ZebraStripingProperty, this, ZebraStripingProperty);
        _popupList.SelectionChanged += OnPopupListSelectionChanged;
        _popupList.ItemActivated += OnPopupListItemActivated;
        if (_prepareContainer != null)
        {
            _popupList.SetPrepareContainer(_prepareContainer);
        }

        if (_clearContainer != null)
        {
            _popupList.SetClearContainer(_clearContainer);
        }

        return _popupList;
    }

    private PrepareContainerHandler<ItemContainer, object?>? _prepareContainer;
    private PrepareContainerHandler<ItemContainer, object?>? _clearContainer;

    /// <summary>
    /// Sets the container-prepare hook of the drop-down list, now if it exists and otherwise when
    /// it is created. Use the typed <c>PrepareContainer</c> extension.
    /// </summary>
    internal void SetPrepareContainer(PrepareContainerHandler<ItemContainer, object?>? hook)
    {
        _prepareContainer = hook;
        _popupList?.SetPrepareContainer(hook);
    }

    /// <summary>
    /// Sets the container-clear hook of the drop-down list. Use the typed <c>ClearContainer</c> extension.
    /// </summary>
    internal void SetClearContainer(PrepareContainerHandler<ItemContainer, object?>? hook)
    {
        _clearContainer = hook;
        _popupList?.SetClearContainer(hook);
    }

    private void OnPopupListSelectionChanged(object? _)
    {
        if (_popupList == null)
        {
            return;
        }

        CommitTargetValue(SelectedIndexProperty, _popupList.SelectedIndex);
    }

    private void OnPopupListItemActivated(int index)
    {
        if (_popupList?.SelectedIndex == index)
        {
            CommitTargetValue(SelectedIndexProperty, index);
        }

        CommitTargetValue(IsDropDownOpenProperty, false);
    }

    protected override void SyncPopupContent(UIElement popup)
    {
        if (popup is not ListBox list)
        {
            return;
        }

        if (!ReferenceEquals(list.ItemsSource, ItemsSource))
        {
            list.ApplyItemsSource(ItemsSource, preserveSelection: false);
        }

        list.ItemsLayout = ItemsLayout;
        list.ItemContainerStyleName = ItemContainerStyleName;
        list.ItemTemplate = ItemTemplate;

        // Ensure popup reflects the current ComboBox selection.
        list.SelectedIndex = SelectedIndex;
    }

    protected override UIElement GetPopupFocusTarget(UIElement popup) => popup;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!IsEffectivelyEnabled)
        {
            base.OnKeyDown(e);
            return;
        }

        // ComboBox special-case: Up/Down opens dropdown and moves selection.
        if (e.Key == Key.Down || e.Key == Key.Up)
        {
            if (!IsDropDownOpen)
            {
                CommitTargetValue(IsDropDownOpenProperty, true);
            }

            int count = ItemsSource.Count;
            if (count > 0)
            {
                if (e.Key == Key.Down)
                {
                    CommitTargetValue(
                        SelectedIndexProperty,
                        Math.Min(count - 1, SelectedIndex < 0 ? 0 : SelectedIndex + 1));
                }
                else
                {
                    CommitTargetValue(
                        SelectedIndexProperty,
                        Math.Max(0, SelectedIndex <= 0 ? 0 : SelectedIndex - 1));
                }
            }

            if (_popupList != null)
            {
                _popupList.SelectedIndex = SelectedIndex;
            }

            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    private protected override void OnMouseWheelCore(ref PointerInput input)
    {
        base.OnMouseWheelCore(ref input);
        if (input.Handled || !IsEffectivelyEnabled || !ChangeOnWheel /*|| IsDropDownOpen*/)
        {
            return;
        }

        int count = ItemsSource.Count;
        if (count == 0)
        {
            return;
        }

        // Accumulate so trackpad sub-notch swipes don't advance an item per micro-event.
        int notches = _wheelAccumulator.TakeY(input.Delta.Y);
        if (notches == 0)
        {
            input.Handled = true;
            return;
        }

        // Wheel up (+notch) selects the previous item; wheel down advances.
        int next = Math.Clamp(SelectedIndex - notches, 0, count - 1);
        if (next != SelectedIndex)
        {
            CommitTargetValue(SelectedIndexProperty, next);
        }

        input.Handled = true;
    }

    protected override void OnDispose()
    {
        if (_popupList != null)
        {
            _popupList.SelectionChanged -= OnPopupListSelectionChanged;
            _popupList.ItemActivated -= OnPopupListItemActivated;
            _popupList.Dispose();
            _popupList = null;
        }
        if (!_itemsSource.IsSharedEmpty())
        {
            _itemsSource.Changed -= OnItemsChanged;
            _itemsSource.SelectionChanged -= OnItemsSelectionChanged;
        }

        base.OnDispose();
    }
}
