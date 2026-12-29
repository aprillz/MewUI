using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Rendering;


namespace Aprillz.MewUI.Controls;

/// <summary>
/// A two-pane layout panel with a draggable splitter.
/// </summary>
public sealed partial class SplitPanel : Panel
{
    /// <summary>The split direction; <see cref="Orientation.Horizontal"/> places the panes left and right, <see cref="Orientation.Vertical"/> top and bottom.</summary>
    public static readonly MewProperty<Orientation> OrientationProperty =
        MewProperty<Orientation>.Register<SplitPanel>(nameof(Orientation), Orientation.Horizontal, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.OnOrientationChanged());

    /// <summary>The splitter thickness in DIPs; the default is 8.</summary>
    public static readonly MewProperty<double> SplitterThicknessProperty =
        MewProperty<double>.Register<SplitPanel>(nameof(SplitterThickness), 8.0, MewPropertyOptions.AffectsLayout);

    /// <summary>The first pane length; a star value shares the remaining space with a star-sized second pane by weight.</summary>
    public static readonly MewProperty<GridLength> FirstLengthProperty =
        MewProperty<GridLength>.Register<SplitPanel>(nameof(FirstLength), GridLength.Star, MewPropertyOptions.AffectsLayout);

    /// <summary>The second pane length; a star value shares the remaining space with a star-sized first pane by weight.</summary>
    public static readonly MewProperty<GridLength> SecondLengthProperty =
        MewProperty<GridLength>.Register<SplitPanel>(nameof(SecondLength), GridLength.Star, MewPropertyOptions.AffectsLayout);

    /// <summary>The minimum length of the first pane in DIPs.</summary>
    public static readonly MewProperty<double> MinFirstProperty =
        MewProperty<double>.Register<SplitPanel>(nameof(MinFirst), 0.0, MewPropertyOptions.AffectsLayout);

    /// <summary>The minimum length of the second pane in DIPs.</summary>
    public static readonly MewProperty<double> MinSecondProperty =
        MewProperty<double>.Register<SplitPanel>(nameof(MinSecond), 0.0, MewPropertyOptions.AffectsLayout);

    /// <summary>The maximum length of the first pane in DIPs; infinity is no bound.</summary>
    public static readonly MewProperty<double> MaxFirstProperty =
        MewProperty<double>.Register<SplitPanel>(nameof(MaxFirst), double.PositiveInfinity, MewPropertyOptions.AffectsLayout);

    /// <summary>The maximum length of the second pane in DIPs; infinity is no bound.</summary>
    public static readonly MewProperty<double> MaxSecondProperty =
        MewProperty<double>.Register<SplitPanel>(nameof(MaxSecond), double.PositiveInfinity, MewPropertyOptions.AffectsLayout);

    /// <summary>The element shown in the first pane; null leaves the pane empty.</summary>
    public static readonly MewProperty<UIElement?> FirstProperty =
        MewProperty<UIElement?>.Register<SplitPanel>(nameof(First), null, MewPropertyOptions.AffectsLayout,
            static (self, oldValue, newValue) => self.OnPaneChanged(oldValue, newValue, SecondProperty!),
            validate: static (self, value) => self.ValidateLogicalChild(value, allowTransfer: true));

    /// <summary>The element shown in the second pane; null leaves the pane empty.</summary>
    public static readonly MewProperty<UIElement?> SecondProperty =
        MewProperty<UIElement?>.Register<SplitPanel>(nameof(Second), null, MewPropertyOptions.AffectsLayout,
            static (self, oldValue, newValue) => self.OnPaneChanged(oldValue, newValue, FirstProperty),
            validate: static (self, value) => self.ValidateLogicalChild(value, allowTransfer: true));

    private readonly SplitterThumb _splitter;

    private double _dragStartMain;
    private double _dragStartFirst;
    private double _dragStartSecond;

    // The panes of the last arrange, before layout rounding; a child can be smaller or larger than its pane.
    private Rect _firstPane;
    private Rect _secondPane;

    // Whether the last arrange laid out something in the child past its pane.
    private bool _firstOverflows;
    private bool _secondOverflows;

    // Set by the last measure: the main axis had no bound, so arrange must not shrink a star pane below its content.
    private bool _measuredUnconstrained;

    /// <summary>
    /// Initializes a split panel with no panes.
    /// </summary>
    public SplitPanel()
    {
        _splitter = new SplitterThumb(this)
        {
            IsVisible = false,
            IsHitTestVisible = true,
        };

        UpdateSplitterCursor();
        RebuildChildren();
    }

