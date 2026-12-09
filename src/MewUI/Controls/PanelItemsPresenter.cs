namespace Aprillz.MewUI.Controls;

/// <summary>Realizes every item into the children of a panel that does not virtualize.</summary>
internal sealed class PanelItemsPresenter : FrameworkElement, IItemsPresenter, IVisualTreeHost
{
    private readonly List<FrameworkElement> _containers = [];
    private readonly TemplateContextTable _contexts = new();
    private readonly ResetHeldContainers _resetHeld = new();
    private readonly Dictionary<FrameworkElement, (int Index, uint Generation)> _bound = [];
    private IItemsView _itemsSource = ItemsView.Empty;
    private IDataTemplate _itemTemplate = DefaultItemTemplates.IndexPlaceholder;
    private Size _viewport;
    private Point _offset;
    private int _pendingScrollIntoView = -1;

    internal PanelItemsPresenter(Panel panel)
    {
        Panel = panel;
        panel.Parent = this;
        _itemsSource.Changed += OnItemsChanged;
    }

    internal Panel Panel { get; }

    public IItemsView ItemsSource
    {
        get => _itemsSource;
        set
        {
            if (ReferenceEquals(_itemsSource, value))
            {
                return;
            }

            _itemsSource.Changed -= OnItemsChanged;
            _itemsSource = value;
            value.Changed += OnItemsChanged;
            RecycleAll();
            InvalidateMeasure();
        }
    }

    public IDataTemplate ItemTemplate
    {
        get => _itemTemplate;
        set
        {
            if (ReferenceEquals(_itemTemplate, value))
            {
                return;
            }

            RecycleAll();
            _itemTemplate = value;
            InvalidateMeasure();
        }
    }

    public Func<int, Rect, Rect>? GetContainerRect { get; set; }

    public double ExtentWidth { get; set; }

    public double ItemRadius { get; set; }

    public uint ItemBindingGeneration { get; set; }

    public ItemsAnchor Anchor { get; set; }

    public double ItemHeightHint { get; set; } = 28;

    public bool UseHorizontalExtentForLayout { get; set; }

    public double PreferredViewportHeight => Panel.DesiredSize.Height;

    public bool FillsAvailableWidth => false;

    public double MeasureItemsHeight(double viewportWidth, double limit)
    {
        SyncContainers();
        Panel.Measure(new Size(viewportWidth, double.PositiveInfinity));
        return Panel.DesiredSize.Height;
    }

    public event Action<Point>? OffsetCorrectionRequested;

    public Size Extent => Panel.DesiredSize;

    public void SetViewport(Size viewport)
    {
        if (_viewport != viewport)
        {
            _viewport = viewport;
            InvalidateArrange();
        }
    }

    public void SetOffset(Point offset)
    {
        var clamped = new Point(
            Math.Clamp(offset.X, 0, Math.Max(0, Extent.Width - _viewport.Width)),
            Math.Clamp(offset.Y, 0, Math.Max(0, Extent.Height - _viewport.Height)));
        if (_offset != clamped)
        {
            _offset = clamped;
            InvalidateArrange();
        }
    }

    protected override Size MeasureContent(Size availableSize)
    {
        SyncContainers();
        Panel.Measure(ScrollConstraint(availableSize));
        return Panel.DesiredSize;
    }

    /// <summary>The axes the surrounding scroll viewer scrolls are unbounded; the other ones keep the viewport.</summary>
    private Size ScrollConstraint(Size availableSize)
    {
        var scrollViewer = Parent as ScrollViewer;
        bool scrollsHorizontally = scrollViewer != null && scrollViewer.HorizontalScroll != ScrollMode.Disabled;
        bool scrollsVertically = scrollViewer == null || scrollViewer.VerticalScroll != ScrollMode.Disabled;
        return new Size(
            scrollsHorizontally ? double.PositiveInfinity : availableSize.Width,
            scrollsVertically ? double.PositiveInfinity : availableSize.Height);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        var desired = Panel.DesiredSize;
        Panel.Arrange(new Rect(
            bounds.X - _offset.X,
            bounds.Y - _offset.Y,
            Math.Max(bounds.Width, desired.Width),
            Math.Max(bounds.Height, desired.Height)));

        if (_pendingScrollIntoView >= 0)
        {
            int index = _pendingScrollIntoView;
            _pendingScrollIntoView = -1;
            BringIntoView(index);
        }
    }

    private void BringIntoView(int index)
    {
        if (!TryGetItemYRange(index, out double top, out double bottom))
        {
            return;
        }

        double target = _offset.Y;
        if (top < target)
        {
            target = top;
        }
        else if (bottom > target + _viewport.Height)
        {
            target = bottom - _viewport.Height;
        }

        if (target != _offset.Y)
        {
            OffsetCorrectionRequested?.Invoke(new Point(_offset.X, target));
        }
    }

