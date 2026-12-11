using Aprillz.MewUI.Controls;
using Aprillz.MewUI.MewDock.Model;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// The auto-hide strip at an edge of the dock area: a <see cref="DockTabStrip"/> of <see cref="DockEdgeTabButton"/>s
/// and the panel a selected tab reveals. Its background and border draw that panel. It reports
/// <see cref="VisualStateFlags.Active"/> while the revealed panel is the active one.
/// </summary>
public class DockEdgeBar : Control, IVisualTreeHost, IPaneContentOwner
{
    static DockEdgeBar() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DockEdgeBar>(DockStyles.CreateEdgeBarStyle);

    private static readonly MewPropertyKey<DockEdge> EdgePropertyKey =
        MewProperty<DockEdge>.RegisterReadOnly<DockEdgeBar>(nameof(Edge), DockEdge.Left, MewPropertyOptions.AffectsRender);

    /// <summary>Identifies <see cref="Edge"/>, for a style condition.</summary>
    public static readonly MewProperty<DockEdge> EdgeProperty = EdgePropertyKey.Property;

    private static readonly MewPropertyKey<bool> IsExpandedPropertyKey =
        MewProperty<bool>.RegisterReadOnly<DockEdgeBar>(nameof(IsExpanded), false, MewPropertyOptions.AffectsRender);

    /// <summary>Identifies <see cref="IsExpanded"/>, for a style condition.</summary>
    public static readonly MewProperty<bool> IsExpandedProperty = IsExpandedPropertyKey.Property;

    private readonly DockTabStrip _strip = new();

    private protected readonly BorderNode _border;
    private protected readonly FlexViewContext _context;
    private protected readonly List<DockEdgeTabButton> _buttons = new();
    private protected readonly DockSplitter _splitter;
    private readonly HashSet<TabNode> _observedTabs = new();
    private bool _released;

    internal DockEdgeBar(BorderNode border, FlexViewContext context)
    {
        _border = border;
        _context = context;
        border.View = this;
        var edge = DockingManager.FromDockLocation(border.Location) ?? DockEdge.Left;
        SetValue(EdgePropertyKey, edge);
        _strip.Edge = edge;
        AttachChild(_strip);

        _splitter = new DockSplitter
        {
            IsColumnAxis = border.Location is DockLocation.Top or DockLocation.Bottom,
            BarThickness = border.Model.SplitterSize,
        };
        _splitter.SplitterDragging += OnSplitterDragging;
        _splitter.SplitterDragCompleted += OnSplitterDragCompleted;
        AttachChild(_splitter);

        border.ChildInserted += OnTabsChanged;
        border.ChildRemoved += OnTabsChanged;
        border.PropertyChanged += OnBorderPropertyChanged;
        SyncButtons();
    }

    internal BorderNode Border => _border;

    /// <summary>Gets the edge of the dock area the strip is on.</summary>
    public DockEdge Edge => GetValue(EdgeProperty);

    /// <summary>Gets whether a tab of the strip has its pane revealed.</summary>
    public bool IsExpanded => GetValue(IsExpandedProperty);

    internal DockLocation Location => _border.Location;

    // The extent of the strip across itself, which its style decides.
    private protected double BarThickness => _strip.MeasureThickness(Horizontal);

    /// <summary>The size the revealed tab's content gets; set when the panel is measured.</summary>
    private protected Size ContentSize { get; set; }

    /// <summary>Where the revealed tab's content goes; set when the panel is arranged.</summary>
    private protected Rect ContentArea { get; set; } = Rect.Empty;

    Size IPaneContentOwner.ContentSize => ContentSize;

    Rect IPaneContentOwner.ContentArea => ContentArea;

    private protected bool Horizontal => _border.Location is DockLocation.Top or DockLocation.Bottom;

    private protected bool Expanded => _border.Selected != -1;

    private protected double PanelSize => Expanded ? Math.Max(0, _border.GetSize()) : 0;

    // Always reserve the splitter-sized gap between the strip and the centre (the draggable grip only renders when
    // expanded; collapsed it is just empty spacing).
    private protected double SplitterSize => _border.Model.SplitterSize;

    // Strip + panel + a splitter gap between the panel and the central content (port of FlexLayout's border layout).
    internal virtual double Footprint => BarThickness + PanelSize + SplitterSize;