    private void UpdateSplitterCursor()
    {
        _splitter.Cursor = Orientation == Orientation.Horizontal
            ? CursorType.SizeWE
            : CursorType.SizeNS;
    }

    /// <summary>
    /// Gets or sets the split direction; <see cref="Orientation.Horizontal"/> (the default) places the panes left and right, <see cref="Orientation.Vertical"/> top and bottom.
    /// </summary>
    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    private void OnOrientationChanged() => UpdateSplitterCursor();

    /// <summary>
    /// Gets or sets the splitter thickness in DIPs; the default is 8.
    /// </summary>
    public double SplitterThickness
    {
        get => GetValue(SplitterThicknessProperty);
        set => SetValue(SplitterThicknessProperty, value);
    }

    /// <summary>
    /// Gets or sets the first pane length; a star value (the default) shares the remaining space with a star-sized second pane by weight.
    /// </summary>
    public GridLength FirstLength
    {
        get => GetValue(FirstLengthProperty);
        set => SetValue(FirstLengthProperty, value);
    }

    /// <summary>
    /// Gets or sets the second pane length; a star value (the default) shares the remaining space with a star-sized first pane by weight.
    /// </summary>
    public GridLength SecondLength
    {
        get => GetValue(SecondLengthProperty);
        set => SetValue(SecondLengthProperty, value);
    }

    /// <summary>
    /// Gets or sets the minimum length of the first pane in DIPs.
    /// </summary>
    public double MinFirst
    {
        get => GetValue(MinFirstProperty);
        set => SetValue(MinFirstProperty, value);
    }

    /// <summary>
    /// Gets or sets the minimum length of the second pane in DIPs.
    /// </summary>
    public double MinSecond
    {
        get => GetValue(MinSecondProperty);
        set => SetValue(MinSecondProperty, value);
    }

    /// <summary>
    /// Gets or sets the maximum length of the first pane in DIPs; the default is no bound.
    /// </summary>
    public double MaxFirst
    {
        get => GetValue(MaxFirstProperty);
        set => SetValue(MaxFirstProperty, value);
    }

    /// <summary>
    /// Gets or sets the maximum length of the second pane in DIPs; the default is no bound.
    /// </summary>
    public double MaxSecond
    {
        get => GetValue(MaxSecondProperty);
        set => SetValue(MaxSecondProperty, value);
    }

    /// <summary>
    /// Gets or sets the element shown in the first pane, or null for an empty pane.
    /// </summary>
    public UIElement? First
    {
        get => GetValue(FirstProperty);
        set => SetValue(FirstProperty, value);
    }

    /// <summary>
    /// Gets or sets the element shown in the second pane, or null for an empty pane.
    /// </summary>
    public UIElement? Second
    {
        get => GetValue(SecondProperty);
        set => SetValue(SecondProperty, value);
    }

    private void OnPaneChanged(UIElement? oldElement, UIElement? newElement, MewProperty<UIElement?> otherPaneProperty)
    {
        if (newElement == null && oldElement != null && !ChildrenList.Contains(oldElement))
        {
            // Another host took it; adding the other pane again would only take its focus away.
            return;
        }

        if (newElement != null && ReferenceEquals(GetValue(otherPaneProperty), newElement))
        {
            // The element moves here from the other pane.
            SetCurrentValue(otherPaneProperty, null);
        }

        RebuildChildren();
    }

    protected override void OnLogicalChildTaken(Element child)
    {
        base.OnLogicalChildTaken(child);

        if (ReferenceEquals(First, child))
        {
            SetCurrentValue(FirstProperty, null);
        }
        else if (ReferenceEquals(Second, child))
        {
            SetCurrentValue(SecondProperty, null);
        }
    }

    private void RebuildChildren()
    {
        Clear();

        var first = First;
        if (first != null)
        {
            Add(first);
        }

        Add(_splitter);

        var second = Second;
        if (second != null)
        {
            Add(second);
        }
    }

