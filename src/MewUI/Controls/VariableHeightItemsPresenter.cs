namespace Aprillz.MewUI.Controls;

/// <summary>
/// Variable-height virtualizing items presenter intended to be hosted by a scroll owner
/// (e.g. <see cref="ScrollViewer"/>) via <see cref="IScrollContent"/>.
/// </summary>
/// <remarks>
/// This presenter maintains a per-index height cache (in DIPs) and uses an estimated height for
/// items that haven't been measured yet. Each arrange keeps one row in place and fills the viewport
/// around it with measured heights, then requests the scroll offset that describes the result.
/// </remarks>
internal sealed class VariableHeightItemsPresenter : Control, IItemsPresenter
{
    private readonly TemplateContextTable _contexts = new();

    private readonly Dictionary<int, FrameworkElement> _realized = new();
    private readonly Dictionary<FrameworkElement, uint> _itemBindingGenerations = new();
    private readonly Stack<FrameworkElement> _pool = new();
    private readonly Dictionary<int, FrameworkElement> _recycledByIndex = new();
    private readonly ResetHeldContainers _resetHeld = new();
    private readonly List<int> _recycleScratch = new();
    private readonly List<(int OldIndex, FrameworkElement Element)> _remapScratch = new();
    private HashSet<int>? _pendingRebind;

    private UIElement? _deferredFocusedElement;
    private UIElement? _deferredFocusOwner;
    private int? _deferredFocusedIndex;

    private Size _viewport;
    private Point _offset;

    private Size _extent;
    private double _extentWidth = double.NaN;

    private readonly HeightTree _heights = new();

    private bool _isRequestingOffsetCorrection;
    private int _pendingScrollIntoViewIndex = -1;
    private ItemsAnchor _anchor;
    private bool _followEndRequest;

    // Re-anchoring at the scroll target, at the end and at the start settles in this many fills.
    private const int MAX_FILLS = 5;

    public event Action<Point>? OffsetCorrectionRequested;

