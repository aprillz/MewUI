namespace Aprillz.MewUI.Controls;

using Aprillz.MewUI.Rendering;

/// <summary>
/// Base class for elements with size, margin, alignment, and data binding support.
/// </summary>
public abstract partial class FrameworkElement : UIElement, IDisposable
{
    private List<Action<Theme, FrameworkElement>>? _themeCallbacks;
    private Size _lastArrangedSize;
    private bool _hasArrangedSize;
    private StyleSheet? _styleSheet;

    /// <summary>The theme this element resolves its metrics and palette from.</summary>
    protected static readonly MewProperty<Theme> ThemeProperty = MewProperty<Theme>.Register<FrameworkElement>(nameof(Theme), null!, MewPropertyOptions.AffectsRender);

    /// <summary>
    /// Gets or sets a <see cref="StyleSheet"/> that provides named styles
    /// and type-based style rules for descendant controls.
    /// </summary>
    public StyleSheet? StyleSheet
    {
        get => _styleSheet;
        set
        {
            if (_styleSheet != value)
            {
                _styleSheet = value;
                InvalidateDescendantStyles();
            }
        }
    }

    private void InvalidateDescendantStyles()
    {
        if (FindVisualRoot() is Window window)
        {
            window.RefreshStyles(this, animate: true);
            return;
        }

        // Includes self: an element hosting its own StyleSheet may resolve its
        // StyleName from it (FindNamedStyle walks from the element itself).
        VisualTree.Visit(this, element =>
        {
            if (element is FrameworkElement frameworkElement)
                frameworkElement.ResolveAndApplyStyle(animate: true);
        });
    }

    private bool _disposed;

    /// <summary>
    /// Gets the element whose control template or data template built this element, or null for an element the
    /// application built.
    /// </summary>
    /// <remarks>
    /// Content a template only displays, such as a control's <c>Content</c> shown through a
    /// <see cref="ContentPresenter"/>, keeps null.
    /// </remarks>
    public FrameworkElement? TemplatedParent { get; private set; }

    /// <summary>Records <paramref name="owner"/> as the templated parent of <paramref name="root"/> and returns it.</summary>
    internal static T Owned<T>(T root, FrameworkElement owner) where T : Element
    {
        RecordTemplatedParent(root, owner);
        return root;
    }