    protected override Size MeasureContent(Size availableSize)
    {
        var paddedSize = availableSize.Deflate(Padding);

        var first = First;
        var second = Second;

        bool firstVisible = first is { IsVisible: true };
        bool secondVisible = second is { IsVisible: true };

        if (!firstVisible && !secondVisible)
        {
            _splitter.IsVisible = false;
            return Size.Empty.Inflate(Padding);
        }

        if (firstVisible && !secondVisible)
        {
            _splitter.IsVisible = false;
            first!.Measure(paddedSize);
            return first.DesiredSize.Inflate(Padding);
        }

        if (!firstVisible && secondVisible)
        {
            _splitter.IsVisible = false;
            second!.Measure(paddedSize);
            return second.DesiredSize.Inflate(Padding);
        }

        _splitter.IsVisible = true;

        double thickness = Math.Max(0, SplitterThickness);
        bool isHorizontal = Orientation == Orientation.Horizontal;

        if (isHorizontal)
        {
            _splitter.Measure(new Size(thickness, paddedSize.Height));
        }
        else
        {
            _splitter.Measure(new Size(paddedSize.Width, thickness));
        }

        // First pass: measure unconstrained to get desired sizes (for Auto).
        first!.Measure(Size.Infinity);
        second!.Measure(Size.Infinity);

        double availableMain = isHorizontal ? paddedSize.Width : paddedSize.Height;
        double availableCross = isHorizontal ? paddedSize.Height : paddedSize.Width;
        double panesMain = double.IsPositiveInfinity(availableMain) ? double.PositiveInfinity : Math.Max(0, availableMain - thickness);

        _measuredUnconstrained = double.IsPositiveInfinity(panesMain);
        double main;

        if (_measuredUnconstrained)
        {
            // Without a main-axis bound a star pane sizes to its content, as a Grid star column does.
            double firstLimit = FirstLength.IsAbsolute ? Math.Max(0, FirstLength.Value) : double.PositiveInfinity;
            double secondLimit = SecondLength.IsAbsolute ? Math.Max(0, SecondLength.Value) : double.PositiveInfinity;

            if (isHorizontal)
            {
                first.Measure(new Size(firstLimit, availableCross));
                second.Measure(new Size(secondLimit, availableCross));
            }
            else
            {
                first.Measure(new Size(availableCross, firstLimit));
                second.Measure(new Size(availableCross, secondLimit));
            }

            double firstMain = UnconstrainedPaneMain(FirstLength, isHorizontal ? first.DesiredSize.Width : first.DesiredSize.Height, MinFirst, MaxFirst);
            double secondMain = UnconstrainedPaneMain(SecondLength, isHorizontal ? second.DesiredSize.Width : second.DesiredSize.Height, MinSecond, MaxSecond);
            main = firstMain + thickness + secondMain;
        }
        else
        {
            ResolvePaneSizes(
                panesMain,
                isHorizontal ? first.DesiredSize.Width : first.DesiredSize.Height,
                isHorizontal ? second.DesiredSize.Width : second.DesiredSize.Height,
                keepStarDesired: false,
                out double firstMain,
                out double secondMain);

            if (isHorizontal)
            {
                first.Measure(new Size(firstMain, availableCross));
                second.Measure(new Size(secondMain, availableCross));
            }
            else
            {
                first.Measure(new Size(availableCross, firstMain));
                second.Measure(new Size(availableCross, secondMain));
            }

            double firstMainDesired = isHorizontal ? first.DesiredSize.Width : first.DesiredSize.Height;
            double secondMainDesired = isHorizontal ? second.DesiredSize.Width : second.DesiredSize.Height;
            main = firstMainDesired + thickness + secondMainDesired;
        }

        double firstCrossDesired = isHorizontal ? first.DesiredSize.Height : first.DesiredSize.Width;
        double secondCrossDesired = isHorizontal ? second.DesiredSize.Height : second.DesiredSize.Width;
        double cross = Math.Max(firstCrossDesired, secondCrossDesired);

        var content = isHorizontal ? new Size(main, cross) : new Size(cross, main);
        return content.Inflate(Padding);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        ArrangePanes(bounds);

        bool firstOverflows = First is UIElement first && !first.IsLaidOutWithin(GetVisiblePane(_firstPane));
        bool secondOverflows = Second is UIElement second && !second.IsLaidOutWithin(GetVisiblePane(_secondPane));
        if (firstOverflows != _firstOverflows || secondOverflows != _secondOverflows)
        {
            _firstOverflows = firstOverflows;
            _secondOverflows = secondOverflows;

            // What changed can lie deep in a pane, where it says nothing about how this panel draws its children.
            RaiseRenderDirty(Rendering.Retained.RenderDirtyKind.Composition);
        }
    }