    public IItemsView ItemsSource
    {
        get => _itemsSource;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_itemsSource, value))
            {
                return;
            }

            if (!_itemsSource.IsSharedEmpty()) _itemsSource.Changed -= OnItemsChanged;

            _itemsSource = value;
            if (!_itemsSource.IsSharedEmpty()) _itemsSource.Changed += OnItemsChanged;

            ResetHeights();
            RecycleAll();
            InvalidateMeasure();
            InvalidateVisual();
        }
    }
    private IItemsView _itemsSource = ItemsView.Empty;

    public bool UseHorizontalExtentForLayout { get; set; }

    public ItemsAnchor Anchor
    {
        get => _anchor;
        set
        {
            if (_anchor == value)
            {
                return;
            }

            _anchor = value;
            InvalidateArrange();
            InvalidateVisual();
        }
    }

    /// <summary>
    /// How far the content block is pushed down so it rests against the anchored edge.
    /// Non-zero only for a bottom anchor whose content is shorter than the viewport, which is
    /// exactly when scrolling is impossible, so scroll math is unaffected.
    /// </summary>
    private double GetAnchorShift()
    {
        if (_anchor != ItemsAnchor.Bottom)
        {
            return 0;
        }

        return Math.Max(0, _viewport.Height - _extent.Height);
    }

    /// <summary>Whether the view currently rests at the end, so a growing extent should follow it.</summary>
    private bool IsPinnedToEnd()
    {
        // Without a real viewport there is no end to be pinned to.
        if (_anchor != ItemsAnchor.Bottom || !double.IsFinite(_viewport.Height))
        {
            return false;
        }

        double dpiScale = GetDpi() / 96.0;
        double onePixelDip = dpiScale > 0 ? 1.0 / dpiScale : 1.0;
        double maxOffsetY = Math.Max(0, _extent.Height - _viewport.Height);
        return _offset.Y >= maxOffsetY - onePixelDip;
    }

    public IDataTemplate ItemTemplate
    {
        get => _itemTemplate;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_itemTemplate, value))
            {
                return;
            }

            RecycleAll();
            _pool.Clear();
            _recycledByIndex.Clear();
            _itemTemplate = value;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }
    private IDataTemplate _itemTemplate = DefaultItemTemplates.IndexPlaceholder;

    public double EstimatedItemHeight
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                RecomputeExtent();
                InvalidateMeasure();
                InvalidateVisual();
            }
        }
    } = 28;

    public double ExtentWidth
    {
        get => _extentWidth;
        set
        {
            if (Set(ref _extentWidth, value))
            {
                RecomputeExtent();
                InvalidateMeasure();
                InvalidateVisual();
            }
        }
    }

    public Func<int, Rect, Rect>? GetContainerRect { get; set; }

    public uint ItemBindingGeneration { get; set; }

    public double ItemRadius
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                InvalidateVisual();
            }
        }
    }

    public double ItemHeightHint
    {
        get => EstimatedItemHeight;
        set => EstimatedItemHeight = value;
    }

    public double PreferredViewportHeight
    {
        get
        {
            int count = ItemsSource.Count;
            double h = EstimatedItemHeight;
            return count == 0 || h <= 0 ? 0 : Math.Min(count * h, h * 12);
        }
    }

    public bool FillsAvailableWidth => true;

    public double MeasureItemsHeight(double viewportWidth, double limit)
    {
        int count = ItemsSource.Count;
        EnsureHeightsCapacity(count);
        double dpiScale = GetDpi() / 96.0;
        double total = 0;
        bool changed = false;
        for (int index = 0; index < count && total < limit; index++)
        {
            changed |= MeasureAndCacheItemHeight(index, viewportWidth, dpiScale);
            total += _heights.GetHeight(index);
        }

        if (changed)
        {
            RecomputeExtent();
        }

        return total;
    }

    public Size Extent => _extent;

    public void SetViewport(Size viewport)
    {
        if (_viewport == viewport)
        {
            return;
        }

        _viewport = viewport;
        RecomputeExtent();
        InvalidateArrange();
    }

    public void SetOffset(Point offset)
    {
        double maxY = Math.Max(0, Extent.Height - _viewport.Height);
        var clamped = new Point(
            Math.Clamp(offset.X, 0, Math.Max(0, Extent.Width - _viewport.Width)),
            Math.Clamp(offset.Y, 0, maxY));

        if (_offset == clamped)
        {
            return;
        }

        CancelEndFollowIfMovedAway(clamped.Y);
        _offset = clamped;
        InvalidateArrange();
    }

    /// <summary>
    /// Drops the end-following request once the offset lands short of the end: that is the scroll
    /// owner reporting a move the presenter did not ask for, so the reader is browsing history.
    /// </summary>
    private void CancelEndFollowIfMovedAway(double offsetY)
    {
        if (!_followEndRequest)
        {
            return;
        }

        double dpiScale = GetDpi() / 96.0;
        double onePixelDip = dpiScale > 0 ? 1.0 / dpiScale : 1.0;
        if (offsetY < Math.Max(0, _extent.Height - _viewport.Height) - onePixelDip)
        {
            _followEndRequest = false;
            _pendingScrollIntoViewIndex = -1;
        }
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
    {
        // Item order is drawing order. A Reset holds containers still attached until the next layout;
        // tree-wide changes must reach them too.
        return VisitRealized(visitor) && _resetHeld.Visit(visitor);
    }

    protected override Size MeasureContent(Size availableSize)
    {
        RecomputeExtent();

        return new Size(
            Math.Max(0, availableSize.Width),
            Math.Max(0, availableSize.Height));
    }

    protected override void ArrangeContent(Rect bounds)
    {
        int count = ItemsSource.Count;
        if (count <= 0)
        {
            RecycleAll();
            return;
        }

        if (_viewport.Height <= 0)
        {
            RecycleAll();
            return;
        }

        EnsureHeightsCapacity(count);

        var dpiScale = GetDpi() / 96.0;

        var contentBounds = LayoutRounding.SnapViewportRectToPixels(bounds, dpiScale);

        // Keep offsets stable at fractional DPI.
        double alignedOffsetY = LayoutRounding.RoundToPixel(_offset.Y, dpiScale);
        double alignedOffsetX = LayoutRounding.RoundToPixel(_offset.X, dpiScale);

        double viewportHeight = double.IsFinite(_viewport.Height) ? _viewport.Height : contentBounds.Height;
        double width = UseHorizontalExtentForLayout
            ? Math.Max(contentBounds.Width, Extent.Width)
            : contentBounds.Width;
        var viewport = new RowViewport(contentBounds.X - alignedOffsetX, contentBounds.Y, width, viewportHeight, dpiScale);
        double onePx = dpiScale > 0 ? 1.0 / dpiScale : 1.0;

        var anchor = ArrangeRows(viewport, alignedOffsetY, onePx);

        double maxOffsetY = Math.Max(0, Extent.Height - viewportHeight);
        double desiredOffsetY = LayoutRounding.RoundToPixel(Math.Clamp(GetTop(anchor.Index) - anchor.Y, 0, maxOffsetY), dpiScale);
        if (!_isRequestingOffsetCorrection && Math.Abs(desiredOffsetY - alignedOffsetY) >= onePx * 0.99)
        {
            RequestOffsetCorrection(new Point(_offset.X, desiredOffsetY));
            InvalidateMeasure();
        }
    }

    /// <summary>The place rows are arranged in: window coordinates of the content origin, the row width and the visible height.</summary>
    private readonly record struct RowViewport(double X, double Y, double Width, double Height, double DpiScale);

    /// <summary>A row and where its top sits below the top of the viewport.</summary>
    private readonly record struct RowAnchor(int Index, double Y);

    /// <summary>The rows a fill realized and where they start and end below the top of the viewport.</summary>
    private readonly record struct RowSpan(int Start, int End, double Top, double Bottom);

    /// <summary>
    /// Realizes and places the rows of the viewport around the row that has to stay put, and returns that row.
    /// </summary>
    private RowAnchor ArrangeRows(RowViewport viewport, double offsetY, double onePx)
    {
        int count = ItemsSource.Count;

        var anchor = ChooseAnchor(viewport, offsetY, onePx);
        bool targetAnchored = false;
        if (_pendingScrollIntoViewIndex is var requested && requested >= 0)
        {
            bool above = GetTop(requested) < offsetY;
            bool below = GetTop(requested + 1) > offsetY + viewport.Height;
            if (NeedsScroll(above, below))
            {
                anchor = AnchorAtRequest(viewport, above);
                targetAnchored = true;
            }
        }

        for (int fill = 0; fill < MAX_FILLS; fill++)
        {
            var span = FillAround(anchor, viewport, out bool heightChanged);
            if (heightChanged)
            {
                RecomputeExtent();
            }

            if (_pendingScrollIntoViewIndex >= 0 && !targetAnchored && IsRequestOutOfView(span, viewport, onePx, out bool above))
            {
                anchor = AnchorAtRequest(viewport, above);
                targetAnchored = true;
                continue;
            }

            if (span.Start == 0 && span.End == count && span.Bottom - span.Top <= viewport.Height)
            {
                double restY = _anchor == ItemsAnchor.Bottom ? viewport.Height - (span.Bottom - span.Top) : 0;
                if (Math.Abs(span.Top - restY) < onePx * 0.5)
                {
                    break;
                }

                anchor = new RowAnchor(0, restY);
            }
            else if (span.End == count && span.Bottom < viewport.Height - onePx * 0.5)
            {
                anchor = new RowAnchor(count - 1, viewport.Height - _heights.GetHeight(count - 1));
            }
            else if (span.Start == 0 && span.Top > onePx * 0.5)
            {
                anchor = new RowAnchor(0, 0);
            }
            else
            {
                break;
            }
        }

        // Kept until here: while it is pending, a changing extent does not start following the end instead.
        _pendingScrollIntoViewIndex = -1;
        return anchor;
    }

    private RowAnchor ChooseAnchor(RowViewport viewport, double offsetY, double onePx)
    {
        int count = ItemsSource.Count;
        double maxOffsetY = Math.Max(0, Extent.Height - viewport.Height);
        if (offsetY > 0 && offsetY >= maxOffsetY - onePx && _heights.GetHeight(count - 1) <= 0)
        {
            // The end is an estimate until the last row is measured; the offset asks for the end itself.
            MeasureRow(count - 1, viewport);
            return new RowAnchor(count - 1, viewport.Height - _heights.GetHeight(count - 1));
        }

        double shift = GetAnchorShift();
        double bottom = offsetY + viewport.Height;
        int first = Math.Min(FindIndexByY(offsetY), count - 1);
        int measured = -1;
        for (int index = first; index < count && GetTop(index) < bottom; index++)
        {
            if (_heights.GetHeight(index) <= 0)
            {
                continue;
            }

            // A row already on screen is the one the reader sees move.
            if (_realized.TryGetValue(index, out var element) && !element.IsHeldOutOfView)
            {
                return new RowAnchor(index, GetTop(index) - offsetY + shift);
            }

            if (measured < 0)
            {
                measured = index;
            }
        }

        int anchor = measured >= 0 ? measured : first;
        return new RowAnchor(anchor, GetTop(anchor) - offsetY + shift);
    }

    private RowAnchor AnchorAtRequest(RowViewport viewport, bool above)
    {
        int index = _pendingScrollIntoViewIndex;
        MeasureRow(index, viewport);

        // Following the end shows the end of the last row even when the row is taller than the viewport. Any other
        // request moves the least, which for a taller row is the edge on the far side.
        double height = _heights.GetHeight(index);
        bool showsTop = !_followEndRequest && above == (height <= viewport.Height);
        return new RowAnchor(index, showsTop ? 0 : viewport.Height - height);
    }

    /// <summary>Whether a requested row past the given edges of the viewport has to move; one past both fills it already.</summary>
    private bool NeedsScroll(bool above, bool below) => _followEndRequest ? above || below : above != below;

    private void MeasureRow(int index, RowViewport viewport)
    {
        if (MeasureAndCacheItemHeight(index, viewport.Width, viewport.DpiScale))
        {
            RecomputeExtent();
        }
    }

    private bool IsRequestOutOfView(RowSpan span, RowViewport viewport, double onePx, out bool above)
    {
        int index = _pendingScrollIntoViewIndex;
        if (index < span.Start || index >= span.End)
        {
            above = index < span.Start;
            return true;
        }

        double top = span.Top;
        for (int row = span.Start; row < index; row++)
        {
            top += _heights.GetHeight(row);
        }

        above = top <= -onePx * 0.99;
        return NeedsScroll(above, top + _heights.GetHeight(index) >= viewport.Height + onePx * 0.99);
    }

    /// <summary>
    /// Realizes rows down from the anchor and then up from it until measured heights cover the viewport and
    /// its overscan, and recycles every other row.
    /// </summary>
    private RowSpan FillAround(RowAnchor anchor, RowViewport viewport, out bool heightChanged)
    {
        int count = ItemsSource.Count;
        double overscan = EstimatedItemHeight * 2;
        heightChanged = false;

        // Rows far from the new place are recycled first, so their containers serve the rows realized below.
        // A pixel of slack keeps a row that ends on the limit, which the sums below may still take in.
        double anchorOffset = GetTop(anchor.Index) - anchor.Y;
        double kept = overscan + (viewport.DpiScale > 0 ? 1.0 / viewport.DpiScale : 1.0);
        RecycleOutside(
            FindIndexByY(Math.Max(0, anchorOffset - kept)),
            Math.Min(count, FindIndexByY(anchorOffset + viewport.Height + kept) + 1));

        int end = anchor.Index;
        double bottom = anchor.Y;
        while (end < count && (end == anchor.Index || bottom < viewport.Height + overscan))
        {
            heightChanged |= MeasureAndCacheItemHeight(end, viewport.Width, viewport.DpiScale);
            ArrangeRow(end, bottom, viewport);
            bottom += _heights.GetHeight(end);
            end++;
        }

        int start = anchor.Index;
        double top = anchor.Y;
        while (start > 0 && top > -overscan)
        {
            start--;
            heightChanged |= MeasureAndCacheItemHeight(start, viewport.Width, viewport.DpiScale);
            top -= _heights.GetHeight(start);
            ArrangeRow(start, top, viewport);
        }

        RecycleOutside(start, end);

        // What the Reset held and no visible item took back has left the view.
        ReleaseResetHeld();
        FlushRecycledByIndexToPool();
        return new RowSpan(start, end, top, bottom);
    }

    private void ArrangeRow(int index, double top, RowViewport viewport)
    {
        var itemRect = new Rect(viewport.X, viewport.Y + top, viewport.Width, _heights.GetHeight(index));
        var containerRect = GetContainerRect != null ? GetContainerRect(index, itemRect) : itemRect;
        _realized[index].Arrange(LayoutRounding.RoundRectToPixels(containerRect, viewport.DpiScale));
    }

    private void RecycleOutside(int start, int endExclusive)
    {
        _recycleScratch.Clear();
        foreach (var key in _realized.Keys)
        {
            if (key >= start && key < endExclusive)
            {
                continue;
            }

            if (!IsFocusedSubtree(key))
            {
                _recycleScratch.Add(key);
            }
            else
            {
                // Don't rebind focus-pinned items immediately - it can reset
                // user-interaction state (e.g. ToggleSwitch.IsChecked).
                // Defer rebind + style snap until the item re-enters the visible range.
                (_pendingRebind ??= new()).Add(key);
                _realized[key].IsHeldOutOfView = true;
            }
        }

        for (int i = 0; i < _recycleScratch.Count; i++)
        {
            Recycle(_recycleScratch[i]);
        }
    }

    protected override UIElement? OnHitTest(Point point)
    {
        if (!IsVisible || !IsHitTestVisible || !IsEffectivelyEnabled)
        {
            return null;
        }

        if (!Bounds.Contains(point))
        {
            return null;
        }

        // The last item drawn is on top, so it is asked first.
        var keys = GetSortedKeys();
        for (int ordinal = keys.Length - 1; ordinal >= 0; ordinal--)
        {
            if (_realized[keys[ordinal]] is UIElement ui && ui.HitTest(point) is UIElement hit)
            {
                return hit;
            }
        }

        return this;
    }

    public void RecycleAll()
    {
        _recycleScratch.Clear();
        foreach (var index in _realized.Keys)
        {
            _recycleScratch.Add(index);
        }
        for (int i = 0; i < _recycleScratch.Count; i++)
        {
            Recycle(_recycleScratch[i]);
        }

        ReleaseResetHeld();
    }

    public void HoldRealizedForReset()
    {
        // An index a focus-pinned item waited on means nothing once the items have moved.
        _pendingRebind?.Clear();
        _recycleScratch.Clear();
        foreach (var index in _realized.Keys)
        {
            _recycleScratch.Add(index);
        }

        for (int i = 0; i < _recycleScratch.Count; i++)
        {
            int index = _recycleScratch[i];
            var element = _realized[index];
            if (_resetHeld.TryHold(element))
            {
                _realized.Remove(index);
                // Bound again whatever it shows next: a key says which item, not what the item holds now.
                _itemBindingGenerations.Remove(element);
            }
            else
            {
                Recycle(index);
            }
        }
    }

    private void ReleaseResetHeld()
        => _resetHeld.Release(element => RecycleElement(element, index: null));

    public void VisitRealized(Action<Element> visitor)
    {
        foreach (var key in GetSortedKeys())
        {
            visitor(_realized[key]);
        }
    }

    public bool VisitRealized(Func<Element, bool> visitor)
    {
        if (_realized.Count == 0)
        {
            return true;
        }

        foreach (var key in GetSortedKeys())
        {
            if (!visitor(_realized[key]))
            {
                return false;
            }
        }

        return true;
    }

    public RealizedItems Realized => _realized.Count == 0 ? default : new(_realized, GetSortedKeys());

    public FrameworkElement? GetRealized(int index) => _realized.GetValueOrDefault(index);

    public void VisitRealized(Action<int, FrameworkElement> visitor)
    {
        foreach (var (index, element) in Realized)
            visitor(index, element);
    }

    // Per-instance (not [ThreadStatic]): GetSortedKeys returns a span over this buffer, so a nested
    // presenter must not share it - that would clobber an in-flight span. A presenter is never its
    // own descendant, so same-instance reentrancy cannot occur.
    private List<int>? _sortedKeysBuffer;

    private ReadOnlySpan<int> GetSortedKeys()
    {
        _sortedKeysBuffer ??= new List<int>();
        _sortedKeysBuffer.Clear();

        foreach (var key in _realized.Keys)
        {
            _sortedKeysBuffer.Add(key);
        }

        _sortedKeysBuffer.Sort();
#if NET8_0_OR_GREATER
        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_sortedKeysBuffer);
#else
        return _sortedKeysBuffer.ToArray();
#endif
    }

    public bool TryGetItemIndexAtY(double yContent, out int index)
    {
        int count = ItemsSource.Count;
        if (count <= 0)
        {
            index = -1;
            return false;
        }

        EnsureHeightsCapacity(count);

        double shift = GetAnchorShift();
        if (yContent < shift)
        {
            index = -1;
            return false;
        }

        index = FindIndexByY(yContent - shift);
        return index >= 0 && index < count;
    }

    public bool TryGetItemYRange(int index, out double top, out double bottom)
    {
        top = 0;
        bottom = 0;

        int count = ItemsSource.Count;
        if (count <= 0 || index < 0 || index >= count)
        {
            return false;
        }

        EnsureHeightsCapacity(count);

        // If the container is realized, prefer measuring it with the current viewport width so we can
        // return an accurate range (instead of estimated heights). This is especially important for
        // ScrollIntoView in variable-height mode.
        if (_realized.TryGetValue(index, out var realized))
        {
            double w = Math.Max(0, _viewport.Width);
            if (w > 0 && !double.IsNaN(w) && !double.IsInfinity(w))
            {
                realized.Measure(new Size(w, double.PositiveInfinity));

                var dpiScale = GetDpi() / 96.0;
                double desiredH = Math.Max(0, realized.DesiredSize.Height);
                double alignedH = LayoutRounding.RoundToPixel(desiredH, dpiScale);
                if (alignedH <= 0 || double.IsNaN(alignedH) || double.IsInfinity(alignedH))
                {
                    alignedH = Math.Max(1, LayoutRounding.RoundToPixel(GetEstimatedHeightDip(index), dpiScale));
                }

                if (!HeightsEqual(_heights.GetHeight(index), alignedH))
                {
                    _heights.Set(index, alignedH);
                    RecomputeExtent();
                }
            }
        }

        double h = _heights.GetHeight(index);
        if (h <= 0 || double.IsNaN(h) || double.IsInfinity(h))
        {
            h = Math.Max(0, GetEstimatedHeightDip(index));
        }

        top = GetTop(index) + GetAnchorShift();
        bottom = top + h;
        return true;
    }

    public void RequestScrollIntoView(int index)
    {
        int count = ItemsSource.Count;
        if (count <= 0 || index < 0 || index >= count)
        {
            return;
        }

        _pendingScrollIntoViewIndex = index;
        _followEndRequest = false;
        InvalidateArrange();
    }

    private double GetEstimatedHeightDip(int index)
    {
        var h = _heights.GetHeight(index);
        if (h > 0)
        {
            return h;
        }

        // On whole pixels like the measured heights, so that row tops stay on the pixels the offset is corrected to.
        return GetUnmeasuredHeight();
    }

    private bool MeasureAndCacheItemHeight(int index, double width, double dpiScale)
    {
        var element = GetOrCreate(index, ItemBindingGeneration);

        element.Measure(new Size(Math.Max(0, width), double.PositiveInfinity));

        double desiredH = Math.Max(0, element.DesiredSize.Height);
        double alignedH = LayoutRounding.RoundToPixel(desiredH, dpiScale);
        if (alignedH <= 0 || double.IsNaN(alignedH) || double.IsInfinity(alignedH))
        {
            alignedH = Math.Max(1, LayoutRounding.RoundToPixel(GetEstimatedHeightDip(index), dpiScale));
        }

        if (HeightsEqual(_heights.GetHeight(index), alignedH))
        {
            return false;
        }

        _heights.Set(index, alignedH);
        return true;
    }

    private double GetRunningEstimateOrDefault()
    {
        double raw = _heights.MeasuredCount > 0
            ? _heights.MeasuredSum / _heights.MeasuredCount
            : EstimatedItemHeight;
        double dpiScale = GetDpi() / 96.0;
        if (dpiScale <= 0) dpiScale = 1.0;
        return LayoutRounding.RoundToPixel(raw, dpiScale);
    }

    private double GetTop(int index) => _heights.GetTop(index, GetUnmeasuredHeight());

    private int FindIndexByY(double yContent) => _heights.FindIndex(yContent, GetUnmeasuredHeight());

    /// <summary>The height a row counts for until it is measured.</summary>
    private double GetUnmeasuredHeight() => Math.Max(1, GetRunningEstimateOrDefault());

    private void EnsureHeightsCapacity(int count)
    {
        if (_heights.Count == count)
        {
            return;
        }

        if (_heights.Count < count)
        {
            _heights.Insert(_heights.Count, count - _heights.Count);
        }
        else
        {
            _heights.Remove(count, _heights.Count - count);
        }

        RecomputeExtent();
    }

    /// <summary>
    /// Discards all cached item heights without recycling the realized containers. Call when
    /// an external factor (e.g. column-width change in a tabular host) invalidates previously
    /// measured row heights but the item set and templates are unchanged. The next arrange
    /// re-measures visible items; off-screen items refresh on demand when scrolled in.
    /// </summary>
    public void InvalidateHeights()
    {
        int count = _heights.Count;
        if (count == 0) return;

        _heights.Clear();
        _heights.Insert(0, count);
        RecomputeExtent();
        InvalidateMeasure();
        InvalidateArrange();
    }

    private void ResetHeights()
    {
        _heights.Clear();
        RecomputeExtent();
    }

    private void RecomputeExtent()
    {
        bool wasPinnedToEnd = IsPinnedToEnd();
        double previousShift = GetAnchorShift();

        int count = ItemsSource.Count;
        double width = double.IsNaN(_extentWidth) ? _viewport.Width : _extentWidth;

        double height;
        if (count <= 0)
        {
            height = 0;
        }
        else
        {
            height = _heights.GetTotal(GetUnmeasuredHeight()) + Math.Max(0, count - _heights.Count) * Math.Max(1, EstimatedItemHeight);
        }

        _extent = new Size(Math.Max(0, width), Math.Max(0, height));

        // Following the end is expressed as "bring the last item into view" rather than as offset
        // arithmetic: with estimated heights the computed end is short of the real one, and the
        // scroll-into-view request is the machinery that keeps refining until the target is reached.
        // The target is refreshed while following so a batch of inserts lands on the newest item,
        // and an explicit request clears the flag so it still wins.
        bool explicitRequest = _pendingScrollIntoViewIndex >= 0 && !_followEndRequest;
        if (!explicitRequest && (wasPinnedToEnd || (_followEndRequest && _pendingScrollIntoViewIndex >= 0)) && ItemsSource.Count > 0)
        {
            RequestScrollIntoView(ItemsSource.Count - 1);
            _followEndRequest = true;
        }

        // Heights are refined during arrange, after the layout loop already placed items using the
        // previous shift. A changed shift therefore needs another arrange pass; the offset-correction
        // path cannot cover it, because a bottom-anchored short list keeps its offset pinned at zero.
        double dpiScale = GetDpi() / 96.0;
        double onePixelDip = dpiScale > 0 ? 1.0 / dpiScale : 1.0;
        if (Math.Abs(GetAnchorShift() - previousShift) >= onePixelDip * 0.99)
        {
            // This also runs inside the arrange pass, which clears an arrange request when it ends; a measured
            // element is arranged again, so the measure request carries it.
            InvalidateMeasure();
        }
    }

    private FrameworkElement CreateItemContainer() => _contexts.Build(ItemTemplate);

    private void BindItemContainer(FrameworkElement element, int index)
        => _contexts.Bind(element, ItemTemplate, ItemsSource.GetItem(index), index, ResetHeldContainers.KeyAt(ItemsSource, index));

    private void UnbindItemContainer(FrameworkElement element) => _contexts.Unbind(element);

    private FrameworkElement GetOrCreate(int index, uint itemBindingGeneration)
    {
        if (_realized.TryGetValue(index, out var existing))
        {
            existing.IsHeldOutOfView = false;

            // Also rebind if the item was focus-pinned and missed a prior rebind pass.
            bool pending = _pendingRebind != null && _pendingRebind.Remove(index);
            bool generationMismatch = !_itemBindingGenerations.TryGetValue(existing, out var boundGeneration)
                || boundGeneration != itemBindingGeneration;
            if (generationMismatch || pending)
            {
                BindItemContainer(existing, index);
                _itemBindingGenerations[existing] = itemBindingGeneration;
                _resetHeld.NoteBound(existing, ResetHeldContainers.KeyAt(ItemsSource, index));
            }

            // When a focus-pinned item re-enters the visible range after being off-screen,
            // its cached VisualState may be stale (e.g. still has Focused/Active flags).
            // Force snap so the next Render applies the correct style immediately.
            if (pending)
            {
                ForceStyleSnapSubtree(existing);
            }

            return existing;
        }

        object? key = ResetHeldContainers.KeyAt(ItemsSource, index);
        FrameworkElement element;
        if (!_resetHeld.IsEmpty && _resetHeld.TryTake(key, out var held))
        {
            // Still attached from before the Reset: it keeps its place in the tree and what it recorded.
            element = held;
        }
        else if (_recycledByIndex.Remove(index, out var recycled))
        {
            element = recycled;
        }
        else
        {
            element = _pool.Count > 0 ? _pool.Pop() : CreateItemContainer();
        }

        element.Parent = this;
        element.IsVisible = true;
        BindItemContainer(element, index);
        _itemBindingGenerations[element] = itemBindingGeneration;
        _resetHeld.NoteBound(element, key);
        _realized[index] = element;
        TryRestoreDeferredFocus(element, index);
        return element;
    }

    private static void ForceStyleSnapSubtree(FrameworkElement container)
    {
        VisualTree.Visit(container, static element =>
        {
            if (element is FrameworkElement frameworkElement)
            {
                frameworkElement.ForceStyleSnap();
            }
        });
    }

    private bool IsFocusedSubtree(int index)
    {
        if (!_realized.TryGetValue(index, out var element) || element is not UIElement uiElement)
        {
            return false;
        }

        if (FindVisualRoot() is not Window window)
        {
            return false;
        }

        var focused = window.FocusManager.FocusedElement;
        return focused != null && VisualTree.IsInSubtreeOf(focused, uiElement);
    }

    private void Recycle(int index)
    {
        if (!_realized.Remove(index, out var element))
        {
            return;
        }

        RecycleElement(element, index);
    }

    /// <summary>
    /// Unbinds and detaches a container no longer realized. Focus inside it moves to this presenter; it
    /// comes back when <paramref name="index"/> is realized again, and not at all without an index.
    /// </summary>
    private void RecycleElement(FrameworkElement element, int? index)
    {
        if (element is UIElement uiElement && FindVisualRoot() is Window window)
        {
            var focused = window.FocusManager.FocusedElement;
            if (focused != null && VisualTree.IsInSubtreeOf(focused, uiElement))
            {
                _deferredFocusedElement = focused;
                _deferredFocusedIndex = index;

                if (Focusable && IsEffectivelyEnabled && IsVisible)
                {
                    _deferredFocusOwner = this;
                    window.FocusManager.SetFocus(this);
                }
                else
                {
                    _deferredFocusOwner = null;
                    window.FocusManager.ClearFocus();
                }
            }
        }

        UnbindItemContainer(element);
        _itemBindingGenerations.Remove(element);
        _resetHeld.Forget(element);
        element.IsHeldOutOfView = false;
        element.Parent = null;

        if (index is not int recycledIndex || !_recycledByIndex.TryAdd(recycledIndex, element))
        {
            _pool.Push(element);
        }
    }

    private void FlushRecycledByIndexToPool()
    {
        if (_recycledByIndex.Count == 0)
        {
            return;
        }

        foreach (var element in _recycledByIndex.Values)
        {
            _pool.Push(element);
        }

        _recycledByIndex.Clear();
    }

    private void RemapRealizedIndicesAfterInsert(int insertIndex, int count)
    {
        if (count <= 0)
        {
            return;
        }

        if (_deferredFocusedIndex is int deferredIndex && deferredIndex >= insertIndex)
        {
            _deferredFocusedIndex = deferredIndex + count;
        }

        if (_realized.Count > 0)
        {
            RemapDictionaryAfterInsert(_realized, insertIndex, count);
        }

        if (_recycledByIndex.Count > 0)
        {
            RemapDictionaryAfterInsert(_recycledByIndex, insertIndex, count);
        }
    }

    // Remaps dictionary keys in place using the reused _remapScratch pair list, avoiding a
    // replacement dictionary allocation per mutation. Keys can't be shifted while enumerating
    // the same dictionary, so entries are copied out to the scratch list first.
    private void RemapDictionaryAfterInsert(Dictionary<int, FrameworkElement> dictionary, int insertIndex, int count)
    {
        _remapScratch.Clear();
        foreach (var (index, element) in dictionary)
        {
            _remapScratch.Add((index, element));
        }

        dictionary.Clear();
        for (int i = 0; i < _remapScratch.Count; i++)
        {
            var (oldIndex, element) = _remapScratch[i];
            int newIndex = oldIndex >= insertIndex ? oldIndex + count : oldIndex;
            dictionary[newIndex] = element;
        }
    }

    private void RemapRealizedIndicesAfterRemove(int removeIndex, int removeCount)
    {
        if (removeCount <= 0)
        {
            return;
        }

        int removeEndExclusive = removeIndex + removeCount;

        if (_deferredFocusedIndex is int deferredIndex)
        {
            if (deferredIndex >= removeEndExclusive)
            {
                _deferredFocusedIndex = deferredIndex - removeCount;
            }
            else if (deferredIndex >= removeIndex)
            {
                _deferredFocusedIndex = null;
                _deferredFocusedElement = null;
                _deferredFocusOwner = null;
            }
        }

        // Recycle realized items that were removed.
        _recycleScratch.Clear();
        foreach (var index in _realized.Keys)
        {
            if (index >= removeIndex && index < removeEndExclusive)
            {
                _recycleScratch.Add(index);
            }
        }
        for (int i = 0; i < _recycleScratch.Count; i++)
        {
            Recycle(_recycleScratch[i]);
        }

        if (_realized.Count > 0)
        {
            RemapDictionaryAfterRemove(_realized, removeEndExclusive, removeCount);
        }

        if (_recycledByIndex.Count > 0)
        {
            // Any recycled-by-index in the removed range is no longer meaningful; return to pool.
            _recycleScratch.Clear();
            foreach (var index in _recycledByIndex.Keys)
            {
                if (index >= removeIndex && index < removeEndExclusive)
                {
                    _recycleScratch.Add(index);
                }
            }
            for (int i = 0; i < _recycleScratch.Count; i++)
            {
                int idx = _recycleScratch[i];
                if (_recycledByIndex.Remove(idx, out var element))
                {
                    _pool.Push(element);
                }
            }

            if (_recycledByIndex.Count > 0)
            {
                RemapDictionaryAfterRemove(_recycledByIndex, removeEndExclusive, removeCount);
            }
        }
    }

    private void RemapDictionaryAfterRemove(Dictionary<int, FrameworkElement> dictionary, int removeEndExclusive, int removeCount)
    {
        _remapScratch.Clear();
        foreach (var (index, element) in dictionary)
        {
            _remapScratch.Add((index, element));
        }

        dictionary.Clear();
        for (int i = 0; i < _remapScratch.Count; i++)
        {
            var (oldIndex, element) = _remapScratch[i];
            int newIndex = oldIndex >= removeEndExclusive ? oldIndex - removeCount : oldIndex;
            dictionary[newIndex] = element;
        }
    }

    private void TryRestoreDeferredFocus(FrameworkElement container, int index)
    {
        if (_deferredFocusedIndex != index)
        {
            return;
        }

        var deferred = _deferredFocusedElement;
        if (deferred == null)
        {
            return;
        }

        if (FindVisualRoot() is not Window window)
        {
            return;
        }

        if (_deferredFocusOwner != null)
        {
            if (!ReferenceEquals(window.FocusManager.FocusedElement, _deferredFocusOwner))
            {
                ClearDeferredFocus();
                return;
            }
        }
        else
        {
            if (window.FocusManager.FocusedElement != null)
            {
                ClearDeferredFocus();
                return;
            }
        }

        if (container is not Element root || !VisualTree.IsInSubtreeOf(deferred, root))
        {
            ClearDeferredFocus();
            return;
        }

        if (!deferred.Focusable || !deferred.IsEffectivelyEnabled || !deferred.IsVisible)
        {
            ClearDeferredFocus();
            return;
        }

        window.FocusManager.SetFocus(deferred);
        ClearDeferredFocus();
    }

    private void ClearDeferredFocus()
    {
        _deferredFocusedElement = null;
        _deferredFocusOwner = null;
        _deferredFocusedIndex = null;
    }

    private void RequestOffsetCorrection(Point correctedOffset)
    {
        _isRequestingOffsetCorrection = true;
        try
        {
            OffsetCorrectionRequested?.Invoke(correctedOffset);

            // Keep the presenter's local offset in sync with the value we just pushed
            // to the host. Subsequent operations within the same synchronous dispatch
            // (e.g. a burst of INCC events from collection mutation) compute anchors
            // against this offset; without this update they all see the pre-correction
            // value and produce the same correction delta every iteration, so 20 inserts
            // collapse to a single 70px shift instead of accumulating 20 × 70px.
            // The next external SetOffset (driven by ScrollViewer arrange) will reconcile
            // any host-side clamping.
            _offset = correctedOffset;
        }
        finally
        {
            _isRequestingOffsetCorrection = false;
        }
    }

    private void OnItemsChanged(ItemsChange change)
    {
        // Keep height cache aligned with indices so prepend/append doesn't destroy scroll anchor.
        // IMPORTANT: ItemsSource.Count is already the NEW count when this callback runs, so we must
        // capture the anchor using the OLD count/_heights BEFORE changing the cache.
        int newCount = ItemsSource.Count;
        int heightsCount = _heights.Count;

        int oldCountForAnchor = change.Kind switch
        {
            ItemsChangeKind.Add => Math.Max(0, newCount - Math.Max(0, change.Count)),
            ItemsChangeKind.Remove => newCount + Math.Max(0, change.Count),
            _ => newCount
        };

        // Cap to the cache we actually have. If we're out of sync, fall back to a reset.
        if (oldCountForAnchor > heightsCount)
        {
            ResetHeights();
            HoldRealizedForReset();
            EnsureHeightsCapacity(newCount);
            InvalidateMeasure();
            InvalidateVisual();
            return;
        }

        var dpiScale = GetDpi() / 96.0;
        double alignedOffsetY = LayoutRounding.RoundToPixel(_offset.Y, dpiScale);

        int anchorIndex = Math.Min(FindIndexByY(alignedOffsetY), oldCountForAnchor);

        bool requestAnchorCorrection = false;
        double correctionDelta = 0;

        switch (change.Kind)
        {
            case ItemsChangeKind.Reset:
                ResetHeights();
                HoldRealizedForReset();
                break;

            case ItemsChangeKind.Add:
                if (change.Count > 0)
                {
                    int insertIndex = Math.Clamp(change.Index, 0, _heights.Count);
                    _heights.Insert(insertIndex, change.Count);
                    RemapRealizedIndicesAfterInsert(insertIndex, change.Count);

                    if (insertIndex <= anchorIndex)
                    {
                        requestAnchorCorrection = true;
                        // New items haven't been measured; use the running mean over already-measured
                        // items rather than a fixed default. Refined later by measurement-based anchor correction.
                        correctionDelta = change.Count * Math.Max(1, GetRunningEstimateOrDefault());
                    }
                }
                break;

            case ItemsChangeKind.Remove:
                if (change.Count > 0 && _heights.Count > 0)
                {
                    int removeIndex = Math.Clamp(change.Index, 0, _heights.Count);
                    int removeCount = Math.Min(change.Count, _heights.Count - removeIndex);
                    if (removeCount > 0)
                    {
                        if (removeIndex < anchorIndex)
                        {
                            requestAnchorCorrection = true;

                            int affected = Math.Min(removeCount, anchorIndex - removeIndex);
                            correctionDelta = GetTop(removeIndex) - GetTop(removeIndex + affected);
                        }

                        _heights.Remove(removeIndex, removeCount);
                        RemapRealizedIndicesAfterRemove(removeIndex, removeCount);
                    }
                }
                break;

            case ItemsChangeKind.Replace:
                if (change.Count > 0)
                {
                    int start = Math.Clamp(change.Index, 0, _heights.Count);
                    int c = Math.Min(change.Count, _heights.Count - start);
                    _heights.Remove(start, c);
                    _heights.Insert(start, c);

                    // Rebind realized containers in the replaced range once (no per-frame rebinding).
                    for (int i = 0; i < c; i++)
                    {
                        int index = start + i;
                        if (_realized.TryGetValue(index, out var element))
                        {
                            BindItemContainer(element, index);
                            _itemBindingGenerations[element] = ItemBindingGeneration;
                        }
                    }
                }
                break;

            case ItemsChangeKind.Move:
                // Heights are measured again; the containers follow their items by key.
                ResetHeights();
                HoldRealizedForReset();
                break;
        }

        // Normalize cache size to the new count.
        EnsureHeightsCapacity(newCount);
        RecomputeExtent();

        if (requestAnchorCorrection && !_isRequestingOffsetCorrection)
        {
            // Best-effort correction using estimates; refined later by measurement-based anchor correction.
            double quantizedDelta = LayoutRounding.RoundToPixel(correctionDelta, dpiScale);
            double desiredOffsetY = _offset.Y + quantizedDelta;
            double clamped = Math.Clamp(desiredOffsetY, 0, Math.Max(0, Extent.Height - _viewport.Height));
            if (Math.Abs(clamped - _offset.Y) > (1.0 / dpiScale) * 0.5)
            {
                RequestOffsetCorrection(new Point(_offset.X, clamped));
            }
        }

        InvalidateMeasure();
        InvalidateVisual();
    }

    private static bool HeightsEqual(double a, double b)
    {
        if (a <= 0 && b <= 0)
        {
            return true;
        }

        return a.Equals(b);
    }

    protected override void OnDispose()
    {
        if (!_itemsSource.IsSharedEmpty()) _itemsSource.Changed -= OnItemsChanged;
        RecycleAll();
        _pool.Clear();
        _recycledByIndex.Clear();
        ClearDeferredFocus();
        base.OnDispose();
    }
}
