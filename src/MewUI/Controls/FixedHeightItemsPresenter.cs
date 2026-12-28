namespace Aprillz.MewUI.Controls;

/// <summary>
/// Fixed-height virtualizing items presenter intended to be hosted by a scroll owner
/// (e.g. <see cref="ScrollViewer"/>) via <see cref="IScrollContent"/>.
/// </summary>
internal sealed class FixedHeightItemsPresenter : Control, IItemsPresenter
{
    private readonly TemplatedItemsHost _itemsHost;

    private Size _viewport;
    private Point _offset;
    private Size _extent;
    private double _extentWidth = double.NaN;

    // The widest row realized since the last reset. It only grows, so the list does not change width back and forth
    // as rows come and go.
    private double _rowsWidth;
    private double _rowWidthConstraint = double.PositiveInfinity;
    private bool _realizesRowsInMeasure = true;
    private double _itemRadius;
    private int _pendingScrollIntoViewIndex = -1;
    private ItemsAnchor _anchor;
    private bool _followEndRequest;

    // The offset the last scroll-into-view correction asked the owner for, so the echo of that
    // request can be told apart from a move the user made. NaN when no correction is outstanding.
    private double _requestedCorrectionOffsetY = double.NaN;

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

            RecycleAll();
            _itemsSource = value;
            if (!_itemsSource.IsSharedEmpty()) _itemsSource.Changed += OnItemsChanged;

            ResetRowsWidth();
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    private IItemsView _itemsSource = ItemsView.Empty;