    private void ArrangePanes(Rect bounds)
    {
        var content = bounds.Deflate(Padding);

        var first = First;
        var second = Second;

        bool firstVisible = first is { IsVisible: true };
        bool secondVisible = second is { IsVisible: true };

        _firstPane = default;
        _secondPane = default;

        if (firstVisible && !secondVisible)
        {
            _splitter.IsVisible = false;
            _firstPane = content;
            first!.Arrange(content);
            _splitter.Arrange(new Rect(content.X, content.Y, 0, 0));
            if (second != null)
            {
                second.Arrange(new Rect(content.X, content.Y, 0, 0));
            }
            return;
        }

        if (!firstVisible && secondVisible)
        {
            _splitter.IsVisible = false;
            _secondPane = content;
            second!.Arrange(content);
            _splitter.Arrange(new Rect(content.X, content.Y, 0, 0));
            if (first != null)
            {
                first.Arrange(new Rect(content.X, content.Y, 0, 0));
            }
            return;
        }

        if (!firstVisible && !secondVisible)
        {
            _splitter.IsVisible = false;
            _splitter.Arrange(new Rect(content.X, content.Y, 0, 0));
            if (first != null)
            {
                first.Arrange(new Rect(content.X, content.Y, 0, 0));
            }
            if (second != null)
            {
                second.Arrange(new Rect(content.X, content.Y, 0, 0));
            }
            return;
        }

        _splitter.IsVisible = true;

        bool isHorizontal = Orientation == Orientation.Horizontal;
        double thickness = Math.Max(0, SplitterThickness);

        double totalMain = isHorizontal ? content.Width : content.Height;
        double panesMain = Math.Max(0, totalMain - thickness);

        ResolvePaneSizes(
            panesMain,
            isHorizontal ? first!.DesiredSize.Width : first!.DesiredSize.Height,
            isHorizontal ? second!.DesiredSize.Width : second!.DesiredSize.Height,
            _measuredUnconstrained,
            out double firstMain,
            out double secondMain);

        Rect splitter;
        if (isHorizontal)
        {
            _firstPane = new Rect(content.X, content.Y, firstMain, content.Height);
            splitter = new Rect(content.X + firstMain, content.Y, thickness, content.Height);
            _secondPane = new Rect(content.X + firstMain + thickness, content.Y, secondMain, content.Height);
        }
        else
        {
            _firstPane = new Rect(content.X, content.Y, content.Width, firstMain);
            splitter = new Rect(content.X, content.Y + firstMain, content.Width, thickness);
            _secondPane = new Rect(content.X, content.Y + firstMain + thickness, content.Width, secondMain);
        }

        first.Arrange(_firstPane);
        _splitter.Arrange(splitter);
        second.Arrange(_secondPane);
    }

    protected override ChildClip? GetChildClip(UIElement child)
    {
        // Content that fits is not held to its pane, so glyphs that lean out of their text's bounds stay whole.
        if (_firstOverflows && ReferenceEquals(child, First))
        {
            return new ChildClip(GetVisiblePane(_firstPane));
        }

        if (_secondOverflows && ReferenceEquals(child, Second))
        {
            return new ChildClip(GetVisiblePane(_secondPane));
        }

        return base.GetChildClip(child);
    }

    /// <summary>
    /// Returns the part of a pane inside the panel, on whole device pixels as the bounds of a child that fills it are.
    /// </summary>
    private Rect GetVisiblePane(Rect pane)
    {
        // Also when layout does not round: the clip edge is not blended, and what is drawn is what takes input.
        double scale = GetDpi() / 96.0;
        var content = LayoutRounding.RoundRectToPixels(Bounds.Deflate(Padding), scale);
        return LayoutRounding.RoundRectToPixels(pane, scale).Intersect(content);
    }

    protected override UIElement? OnHitTest(Point point)
    {
        if (!IsVisible || !IsHitTestVisible || !IsEffectivelyEnabled || !Bounds.Contains(point))
        {
            return null;
        }

        // What a child lays out past its pane is not drawn, so it takes no input there either.
        UIElement? hit;
        if (GetVisiblePane(_firstPane).Contains(point))
        {
            hit = First?.HitTest(point);
        }
        else if (GetVisiblePane(_secondPane).Contains(point))
        {
            hit = Second?.HitTest(point);
        }
        else
        {
            hit = _splitter.HitTest(point);
        }

        return hit ?? this;
    }