    protected override UIElement? OnHitTest(Point point)
        => IsVisible && IsHitTestVisible && IsEffectivelyEnabled ? Panel.HitTest(point) : null;

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor) => visitor(Panel);

    private void OnItemsChanged(ItemsChange change)
    {
        // The containers of items that stay keep them, so what the user is doing in one is not disturbed.
        switch (change.Kind)
        {
            case not ItemsChangeKind.Reset when !_resetHeld.IsEmpty:
                break;
            case ItemsChangeKind.Add when change.Index <= _containers.Count && _containers.Count == _itemsSource.Count - change.Count:
                for (int added = 0; added < change.Count; added++)
                {
                    InsertContainer(change.Index + added);
                }

                break;
            case ItemsChangeKind.Remove when change.Index + change.Count <= _containers.Count:
                for (int removed = 0; removed < change.Count; removed++)
                {
                    RemoveContainer(change.Index);
                }

                break;
            default:
                HoldRealizedForReset();
                break;
        }

        InvalidateMeasure();
    }

    private void SyncContainers()
    {
        TakeBackHeld();
        while (_containers.Count > _itemsSource.Count)
        {
            RemoveContainer(_containers.Count - 1);
        }

        while (_containers.Count < _itemsSource.Count)
        {
            InsertContainer(_containers.Count);
        }

        for (int index = 0; index < _containers.Count; index++)
        {
            var container = _containers[index];
            if (!_bound.TryGetValue(container, out var bound) || bound != (index, ItemBindingGeneration))
            {
                BindContainer(container, index);

                // It showed another item until now, and must not animate from that item's look.
                ForceStyleSnapSubtree(container);
            }
        }
    }

    private void InsertContainer(int index)
    {
        var container = _contexts.Build(_itemTemplate);

        // Bound before it enters the tree, so its first style resolution takes the bound state instead of animating to it.
        BindContainer(container, index);
        _containers.Insert(index, container);
        Panel.Insert(index, container);
    }

    private void BindContainer(FrameworkElement container, int index)
    {
        _contexts.Bind(container, _itemTemplate, _itemsSource.GetItem(index), index);
        _resetHeld.NoteBound(container, ResetHeldContainers.KeyAt(_itemsSource, index));
        _bound[container] = (index, ItemBindingGeneration);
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

    private void RemoveContainer(int index)
    {
        var container = _containers[index];
        _containers.RemoveAt(index);
        Discard(container);
    }

    private void Discard(FrameworkElement container)
    {
        _bound.Remove(container);
        _resetHeld.Forget(container);
        _contexts.Unbind(container);
        Panel.Remove(container);
    }

    /// <summary>Puts the containers a Reset held back in the order of the items, without detaching one that keeps its place.</summary>
    private void TakeBackHeld()
    {
        if (_resetHeld.IsEmpty)
        {
            return;
        }

        var taken = new FrameworkElement?[_itemsSource.Count];
        for (int index = 0; index < taken.Length; index++)
        {
            taken[index] = _resetHeld.TryTake(ResetHeldContainers.KeyAt(_itemsSource, index), out var container) ? container : null;
        }

        _resetHeld.Release(Discard);
        for (int index = 0; index < taken.Length; index++)
        {
            if (taken[index] is not FrameworkElement container)
            {
                InsertContainer(index);
                continue;
            }

            _containers.Insert(index, container);
            _bound.Remove(container);
            if (!ReferenceEquals(Panel.Children[index], container))
            {
                Panel.Remove(container);
                Panel.Insert(index, container);
            }
        }
    }

    public void RecycleAll()
    {
        _resetHeld.Release(Discard);
        while (_containers.Count > 0)
        {
            RemoveContainer(_containers.Count - 1);
        }
    }

    public void HoldRealizedForReset()
    {
        for (int index = _containers.Count - 1; index >= 0; index--)
        {
            if (_resetHeld.TryHold(_containers[index]))
            {
                _containers.RemoveAt(index);
            }
            else
            {
                RemoveContainer(index);
            }
        }
    }

    public bool TryGetItemIndexAtY(double yContent, out int index) => TryGetItemIndexAt(double.NaN, yContent, out index);

    public bool TryGetItemIndexAt(double xContent, double yContent, out int index)
    {
        var origin = Panel.Bounds;
        for (index = 0; index < _containers.Count; index++)
        {
            var row = _containers[index].Bounds;
            double top = row.Y - origin.Y;
            double left = row.X - origin.X;
            if (yContent >= top && yContent < top + row.Height &&
                (double.IsNaN(xContent) || (xContent + _offset.X >= left && xContent + _offset.X < left + row.Width)))
            {
                return true;
            }
        }

        index = -1;
        return false;
    }

    public bool TryGetItemYRange(int index, out double top, out double bottom)
    {
        if ((uint)index >= (uint)_containers.Count)
        {
            top = 0;
            bottom = 0;
            return false;
        }

        var row = _containers[index].Bounds;
        top = row.Y - Panel.Bounds.Y;
        bottom = top + row.Height;
        return true;
    }

    public void RequestScrollIntoView(int index)
    {
        _pendingScrollIntoView = index;
        InvalidateArrange();
    }

    public void VisitRealized(Action<Element> visitor)
    {
        foreach (var container in _containers)
        {
            visitor(container);
        }
    }

    public bool VisitRealized(Func<Element, bool> visitor)
    {
        foreach (var container in _containers)
        {
            if (!visitor(container))
            {
                return false;
            }
        }

        return true;
    }

    public void VisitRealized(Action<int, FrameworkElement> visitor)
    {
        for (int index = 0; index < _containers.Count; index++)
        {
            visitor(index, _containers[index]);
        }
    }

    protected override void OnDispose()
    {
        _itemsSource.Changed -= OnItemsChanged;
        RecycleAll();
        base.OnDispose();
    }
}