    public IDataTemplate ItemTemplate
    {
        get => _itemsHost.ItemTemplate;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _itemsHost.ItemTemplate = value;
            ResetRowsWidth();
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    public double ItemHeight
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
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

    public double ItemRadius
    {
        get => _itemRadius;
        set
        {
            if (Set(ref _itemRadius, value))
            {
                InvalidateVisual();
            }
        }
    }

    public Func<int, Rect, Rect>? GetContainerRect { get; set; }

    public uint ItemBindingGeneration { get; set; }

    public double ItemHeightHint
    {
        get => ItemHeight;
        set => ItemHeight = value;
    }

    public bool UseHorizontalExtentForLayout
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                ResetRowsWidth();
            }
        }
    }

    /// <summary>
    /// Whether the extent is as wide as the widest row realized so far, in place of <see cref="ExtentWidth"/>.
    /// </summary>
    public bool SizesToRows
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                ResetRowsWidth();
            }
        }
    }

    /// <summary>Forgets how wide the rows seen so far were; the next measure works it out from the rows in view.</summary>
    public void ResetRowsWidth()
    {
        if (!SizesToRows)
        {
            return;
        }

        _rowsWidth = 0;
        _realizesRowsInMeasure = true;
        _itemsHost.ForgetWidths();
        InvalidateMeasure();
    }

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

    public double PreferredViewportHeight
    {
        get
        {
            int count = ItemsSource.Count;
            double h = GetPixelAlignedItemHeight();
            return count == 0 || h <= 0 ? 0 : Math.Min(count * h, h * 12);
        }
    }

    public bool FillsAvailableWidth => false;

    public double MeasureItemsHeight(double viewportWidth, double limit) => ItemsSource.Count * GetPixelAlignedItemHeight();

    public event Action<Point>? OffsetCorrectionRequested;

    public void RecycleAll() => _itemsHost.RecycleAll();

    public void HoldRealizedForReset() => _itemsHost.HoldRealizedForReset();

    public void VisitRealized(Action<Element> visitor) => _itemsHost.VisitRealized(visitor);

    public bool VisitRealized(Func<Element, bool> visitor) => _itemsHost.VisitRealized(visitor);

    public RealizedItems Realized => _itemsHost.Realized;

    public FrameworkElement? GetRealized(int index) => _itemsHost.GetRealized(index);

    public void VisitRealized(Action<int, FrameworkElement> visitor) => _itemsHost.VisitRealized(visitor);

    public FixedHeightItemsPresenter()
    {
        _itemsHost = new TemplatedItemsHost(
            owner: this,
            getItem: i => ItemsSource.GetItem(i),
            getKey: index => ResetHeldContainers.KeyAt(ItemsSource, index),
            invalidateMeasureAndVisual: () =>
            {
                InvalidateMeasure();
                InvalidateVisual();
            },
            template: DefaultItemTemplates.IndexPlaceholder);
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
        // The scroll owner clamps against its own metrics; be defensive anyway.
        var clamped = new Point(
            Math.Clamp(offset.X, 0, Math.Max(0, Extent.Width - _viewport.Width)),
            Math.Clamp(offset.Y, 0, Math.Max(0, Extent.Height - _viewport.Height)));

        if (_offset == clamped)
        {
            return;
        }

        CancelEndFollowIfMovedAway(clamped.Y);
        CancelScrollIntoViewIfMovedAway(clamped.Y);
        _offset = clamped;
        InvalidateArrange();
    }

    /// <summary>
    /// Drops a pending scroll-into-view once the owner reports an offset the presenter did not ask
    /// for: the user scrolled, and honouring the older request would snap the list away from them.
    /// </summary>
    private void CancelScrollIntoViewIfMovedAway(double offsetY)
    {
        if (_pendingScrollIntoViewIndex < 0)
        {
            return;
        }

        double dpiScale = GetDpi() / 96.0;
        double onePixelDip = dpiScale > 0 ? 1.0 / dpiScale : 1.0;
        if (!double.IsNaN(_requestedCorrectionOffsetY) &&
            Math.Abs(offsetY - _requestedCorrectionOffsetY) < onePixelDip)
        {
            // The owner is echoing back the correction this presenter asked for.
            return;
        }

        _pendingScrollIntoViewIndex = -1;
        _requestedCorrectionOffsetY = double.NaN;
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
        return _itemsHost.VisitChildren(visitor);
    }

    protected override Size MeasureContent(Size availableSize)
    {
        // We are scroll-driven; desired size is the viewport slot.
        // Extent is reported via IScrollContent.Extent.
        if (SizesToRows)
        {
            MeasureRowsWidth(availableSize);
        }

        RecomputeExtent();
        return new Size(
            Math.Max(0, availableSize.Width),
            Math.Max(0, availableSize.Height));
    }

    private void MeasureRowsWidth(Size availableSize)
    {
        int count = ItemsSource.Count;
        double itemHeight = GetPixelAlignedItemHeight();
        if (count == 0 || itemHeight <= 0)
        {
            return;
        }

        // Rows that can scroll sideways take the width they ask for; the others get the width there is.
        _rowWidthConstraint = UseHorizontalExtentForLayout ? double.PositiveInfinity : Math.Max(0, availableSize.Width);
        if (_realizesRowsInMeasure)
        {
            // Only what the list asks to show: arrange realizes the rest of a taller viewport, and one that is wider
            // widens the extent then.
            _realizesRowsInMeasure = false;
            double height = Math.Max(itemHeight, Math.Min(availableSize.Height, PreferredViewportHeight));
            double offset = Math.Clamp(_offset.Y, 0, Math.Max(0, count * itemHeight - height));
            ItemsViewportMath.ComputeVisibleRange(count, itemHeight, height, 0, offset, out int first, out int lastExclusive, out _, out _);
            _itemsHost.Realize(first, lastExclusive, ItemBindingGeneration);
        }

        _rowsWidth = Math.Max(_rowsWidth, _itemsHost.MeasureNewWidths(count, _rowWidthConstraint, itemHeight, ItemBindingGeneration));
    }

    /// <summary>Realizes the rows about to be placed and widens the extent when one of them is wider than any before.</summary>
    private void WidenToRows(int first, int lastExclusive, double itemHeight)
    {
        // Rows that left the view go first, so their containers serve the rows that came into it.
        _itemsHost.RecycleOutside(first, lastExclusive);
        _itemsHost.Realize(first, lastExclusive, ItemBindingGeneration);
        double width = _itemsHost.MeasureNewWidths(ItemsSource.Count, _rowWidthConstraint, itemHeight, ItemBindingGeneration);
        if (width > _rowsWidth)
        {
            _rowsWidth = width;
            RecomputeExtent();
            InvalidateMeasure();
        }
    }

    protected override void ArrangeContent(Rect bounds)
    {
        if (ItemsSource.Count == 0)
        {
            // Containers left over from the previous items would otherwise keep their old place and be drawn.
            _itemsHost.RecycleAll();
            return;
        }

        double alignedItemHeight = GetPixelAlignedItemHeight();
        if (alignedItemHeight <= 0 || _viewport.Height <= 0)
        {
            _itemsHost.RecycleAll();
            return;
        }

        var dpiScale = GetDpi() / 96.0;
        var contentBounds = LayoutRounding.SnapViewportRectToPixels(bounds, dpiScale);

        double alignedOffsetY = LayoutRounding.RoundToPixel(_offset.Y, dpiScale);
        double alignedOffsetX = LayoutRounding.RoundToPixel(_offset.X, dpiScale);

        if (_pendingScrollIntoViewIndex >= 0)
        {
            double viewportH = _viewport.Height;
            double top = _pendingScrollIntoViewIndex * alignedItemHeight;
            double bottom = top + alignedItemHeight;

            // Following the end shows the end of the last row even when the row is taller than the viewport.
            double desiredOffsetY = _followEndRequest
                ? bottom - viewportH
                : ItemsViewportMath.ComputeOffsetToBringIntoView(top, bottom - top, viewportH, alignedOffsetY);
            desiredOffsetY = Math.Clamp(desiredOffsetY, 0, Math.Max(0, Extent.Height - viewportH));
            double onePx = dpiScale > 0 ? 1.0 / dpiScale : 1.0;
            if (Math.Abs(desiredOffsetY - alignedOffsetY) >= onePx * 0.99)
            {
                alignedOffsetY = desiredOffsetY;
                _requestedCorrectionOffsetY = desiredOffsetY;
                OffsetCorrectionRequested?.Invoke(new Point(_offset.X, desiredOffsetY));
                InvalidateMeasure();
            }
            else
            {
                _pendingScrollIntoViewIndex = -1;
                _requestedCorrectionOffsetY = double.NaN;
            }
        }

        ItemsViewportMath.ComputeVisibleRange(
            ItemsSource.Count,
            alignedItemHeight,
            contentBounds.Height,
            contentBounds.Y,
            alignedOffsetY,
            out int first,
            out int lastExclusive,
            out double yStart,
            out _);

        if (SizesToRows && lastExclusive > first)
        {
            WidenToRows(first, lastExclusive, alignedItemHeight);
        }

        double layoutWidth = UseHorizontalExtentForLayout
            ? Math.Max(contentBounds.Width, Extent.Width)
            : contentBounds.Width;

        var scrollContentBounds = new Rect(
            contentBounds.X - alignedOffsetX,
            contentBounds.Y,
            layoutWidth,
            contentBounds.Height);

        _itemsHost.Layout = new TemplatedItemsHost.ItemsRangeLayout
        {
            ContentBounds = scrollContentBounds,
            First = first,
            LastExclusive = lastExclusive,
            ItemHeight = alignedItemHeight,
            YStart = LayoutRounding.RoundToPixel(yStart + GetAnchorShift(), dpiScale),
            ItemRadius = ItemRadius,
            ItemBindingGeneration = ItemBindingGeneration,
        };

        _itemsHost.Options = new TemplatedItemsHost.ItemsRangeOptions
        {
            GetContainerRect = GetContainerRect,
        };

        _itemsHost.Arrange();
    }

    protected override UIElement? OnHitTest(Point point)
    {
        if (!IsVisible || !IsHitTestVisible || !IsEffectivelyEnabled)
        {
            return null;
        }

        // We are arranged in window coordinates by the scroll owner.
        // Prevent "ghost" hits outside the visible (clipped) viewport.
        if (!Bounds.Contains(point))
        {
            return null;
        }

        UIElement? hit = null;
        _itemsHost.VisitRealized(element =>
        {
            if (hit != null)
            {
                return;
            }

            if (element is UIElement ui)
            {
                hit = ui.HitTest(point);
            }
        });

        return hit ?? this;
    }

    private void RecomputeExtent()
    {
        bool wasPinnedToEnd = IsPinnedToEnd();

        double itemHeight = GetPixelAlignedItemHeight();
        double height = ItemsSource.Count == 0 || itemHeight <= 0 ? 0 : ItemsSource.Count * itemHeight;

        double width = SizesToRows ? _rowsWidth : double.IsNaN(_extentWidth) ? _viewport.Width : _extentWidth;
        _extent = new Size(Math.Max(0, width), Math.Max(0, height));

        // Following the end is expressed as "bring the last item into view" so it reuses the request
        // the owner already uses. The target is refreshed while following so a batch of inserts lands
        // on the newest item, and an explicit request clears the flag so it still wins.
        bool explicitRequest = _pendingScrollIntoViewIndex >= 0 && !_followEndRequest;
        if (!explicitRequest && (wasPinnedToEnd || (_followEndRequest && _pendingScrollIntoViewIndex >= 0)) && ItemsSource.Count > 0)
        {
            RequestScrollIntoView(ItemsSource.Count - 1);
            _followEndRequest = true;
        }
    }

    /// <summary>Whether the view currently rests at the end, so a growing extent should follow it.</summary>
    private bool IsPinnedToEnd()
    {
        // Without a real viewport there is no end to be pinned to.
        if (Anchor != ItemsAnchor.Bottom || !double.IsFinite(_viewport.Height))
        {
            return false;
        }

        double maxOffsetY = Math.Max(0, _extent.Height - _viewport.Height);
        return _offset.Y >= maxOffsetY - GetOnePixelDip();
    }

    private double GetOnePixelDip()
    {
        double dpiScale = GetDpi() / 96.0;
        return dpiScale > 0 ? 1.0 / dpiScale : 1.0;
    }

    /// <summary>
    /// How far the content block is pushed down so it rests against the anchored edge.
    /// Non-zero only for a bottom anchor whose content is shorter than the viewport, which is
    /// exactly when scrolling is impossible, so scroll math is unaffected.
    /// </summary>
    private double GetAnchorShift()
    {
        if (Anchor != ItemsAnchor.Bottom)
        {
            return 0;
        }

        return Math.Max(0, _viewport.Height - _extent.Height);
    }

    private void OnItemsChanged(ItemsChange change)
    {
        if (change.Kind is ItemsChangeKind.Add or ItemsChangeKind.Move)
        {
            // Every row seen so far is still there, so the list does not get narrower.
            _realizesRowsInMeasure = true;
        }
        else
        {
            ResetRowsWidth();
        }

        RecomputeExtent();
        InvalidateMeasure();
        InvalidateVisual();
    }

    public bool TryGetItemIndexAtY(double yContent, out int index)
    {
        index = -1;

        int count = ItemsSource.Count;
        if (count <= 0)
        {
            return false;
        }

        double itemHeight = GetPixelAlignedItemHeight();
        if (itemHeight <= 0)
        {
            return false;
        }

        int i = (int)Math.Floor((yContent - GetAnchorShift()) / itemHeight);
        if (i < 0 || i >= count)
        {
            return false;
        }

        index = i;
        return true;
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

        double itemHeight = GetPixelAlignedItemHeight();
        if (itemHeight <= 0)
        {
            return false;
        }

        top = index * itemHeight + GetAnchorShift();
        bottom = top + itemHeight;
        return true;
    }

    // Must match the pixel-aligned height used in ArrangeContent so hit-test
    // and ScrollIntoView stay consistent with the visual layout (esp. at 125% DPI,
    // where 26 DIP rounds to 26.4 DIP per item).
    private double GetPixelAlignedItemHeight() => ItemsViewportMath.AlignItemSize(ItemHeight, GetDpi() / 96.0);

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

    protected override void OnDpiChanged(uint oldDpi, uint newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        ResetRowsWidth();
    }

    protected override void OnDispose()
    {
        if (!_itemsSource.IsSharedEmpty()) _itemsSource.Changed -= OnItemsChanged;
        _itemsHost.Dispose();
        base.OnDispose();
    }
}