    private void ResolvePaneSizes(double panesMain, double firstDesiredMain, double secondDesiredMain, bool keepStarDesired, out double firstMain, out double secondMain)
    {
        panesMain = Math.Max(0, panesMain);

        double minFirst = Math.Max(0, MinFirst);
        double minSecond = Math.Max(0, MinSecond);
        double maxFirst = MaxFirst;
        double maxSecond = MaxSecond;

        double fixedFirst = LengthToMain(FirstLength, firstDesiredMain);
        double fixedSecond = LengthToMain(SecondLength, secondDesiredMain);

        bool firstStar = FirstLength.IsStar;
        bool secondStar = SecondLength.IsStar;

        if (double.IsPositiveInfinity(panesMain))
        {
            firstMain = fixedFirst;
            secondMain = fixedSecond;
        }
        else if (firstStar && secondStar)
        {
            double a = Math.Max(0, FirstLength.Value);
            double b = Math.Max(0, SecondLength.Value);
            double denom = a + b;
            if (denom <= 0)
            {
                firstMain = panesMain * 0.5;
                secondMain = panesMain - firstMain;
            }
            else
            {
                firstMain = panesMain * (a / denom);
                secondMain = panesMain - firstMain;
            }

            // After an unbounded measure each pane keeps its content length; only the surplus follows the weights.
            if (keepStarDesired && firstDesiredMain + secondDesiredMain <= panesMain)
            {
                if (firstMain < firstDesiredMain)
                {
                    firstMain = firstDesiredMain;
                    secondMain = panesMain - firstMain;
                }
                else if (secondMain < secondDesiredMain)
                {
                    secondMain = secondDesiredMain;
                    firstMain = panesMain - secondMain;
                }
            }
        }
        else if (firstStar && !secondStar)
        {
            secondMain = fixedSecond;
            firstMain = panesMain - secondMain;
        }
        else if (!firstStar && secondStar)
        {
            firstMain = fixedFirst;
            secondMain = panesMain - firstMain;
        }
        else
        {
            firstMain = fixedFirst;
            secondMain = fixedSecond;

            double sum = firstMain + secondMain;
            if (sum < panesMain)
            {
                secondMain += panesMain - sum;
            }
            else if (sum > panesMain)
            {
                secondMain = Math.Max(0, panesMain - firstMain);
                if (firstMain + secondMain > panesMain)
                {
                    firstMain = panesMain;
                    secondMain = 0;
                }
            }
        }

        // Clamp second then first (keep sum constant when possible).
        secondMain = Math.Clamp(secondMain, minSecond, maxSecond);
        firstMain = panesMain - secondMain;
        firstMain = Math.Clamp(firstMain, minFirst, maxFirst);
        secondMain = panesMain - firstMain;
        secondMain = Math.Clamp(secondMain, minSecond, maxSecond);
        firstMain = panesMain - secondMain;

        firstMain = Math.Max(0, firstMain);
        secondMain = Math.Max(0, secondMain);
    }

    private static double UnconstrainedPaneMain(GridLength length, double desired, double min, double max)
    {
        double main = length.IsAbsolute ? length.Value : desired;
        return Math.Max(Math.Max(0, min), Math.Min(max, main));
    }

    private static double LengthToMain(GridLength length, double desired)
    {
        if (length.IsAbsolute)
        {
            return Math.Max(0, length.Value);
        }

        if (length.IsAuto)
        {
            return Math.Max(0, desired);
        }

        // Star: return a placeholder (handled by distribution).
        return desired;
    }

    private void BeginDrag(MouseEventArgs e)
    {
        if (_splitter.IsDragging)
        {
            return;
        }

        if (First is not { IsVisible: true } || Second is not { IsVisible: true })
        {
            return;
        }

        var pos = e.GetPosition(this);
        bool isHorizontal = Orientation == Orientation.Horizontal;
        _dragStartMain = isHorizontal ? pos.X : pos.Y;
        _dragStartFirst = isHorizontal ? _firstPane.Width : _firstPane.Height;
        _dragStartSecond = isHorizontal ? _secondPane.Width : _secondPane.Height;

        var root = FindVisualRoot();
        if (root is Window window)
        {
            window.CaptureMouse(_splitter);
        }

        // Only a held capture delivers the release that ends the drag.
        _splitter.IsDragging = _splitter.IsMouseCaptured;
    }

