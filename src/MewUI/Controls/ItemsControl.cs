using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A scrollable items host without built-in selection semantics.
/// </summary>
[TemplatePart(PART_ITEMS_HOST, typeof(Border), IsRequired = true)]
public partial class ItemsControl : ScrollableItemsBase, IOwnerStyleSource
{
    static ItemsControl() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ItemsControl>(DefaultStyles.CreateItemsControlStyle);

    /// <summary>
    /// The host part of a template: a <see cref="Border"/> the control puts its scrolling items into. They are the
    /// control's own working element, so a template without this part cannot show the items.
    /// </summary>
    public const string PART_ITEMS_HOST = "PART_ItemsHost";

    private protected IItemsPresenter _presenter;
    private readonly IDataTemplate _defaultItemTemplate;
    private ItemTextWidths? _itemTextWidths;
    private ItemsArea? _itemsArea;
    private Border? _itemsHost;
    private IDisposable? _itemsHostCorner;

    private bool _showRowHover;

    internal bool ShowRowHover
    {
        get => _showRowHover;
        set
        {
            if (_showRowHover == value)
            {
                return;
            }

            _showRowHover = value;
            RefreshContainerConfiguration();
            InvalidateVisual();
        }
    }

    private protected int _hoverIndex = -1;
    private bool _hasLastMousePosition;
    private Point _lastMousePosition;

    private IItemsView _itemsSource = ItemsView.EmptySelectable;

    /// <summary>How the items are laid out; null uses the control's own layout.</summary>
    public static readonly MewProperty<ItemsLayout?> ItemsLayoutProperty =
        MewProperty<ItemsLayout?>.Register<ItemsControl>(nameof(ItemsLayout), null, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.ApplyItemsLayout(),
            validate: static (_, value) => value?.Validate());

    /// <summary>
    /// Gets or sets how the items are laid out; null uses the control's own layout, rows of the theme's height unless
    /// the control says otherwise.
    /// </summary>
    /// <remarks>
    /// A layout of the same kind with other numbers keeps the scroll position and the realized items.
    /// </remarks>
    public ItemsLayout? ItemsLayout
    {
        get => GetValue(ItemsLayoutProperty);
        set => SetValue(ItemsLayoutProperty, value);
    }

    /// <summary>The layout used while <see cref="ItemsLayout"/> is null.</summary>
    private protected virtual ItemsLayout DefaultItemsLayout => new RowsLayout { ItemHeight = RowsLayout.DefaultListRowHeight(Theme) };

    private void ApplyItemsLayout()
    {
        var layout = ItemsLayout ?? DefaultItemsLayout;
        if (_presenter != null && !layout.TryApply(_presenter))
        {
            SetPresenter(layout.CreatePresenter());
        }
    }

    /// <summary>The panel of a <see cref="PanelLayout"/>; null under any other layout.</summary>
    private protected Panel? LayoutPanel => (_presenter as PanelItemsPresenter)?.Panel;

    /// <summary>The items the control shows; null shows none.</summary>
    public static readonly MewProperty<IItemsView> ItemsSourceProperty =
        MewProperty<IItemsView>.Register<ItemsControl>(nameof(ItemsSource), ItemsView.EmptySelectable, MewPropertyOptions.None,
            static (self, _, newValue) => self.ChangeItemsSource(newValue),
            validate: static (self, value) => self.ValidateItemsSource(value));

    /// <summary>
    /// Gets or sets the items source.
    /// </summary>
    public IItemsView ItemsSource
    {
        get => _itemsSource;
        set => SetValue(ItemsSourceProperty, value ?? ItemsView.EmptySelectable);
    }

    private void ChangeItemsSource(IItemsView value)
    {
        if (ReferenceEquals(_itemsSource, value))
        {
            return;
        }

        var previous = _itemsSource;
        if (!previous.IsSharedEmpty()) previous.Changed -= HandleItemsChanged;
        _itemsSource = value;
        if (!value.IsSharedEmpty()) value.Changed += HandleItemsChanged;

        _presenter.ItemsSource = value;

        _hoverIndex = -1;
        InvalidateItemBindings();
        OnItemsSourceChanged(previous, value);
    }

    /// <summary>Rejects an items source the control cannot show.</summary>
    private protected virtual void ValidateItemsSource(IItemsView? value)
    {
    }

    /// <summary>Called after the items source was replaced.</summary>
    private protected virtual void OnItemsSourceChanged(IItemsView previous, IItemsView current)
    {
    }