    // Extra extent (beyond Footprint, toward the centre) the bar paints OVER the document content without reserving
    // space. Default 0 (faithful borders push content); the Extended auto-hide reveal overlays its panel here.
    internal virtual double OverlayExtent => 0;

    // Override point: the Extended layer creates a horizontal (non-rotated) button for the bottom strip.
    private protected virtual DockEdgeTabButton CreateButton(TabNode tab) => new(tab, _border, _context);

    /// <summary>Stops following the border; the bar is not used again.</summary>
    internal void Release()
    {
        if (_released)
        {
            return;
        }
        _released = true;
        _border.ChildInserted -= OnTabsChanged;
        _border.ChildRemoved -= OnTabsChanged;
        _border.PropertyChanged -= OnBorderPropertyChanged;
        foreach (var tab in _observedTabs)
        {
            tab.PropertyChanged -= OnTabPropertyChanged;
        }
        _observedTabs.Clear();
        foreach (var button in _buttons)
        {
            button.ReleaseHeader();
            DetachChild(button);
        }
        _buttons.Clear();
        if (ReferenceEquals(_border.View, this))
        {
            _border.View = null;
        }
    }

    private void OnTabsChanged(Node tab, int index) => SyncButtons();

    private void OnBorderPropertyChanged(Node node, NodeProperty property)
    {
        switch (property)
        {
            case NodeProperty.Selected:
                SyncSelection();
                // Opening or closing the panel changes the space the layout gives everything else.
                FindLayoutView()?.InvalidateMeasure();
                break;
            case NodeProperty.Size:
                FindLayoutView()?.InvalidateMeasure();
                break;
        }
    }

    private void OnTabPropertyChanged(Node tab, NodeProperty property)
    {
        if (property == NodeProperty.Name)
        {
            RefreshNames();
        }
    }

    /// <summary>Makes the strip hold one button per tab in the border's order, keeping the buttons of tabs that stay.</summary>
    private void SyncButtons()
    {
        if (_released)
        {
            return;
        }

        foreach (var tab in _observedTabs.ToList())
        {
            if (!ReferenceEquals(tab.Parent, _border))
            {
                tab.PropertyChanged -= OnTabPropertyChanged;
                _observedTabs.Remove(tab);
            }
        }

        var buttons = new List<DockEdgeTabButton>(_border.Children.Count);
        foreach (var child in _border.Children)
        {
            var tab = (TabNode)child;
            if (_observedTabs.Add(tab))
            {
                tab.PropertyChanged += OnTabPropertyChanged;
            }
            var button = _buttons.Find(candidate => ReferenceEquals(candidate.Tab, tab));
            if (button is null)
            {
                button = CreateButton(tab);
                AttachChild(button);
            }
            buttons.Add(button);
        }
        foreach (var button in _buttons)
        {
            if (!buttons.Contains(button))
            {
                button.ReleaseHeader();
                DetachChild(button);
            }
        }
        _buttons.Clear();
        _buttons.AddRange(buttons);
        SyncSelection();
    }

    /// <summary>Re-syncs the button highlights and re-lays out (the panel size may have changed) on selection.</summary>
    internal virtual void SyncSelection()
    {
        SetValue(IsExpandedPropertyKey, Expanded);
        foreach (var button in _buttons)
        {
            button.RefreshState();
        }
        InvalidateMeasure();
    }

    /// <summary>Shows the tabs' current names on the strip and the panel, without recreating controls.</summary>
    internal virtual void RefreshNames()
    {
        foreach (var button in _buttons)
        {
            button.RefreshName();
        }
        InvalidateMeasure();
    }

    // Live border resize: the size changes as the splitter moves (each change re-lays out the layout, which re-carves
    // this border's footprint) and is committed once, when the drag ends.
    private protected void OnSplitterDragging(MouseEventArgs e)
    {
        if (FindVisualRoot() is not UIElement root)
        {
            return;
        }
        var position = e.GetPosition(root);
        double splitterPos = Horizontal ? position.Y : position.X;
        _border.SetSize(_border.CalculateSplit(splitterPos));
    }

    private void OnSplitterDragCompleted() =>
        _border.Model.DoAction(DockAction.AdjustBorderSplit(_border.GetId(), _border.GetSize()));