    /// <summary>
    /// Records <paramref name="owner"/> as the templated parent of the tree a template built under
    /// <paramref name="root"/>, leaving subtrees another owner already recorded.
    /// </summary>
    internal static void RecordTemplatedParent(Element root, FrameworkElement owner)
    {
        var visited = new HashSet<Element>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<Element>();
        pending.Push(root);
        Func<Element, bool> collect = child =>
        {
            pending.Push(child);
            return true;
        };

        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (!visited.Add(element))
            {
                continue;
            }

            if (element is FrameworkElement framework)
            {
                if (framework.TemplatedParent != null)
                {
                    continue;
                }

                framework.TemplatedParent = owner;
                framework.InvalidateResolvedStyle();
            }

            if (element is IVisualTreeHost visualHost)
            {
                visualHost.VisitChildren(collect);
            }

            if (element is ILogicalTreeHost logicalHost)
            {
                logicalHost.VisitLogicalChildren(collect);
            }
        }
    }

    #region MewProperty Declarations

    /// <summary>The explicit width in DIPs; NaN sizes to content.</summary>
    public static readonly MewProperty<double> WidthProperty =
        MewProperty<double>.Register<FrameworkElement>(nameof(Width), double.NaN, MewPropertyOptions.AffectsLayout);

    /// <summary>The explicit height in DIPs; NaN sizes to content.</summary>
    public static readonly MewProperty<double> HeightProperty =
        MewProperty<double>.Register<FrameworkElement>(nameof(Height), double.NaN, MewPropertyOptions.AffectsLayout);

    /// <summary>The minimum width in DIPs.</summary>
    public static readonly MewProperty<double> MinWidthProperty =
        MewProperty<double>.Register<FrameworkElement>(nameof(MinWidth), 0.0, MewPropertyOptions.AffectsLayout);

    /// <summary>The minimum height in DIPs.</summary>
    public static readonly MewProperty<double> MinHeightProperty =
        MewProperty<double>.Register<FrameworkElement>(nameof(MinHeight), 0.0, MewPropertyOptions.AffectsLayout);

    /// <summary>The maximum width in DIPs; infinity is no bound.</summary>
    public static readonly MewProperty<double> MaxWidthProperty =
        MewProperty<double>.Register<FrameworkElement>(nameof(MaxWidth), double.PositiveInfinity, MewPropertyOptions.AffectsLayout);

    /// <summary>The maximum height in DIPs; infinity is no bound.</summary>
    public static readonly MewProperty<double> MaxHeightProperty =
        MewProperty<double>.Register<FrameworkElement>(nameof(MaxHeight), double.PositiveInfinity, MewPropertyOptions.AffectsLayout);

    /// <summary>The outer margin in DIPs.</summary>
    public static readonly MewProperty<Thickness> MarginProperty =
        MewProperty<Thickness>.Register<FrameworkElement>(nameof(Margin), default, MewPropertyOptions.AffectsLayout);

    /// <summary>The horizontal alignment within the parent; the default is <see cref="HorizontalAlignment.Stretch"/>.</summary>
    public static readonly MewProperty<HorizontalAlignment> HorizontalAlignmentProperty =
        MewProperty<HorizontalAlignment>.Register<FrameworkElement>(nameof(HorizontalAlignment), HorizontalAlignment.Stretch, MewPropertyOptions.AffectsLayout);

    /// <summary>The vertical alignment within the parent; the default is <see cref="VerticalAlignment.Stretch"/>.</summary>
    public static readonly MewProperty<VerticalAlignment> VerticalAlignmentProperty =
        MewProperty<VerticalAlignment>.Register<FrameworkElement>(nameof(VerticalAlignment), VerticalAlignment.Stretch, MewPropertyOptions.AffectsLayout);

    /// <summary>An arbitrary object value for custom use.</summary>
    public static readonly MewProperty<object?> TagProperty =
        MewProperty<object?>.Register<FrameworkElement>(nameof(Tag), null, MewPropertyOptions.None);

    /// <summary>What to show when the pointer rests on this element, or null for nothing.</summary>
    public static readonly MewProperty<Element?> ToolTipProperty =
        MewProperty<Element?>.Register<FrameworkElement>(nameof(ToolTip), null, MewPropertyOptions.None);

    /// <summary>The menu shown when the pointer is right-pressed over this element, or null for none.</summary>
    public static readonly MewProperty<ContextMenu?> ContextMenuProperty =
        MewProperty<ContextMenu?>.Register<FrameworkElement>(nameof(ContextMenu), null, MewPropertyOptions.None);

    #endregion

    private Point _lastMousePositionInWindow;

    /// <summary>
    /// Gets or sets what to show when the pointer rests on this element.
    /// </summary>
    /// <remarks>
    /// For simple text tooltips, use the <see cref="ControlExtensions.ToolTip{T}(T, string)"/>
    /// extension.
    /// </remarks>
    public Element? ToolTip
    {
        get => GetValue(ToolTipProperty);
        set => SetValue(ToolTipProperty, value);
    }

    /// <summary>
    /// Gets or sets the menu shown when the pointer is right-pressed over this element.
    /// </summary>
    public ContextMenu? ContextMenu
    {
        get => GetValue(ContextMenuProperty);
        set => SetValue(ContextMenuProperty, value);
    }

    private protected override void OnMouseEnterCore(ref PointerInput input)
    {
        base.OnMouseEnterCore(ref input);
        ShowToolTip();
    }

    private protected override void OnMouseLeaveCore(ref PointerInput input)
    {
        base.OnMouseLeaveCore(ref input);
        HideToolTip();
    }

    private protected override void OnMouseMoveCore(ref PointerInput input)
    {
        base.OnMouseMoveCore(ref input);
        _lastMousePositionInWindow = input.Position;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        HideToolTip();

        if (e.Handled)
        {
            return;
        }

        if (e.Button == MouseButton.Right && ContextMenu is ContextMenu menu)
        {
            if (menu.Placement == MenuPlacement.Pointer)
            {
                menu.Show(this, e.Position);
            }
            else
            {
                menu.Show(this);
            }

            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled)
        {
            return;
        }

        HideToolTip();
    }

    /// <summary>
    /// Returns what to show when the pointer rests on this element, or <see langword="null"/> for nothing; called each
    /// time a tooltip is about to appear, so content built from changing state is built here rather than kept in
    /// step through <see cref="ToolTip"/>.
    /// </summary>
    protected virtual Element? ResolveToolTipContent() => ToolTip;

    internal Element? ResolveToolTipContentInternal() => ResolveToolTipContent();

    private void ShowToolTip()
    {
        if (!IsMouseOver)
        {
            return;
        }

        if (ResolveToolTipContent() is not Element content)
        {
            return;
        }

        var root = FindVisualRoot();
        if (root is not Window window)
        {
            return;
        }

        ShowToolTip(window, content);
    }

    private void ShowToolTip(Window window, Element content)
    {
        // Moves over a native popup reach that popup's surface, not the owner window; both record them in the owner's coordinates.
        var anchor = (ResolveInputHostWindow() ?? window).LastMousePositionDip;
        if (anchor.X == 0 && anchor.Y == 0)
        {
            anchor = _lastMousePositionInWindow;
        }
        if (anchor.X == 0 && anchor.Y == 0 && Bounds.Width > 0 && Bounds.Height > 0)
        {
            var drawnBounds = GetBoundsInRoot();
            anchor = new Point(drawnBounds.X + drawnBounds.Width / 2, drawnBounds.Bottom);
        }

        var region = window.GetPopupPlacementRegion(new Rect(anchor.X, anchor.Y, 0, 0), this);
        var measureSize = new Size(Math.Max(0, region.Width), Math.Max(0, region.Height));

        window.ShowToolTip(this, content, measureSize, desired =>
        {
            const double dx = 12;
            const double dy = 18;
            double w = Math.Max(0, desired.Width);
            double h = Math.Max(0, desired.Height);

            double x = PopupPlacement.ClampHorizontal(anchor.X + dx, w, region, floorToLeftEdge: false);
            double y = anchor.Y + dy;

            if (y + h > region.Bottom)
            {
                y = Math.Max(region.Y, anchor.Y - h - dy);
            }

            return new Rect(x, y, w, h);
        });
    }

    private protected void HideToolTip()
    {
        var root = FindVisualRoot();
        if (root is not Window window)
        {
            return;
        }

        window.CloseToolTip(this);
    }

    /// <summary>
    /// Occurs when the element's size changes.
    /// </summary>
    public event Action<SizeChangedEventArgs>? SizeChanged;

    /// <summary>Gets or sets the explicit width; <see cref="double.NaN"/> means automatic sizing.</summary>
    public double Width
    {
        get => GetValue(WidthProperty);
        set => SetValue(WidthProperty, value);
    }

    /// <summary>Gets or sets the explicit height; <see cref="double.NaN"/> means automatic sizing.</summary>
    public double Height
    {
        get => GetValue(HeightProperty);
        set => SetValue(HeightProperty, value);
    }

    /// <summary>Width that measure and arrange honor; NaN sizes to content.</summary>
    internal virtual double LayoutWidth => Width;

    /// <summary>Height that measure and arrange honor; NaN sizes to content.</summary>
    internal virtual double LayoutHeight => Height;

    /// <summary>
    /// Gets or sets the minimum width in DIPs.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public double MinWidth
    {
        get => GetValue(MinWidthProperty);
        set
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "MinWidth must be 0 or greater.");
            SetValue(MinWidthProperty, value);
        }
    }

    /// <summary>
    /// Gets or sets the minimum height in DIPs.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public double MinHeight
    {
        get => GetValue(MinHeightProperty);
        set
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "MinHeight must be 0 or greater.");
            SetValue(MinHeightProperty, value);
        }
    }

    /// <summary>
    /// Gets or sets the maximum width in DIPs; the default is no bound.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public double MaxWidth
    {
        get => GetValue(MaxWidthProperty);
        set
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "MaxWidth must be 0 or greater.");
            SetValue(MaxWidthProperty, value);
        }
    }

    /// <summary>
    /// Gets or sets the maximum height in DIPs; the default is no bound.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public double MaxHeight
    {
        get => GetValue(MaxHeightProperty);
        set
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "MaxHeight must be 0 or greater.");
            SetValue(MaxHeightProperty, value);
        }
    }

    /// <summary>
    /// Gets or sets the outer margin.
    /// </summary>
    public Thickness Margin
    {
        get => GetValue(MarginProperty);
        set => SetValue(MarginProperty, value);
    }

    /// <summary>
    /// Gets or sets the horizontal alignment within the parent.
    /// </summary>
    public HorizontalAlignment HorizontalAlignment
    {
        get => GetValue(HorizontalAlignmentProperty);
        set => SetValue(HorizontalAlignmentProperty, value);
    }

    /// <summary>
    /// Gets or sets the vertical alignment within the parent.
    /// </summary>
    public VerticalAlignment VerticalAlignment
    {
        get => GetValue(VerticalAlignmentProperty);
        set => SetValue(VerticalAlignmentProperty, value);
    }

    /// <summary>
    /// Gets or sets an arbitrary object value for custom use.
    /// </summary>
    public object? Tag
    {
        get => GetValue(TagProperty);
        set => SetValue(TagProperty, value);
    }

    /// <summary>
    /// Gets the width from the last arrange pass, in DIPs.
    /// </summary>
    public double ActualWidth => Bounds.Width;

    /// <summary>
    /// Gets the height from the last arrange pass, in DIPs.
    /// </summary>
    public double ActualHeight => Bounds.Height;

    /// <summary>
    /// Gets the DPI of the window hosting this element, or the system DPI when detached.
    /// </summary>
    /// <returns>The DPI value.</returns>
    public uint GetDpi() => GetDpiCached();

    /// <summary>
    /// Gets the theme in effect for this element.
    /// </summary>
    protected Theme Theme => ThemeInternal;

    internal Theme ThemeInternal
    {
        get
        {
            if (Application.IsRunning)
            {
                if (GetValue(ThemeProperty) is null)
                {
                    SetValue(ThemeProperty, Application.Current.Theme);
                }
                return GetValue(ThemeProperty);
            }
            else
            {
                // Stamp the provisional pre-run resolution so Window.Show can reconcile it once Run decides the theme.
                if (GetValue(ThemeProperty) is null)
                {
                    SetValue(ThemeProperty, ThemeManager.GetDefaultTheme(ThemeManager.ResolveVariantForStartup(ThemeManager.Default)));
                }
                return GetValue(ThemeProperty);
            }
        }
        set => SetValue(ThemeProperty, value);
    }

    /// <summary>
    /// Hides the tooltip, releases bindings and calls <see cref="OnDispose"/>; later calls do nothing.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        HideToolTip();

        // Release extension-managed bindings (and any other UIElement-registered disposables).
        DisposeBindings();

        OnDispose();
    }

    internal void NotifyDpiChanged(uint oldDpi, uint newDpi)
    {
        OnDpiChanged(oldDpi, newDpi);

        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Passes a DPI change to every element of the tree under <paramref name="root"/>.</summary>
    internal static void NotifyDpiChangedDeep(Element root, uint oldDpi, uint newDpi)
    {
        root.ClearDpiCacheDeep();
        VisualTree.Visit(root, element =>
        {
            if (element is FrameworkElement frameworkElement)
            {
                frameworkElement.NotifyDpiChanged(oldDpi, newDpi);
            }
            else
            {
                element.InvalidateMeasure();
            }
        });
    }

    /// <summary>Passes a theme change to every element of the tree under <paramref name="root"/>.</summary>
    internal static void NotifyThemeChangedDeep(Element root, Theme oldTheme, Theme newTheme)
        => VisualTree.Visit(root, element =>
        {
            if (element is FrameworkElement frameworkElement)
            {
                frameworkElement.NotifyThemeChanged(oldTheme, newTheme);
            }
        });

    internal void NotifyThemeChanged(Theme oldTheme, Theme newTheme)
    {
        ThemeInternal = newTheme;

        // Theme resolvers in the style resolve against the new theme before the element reacts to it.
        ResolveAndApplyStyle();
        OnThemeChanged(oldTheme, newTheme);
        InvokeThemeCallbacks(newTheme);

        // A style invalidation broadcasts the same theme and still needs the re-resolve and repaint.
        bool reresolve = !ReferenceEquals(oldTheme, newTheme) ||
            (Application.IsRunning && Application.Current.IsInvalidatingStyles);

        // Theme-resolver setters in active element triggers resolve against the new theme.
        if (reresolve)
        {
            EvaluateElementTriggers();
        }

        // Theme changes should cause a repaint even if no other input/layout happens.
        // This is especially important on platforms where theme notifications are not tied to OS paint messages.
        if (reresolve)
        {
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    /// <summary>Re-runs the theme pass when this element's stored theme differs from <paramref name="currentTheme"/>.</summary>
    internal void ReconcileTheme(Theme currentTheme)
    {
        var stored = GetValue(ThemeProperty);
        if (stored is null || stored == currentTheme)
        {
            return;
        }

        NotifyThemeChanged(stored, currentTheme);
    }

    internal void RegisterThemeCallback(Action<Theme, FrameworkElement> callback, bool invokeImmediately = true)
    {
        ArgumentNullException.ThrowIfNull(callback);

        _themeCallbacks ??= new List<Action<Theme, FrameworkElement>>(capacity: 1);
        _themeCallbacks.Add(callback);

        if (invokeImmediately)
        {
            callback(ThemeInternal, this);
        }
    }

    /// <summary>
    /// Called when the element is being disposed. Override to release resources.
    /// </summary>
    protected virtual void OnDispose()
    { }

    /// <summary>
    /// Snaps the border bounds to device pixels for crisp rendering.
    /// </summary>
    /// <param name="bounds">The bounds to snap.</param>
    /// <returns>Pixel-snapped bounds.</returns>
    protected Rect GetSnappedBorderBounds(Rect bounds)
    {
        var dpiScale = GetDpi() / 96.0;
        return LayoutRounding.SnapBoundsRectToPixels(bounds, dpiScale);
    }

    /// <summary>
    /// Called when the DPI changes.
    /// </summary>
    /// <param name="oldDpi">The old DPI value.</param>
    /// <param name="newDpi">The new DPI value.</param>
    protected virtual void OnDpiChanged(uint oldDpi, uint newDpi)
    {
    }

    /// <summary>
    /// Gets the process-wide graphics factory; safe off the UI thread, since unlike a
    /// <see cref="Element.FindVisualRoot"/> lookup it never reads the parent chain.
    /// </summary>
    /// <returns>The graphics factory.</returns>
    protected IGraphicsFactory GetGraphicsFactory()
        => Application.IsRunning ? Application.Current.GraphicsFactory : Application.DefaultGraphicsFactory;

    /// <summary>
    /// Called when the theme changes.
    /// </summary>
    /// <param name="oldTheme">The old theme.</param>
    /// <param name="newTheme">The new theme.</param>
    protected virtual void OnThemeChanged(Theme oldTheme, Theme newTheme)
    { }

    internal bool OverridesSizeChanged()
    {
        Action<SizeChangedEventArgs> handler = OnSizeChanged;
        return handler.Method.DeclaringType != typeof(FrameworkElement);
    }

    /// <summary>
    /// Called when the element's size changes.
    /// </summary>
    /// <param name="e">Size change event arguments.</param>
    protected virtual void OnSizeChanged(SizeChangedEventArgs e)
    { }

    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);

        if (newRoot == null)
        {
            ReleaseResolvedStyle();
        }
        else
        {
            RefreshDpiAndTheme(newRoot);
            ResolveAndApplyStyle();
        }
    }

    private void RefreshDpiAndTheme(Element newRoot)
    {
        // DPI, like theme, is broadcast only to attached elements. A detached subtree (e.g. a cached
        // navigation page) that resolved a different DPI keeps stale, DPI-baked font caches; re-run the
        // standard DpiChanged pass so measure and fonts refresh. The DPI cache was invalidated by the
        // context-version bump and re-resolves lazily, so don't stamp it - at startup the window may not
        // know its real DPI yet, and comparing against a stamped value would suppress the first change.
        uint previousDpi = LastResolvedDpi;
        uint newDpi = newRoot is Window window ? window.Dpi : 0;
        if (previousDpi != 0 && newDpi != 0 && previousDpi != newDpi)
        {
            NotifyDpiChanged(previousDpi, newDpi);
        }

        // Theme changes are broadcast only to elements currently in the visual tree.
        // Elements that were detached (e.g. recycled/pooled item containers) may retain a stale ThemeInternal.
        // When re-attached, refresh theme so controls render with the current theme without requiring re-binding.
        if (!Application.IsRunning)
        {
            return;
        }

        var newTheme = Application.Current.Theme;
        // Read the stored value directly. ThemeInternal's getter initializes a null value from the
        // current application theme, which would make oldTheme == newTheme and suppress the
        // OnThemeChanged notification for a detached element that rendered with the startup theme.
        var oldTheme = GetValue(ThemeProperty);
        if (oldTheme is null)
        {
            oldTheme = ThemeManager.GetDefaultTheme(
                ThemeManager.ResolveVariantForStartup(ThemeManager.Default));
        }
        if (oldTheme != newTheme)
        {
            NotifyThemeChanged(oldTheme, newTheme);
        }
        else
        {
            ThemeInternal = newTheme;
        }
    }

    protected override void ArrangeCore(Rect finalRect)
    {
        var oldSize = _lastArrangedSize;
        var hadOldSize = _hasArrangedSize;

        base.ArrangeCore(finalRect);

        if (!IsVisible)
        {
            return;
        }

        var newSize = new Size(Bounds.Width, Bounds.Height);
        if (!hadOldSize || oldSize != newSize)
        {
            _lastArrangedSize = newSize;
            _hasArrangedSize = true;

            if (SizeChanged != null || Overrides.SizeChanged)
            {
                var args = new SizeChangedEventArgs(hadOldSize ? oldSize : Size.Empty, newSize);
                OnSizeChanged(args);
                SizeChanged?.Invoke(args);
            }
        }
    }

    protected override Rect GetArrangedBounds(Rect finalRect)
    {
        var limits = GetLayoutLimits();
        var innerSlot = finalRect.Deflate(limits.Margin);

        double availableWidth = Math.Max(0, innerSlot.Width);
        double availableHeight = Math.Max(0, innerSlot.Height);

        double layoutWidth = limits.Width;
        double layoutHeight = limits.Height;

        // If we have explicit size, use it; otherwise use desired (excluding margin)
        double arrangeWidth = !double.IsNaN(layoutWidth)
            ? layoutWidth
            : ResolveDesiredExtent(DesiredSize.Width, UnclippedDesiredSize.Width, limits.Margin.HorizontalThickness, availableWidth);
        double arrangeHeight = !double.IsNaN(layoutHeight)
            ? layoutHeight
            : ResolveDesiredExtent(DesiredSize.Height, UnclippedDesiredSize.Height, limits.Margin.VerticalThickness, availableHeight);

        arrangeWidth = Math.Clamp(arrangeWidth, limits.MinWidth, limits.MaxWidth);
        arrangeHeight = Math.Clamp(arrangeHeight, limits.MinHeight, limits.MaxHeight);

        // Auto-sized elements stretch to fill the slot. Otherwise preserve the explicit or
        // desired size after min/max constraints, even when it exceeds the available slot.
        double width = (HorizontalAlignment == HorizontalAlignment.Stretch && double.IsNaN(layoutWidth))
            ? availableWidth
            : arrangeWidth;

        double height = (VerticalAlignment == VerticalAlignment.Stretch && double.IsNaN(layoutHeight))
            ? availableHeight
            : arrangeHeight;

        double x = innerSlot.X;
        if (HorizontalAlignment == HorizontalAlignment.Center)
        {
            x = innerSlot.X + (availableWidth - width) / 2;
        }
        else if (HorizontalAlignment == HorizontalAlignment.Right)
        {
            x = innerSlot.Right - width;
        }

        double y = innerSlot.Y;
        if (VerticalAlignment == VerticalAlignment.Center)
        {
            y = innerSlot.Y + (availableHeight - height) / 2;
        }
        else if (VerticalAlignment == VerticalAlignment.Bottom)
        {
            y = innerSlot.Bottom - height;
        }

        return new Rect(x, y, width, height);
    }

    /// <summary>
    /// Returns the extent, without margin, an auto-sized element takes on one axis of a slot whose inner extent is
    /// <paramref name="available"/>.
    /// </summary>
    private static double ResolveDesiredExtent(double desired, double unclippedDesired, double margin, double available)
    {
        double clipped = desired - margin;
        double natural = unclippedDesired - margin;

        // A measure constraint can be tighter than the slot the element is then arranged in (a span over Auto and
        // Star tracks is measured against the Star tracks alone), so what the constraint clipped is given back as
        // far as the slot holds it.
        return natural > clipped ? Math.Max(clipped, Math.Min(natural, available)) : clipped;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var limits = GetLayoutLimits();

        // Available content space, after margin (used when Width/Height is auto).
        var availableWidth = Math.Max(0, availableSize.Width - limits.Margin.HorizontalThickness);
        var availableHeight = Math.Max(0, availableSize.Height - limits.Margin.VerticalThickness);

        double layoutWidth = limits.Width;
        double layoutHeight = limits.Height;

        // Measure content with explicit Width/Height when set; otherwise use the available
        // content size. Clamp both cases to [Min, Max] so wrapped content respects MaxWidth.
        var constrainedWidth = Math.Clamp(double.IsNaN(layoutWidth) ? availableWidth : layoutWidth, limits.MinWidth, limits.MaxWidth);
        var constrainedHeight = Math.Clamp(double.IsNaN(layoutHeight) ? availableHeight : layoutHeight, limits.MinHeight, limits.MaxHeight);

        var measured = MeasureContent(new Size(limits.Round(constrainedWidth), limits.Round(constrainedHeight)));

        // Desired size honors explicit Width/Height when set (else the measured size), clamped, plus margin.
        var finalWidth = Math.Clamp(double.IsNaN(layoutWidth) ? measured.Width : layoutWidth, limits.MinWidth, limits.MaxWidth);
        var finalHeight = Math.Clamp(double.IsNaN(layoutHeight) ? measured.Height : layoutHeight, limits.MinHeight, limits.MaxHeight);

        return new Size(
            limits.Round(finalWidth) + limits.Margin.HorizontalThickness,
            limits.Round(finalHeight) + limits.Margin.VerticalThickness);
    }

    /// <summary>Returns the margin, size and limits layout uses, on whole device pixels when the window rounds layout.</summary>
    private LayoutLimits GetLayoutLimits()
    {
        // As in WPF, each is rounded on its own, so a box is a whole number of pixels and snapping its edges keeps its size.
        double scale = LayoutRoundingScale;
        var margin = Margin;
        if (scale > 0)
        {
            margin = new Thickness(
                LayoutRounding.RoundToPixel(margin.Left, scale),
                LayoutRounding.RoundToPixel(margin.Top, scale),
                LayoutRounding.RoundToPixel(margin.Right, scale),
                LayoutRounding.RoundToPixel(margin.Bottom, scale));
        }

        var limits = new LayoutLimits(scale, margin, LayoutWidth, LayoutHeight, MinWidth, MaxWidth, MinHeight, MaxHeight);
        return limits with
        {
            Width = limits.Round(limits.Width),
            Height = limits.Round(limits.Height),
            MinWidth = limits.Round(limits.MinWidth),
            MaxWidth = limits.Round(limits.MaxWidth),
            MinHeight = limits.Round(limits.MinHeight),
            MaxHeight = limits.Round(limits.MaxHeight),
        };
    }

    /// <summary>The margin, explicit size and limits one layout pass reads.</summary>
    private readonly record struct LayoutLimits(
        double Scale, Thickness Margin, double Width, double Height,
        double MinWidth, double MaxWidth, double MinHeight, double MaxHeight)
    {
        /// <summary>Rounds a length to a whole device pixel when the window rounds layout; NaN and infinity pass through.</summary>
        public double Round(double value) => Scale > 0 ? LayoutRounding.RoundToPixel(value, Scale) : value;
    }

    /// <summary>
    /// Measures the content within the available size, after margin and explicit size constraints.
    /// </summary>
    protected virtual Size MeasureContent(Size availableSize) => Size.Empty;

    protected override Size ArrangeOverride(Size finalSize)
    {
        ArrangeContent(Bounds);
        return finalSize;
    }

    /// <summary>
    /// Arranges the content within the final bounds.
    /// </summary>
    protected virtual void ArrangeContent(Rect bounds)
    { }

    private void InvokeThemeCallbacks(Theme theme)
    {
        if (_themeCallbacks == null)
        {
            return;
        }

        for (int i = 0; i < _themeCallbacks.Count; i++)
        {
            _themeCallbacks[i](theme, this);
        }
    }
}