    /// <summary>
    /// Gets or sets the padding for each item, or null to leave each item the padding of its own style.
    /// </summary>
    public static readonly MewProperty<Thickness?> ItemPaddingProperty =
        MewProperty<Thickness?>.Register<ItemsControl>(nameof(ItemPadding), null, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.OnItemPaddingChanged());

    /// <summary>Gets or sets the padding for each item, or null to leave each item the padding of its own style.</summary>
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
            RefreshContainerConfiguration();
            InvalidateItemBindings();
        }
    }

    /// <summary>The template of an item; null uses the default template, which shows the item's text.</summary>
    public static readonly MewProperty<IDataTemplate?> ItemTemplateProperty =
        MewProperty<IDataTemplate?>.Register<ItemsControl>(nameof(ItemTemplate), null, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.OnItemTemplateChanged());

    /// <summary>Gets or sets the item template; null uses the default template, which shows the item's text.</summary>
    public IDataTemplate? ItemTemplate
    {
        get => GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    private void OnItemTemplateChanged()
    {
        if (_presenter != null)
        {
            ReapplyItemTemplate();
            InvalidateItemBindings();
        }
    }

    private protected override Element? TemplateItemsArea => _itemsArea;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _itemsHost = GetRequiredTemplateChild<Border>(PART_ITEMS_HOST);
        ScrollHost.Parent = null;
        _itemsArea = new ItemsArea(this);
        _itemsHost.Child = _itemsArea;
        _itemsHostCorner = _itemsHost.ObserveProperty(CornerRadiusProperty, _ => _itemsArea?.InvalidateArrange());
    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();
        if (_itemsHost == null || _itemsArea == null)
        {
            return;
        }

        _itemsHostCorner?.Dispose();
        _itemsHostCorner = null;
        _itemsArea.Release();
        if (ReferenceEquals(_itemsHost.Child, _itemsArea))
        {
            _itemsHost.Child = null;
        }

        _itemsArea = null;
        _itemsHost = null;
        ScrollHost.Parent = this;
        InvalidateMeasure();
    }

    protected override bool VisitScrollChildren(Func<Element, bool> visitor)
        => _itemsArea != null && TemplateVisualRoot is Element root ? visitor(root) : base.VisitScrollChildren(visitor);

    /// <summary>Holds the scroll viewer in the host part, laying it out as the control does without a template.</summary>
    private sealed class ItemsArea : FrameworkElement, IVisualTreeHost
    {
        private readonly ItemsControl _owner;

        public ItemsArea(ItemsControl owner)
        {
            _owner = owner;
            owner.ScrollHost.Parent = this;
        }

        public void Release() => _owner.ScrollHost.Parent = null;

        protected override Size MeasureContent(Size availableSize) => _owner.MeasureItemsArea(availableSize, 0);

        protected override void ArrangeContent(Rect bounds) => _owner.ArrangeItemsArea(bounds);

        protected override UIElement? OnHitTest(Point point)
            => IsVisible && IsHitTestVisible && IsEffectivelyEnabled ? _owner.ScrollHost.HitTest(point) : null;

        bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor) => visitor(_owner.ScrollHost);
    }

    /// <summary>Whether the item at that index shows the pointer being over it.</summary>
    private protected virtual bool ShowsHover(int index) => true;

    private protected override IItemsPresenter? ContainerPresenter => _presenter;

    private protected override void ReapplyItemTemplate() => _presenter.ItemTemplate = WrapItemTemplate(ItemTemplate ?? _defaultItemTemplate);

    public ItemsControl()
    {
        ScrollHost.SetBinding(PaddingProperty, this, PaddingProperty);

        // The scroller clips its content square: the control rounds the items to its own frame.
        ScrollHost.CornerRadius = 0;

        _defaultItemTemplate = CreateDefaultItemTemplate();
        _presenter = DefaultItemsLayout.CreatePresenter();
        InitializePresenter(_presenter);
        ScrollHost.Content = (UIElement)_presenter;
    }

    protected override Size MeasureContent(Size availableSize)
        => IsTemplateApplied ? base.MeasureContent(availableSize) : MeasureItemsArea(availableSize, GetBorderVisualInset());

    private Size MeasureItemsArea(Size availableSize, double borderInset)
    {
        _presenter.ItemBindingGeneration = ItemBindingGeneration;

        // Measuring can realize items, and a radius that changes after that would prepare them a second time.
        UpdateItemCornerRadius();
        if (_presenter is PanelItemsPresenter)
        {
            // A panel decides its own size, so the text of the items says nothing about it.
            var inset = new Thickness(borderInset);
            ScrollHost.Measure(availableSize.Deflate(inset));
            return ScrollHost.DesiredSize.Inflate(inset);
        }

        return MeasureItems(availableSize, borderInset);
    }

    /// <summary>Measures the control from the natural width of its items and the height the presenter prefers.</summary>
    private protected virtual Size MeasureItems(Size availableSize, double borderInset)
    {
        double widthLimit = double.IsPositiveInfinity(availableSize.Width)
            ? double.PositiveInfinity
            : Math.Max(0, availableSize.Width - Padding.HorizontalThickness - borderInset * 2);

        // Some presenters (Variable, Stack, Wrap) fill available width by their own contract.
        // Alignment must not leak into Measure: desired width is the natural item width, stretch
        // is applied by the arrange pass (issue #199).
        double? givenWidth = !double.IsPositiveInfinity(widthLimit) && _presenter.FillsAvailableWidth ? widthLimit : null;
        double width = MeasureScrollHost(availableSize, borderInset, widthLimit, givenWidth);

        double heightLimit = double.IsPositiveInfinity(availableSize.Height)
            ? double.PositiveInfinity
            : Math.Max(0, availableSize.Height - Padding.VerticalThickness - borderInset * 2);

        // Preferred viewport height clamped to the constraint: echoing the full available height
        // made fit-content windows expand to their max (issue #199). The real viewport still
        // arrives via Arrange/SetViewport, so virtualization is unaffected.
        double desiredHeight = Math.Min(_presenter.PreferredViewportHeight, heightLimit);

        return new Size(
            Math.Max(0, Math.Min(width, widthLimit) + Padding.HorizontalThickness + borderInset * 2),
            Math.Max(0, desiredHeight + Padding.VerticalThickness + borderInset * 2));
    }

    /// <summary>
    /// Measures the scroll viewer and returns the natural width of the items, which can be more than
    /// <paramref name="widthLimit"/> so that wide items can scroll. A <paramref name="givenWidth"/> stands for it.
    /// </summary>
    private protected double MeasureScrollHost(Size availableSize, double borderInset, double widthLimit, double? givenWidth = null)
    {
        _presenter.ItemHeightHint = RowHeight;

        var rows = _presenter as FixedHeightItemsPresenter;
        if (rows != null)
        {
            rows.SizesToRows = true;
            var inputs = new RowWidthInputs(GetTextRunStyle(), LetterSpacing, ItemPadding, Theme);
            if (_rowWidthInputs != inputs)
            {
                _rowWidthInputs = inputs;
                rows.ResetRowsWidth();
            }
        }
        else
        {
            // These give a row the width of the viewport, so a row cannot tell how wide its item would like to be.
            _presenter.ExtentWidth = givenWidth ?? MeasureItemTexts(availableSize, borderInset, widthLimit);
        }

        // Let ScrollViewer update bar visibility/metrics for the current slot.
        ScrollHost.Measure(new Size(
            double.IsPositiveInfinity(availableSize.Width) ? double.PositiveInfinity : Math.Max(0, availableSize.Width - borderInset * 2),
            double.IsPositiveInfinity(availableSize.Height) ? double.PositiveInfinity : Math.Max(0, availableSize.Height - borderInset * 2)));

        return rows != null ? rows.Extent.Width : _presenter.ExtentWidth;
    }

    // What makes every row narrower or wider at once. The rows are recycled, so those out of view are not seen to change.
    private readonly record struct RowWidthInputs(TextRunStyle Style, double LetterSpacing, Thickness? ItemPadding, Theme? Theme);

    private RowWidthInputs _rowWidthInputs;

    private double MeasureItemTexts(Size availableSize, double borderInset, double widthLimit)
    {
        int count = ItemsSource.Count;
        if (count == 0 || widthLimit <= 0)
        {
            return 0;
        }

        int measuredCount = count;
        if (count > 4096)
        {
            double itemHeight = RowHeight;
            double viewport = double.IsPositiveInfinity(availableSize.Height)
                ? itemHeight * 12
                : Math.Max(0, availableSize.Height - Padding.VerticalThickness - borderInset * 2);
            int visible = itemHeight <= 0 ? count : (int)Math.Ceiling(viewport / itemHeight) + 1;
            measuredCount = Math.Clamp(visible, 32, 256);
        }

        var style = GetTextRunStyle();
        var widths = _itemTextWidths ??= new ItemTextWidths();
        widths.Begin(GetGraphicsFactory(), GetDpi(), in style, LetterSpacing, count);
        double padding = MeasuredItemPadding.HorizontalThickness;
        double widest = 0;

        // Measuring stops at the limit, but the width stays uncapped: the scroll extent must stay natural (desired is
        // clamped separately).
        for (int i = 0; i < measuredCount && widest < widthLimit; i++)
        {
            Include(i);
        }

        if (this is SelectingItemsControl { SelectedIndex: int selected } && selected >= measuredCount && selected < count && widest < widthLimit)
        {
            Include(selected);
        }

        return widest;

        void Include(int index)
        {
            string? text = ItemsSource.GetText(index);
            if (!string.IsNullOrEmpty(text))
            {
                widest = Math.Max(widest, widths.Measure(text) + padding);
            }
        }
    }

    protected override void ArrangeContent(Rect bounds)
    {
        base.ArrangeContent(bounds);
        if (!IsTemplateApplied)
        {
            ArrangeItemsArea(GetSnappedBorderBounds(Bounds).Deflate(new Thickness(GetBorderVisualInset())));
        }

        if (TryConsumeScrollIntoViewRequest(out var request) &&
            request.Kind == ScrollIntoViewRequestKind.Index)
        {
            ScrollIntoView(request.Index);
        }
    }

    private void ArrangeItemsArea(Rect bounds)
    {
        _presenter.ItemBindingGeneration = ItemBindingGeneration;
        UpdateItemCornerRadius();
        ScrollHost.Arrange(bounds);
    }

    /// <summary>Re-derives the item corner radius from the border around the items, before they bind.</summary>
    private void UpdateItemCornerRadius()
    {
        var dpiScale = GetDpi() / 96.0;
        double radius = CornerRadius;
        double inset = GetBorderVisualInset();
        if (_itemsHost != null)
        {
            radius = _itemsHost.CornerRadius;
            inset = _itemsHost.BorderThickness <= 0 ? 0 : LayoutRounding.SnapThicknessToPixels(_itemsHost.BorderThickness, dpiScale, 1);
        }

        var clipRadius = Math.Max(0, LayoutRounding.RoundToPixel(radius, dpiScale) - inset);
        if (clipRadius == _presenter.ItemRadius)
        {
            return;
        }

        _presenter.ItemRadius = clipRadius;
        InvalidateItemStyles();
        RefreshContainerConfiguration();
    }

    protected override void OnMewPropertyChanged(MewProperty property)
    {
        base.OnMewPropertyChanged(property);

        // CornerRadius only affects render, so nothing re-arranges on its own to pick the item radius up.
        if (property.Id == CornerRadiusProperty.Id)
        {
            InvalidateArrange();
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

    // The stroke goes over the items: it covers the edge they are clipped at.
    protected override void OnRenderOverlay(IGraphicsContext context)
    {
        if (!IsTemplateApplied)
        {
            DrawFrameStroke(context);
        }
    }

    // The scroller clips its content square: the control rounds the items to its own frame, and under a template
    // the host does when it clips.
    protected override ChildClip? GetChildClip(UIElement child)
        => !IsTemplateApplied && ReferenceEquals(child, ScrollHost) ? GetFrameChildClip() : null;

    private protected override void OnMouseMoveCore(ref PointerInput input)
    {
        base.OnMouseMoveCore(ref input);

        if (!IsEffectivelyEnabled)
        {
            return;
        }

        // A finger does not hover, and a position it left behind must not seed the row hover
        // that the next scroll re-derives from it.
        if (input.PointerType == PointerType.Touch)
        {
            _hasLastMousePosition = false;
            SetHoverIndex(-1);
            return;
        }

        _hasLastMousePosition = true;
        _lastMousePosition = input.GetPosition(this);

        if (!TryGetItemIndexAtCore(_lastMousePosition, out int index) || !ShowsHover(index))
        {
            SetHoverIndex(-1);
            return;
        }

        SetHoverIndex(index);
    }

    private protected override void OnMouseLeaveCore(ref PointerInput input)
    {
        base.OnMouseLeaveCore(ref input);

        _hasLastMousePosition = false;
        SetHoverIndex(-1);
    }

    public void ScrollIntoView(int index)
    {
        int count = ItemsSource.Count;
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

        _presenter.RequestScrollIntoView(index);
        InvalidateVisual();
    }

    /// <summary>
    /// Sets both scroll offsets simultaneously.
    /// </summary>
    /// <param name="horizontalOffset">The horizontal offset in DIPs.</param>
    /// <param name="verticalOffset">The vertical offset in DIPs.</param>
    public void SetScrollOffsets(double horizontalOffset, double verticalOffset)
        => ScrollHost.SetScrollOffsets(horizontalOffset, verticalOffset);

    private void HandleItemsChanged(ItemsChange change) => OnItemsChanged(change);

    private protected virtual void OnItemsChanged(ItemsChange change)
    {
        InvalidateItemBindings();
    }

    private protected override void OnScrollHostChanged()
    {
        // The base constructor lays nothing out yet, and a presenter is only there after this one has run.
        if (_presenter == null)
        {
            return;
        }

        if (_hasLastMousePosition && TryGetItemIndexAtCore(_lastMousePosition, out int hover) && ShowsHover(hover))
        {
            SetHoverIndex(hover);
        }
        else
        {
            SetHoverIndex(-1);
        }
    }

    private const string ROW_STYLE_NAME = "items-control-row";
    private const double ROW_HOVER_ACCENT_SHARE = 0.10;

    // Registered on first use, as the named styles of the framework are: a list of rows hovers more faintly than a list box.
    private static readonly string _rowStyleName = RegisterRowStyle();

    private static string RegisterRowStyle()
    {
        FrameworkNamedStyles.Register(ROW_STYLE_NAME, static () => ItemContainer.CreateRowStyle(ROW_HOVER_ACCENT_SHARE));
        return ROW_STYLE_NAME;
    }

    protected override void PrepareContainerForItem(ItemContainer container, object? item, int index)
    {
        base.PrepareContainerForItem(container, item, index);
        PrepareRowState(container, index);
    }

    /// <summary>
    /// Whether the control sets the look of a container; a derived container type gets it from its own style, and a
    /// container with a style the application named gets it from that.
    /// </summary>
    private protected bool OwnsContainerLook(ItemContainer container)
        => ItemContainerStyleName == null && container.GetType() == typeof(ItemContainer);

    private readonly ItemStyleCache _itemStyles = new();

    /// <summary>
    /// The padding of an item, for measuring its text without its container: the control's own, else that of a
    /// realized item, else the theme's, which is what the default item style gives.
    /// </summary>
    private protected Thickness MeasuredItemPadding
    {
        get
        {
            if (ItemPadding is Thickness padding)
            {
                return padding;
            }

            foreach (var (_, element) in RealizedRows)
            {
                if (element is ItemContainer container)
                    return container.Padding;
            }

            return Theme.Metrics.ItemPadding;
        }
    }

    /// <summary>
    /// The padding this control gives a container, or null when its style keeps its own: a derived container type
    /// keeps the padding of its own style.
    /// </summary>
    private protected virtual Thickness? ItemPaddingFor(ItemContainer container)
        => container.GetType() == typeof(ItemContainer) ? ItemPadding : null;

    /// <summary>The corner radius this control gives a container, or null when its style keeps its own.</summary>
    private protected virtual double? ItemCornerRadiusFor(ItemContainer container) => null;

    Style? IOwnerStyleSource.GetDefaultStyle(FrameworkElement element, DefaultStyleLayers layers)
        => element is ItemContainer container
            ? _itemStyles.Get(container.GetType(), layers, ItemPaddingFor(container), ItemCornerRadiusFor(container))
            : GetItemContentDefaultStyle(element, layers);

    string? IOwnerStyleSource.GetStyleName(FrameworkElement element)
        => element is ItemContainer ? null : GetItemContentStyleName(element);

    /// <summary>The style this control lays under the style of an element its items show; null for the default style of its type.</summary>
    private protected virtual Style? GetItemContentDefaultStyle(FrameworkElement element, DefaultStyleLayers layers) => null;

    /// <summary>The name of the style this control gives an element its items show; null for none.</summary>
    private protected virtual string? GetItemContentStyleName(FrameworkElement element) => null;

    /// <summary>Drops the styles a derived control built for the elements its items show.</summary>
    private protected virtual void ClearItemContentStyles() { }

    /// <summary>Drops the item styles after a setting they carry changed, and restyles the realized containers.</summary>
    private protected void InvalidateItemStyles()
    {
        _itemStyles.Clear();
        ClearItemContentStyles();
        foreach (var (_, element) in RealizedRows)
        {
            if (element is ItemContainer container && ReferenceEquals(container.StyleSource, this))
            {
                container.ResolveAndApplyStyle();
                if (container.Content is FrameworkElement content && ReferenceEquals(content.StyleSource, this))
                {
                    content.ResolveAndApplyStyle();
                }
            }
        }
    }

    /// <summary>Gives a container the row state it draws.</summary>
    private protected virtual void PrepareRowState(ItemContainer container, int index)
    {
        container.ShowsRowState = ShowRowHover && IsEffectivelyEnabled;
        if (OwnsContainerLook(container))
        {
            container.StyleName = _rowStyleName;
        }

        container.StyleSource = this;

        container.SetIsHovered(index == _hoverIndex);
    }

    /// <summary>Moves the hover to one item, repainting only the containers that change.</summary>
    private protected void SetHoverIndex(int index)
    {
        if (_hoverIndex == index)
        {
            return;
        }

        _hoverIndex = index;
        RefreshContainerHover(_presenter, index);
    }

    private protected virtual IDataTemplate CreateDefaultItemTemplate()
        => new DelegateTemplate<object?>(
            build: _ => new TextBlock(),
            bind: (view, _, index, _) =>
            {
                if (view is not TextBlock label)
                {
                    return;
                }

                label.Text = ItemsSource.GetText(index);
            });

    private protected virtual bool TryGetItemIndexAtCore(Point position, out int index)
    {
        index = -1;

        int count = ItemsSource.Count;
        if (count <= 0)
        {
            return false;
        }

        // Unlike ListBox/NavigationList, no scrollbar-hit guard here: ItemsControl only uses this
        // for hover highlighting (no click/selection), so a hover landing under the scrollbar is harmless.
        return TryMapPointToItemIndex(position, _presenter, out index);
    }

    /// <summary>The row height the layout gives, or the theme's where it gives none.</summary>
    private protected double RowHeight => RowsLayout.HeightOf(ItemsLayout, RowsLayout.DefaultListRowHeight(Theme));

    protected override void OnDispose()
    {
        if (!_itemsSource.IsSharedEmpty()) _itemsSource.Changed -= HandleItemsChanged;
        _presenter.OffsetCorrectionRequested -= OnPresenterOffsetCorrectionRequested;
        if (_presenter is IDisposable dp)
        {
            dp.Dispose();
        }

        base.OnDispose();
    }

    private void SetPresenter(IItemsPresenter presenter)
    {
        double oldX = ScrollHost.HorizontalOffset;
        double oldY = ScrollHost.VerticalOffset;

        _presenter.OffsetCorrectionRequested -= OnPresenterOffsetCorrectionRequested;
        if (_presenter is IDisposable d)
        {
            ScrollHost.Content = null;
            d.Dispose();
        }

        InitializePresenter(presenter);

        _presenter = presenter;
        ScrollHost.Content = (UIElement)_presenter;
        ApplyScrollModes(presenter);

        ScrollHost.SetScrollOffsets(oldX, oldY);

        InvalidateItemBindings();
        _hoverIndex = -1;
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Sets the scroll modes the scroll viewer needs for a presenter.</summary>
    private protected virtual void ApplyScrollModes(IItemsPresenter presenter)
    {
        ScrollHost.HorizontalScroll = ScrollMode.Disabled;
        ScrollHost.VerticalScroll = ScrollMode.Auto;
    }

    private protected virtual void InitializePresenter(IItemsPresenter presenter)
    {
        if (presenter is PanelItemsPresenter panelPresenter)
        {
            // The panel comes from a template, so a type rule of the application stops at it as at a control template.
            RecordTemplatedParent(panelPresenter, this);
        }

        presenter.ItemsSource = _itemsSource;
        presenter.ItemTemplate = WrapItemTemplate(ItemTemplate ?? _defaultItemTemplate);
        presenter.ItemBindingGeneration = ItemBindingGeneration;
        presenter.ItemHeightHint = RowHeight;
        presenter.OffsetCorrectionRequested += OnPresenterOffsetCorrectionRequested;
    }

    private void OnPresenterOffsetCorrectionRequested(Point offset)
    {
        ScrollHost.SetScrollOffsets(ScrollHost.HorizontalOffset, offset.Y);
    }
}