    private void Drag(ref PointerInput input)
    {
        if (!_splitter.IsDragging)
        {
            return;
        }

        if (First is not { IsVisible: true } || Second is not { IsVisible: true })
        {
            return;
        }

        var pos = input.GetPosition(this);
        bool isHorizontal = Orientation == Orientation.Horizontal;
        double main = isHorizontal ? pos.X : pos.Y;

        double delta = main - _dragStartMain;
        double panesMain = Math.Max(0, _dragStartFirst + _dragStartSecond);
        double newFirst = _dragStartFirst + delta;

        double minFirst = Math.Max(0, MinFirst);
        double minSecond = Math.Max(0, MinSecond);
        double maxFirst = MaxFirst;
        double maxSecond = MaxSecond;

        // Clamp by second constraints.
        double newSecond = panesMain - newFirst;
        newSecond = Math.Clamp(newSecond, minSecond, maxSecond);
        newFirst = panesMain - newSecond;
        newFirst = Math.Clamp(newFirst, minFirst, maxFirst);
        newSecond = panesMain - newFirst;

        CommitTargetValue(FirstLengthProperty, GridLength.Pixels(newFirst));
        CommitTargetValue(SecondLengthProperty, GridLength.Star);
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void EndDrag()
    {
        _splitter.IsDragging = false;

        var root = FindVisualRoot();
        if (root is Window window)
        {
            window.ReleaseMouseCapture();
        }
    }

    internal sealed partial class SplitterThumb : Control
    {
        static SplitterThumb() { }

        private static readonly bool _defaultStyleRegistered =
            DefaultStyles.Register<SplitterThumb>(DefaultStyles.CreateSplitterThumbStyle);

        private static readonly MewProperty<bool> IsDraggingProperty =
            MewProperty<bool>.Register<SplitterThumb>(nameof(IsDragging), false,
                MewPropertyOptions.AffectsRender | MewPropertyOptions.AffectsVisualState);

        private readonly SplitPanel _owner;

        public SplitterThumb(SplitPanel owner)
        {
            _owner = owner;
        }

        internal bool IsDragging
        {
            get => GetValue(IsDraggingProperty);
            set => SetValue(IsDraggingProperty, value);
        }

        protected override VisualState ComputeVisualState()
        {
            var state = base.ComputeVisualState();
            if (IsDragging)
            {
                state = new VisualState { Flags = state.Flags | VisualStateFlags.Pressed };
            }

            return state;
        }

        protected override void OnMewPropertyChanged(MewProperty property)
        {
            base.OnMewPropertyChanged(property);

            // A capture taken away never delivers the release that would end the drag.
            if (property == IsMouseCapturedProperty && !IsMouseCaptured)
            {
                IsDragging = false;
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButton.Left && _owner.IsEffectivelyEnabled)
            {
                _owner.BeginDrag(e);
                e.Handled = true;
            }
        }

        private protected override void OnMouseMoveCore(ref PointerInput input)
        {
            base.OnMouseMoveCore(ref input);
            if (IsDragging && IsMouseCaptured && input.LeftButton)
            {
                _owner.Drag(ref input);
                input.Handled = true;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButton.Left && IsDragging)
            {
                _owner.EndDrag();
                e.Handled = true;
            }
        }

        protected override void OnRender(IGraphicsContext context)
        {
            // Skip base.OnRender - SplitterThumb draws its own visuals.
            var bounds = Bounds;

            var bgColor = GetValue(BackgroundProperty);
            var lineColor = GetValue(BorderBrushProperty);

            // Background highlight.
            if (bgColor.A > 0)
            {
                var r = Math.Min(Theme.Metrics.ControlCornerRadius, _owner.SplitterThickness / 2.0);
                if (r > 0)
                {
                    context.FillRoundedRectangle(bounds, r, r, bgColor);
                }
                else
                {
                    context.FillRectangle(bounds, bgColor);
                }
            }

            // Centered line.
            var length = Theme.Metrics.BaseControlHeight;

            if (_owner.Orientation == Orientation.Horizontal)
            {
                double x = bounds.X + bounds.Width / 2;
                length = Math.Min(length, bounds.Height - 8);
                var y = bounds.Y + bounds.Height / 2;
                context.DrawLine(new Point(x, y - length / 2), new Point(x, y + length / 2), lineColor, Theme.Metrics.ControlBorderThickness);
            }
            else
            {
                double y = bounds.Y + bounds.Height / 2;
                length = Math.Min(length, bounds.Width - 8);
                var x = bounds.X + bounds.Width / 2;
                context.DrawLine(new Point(x - length / 2, y), new Point(x + length / 2, y), lineColor, Theme.Metrics.ControlBorderThickness);
            }
        }
    }
}