    private protected FlexLayoutView? FindLayoutView()
    {
        Element? node = Parent;
        while (node is not null)
        {
            if (node is FlexLayoutView layoutView)
            {
                return layoutView;
            }
            node = node.Parent;
        }
        return null;
    }

    // Explicit interface impl cannot be overridden; delegate to a protected virtual so the Extended layer can add
    // its caption to the visual-tree walk. The walk is the drawing order: buttons first, the splitter over them.
    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor) => VisitChildrenCore(visitor);

    private protected virtual bool VisitChildrenCore(Func<Element, bool> visitor)
    {
        if (!visitor(_strip))
        {
            return false;
        }
        foreach (var button in _buttons)
        {
            if (!visitor(button))
            {
                return false;
            }
        }
        return visitor(_splitter);
    }

    protected override Size MeasureContent(Size availableSize)
    {
        // Buttons are measured with the strip they are arranged in.
        double barThickness = BarThickness;
        var strip = Horizontal ? new Size(availableSize.Width, barThickness) : new Size(barThickness, availableSize.Height);
        foreach (var button in _buttons)
        {
            button.Measure(strip);
        }
        _splitter.Measure(availableSize);
        double panel = PanelSize;
        MeasurePanel(Horizontal ? new Size(availableSize.Width, panel) : new Size(panel, availableSize.Height));
        return availableSize;
    }

    protected override void ArrangeContent(Rect bounds)
    {
        double panel = PanelSize;
        double splitter = SplitterSize;
        double barThickness = BarThickness;
        Rect barRect;
        Rect panelRect;
        Rect splitterRect;
        switch (_border.Location)
        {
            case DockLocation.Top:
                barRect = new Rect(bounds.X, bounds.Y, bounds.Width, barThickness);
                panelRect = new Rect(bounds.X, bounds.Y + barThickness, bounds.Width, panel);
                splitterRect = new Rect(bounds.X, bounds.Y + barThickness + panel, bounds.Width, splitter);
                break;
            case DockLocation.Bottom:
                barRect = new Rect(bounds.X, bounds.Bottom - barThickness, bounds.Width, barThickness);
                panelRect = new Rect(bounds.X, bounds.Bottom - barThickness - panel, bounds.Width, panel);
                splitterRect = new Rect(bounds.X, bounds.Bottom - barThickness - panel - splitter, bounds.Width, splitter);
                break;
            case DockLocation.Left:
                barRect = new Rect(bounds.X, bounds.Y, barThickness, bounds.Height);
                panelRect = new Rect(bounds.X + barThickness, bounds.Y, panel, bounds.Height);
                splitterRect = new Rect(bounds.X + barThickness + panel, bounds.Y, splitter, bounds.Height);
                break;
            case DockLocation.Right:
                barRect = new Rect(bounds.Right - barThickness, bounds.Y, barThickness, bounds.Height);
                panelRect = new Rect(bounds.Right - barThickness - panel, bounds.Y, panel, bounds.Height);
                splitterRect = new Rect(bounds.Right - barThickness - panel - splitter, bounds.Y, splitter, bounds.Height);
                break;
            default:
                throw new ArgumentException();
        }

        _border.SetTabHeaderRect(barRect);
        _strip.Place(barRect);
        double spacing = _strip.Spacing;
        _border.SetContentRect(panelRect);

        if (Horizontal)
        {
            double offset = barRect.X;
            foreach (var button in _buttons)
            {
                double width = button.DesiredSize.Width;
                var buttonRect = new Rect(offset, barRect.Y, width, barRect.Height);
                button.Arrange(buttonRect);
                button.Tab.TabRect = buttonRect; // drop-target insertion math reads each tab's TabRect
                offset += width + spacing;
            }
        }
        else
        {
            double offset = barRect.Y;
            foreach (var button in _buttons)
            {
                double height = button.DesiredSize.Height;
                var buttonRect = new Rect(barRect.X, offset, barRect.Width, height);
                button.Arrange(buttonRect);
                button.Tab.TabRect = buttonRect;
                offset += height + spacing;
            }
        }

        if (panel > 0)
        {
            ArrangePanel(panelRect);
        }
        else
        {
            ContentArea = Rect.Empty;
        }

        // The splitter only shows while the panel is open; closed, it takes no place.
        _splitter.Arrange(Expanded ? splitterRect : Rect.Empty);
    }

    /// <summary>Works out the size the revealed content gets, the one <see cref="ArrangePanel"/> places it in.</summary>
    private protected virtual void MeasurePanel(Size panelSize)
    {
        double border = BorderThickness;
        ContentSize = new Size(Math.Max(0, panelSize.Width - 2 * border), Math.Max(0, panelSize.Height - 2 * border));
    }

    /// <summary>Works out where the revealed content goes: inside the panel's frame border.</summary>
    private protected virtual void ArrangePanel(Rect panelRect)
    {
        ContentArea = DockPixels.Inside(GetSnappedBorderBounds(panelRect), BorderThickness, GetDpi() / 96.0);
    }

    protected override UIElement? OnHitTest(Point point)
    {
        if (!IsVisible || !IsHitTestVisible || !IsEffectivelyEnabled)
        {
            return null;
        }
        if (Expanded && _splitter.HitTest(point) is UIElement splitterHit)
        {
            return splitterHit;
        }
        for (int index = _buttons.Count - 1; index >= 0; index--)
        {
            if (_buttons[index].HitTest(point) is UIElement buttonHit)
            {
                return buttonHit;
            }
        }
        return Bounds.Contains(point) ? this : null;
    }

    protected override void OnRender(IGraphicsContext context)
    {
        if (Expanded)
        {
            var panelRect = _border.ContentRect;
            if (panelRect.Width > 0 && panelRect.Height > 0)
            {
                double r = CornerRadius;
                double t = BorderThickness;
                var background = GetValue(BackgroundProperty);
                // Fully closed border on all sides; only the rounding differs by direction (round the centre-facing
                // corners, square on the bar side).
                var corner = _border.Location switch
                {
                    DockLocation.Bottom => new CornerRadius(r, r, 0, 0), // centre above -> round top
                    DockLocation.Top => new CornerRadius(0, 0, r, r),    // centre below -> round bottom
                    DockLocation.Left => new CornerRadius(0, r, r, 0),   // centre right -> round right
                    _ => new CornerRadius(r, 0, 0, r),                   // Right: centre left -> round left
                };
                var snapped = GetSnappedBorderBounds(panelRect);
                DrawBackgroundAndBorder(context, snapped, background, GetValue(BorderBrushProperty), new Thickness(t), corner);
                PierceSelectedTab(context, snapped, background);
            }
        }
    }

    // Erase the panel's bar-facing border under the selected button so it connects into the panel (port of the
    // tabset's PierceActiveTabBorder, adapted to each border edge).
    private void PierceSelectedTab(IGraphicsContext context, Rect panelRect, Color background)
    {
        int selected = _border.Selected;
        if (selected < 0 || selected >= _buttons.Count)
        {
            return;
        }
        double thickness = GetBorderVisualInset();
        if (thickness <= 0)
        {
            return;
        }
        var sel = _buttons[selected].Bounds;
        if (sel.Width <= 0 || sel.Height <= 0)
        {
            return;
        }

        Rect seam;
        if (_border.Location is DockLocation.Top or DockLocation.Bottom)
        {
            double gapLeft = Math.Clamp(sel.Left + thickness, panelRect.X, panelRect.Right);
            double gapRight = Math.Clamp(sel.Right - thickness, panelRect.X, panelRect.Right);
            if (gapRight <= gapLeft)
            {
                return;
            }
            double edgeY = _border.Location == DockLocation.Bottom ? panelRect.Bottom : panelRect.Y;
            // Centre the seam on the edge so it covers the border whether it sits inside (Top) or outside (Bottom) it.
            seam = new Rect(gapLeft, edgeY - thickness, gapRight - gapLeft, thickness * 2);
        }
        else
        {
            double gapTop = Math.Clamp(sel.Top + thickness, panelRect.Y, panelRect.Bottom);
            double gapBottom = Math.Clamp(sel.Bottom - thickness, panelRect.Y, panelRect.Bottom);
            if (gapBottom <= gapTop)
            {
                return;
            }
            double edgeX = _border.Location == DockLocation.Right ? panelRect.Right : panelRect.X;
            seam = new Rect(edgeX - thickness, gapTop, thickness * 2, gapBottom - gapTop);
        }
        context.FillRectangle(seam, background);
    }
}
