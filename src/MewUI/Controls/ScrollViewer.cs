using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Scroll mode for scrollbars.
/// </summary>
public enum ScrollMode
{
    /// <summary>Scrolling is disabled.</summary>
    Disabled,
    /// <summary>Scrollbars appear automatically when needed.</summary>
    Auto,
    /// <summary>Scrollbars are always visible.</summary>
    Visible,
    /// <summary>The content scrolls but no scrollbar appears.</summary>
    Hidden
}

/// <summary>
/// A scrollable content container with horizontal and vertical scrollbars.
/// </summary>
[TemplatePart(PART_CONTENT_HOST, typeof(Border), IsRequired = true)]
[TemplatePart(PART_VERTICAL_SCROLL_BAR, typeof(ScrollBar))]
[TemplatePart(PART_HORIZONTAL_SCROLL_BAR, typeof(ScrollBar))]
public sealed partial class ScrollViewer : ContentControl
    , IVisualTreeHost
    , IFocusIntoViewHost
{
    public static readonly MewProperty<ScrollMode> VerticalScrollProperty =
        MewProperty<ScrollMode>.Register<ScrollViewer>(nameof(VerticalScroll), ScrollMode.Auto, MewPropertyOptions.AffectsLayout);

    public static readonly MewProperty<ScrollMode> HorizontalScrollProperty =
        MewProperty<ScrollMode>.Register<ScrollViewer>(nameof(HorizontalScroll), ScrollMode.Disabled, MewPropertyOptions.AffectsLayout);

    private static readonly MewPropertyKey<double> VerticalOffsetPropertyKey =
        MewProperty<double>.RegisterReadOnly<ScrollViewer>(nameof(VerticalOffset), 0);
    public static readonly MewProperty<double> VerticalOffsetProperty = VerticalOffsetPropertyKey.Property;

    private static readonly MewPropertyKey<double> HorizontalOffsetPropertyKey =
        MewProperty<double>.RegisterReadOnly<ScrollViewer>(nameof(HorizontalOffset), 0);
    public static readonly MewProperty<double> HorizontalOffsetProperty = HorizontalOffsetPropertyKey.Property;

    // Published with the offsets once an arrange is complete; the CLR getters read the live layout, which content asks for while it is measured.
    private static readonly MewPropertyKey<double> ViewportWidthPropertyKey =
        MewProperty<double>.RegisterReadOnly<ScrollViewer>(nameof(ViewportWidth), 0);

    /// <summary>The content viewport width (excluding border inset and padding).</summary>
    public static readonly MewProperty<double> ViewportWidthProperty = ViewportWidthPropertyKey.Property;

    private static readonly MewPropertyKey<double> ViewportHeightPropertyKey =
        MewProperty<double>.RegisterReadOnly<ScrollViewer>(nameof(ViewportHeight), 0);

    /// <summary>The content viewport height (excluding border inset and padding).</summary>
    public static readonly MewProperty<double> ViewportHeightProperty = ViewportHeightPropertyKey.Property;

    private static readonly MewPropertyKey<double> ExtentWidthPropertyKey =
        MewProperty<double>.RegisterReadOnly<ScrollViewer>(nameof(ExtentWidth), 0);

    /// <summary>The width of the scrollable content.</summary>
    public static readonly MewProperty<double> ExtentWidthProperty = ExtentWidthPropertyKey.Property;

    private static readonly MewPropertyKey<double> ExtentHeightPropertyKey =
        MewProperty<double>.RegisterReadOnly<ScrollViewer>(nameof(ExtentHeight), 0);

    /// <summary>The height of the scrollable content.</summary>
    public static readonly MewProperty<double> ExtentHeightProperty = ExtentHeightPropertyKey.Property;

    /// <summary>
    /// The host part of a template: a <see cref="Border"/> the viewer puts its scrolled content into. The content is
    /// the viewer's own working element, so a template without this part cannot show it.
    /// </summary>
    public const string PART_CONTENT_HOST = "PART_ContentHost";

    /// <summary>The optional vertical bar of a template; without it the content still scrolls but shows no vertical bar.</summary>
    public const string PART_VERTICAL_SCROLL_BAR = "PART_VerticalScrollBar";

    /// <summary>The optional horizontal bar of a template; without it the content still scrolls but shows no horizontal bar.</summary>
    public const string PART_HORIZONTAL_SCROLL_BAR = "PART_HorizontalScrollBar";

    private readonly ScrollBar _builtInVBar;
    private readonly ScrollBar _builtInHBar;

    // The bars the viewer drives: its own, or a template's parts.
    private ScrollBar _vBar;
    private ScrollBar _hBar;
    private ScrollArea? _scrollArea;

    internal override Element? TemplateLayoutArea => _scrollArea;
    private Border? _contentHost;
    private readonly ScrollController _scroll = new();

    // A bar whose maximum drops coerces its old value and reports it, which would overwrite the offset being synced.
    private bool _syncingScrollBars;

    private Size _extent = Size.Empty;
    private Size _viewport = Size.Empty;
    private Size _lastNotifiedExtent = Size.Empty;
    private Size _lastNotifiedViewport = Size.Empty;
    private Point _lastNotifiedOffset = new(double.NaN, double.NaN);

    // Whether content overflows on each axis (scrollable), independent of the bar's fade state.
    private bool _canScrollV;
    private bool _canScrollH;

    // Overlay auto-hide fade state machine (macOS-style); only exercised when AutoHideScrollBars is set.
    private ScrollBarFade? _barFade;
    private ScrollBarFade BarFade => _barFade ??= new ScrollBarFade(this, InvalidateVisual);

    public static readonly MewProperty<bool> AutoHideScrollBarsProperty =
        MewProperty<bool>.Register<ScrollViewer>(nameof(AutoHideScrollBars), false,
            MewPropertyOptions.AffectsLayout,
            static (self, _, newVal) => self.OnAutoHideScrollBarsChanged(newVal));

    /// <summary>
    /// Gets or sets whether scrollbars overlay the content, reserving no width, and stay hidden
    /// until a scroll or a pointer over the bar region reveals them; the default is false.
    /// </summary>
    /// <remarks>
    /// Revealed bars fade out after the pointer leaves or the view goes idle; with the option off,
    /// bars follow the normal visibility rules at full opacity.
    /// </remarks>
    public bool AutoHideScrollBars
    {
        get => GetValue(AutoHideScrollBarsProperty);
        set => SetValue(AutoHideScrollBarsProperty, value);
    }

    // Reset the fade state when the mode toggles at runtime so bars start hidden (auto-hide on) or
    // return to full opacity (off); the next arrange applies the baseline.
    private void OnAutoHideScrollBarsChanged(bool enabled) => _barFade?.Reset(enabled);

    /// <summary>
    /// Raised when scroll metrics or offsets change.
    /// </summary>
    public event Action? ScrollChanged;

    /// <summary>
    /// Gets or sets the vertical scroll mode.
    /// </summary>
    public ScrollMode VerticalScroll
    {
        get => GetValue(VerticalScrollProperty);
        set => SetValue(VerticalScrollProperty, value);
    }

    /// <summary>
    /// Gets or sets the horizontal scroll mode.
    /// </summary>
    public ScrollMode HorizontalScroll
    {
        get => GetValue(HorizontalScrollProperty);
        set => SetValue(HorizontalScrollProperty, value);
    }

    /// <summary>
    /// Gets the vertical scroll offset. Observable: the value is published whenever the scroll
    /// state settles, which is also when <see cref="ScrollChanged"/> is raised.
    /// </summary>
    public double VerticalOffset
    {
        get => GetValue(VerticalOffsetProperty);
        private set
        {
            _scroll.DpiScale = DpiScale;
            if (_scroll.SetOffsetDip(1, value))
            {
                InvalidateArrange();
            }
        }
    }

    /// <summary>
    /// Gets the content viewport width (excluding border inset and padding).
    /// </summary>
    public double ViewportWidth => _viewport.Width;

    /// <summary>
    /// Gets the content viewport height (excluding border inset and padding).
    /// </summary>
    public double ViewportHeight => _viewport.Height;

    /// <summary>
    /// Gets the width of the scrollable content. <see cref="ScrollChanged"/> is raised when it changes.
    /// </summary>
    public double ExtentWidth => _extent.Width;

    /// <summary>
    /// Gets the height of the scrollable content. <see cref="ScrollChanged"/> is raised when it changes.
    /// </summary>
    public double ExtentHeight => _extent.Height;

    /// <summary>
    /// Gets the horizontal scroll offset. Observable: the value is published whenever the scroll
    /// state settles, which is also when <see cref="ScrollChanged"/> is raised.
    /// </summary>
    public double HorizontalOffset
    {
        get => GetValue(HorizontalOffsetProperty);
        private set
        {
            _scroll.DpiScale = DpiScale;
            if (_scroll.SetOffsetDip(0, value))
            {
                InvalidateArrange();
            }
        }
    }

    /// <summary>
    /// Sets both scroll offsets simultaneously.
    /// </summary>
    /// <param name="horizontalOffset">The horizontal offset.</param>
    /// <param name="verticalOffset">The vertical offset.</param>
    public void SetScrollOffsets(double horizontalOffset, double verticalOffset)
    {
        // Sync extent metrics before applying the offset; ScrollController.SetOffsetDip
        // clamps against (extent - viewport), and stale extent (e.g. when content's INCC
        // grows the extent and immediately requests an offset correction before the next
        // arrange) would clamp the requested offset to the OLD maxima. Pulling the latest
        // extent from the content lets the clamp see the new bounds.
        if (Content is IScrollContent scrollContent)
        {
            _scroll.DpiScale = DpiScale;
            var contentExtent = scrollContent.Extent;
            _scroll.SetMetricsDip(0, contentExtent.Width, _viewport.Width);
            _scroll.SetMetricsDip(1, contentExtent.Height, _viewport.Height);
        }

        HorizontalOffset = horizontalOffset;
        VerticalOffset = verticalOffset;
        SyncBars();
        RaiseScrolled();
        ReevaluateMouseOverAfterScroll();
        NotifyScrollChanged();
    }

    bool IFocusIntoViewHost.OnDescendantFocused(UIElement focusedElement)
    {
        if (focusedElement == this || Content == null)
        {
            return false;
        }

        // Don't scroll when the focused element is the direct content itself -
        // it spans the entire scrollable area and scrolling it "into view" is nonsensical.
        if (focusedElement == Content)
        {
            return true;
        }

        var size = focusedElement.RenderSize;
        if (size.Width <= 0 || size.Height <= 0)
        {
            // An element that has not been arranged sits at the tree origin with an empty box, so
            // scrolling it into view would drag the viewport to the top instead of leaving it alone.
            return false;
        }

        var localRect = new Rect(0, 0, size.Width, size.Height);

        Rect rectInViewer;
        try
        {
            // TranslateRect returns coords in ScrollViewer-local space (relative to this.Bounds.TopLeft).
            rectInViewer = focusedElement.TranslateRect(localRect, this);
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        // GetContentViewportBounds returns in parent coordinate space; convert to local space.
        var borderInset = GetBorderVisualInset();
        var vpParent = GetContentViewportBounds(Bounds, borderInset);
        var vp = new Rect(vpParent.X - Bounds.X, vpParent.Y - Bounds.Y, vpParent.Width, vpParent.Height);

        double newOffsetX = HorizontalOffset;
        double newOffsetY = VerticalOffset;

        if (_canScrollV)
        {
            newOffsetY += ItemsViewportMath.ComputeOffsetToBringIntoView(
                rectInViewer.Y - vp.Y, rectInViewer.Height, vp.Height, currentOffset: 0);
        }

        if (_canScrollH)
        {
            newOffsetX += ItemsViewportMath.ComputeOffsetToBringIntoView(
                rectInViewer.X - vp.X, rectInViewer.Width, vp.Width, currentOffset: 0);
        }

        // Clamp via ScrollController (DPI-aware pixel-accurate max) rather than raw extent arithmetic.
        _scroll.DpiScale = DpiScale;
        newOffsetX = Math.Clamp(newOffsetX, 0, _scroll.GetMaxDip(0));
        newOffsetY = Math.Clamp(newOffsetY, 0, _scroll.GetMaxDip(1));

        bool changed = !newOffsetX.Equals(HorizontalOffset) || !newOffsetY.Equals(VerticalOffset);
        if (changed)
        {
            SetScrollOffsets(newOffsetX, newOffsetY);
        }

        return true;
    }

    /// <summary>
    /// Initializes a new instance of the ScrollViewer class.
    /// </summary>
    public ScrollViewer()
    {
        _builtInVBar = new ScrollBar { Orientation = Orientation.Vertical, IsVisible = false };
        _builtInHBar = new ScrollBar { Orientation = Orientation.Horizontal, IsVisible = false };
        _vBar = _builtInVBar;
        _hBar = _builtInHBar;

        _vBar.Parent = this;
        _hBar.Parent = this;

        ConnectBar(_vBar, OnVerticalBarValueChanged);
        ConnectBar(_hBar, OnHorizontalBarValueChanged);
    }

    private void ConnectBar(ScrollBar bar, Action<double> valueChanged)
    {
        // A bar keeps the fade revealed while it holds the capture; re-evaluate once the drag lets go.
        bar.CaptureEnded = OnBarCaptureEnded;
        bar.ValueChanged += valueChanged;
    }

    private void DisconnectBar(ScrollBar bar, Action<double> valueChanged)
    {
        bar.CaptureEnded = null;
        bar.ValueChanged -= valueChanged;
    }

    private void OnVerticalBarValueChanged(double value)
    {
        if (_syncingScrollBars)
        {
            return;
        }

        VerticalOffset = value;
        RaiseScrolled();
        ReevaluateMouseOverAfterScroll();
        NotifyScrollChanged();
    }

    private void OnHorizontalBarValueChanged(double value)
    {
        if (_syncingScrollBars)
        {
            return;
        }

        HorizontalOffset = value;
        RaiseScrolled();
        ReevaluateMouseOverAfterScroll();
        NotifyScrollChanged();
    }

    /// <summary>Switches the bars the viewer drives; a missing part keeps the viewer's own bar out of the tree.</summary>
    private void UseBars(ScrollBar vertical, ScrollBar horizontal)
    {
        if (!ReferenceEquals(_vBar, vertical))
        {
            DisconnectBar(_vBar, OnVerticalBarValueChanged);
            _vBar = vertical;
            ConnectBar(_vBar, OnVerticalBarValueChanged);
        }

        if (!ReferenceEquals(_hBar, horizontal))
        {
            DisconnectBar(_hBar, OnHorizontalBarValueChanged);
            _hBar = horizontal;
            ConnectBar(_hBar, OnHorizontalBarValueChanged);
        }

        InvalidateArrange();
    }

    protected override MewProperty<Element?>? DefaultContentSource => null;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _contentHost = GetRequiredTemplateChild<Border>(PART_CONTENT_HOST);
        _builtInVBar.Parent = null;
        _builtInHBar.Parent = null;
        if (Content != null && Content.Parent == this)
        {
            Content.Parent = null;
        }

        _scrollArea = new ScrollArea(this);
        _contentHost.Child = _scrollArea;
        UseBars(
            GetTemplateChild<ScrollBar>(PART_VERTICAL_SCROLL_BAR) ?? _builtInVBar,
            GetTemplateChild<ScrollBar>(PART_HORIZONTAL_SCROLL_BAR) ?? _builtInHBar);

        // A bar asks for the whole length it is offered, so one that shows before the first arrange decides
        // it is needed would stretch a viewer that is measured to find its natural size.
        _vBar.IsVisible = false;
        _hBar.IsVisible = false;
    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();
        if (_contentHost == null || _scrollArea == null)
        {
            return;
        }

        UseBars(_builtInVBar, _builtInHBar);
        _scrollArea.Release();
        if (ReferenceEquals(_contentHost.Child, _scrollArea))
        {
            _contentHost.Child = null;
        }

        _scrollArea = null;
        _contentHost = null;
        _builtInVBar.Parent = this;
        _builtInHBar.Parent = this;
        if (Content != null && Content.Parent == null)
        {
            Content.Parent = this;
        }

        InvalidateMeasure();
    }

    protected override void OnContentChanged(Element? oldValue, Element? newValue)
    {
        base.OnContentChanged(oldValue, newValue);
        if (_scrollArea == null)
        {
            return;
        }

        if (oldValue != null && ReferenceEquals(oldValue.Parent, _scrollArea))
        {
            oldValue.Parent = null;
        }

        if (newValue != null && newValue.Parent == null)
        {
            newValue.Parent = _scrollArea;
        }

        _scrollArea.InvalidateMeasure();
    }

    /// <summary>The box the content and the bars share, and the border inside it: the host part's area under a template.</summary>
    private void GetFrame(out Rect bounds, out double borderInset)
    {
        if (_scrollArea != null)
        {
            bounds = _scrollArea.Bounds;
            borderInset = 0;
        }
        else
        {
            bounds = Bounds;
            borderInset = GetBorderVisualInset();
        }
    }

    /// <summary>Holds the content in the host part, laying it out and clipping it as the viewer does without a template.</summary>
    private sealed class ScrollArea : FrameworkElement, IVisualTreeHost
    {
        private readonly ScrollViewer _owner;

        public ScrollArea(ScrollViewer owner)
        {
            _owner = owner;
            if (owner.Content != null && owner.Content.Parent == null)
            {
                owner.Content.Parent = this;
            }
        }

        public void Release()
        {
            if (_owner.Content != null && ReferenceEquals(_owner.Content.Parent, this))
            {
                _owner.Content.Parent = null;
            }
        }

        protected override Size MeasureContent(Size availableSize) => _owner.MeasureScroll(availableSize, 0);

        protected override void ArrangeContent(Rect bounds) => _owner.ArrangeScroll(bounds, 0);

        internal override bool IsChildFrame(UIElement child)
            => ReferenceEquals(child, _owner.Content) && child is not IScrollContent;

        protected override ChildClip? GetChildClip(UIElement child)
        {
            if (!ReferenceEquals(child, _owner.Content))
            {
                return null;
            }

            _owner.GetContentClip(out var clip, out double clipRadius);
            return ChildClip.Rounded(clip, clipRadius);
        }

        protected override UIElement? OnHitTest(Point point)
        {
            if (!IsVisible || !IsHitTestVisible || !IsEffectivelyEnabled || !Bounds.Contains(point))
            {
                return null;
            }

            return _owner.Content is UIElement content ? content.HitTest(point) ?? this : this;
        }

        bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
            => _owner.Content == null || visitor(_owner.Content);
    }

    private double DpiScale => GetDpi() / 96.0;

    protected override void OnDpiChanged(uint oldDpi, uint newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);

        if (oldDpi == 0 || newDpi == 0 || oldDpi == newDpi)
        {
            return;
        }

        double oldScale = oldDpi / 96.0;
        double newScale = newDpi / 96.0;
        if (oldScale <= 0 || newScale <= 0 || double.IsNaN(oldScale) || double.IsNaN(newScale) || double.IsInfinity(oldScale) || double.IsInfinity(newScale))
        {
            return;
        }

        // Preserve logical (DIP) scroll offsets across DPI changes.
        // ScrollController stores metrics/offsets in pixels for stable rounding, so when the DPI scale changes
        // we must rescale the stored pixel offset to keep the same DIP position visible.
        _scroll.DpiScale = oldScale;
        double offsetX = _scroll.GetOffsetDip(0);
        double offsetY = _scroll.GetOffsetDip(1);

        _scroll.DpiScale = newScale;
        _scroll.SetMetricsDip(0, _extent.Width, _viewport.Width);
        _scroll.SetMetricsDip(1, _extent.Height, _viewport.Height);

        bool changed = false;
        changed |= _scroll.SetOffsetDip(0, offsetX);
        changed |= _scroll.SetOffsetDip(1, offsetY);

        if (changed)
        {
            InvalidateArrange();
        }

        SyncBars();
    }

    protected override Size MeasureContent(Size availableSize)
        => IsTemplateApplied ? base.MeasureContent(availableSize) : MeasureScroll(availableSize, GetBorderVisualInset());

    private Size MeasureScroll(Size availableSize, double borderInset)
    {
        var chromeSlot = new Rect(0, 0, availableSize.Width, availableSize.Height)
            .Deflate(new Thickness(borderInset));

        // Get DPI scale for consistent layout rounding between Measure and Arrange.
        // Without this, viewport calculated here may differ from the one in ArrangeContent/Render
        // due to rounding differences, causing content clipping at non-100% DPI.
        var dpiScale = DpiScale;

        if (Content is not UIElement content)
        {
            _extent = Size.Empty;
            _viewport = Size.Empty;
            return new Size(0, 0).Inflate(Padding);
        }

        double slotW = Math.Max(0, chromeSlot.Width);
        double slotH = Math.Max(0, chromeSlot.Height);


        double viewportW0 = Math.Max(0, slotW - Padding.HorizontalThickness);
        double viewportH0 = Math.Max(0, slotH - Padding.VerticalThickness);

        var viewportRect = LayoutRounding.SnapConstraintRectToPixels(new Rect(0, 0, viewportW0, viewportH0), dpiScale);
        _viewport = LayoutRounding.RoundSizeToPixels(viewportRect.Size, dpiScale);

        var measureSize = new Size(
            HorizontalScroll == ScrollMode.Disabled ? _viewport.Width : double.PositiveInfinity,
            VerticalScroll == ScrollMode.Disabled ? _viewport.Height : double.PositiveInfinity);

        if (content is IScrollContent scrollContent)
        {
            // An unconstrained measure (a SplitPanel sizing its panes, a popup owner asking for the
            // natural size) is hypothetical: an infinite viewport would make the content see every
            // offset as the end and re-anchor there. Arrange hands over the displayed viewport.
            if (!double.IsPositiveInfinity(_viewport.Width) && !double.IsPositiveInfinity(_viewport.Height))
            {
                scrollContent.SetViewport(_viewport);
            }

            // Scroll-driven content should not require infinite measurement; it virtualizes internally.
            content.Measure(_viewport);

            // Read extent AFTER measuring: measurement may sync containers and compute the real extent
            // (e.g. StackItemsPresenter computes _totalHeight in MeasureAllItems).
            _extent = LayoutRounding.RoundSizeToPixels(scrollContent.Extent, dpiScale);
        }
        else
        {
            content.Measure(measureSize);
            _extent = LayoutRounding.RoundSizeToPixels(content.DesiredSize, dpiScale);
        }

        // Note: _scroll state (DpiScale, metrics, offset) and bar properties (IsVisible,
        // ViewportSize, Max) are intentionally NOT mutated here. Measure may be called
        // with hypothetical sizes (e.g. popup owners measuring for natural size every
        // frame), and those propagations would corrupt state that drives the rendered
        // scrollbar or reset the user's scroll offset. All mutations happen in Arrange,
        // where the viewport reflects the actual displayed size.

        // Desired size: cap by available chrome slot (exclude padding here because we inflate it below).
        double capW = Math.Max(0, slotW - Padding.HorizontalThickness);
        double capH = Math.Max(0, slotH - Padding.VerticalThickness);
        double desiredW = double.IsPositiveInfinity(availableSize.Width) ? _extent.Width : Math.Min(_extent.Width, capW);
        double desiredH = double.IsPositiveInfinity(availableSize.Height) ? _extent.Height : Math.Min(_extent.Height, capH);

        var finalDesired = new Size(desiredW, desiredH).Inflate(Padding).Inflate(new Thickness(borderInset));
        return finalDesired;
    }

    protected override void ArrangeContent(Rect bounds)
    {
        if (IsTemplateApplied)
        {
            base.ArrangeContent(bounds);
            return;
        }

        ArrangeScroll(bounds, GetBorderVisualInset());
    }

    private void ArrangeScroll(Rect bounds, double borderInset)
    {
        var viewport = GetContentViewportBounds(bounds, borderInset);

        var dpiScale = DpiScale;
        // Keep viewport consistent with the one used for clamping offsets and bar ranges.
        _viewport = LayoutRounding.RoundSizeToPixels(viewport.Size, dpiScale);
        _scroll.DpiScale = dpiScale;
        _scroll.SetMetricsDip(0, _extent.Width, _viewport.Width);
        _scroll.SetMetricsDip(1, _extent.Height, _viewport.Height);

        // Bar visibility reflects actual arranged viewport vs content extent.
        // Setting this in Arrange (not Measure) keeps visibility stable even when
        // Measure is called with hypothetical/unconstrained sizes (e.g. from popup
        // owners computing natural size every frame).
        // Allow 1 device-pixel tolerance to suppress scrollbars caused by sub-pixel
        // rounding differences at non-integer DPI scales.
        bool needV = (long)_scroll.GetExtentPx(1) > (long)_scroll.GetViewportPx(1) + 1;
        bool needH = (long)_scroll.GetExtentPx(0) > (long)_scroll.GetViewportPx(0) + 1;
        _canScrollV = CanScroll(VerticalScroll, needV);
        _canScrollH = CanScroll(HorizontalScroll, needH);
        _vBar.IsVisible = _canScrollV && VerticalScroll != ScrollMode.Hidden;
        _hBar.IsVisible = _canScrollH && HorizontalScroll != ScrollMode.Hidden;
        double barOpacity = AutoHideScrollBars ? BarFade.Opacity : 1.0;
        _vBar.RenderOpacity = barOpacity;
        _hBar.RenderOpacity = barOpacity;

        // Clamp offsets against the latest extent/viewport before arranging children.
        // Clamp using DIP offsets to avoid quantizing the logical offset via px roundtrips,
        // especially noticeable when DPI changes.
        _scroll.SetOffsetDip(0, _scroll.GetOffsetDip(0));
        _scroll.SetOffsetDip(1, _scroll.GetOffsetDip(1));
        SyncBars();

        if (Content is UIElement content)
        {
            // The offset keeps every fraction a finger or touchpad scrolled by, but content moves in whole
            // device pixels: the scene can only reuse a drawing that moved by whole pixels, and a
            // fractional move would record everything scrolled again on every frame of a fling.
            var placement = new Point(_scroll.GetOffsetPx(0) / dpiScale, _scroll.GetOffsetPx(1) / dpiScale);
            if (content is IScrollContent scrollContent)
            {
                scrollContent.SetViewport(_viewport);
                scrollContent.SetOffset(placement);

                // Do not translate content via Arrange when it is scroll-driven.
                // Content renders/arranges internally based on the provided offset.
                content.Arrange(new Rect(
                    viewport.X,
                    viewport.Y,
                    viewport.Width,
                    viewport.Height));
            }
            else
            {
                content.Arrange(new Rect(
                    viewport.X - placement.X,
                    viewport.Y - placement.Y,
                    Math.Max(_extent.Width, viewport.Width),
                    Math.Max(_extent.Height, viewport.Height)));
            }
        }

        // A template lays out its own bar parts.
        if (_scrollArea == null)
        {
            ArrangeBars(GetChromeBounds(bounds, borderInset));
        }

        NotifyScrollChanged();
    }

    protected override void OnRender(IGraphicsContext context)
    {
        // Optional background/border (thin style defaults to none); a template owns all of it.
        if (!IsTemplateApplied && (Background.A > 0 || BorderThickness > 0))
        {
            DrawBackgroundAndBorder(context, Bounds, Background, BorderBrush, BorderThickness, CornerRadius);
        }
    }

    /// <summary>
    /// Content that is not scroll-driven is moved as a whole by the arrange, so the scene frames it. A
    /// scroll-driven content stays where the viewport is and places its items itself.
    /// </summary>
    internal override bool IsChildFrame(UIElement child)
        => _scrollArea == null && ReferenceEquals(child, Content) && child is not IScrollContent;

    /// <summary>The content is clipped to the viewport; the bars draw over it unclipped.</summary>
    protected override ChildClip? GetChildClip(UIElement child)
    {
        if (_scrollArea != null || !ReferenceEquals(child, Content))
        {
            return null;
        }

        GetContentClip(out var clip, out double clipRadius);
        return ChildClip.Rounded(clip, clipRadius);
    }

    private void GetContentClip(out Rect clip, out double clipRadius)
    {
        GetFrame(out var frame, out double borderInset);
        var viewport = GetContentViewportBounds(frame, borderInset);
        clip = GetContentClipBounds(viewport);

        double cornerRadius = _contentHost != null ? _contentHost.CornerRadius : CornerRadius;
        clipRadius = Math.Max(0, cornerRadius - Math.Min(Padding.Left, Math.Min(Padding.Right, Math.Min(Padding.Top, Padding.Bottom))));
        if (clipRadius > 0)
        {
            clipRadius = Math.Min(clipRadius, Math.Min(clip.Width, clip.Height) / 2);
        }
    }

    protected override UIElement? OnHitTest(Point point)
    {
        if (IsTemplateApplied)
        {
            return base.OnHitTest(point);
        }

        if (!IsVisible || !IsHitTestVisible || !IsEffectivelyEnabled)
        {
            return null;
        }

        if (_vBar.IsVisible && _vBar.Bounds.Contains(point))
        {
            return _vBar;
        }

        if (_hBar.IsVisible && _hBar.Bounds.Contains(point))
        {
            return _hBar;
        }

        var borderInset = GetBorderVisualInset();
        var viewport = GetContentViewportBounds(Bounds, borderInset);
        if (!viewport.Contains(point))
        {
            return Bounds.Contains(point) ? this : null;
        }

        if (Content is UIElement uiContent)
        {
            var hit = uiContent.HitTest(point);
            if (hit != null)
            {
                return hit;
            }
        }

        return this;
    }

    private protected override void OnMouseWheelCore(ref PointerInput input)
    {
        base.OnMouseWheelCore(ref input);
        if (!input.Handled)
            input.Handled = ApplyWheel(input.Delta);
    }

    private bool ApplyWheel(Vector delta)
    {
        if (AutoHideScrollBars)
        {
            BarFade.UpdateHot();
        }

        bool handled = false;
        if (_canScrollV && delta.Y != 0)
        {
            ScrollBy(-delta.Y);
            handled = true;
        }
        if (_canScrollH && delta.X != 0)
        {
            ScrollByHorizontal(-delta.X);
            handled = true;
        }
        return handled;
    }

    private protected override void OnMouseMoveCore(ref PointerInput input)
    {
        base.OnMouseMoveCore(ref input);
        UpdateScrollBarHover();
    }

    private void UpdateScrollBarHover()
    {
        if (AutoHideScrollBars)
        {
            BarFade.UpdateHot();
        }
    }

    private protected override void OnMouseLeaveCore(ref PointerInput input)
    {
        base.OnMouseLeaveCore(ref input);
        if (AutoHideScrollBars)
        {
            BarFade.ClearHot();
        }
    }

    private void OnBarCaptureEnded()
    {
        if (AutoHideScrollBars)
        {
            BarFade.UpdateHot();
        }
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
    {
        if (TemplateVisualRoot is Element root) return visitor(root);
        if (Content != null && !visitor(Content)) return false;
        if (!visitor(_vBar)) return false;
        return visitor(_hBar);
    }

    /// <summary>
    /// Scrolls vertically by a fractional notch count. 1.0 = one wheel notch worth of DIPs
    /// (defined by <see cref="ThemeMetrics.ScrollWheelStep"/>).
    /// </summary>
    public void ScrollBy(double notches)
    {
        ScrollAxisByNotches(axis: 1, notches);
    }

    /// <summary>
    /// Scrolls horizontally by a fractional notch count. 1.0 = one wheel notch worth of DIPs.
    /// </summary>
    public void ScrollByHorizontal(double notches)
    {
        ScrollAxisByNotches(axis: 0, notches);
    }

    private void ScrollAxisByNotches(int axis, double notches)
    {
        double dip = notches * Theme.Metrics.ScrollWheelStep;

        // A movement smaller than one device pixel cannot change what is on screen. Measuring that
        // in DIPs instead would be right only at 200% scale: at 300% it discards movement worth one
        // and a half pixels, which a slow drag or a coasting scroll does show.
        double dpiScale = DpiScale > 0 ? DpiScale : 1;
        if (Math.Abs(dip) * dpiScale < 1)
        {
            return;
        }

        _scroll.DpiScale = DpiScale;
        if (_scroll.ScrollByDip(axis, dip))
        {
            InvalidateArrange();
        }
        SyncBars();
        RaiseScrolled();
        ReevaluateMouseOverAfterScroll();
        NotifyScrollChanged();
    }

    private void ReevaluateMouseOverAfterScroll()
    {
        if (FindVisualRoot() is Window window)
        {
            window.ReevaluateMouseOver();
        }
    }

    private void ArrangeBars(Rect viewport)
    {

        double t = Theme.Metrics.ScrollBarHitThickness;
        const double inset = 0;

        if (_vBar.IsVisible)
        {
            _vBar.Arrange(new Rect(
                viewport.Right - t - inset,
                viewport.Y + inset,
                t,
                Math.Max(0, viewport.Height - (_hBar.IsVisible ? t : 0) - inset * 2)));
        }

        if (_hBar.IsVisible)
        {
            _hBar.Arrange(new Rect(
                viewport.X + inset,
                viewport.Bottom - t - inset,
                Math.Max(0, viewport.Width - (_vBar.IsVisible ? t : 0) - inset * 2),
                t));
        }
    }

    private Rect GetChromeBounds(Rect bounds, double borderInset)
    {
        // Avoid using GetSnappedBorderBounds here: it rounds edges and can shift the viewport by 1px at fractional DPI.
        // For scroll chrome/viewport we prefer outward snapping so the clip never shrinks.
        var chrome = bounds.Deflate(new Thickness(borderInset));
        return LayoutRounding.SnapViewportRectToPixels(chrome, DpiScale);
    }

    private Rect GetContentViewportBounds(Rect bounds, double borderInset)
    {
        var viewport = bounds.Deflate(new Thickness(borderInset)).Deflate(Padding);
        return LayoutRounding.SnapViewportRectToPixels(viewport, DpiScale);
    }

    private Rect GetContentClipBounds(Rect viewport)
    {
        // At fractional DPI (e.g. 150%), many primitives draw strokes centered on the edge of their bounds.
        // When a child is aligned exactly on the viewport edge, the stroke can overhang by ~0.5px and get clipped.
        //
        // Expand the clip by 1 device pixel horizontally into the ScrollViewer padding so borders/glyph overhang
        // don't get cut, while still keeping the clip strict against the chrome/border areas.
        var dpiScale = DpiScale;
        var onePx = 1.0 / dpiScale;

        // Avoid expanding past the scroll chrome (or into negative coordinates). Some backends clamp
        // negative clip origins, which effectively shifts the clip right and can "eat" the leftmost pixel.
        GetFrame(out var frame, out double borderInset);
        var chrome = GetChromeBounds(frame, borderInset);
        double leftRoom = Math.Max(0, viewport.X - chrome.X);
        double rightRoom = Math.Max(0, chrome.Right - viewport.Right);

        double expandL = Math.Min(onePx, leftRoom);
        double expandR = Math.Min(onePx, rightRoom);

        var expanded = new Rect(
            viewport.X - expandL,
            viewport.Y,
            viewport.Width + expandL + expandR,
            viewport.Height);
        return LayoutRounding.MakeClipRect(expanded, dpiScale, rightPx: 0, bottomPx: 0);
    }

    private static bool CanScroll(ScrollMode mode, bool needed)
        => mode switch
        {
            ScrollMode.Disabled => false,
            ScrollMode.Visible => true,
            ScrollMode.Auto or ScrollMode.Hidden => needed,
            _ => false
        };

    /// <summary>
    /// A scroll moves the content and the bars; nothing this viewer draws itself changes, so it reports
    /// a change of what is applied around its children and lets the moved visuals report their own.
    /// </summary>
    private void RaiseScrolled() => RaiseRenderDirty(Rendering.Retained.RenderDirtyKind.State);

    private void SyncBars()
    {
        bool wasSyncing = _syncingScrollBars;
        _syncingScrollBars = true;
        try
        {
            SyncBarValues();
        }
        finally
        {
            _syncingScrollBars = wasSyncing;
        }
    }

    private void SyncBarValues()
    {
        _scroll.DpiScale = DpiScale;
        double viewportW = _scroll.GetViewportDip(0);
        double viewportH = _scroll.GetViewportDip(1);
        double maxH = _scroll.GetMaxDip(0);
        double maxV = _scroll.GetMaxDip(1);

        if (_vBar.IsVisible)
        {
            _vBar.Minimum = 0;
            _vBar.Maximum = maxV;
            _vBar.ViewportSize = viewportH;
            _vBar.SmallChange = Theme.Metrics.ScrollBarSmallChange;
            _vBar.LargeChange = Theme.Metrics.ScrollBarLargeChange;
            _vBar.Value = _scroll.GetOffsetDip(1);
        }

        if (_hBar.IsVisible)
        {
            _hBar.Minimum = 0;
            _hBar.Maximum = maxH;
            _hBar.ViewportSize = viewportW;
            _hBar.SmallChange = Theme.Metrics.ScrollBarSmallChange;
            _hBar.LargeChange = Theme.Metrics.ScrollBarLargeChange;
            _hBar.Value = _scroll.GetOffsetDip(0);
        }
    }

    private void NotifyScrollChanged()
    {
        // The controller holds the live offset; publishing it here keeps the observable properties
        // in step with the ScrollChanged notification.
        var offset = new Point(_scroll.GetOffsetDip(0), _scroll.GetOffsetDip(1));
        SetValue(ViewportWidthPropertyKey, _viewport.Width);
        SetValue(ViewportHeightPropertyKey, _viewport.Height);
        SetValue(ExtentWidthPropertyKey, _extent.Width);
        SetValue(ExtentHeightPropertyKey, _extent.Height);
        SetValue(HorizontalOffsetPropertyKey, offset.X);
        SetValue(VerticalOffsetPropertyKey, offset.Y);

        if (_lastNotifiedExtent == _extent && _lastNotifiedViewport == _viewport && _lastNotifiedOffset == offset)
        {
            return;
        }

        // Both of these react to actual scrolling (offset moved between two real values), not to
        // layout/extent changes or the initial offset being established from its NaN sentinel.
        if (!double.IsNaN(_lastNotifiedOffset.X) && _lastNotifiedOffset != offset)
        {
            OnScrolled();

            // Popups anchored to content inside this viewer would be left pointing at the wrong place
            // (standard desktop UX closes them).
            if (FindVisualRoot() is Window window)
            {
                window.RequestClosePopups(PopupCloseRequest.Scroll(source: this));
            }
        }

        _lastNotifiedExtent = _extent;
        _lastNotifiedViewport = _viewport;
        _lastNotifiedOffset = offset;
        ScrollChanged?.Invoke();
    }

    // Called when the offset actually moves; reveals the auto-hidden bars for the idle window.
    private void OnScrolled()
    {
        if (AutoHideScrollBars)
        {
            BarFade.NotifyScrolled();
        }
    }

    protected override void OnDispose()
    {
        _barFade?.Dispose();

        if (_builtInVBar is IDisposable dv)
        {
            dv.Dispose();
        }

        if (_builtInHBar is IDisposable dh)
        {
            dh.Dispose();
        }

        base.OnDispose();
    }

    /// <summary>
    /// Overlay scroll-bar auto-hide fade state machine (macOS-style): bars stay hidden at rest and fade
    /// in on scroll or hover, then fade back out after an idle delay / on leave. Groups the fade state so
    /// <see cref="ScrollViewer"/> holds a single field instead of seven scattered ones.
    /// </summary>
    private sealed class ScrollBarFade
    {
        private readonly ScrollViewer _owner;
        private readonly Action _invalidate;

        private bool _hot;            // pointer over a bar region (sticky reveal until leave)
        private bool _scrollActive;   // recently scrolled (transient reveal; idle timer running)
        private double _opacity;      // current faded thumb opacity
        private double _fadeFrom;
        private double _fadeTarget;
        private DispatcherTimer? _idleTimer;
        private AnimationClock? _fadeClock;

        public ScrollBarFade(ScrollViewer owner, Action invalidate)
        {
            _owner = owner;
            _invalidate = invalidate;
        }

        /// <summary>Current thumb opacity (0 hidden .. 1 shown).</summary>
        public double Opacity => _opacity;

        /// <summary>Resets to the mode baseline: hidden when enabled, fully shown when disabled.</summary>
        public void Reset(bool enabled)
        {
            _idleTimer?.Stop();
            _fadeClock?.Stop();
            _scrollActive = false;
            _hot = false;
            _opacity = enabled ? 0.0 : 1.0;
        }

        /// <summary>Reveals the bars on a real scroll, then fades them out after an idle delay.</summary>
        public void NotifyScrolled()
        {
            _scrollActive = true;
            (_idleTimer ??= CreateIdleTimer()).Stop();
            _idleTimer.Start();
            UpdateFade();
        }

        /// <summary>Recomputes hover from the bars (called on move/wheel and when a bar's drag ends) and refreshes the fade.</summary>
        public void UpdateHot()
        {
            bool hot = IsBarHot(_owner._vBar) || IsBarHot(_owner._hBar);
            if (hot == _hot)
            {
                return;
            }

            _hot = hot;
            if (hot)
            {
                _idleTimer?.Stop();
                _scrollActive = false;
            }
            UpdateFade();
        }

        /// <summary>Clears hover (pointer left the control) and lets the bars fade out, unless a bar is being dragged.</summary>
        public void ClearHot()
        {
            if (!_hot || _owner._vBar.IsMouseCaptured || _owner._hBar.IsMouseCaptured)
            {
                return;
            }

            _hot = false;
            UpdateFade();
        }

        /// <summary>Whether a bar keeps the fade revealed: hovered, or holding the capture for a thumb drag that left it.</summary>
        private static bool IsBarHot(ScrollBar bar) => bar.IsVisible && (bar.IsMouseOver || bar.IsMouseCaptured);

        public void Dispose()
        {
            _idleTimer?.Stop();
            _fadeClock?.Stop();
        }

        private DispatcherTimer CreateIdleTimer()
        {
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(900));
            timer.Tick += () =>
            {
                timer.Stop();
                _scrollActive = false;
                UpdateFade();
            };
            return timer;
        }

        // Bars are shown while the pointer is over them or scrolling is active; otherwise they fade out.
        private void UpdateFade() => StartFade(_hot || _scrollActive ? 1.0 : 0.0);

        private void StartFade(double target)
        {
            if (target.Equals(_fadeTarget) && _fadeClock is { IsRunning: true })
            {
                return;
            }

            _fadeFrom = _opacity;
            _fadeTarget = target;
            if (_fadeFrom.Equals(target))
            {
                return;
            }

            _fadeClock ??= CreateFadeClock();
            _fadeClock.Stop();
            _fadeClock.Duration = TimeSpan.FromMilliseconds(target > _fadeFrom ? 140 : 320);
            _fadeClock.Start();
        }

        private AnimationClock CreateFadeClock()
        {
            var clock = new AnimationClock(TimeSpan.FromMilliseconds(200), Easing.EaseOutCubic)
                .AttachTo(_owner);
            clock.TickCallback = progress =>
            {
                _opacity = Math.Clamp(_fadeFrom + (_fadeTarget - _fadeFrom) * progress, 0, 1);
                _owner._vBar.RenderOpacity = _opacity;
                _owner._hBar.RenderOpacity = _opacity;
                _invalidate();
            };
            return clock;
        }
    }

    /// <summary>The content size the offsets scroll over, for an automation client's scroll percent.</summary>
    internal Size Extent => _extent;
}
