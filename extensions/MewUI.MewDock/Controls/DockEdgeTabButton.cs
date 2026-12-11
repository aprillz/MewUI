using Aprillz.MewUI.Controls;
using Aprillz.MewUI.MewDock.Model;
using Aprillz.MewUI.Platform;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// A tab on an auto-hide strip at an edge of the dock area. Clicking it reveals its pane. It reports
/// <see cref="VisualStateFlags.Selected"/> while its pane is the revealed one.
/// </summary>
/// <remarks>
/// On a side strip the tab turns its header to read along the strip, so a template lays the header out the
/// same way on every edge. A template takes the header through a <see cref="ContentPresenter"/> and may register
/// <see cref="PART_CLOSE_BUTTON"/>.
/// </remarks>
[TemplatePart(PART_CLOSE_BUTTON, typeof(Button))]
public class DockEdgeTabButton : Button
{
    static DockEdgeTabButton() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DockEdgeTabButton>(DockStyles.CreateEdgeTabButtonStyle);

    /// <summary>The name of the optional button that closes the tab's pane.</summary>
    public const string PART_CLOSE_BUTTON = "PART_CloseButton";

    private static readonly MewPropertyKey<bool> IsSelectedPropertyKey =
        MewProperty<bool>.RegisterReadOnly<DockEdgeTabButton>(nameof(IsSelected), false, MewPropertyOptions.AffectsRender);

    /// <summary>Identifies <see cref="IsSelected"/>, for a style condition.</summary>
    public static readonly MewProperty<bool> IsSelectedProperty = IsSelectedPropertyKey.Property;

    private static readonly MewPropertyKey<DockEdge> EdgePropertyKey =
        MewProperty<DockEdge>.RegisterReadOnly<DockEdgeTabButton>(nameof(Edge), DockEdge.Left, MewPropertyOptions.AffectsLayout);

    /// <summary>Identifies <see cref="Edge"/>, for a style condition.</summary>
    public static readonly MewProperty<DockEdge> EdgeProperty = EdgePropertyKey.Property;

    private protected readonly TabNode _tab;
    private protected readonly BorderNode _border;
    private protected readonly FlexViewContext _context;
    private readonly TextBlock? _defaultLabel;
    private readonly UIElement? _hostHeader;
    // The header as the strip shows it: turned on a side strip, as it is on the top and bottom strips.
    private readonly UIElement _header;
    private readonly DockPanel _ownLayout;
    private Button? _closePart;

    internal DockEdgeTabButton(TabNode tab, BorderNode border, FlexViewContext context)
    {
        _tab = tab;
        _border = border;
        _context = context;
        bool rotated = border.Location is DockLocation.Left or DockLocation.Right;

        // A host header is made once per tab and passes from button to button as the tab moves.
        _hostHeader = context.HeaderFor(tab);
        if (_hostHeader is null)
        {
            _defaultLabel = CreateDefaultLabel(tab);
        }
        else
        {
            FlexViewContext.DetachHeader(_hostHeader);
        }
        UIElement headerContent = _hostHeader ?? _defaultLabel!;
        // The left strip reads bottom to top, the right strip top to bottom.
        _header = rotated
            ? new RotationDecorator
            {
                Child = headerContent,
                Rotation = border.Location == DockLocation.Left
                    ? Rotation.CounterClockwise90
                    : Rotation.Clockwise90,
            }
            : headerContent;

        _ownLayout = new DockPanel { LastChildFill = true, Spacing = 4 };
        if (ShowsCloseButton)
        {
            var close = new DockGlyphButton { Kind = DockGlyphKind.TabClose };
            close.Click += OnCloseClick;
            close.ToolTip = new TextBlock().BindText(MewUIDockString.ToolTipClose);
            _ownLayout.Add(rotated ? close.DockBottom() : close.DockRight());
        }

        SetValue(EdgePropertyKey, DockingManager.FromDockLocation(border.Location) ?? DockEdge.Left);
        SetValue(IsSelectedPropertyKey, ShowsSelected);
        ShowContent();

        Click += OnSelectClick;
        CanDrag = tab.IsEnableDrag && IsTabDragSource;
    }

    /// <summary>Gets whether the tab's pane is the one its strip has revealed.</summary>
    public bool IsSelected => GetValue(IsSelectedProperty);

    /// <summary>Gets the edge of the dock area the tab's strip is on.</summary>
    public DockEdge Edge => GetValue(EdgeProperty);

    /// <summary>Gets the pane the tab stands for.</summary>
    public DockPane Pane => _context.PaneFor(_tab);

    internal TabNode Tab => _tab;

    internal bool ShowsSelected => ReferenceEquals(_border.GetSelectedNode(), _tab);

    // A strip of border tabs closes and drags each tab; an auto-hide strip leaves both to the revealed caption.
    private protected virtual bool HasCloseButton => true;

    private protected virtual bool IsTabDragSource => true;

    private bool ShowsCloseButton => _tab.IsEnableClose && HasCloseButton;

    // Selecting the revealed tab again hides it. The auto-hide strip overrides this to only switch tabs.
    private protected virtual void OnSelectClick() => _border.Model.DoAction(DockAction.SelectTab(_tab.GetId()));

    /// <summary>Shows the tab's current name in the default label; a host header follows the pane title itself.</summary>
    internal void RefreshName()
    {
        if (_defaultLabel is not null)
        {
            _defaultLabel.Text = _tab.Name ?? MewUIDockString.TitleUnnamedTab.Value;
        }
    }

    /// <summary>Brings the selection the styles see in step with the model.</summary>
    internal void RefreshState()
    {
        SetValue(IsSelectedPropertyKey, ShowsSelected);
        InvalidateVisualState();
    }

    /// <summary>Gives the host header back so the tab's next button can show it.</summary>
    internal void ReleaseHeader()
    {
        if (_hostHeader is null)
        {
            return;
        }

        if (ReferenceEquals(Content, _hostHeader))
        {
            Content = null;
        }
        else
        {
            FlexViewContext.DetachHeader(_hostHeader);
        }
    }

    /// <summary>Puts the bare header a template presents, or the header with the tab's own close button, in the content slot.</summary>
    private void ShowContent()
    {
        if (Template is not null)
        {
            if (ReferenceEquals(_header.Parent, _ownLayout))
            {
                _ownLayout.Remove(_header);
            }
            Content = _header;
        }
        else
        {
            if (!ReferenceEquals(_header.Parent, _ownLayout))
            {
                if (ReferenceEquals(Content, _header))
                {
                    Content = null;
                }
                _ownLayout.Add(_header);
            }
            Content = _ownLayout;
        }
    }

    protected override void OnMewPropertyChanged(MewProperty property)
    {
        base.OnMewPropertyChanged(property);
        if (property == TemplateProperty)
        {
            ShowContent();
        }
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _closePart = GetTemplateChild<Button>(PART_CLOSE_BUTTON);
        if (_closePart is not null)
        {
            _closePart.Click += OnCloseClick;
            _closePart.IsVisible = ShowsCloseButton;
        }
    }

    protected override void OnTemplateDetached()
    {
        if (_closePart is not null)
        {
            _closePart.Click -= OnCloseClick;
            _closePart = null;
        }
        base.OnTemplateDetached();
    }

    private void OnCloseClick() => _context.Close(_tab);

    private static TextBlock CreateDefaultLabel(TabNode tab)
    {
        var label = new TextBlock
        {
            Text = tab.Name ?? MewUIDockString.TitleUnnamedTab.Value,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        return label;
    }

    // The base reports Focused from keyboard focus, which a strip tab does not show.
    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        var flags = state.Flags & ~VisualStateFlags.Focused;
        if (ShowsSelected)
        {
            flags |= VisualStateFlags.Selected;
        }
        return state with { Flags = flags };
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButton.Middle && _tab.IsEnableClose)
        {
            _context.Close(_tab);
            e.Handled = true;
            return;
        }
        if (e.Button == MouseButton.Right)
        {
            ShowContextMenu(e.GetPosition(this));
            e.Handled = true;
            return;
        }
        base.OnMouseDown(e);
    }

    // An auto-hidden tool's menu mirrors the ForBorder caption: dock (pin) / float / close.
    private void ShowContextMenu(Point localPosition)
    {
        var model = _border.Model;
        string tabId = _tab.GetId();
        var menu = new ContextMenu();
        var commands = new CommandScope();
        DockMenuCommands.Add(menu, commands, "dock", MewUIDockString.MemuDock.Value, () => model.DoAction(DockAction.PinTool(tabId)));
        DockMenuCommands.Add(menu, commands, "float", MewUIDockString.MenuFloat.Value, () => model.DoAction(DockAction.PopoutTab(tabId)));
        DockMenuCommands.Add(menu, commands, "close", MewUIDockString.MenuClose.Value, () => _context.Close(_tab), _tab.IsEnableClose);
        _context.ConfigureTabMenu?.Invoke(_tab, menu, commands); // host appends app commands
        menu.SetCommandTarget(CommandTarget.From(commands));
        menu.Show(this, new Point(Bounds.X + localPosition.X, Bounds.Y + localPosition.Y));
    }

    protected override void OnDragStarting(DragStartingEventArgs e)
    {
        base.OnDragStarting(e);
        var data = new DataObject();
        data.SetData(FlexLayoutView.DragFormat, _tab);
        e.Data = data;
        e.AllowedEffects = DragDropEffects.Move;
        e.Preview = new DragPreviewContent
        {
            Scope = DragPreviewScope.CrossWindow,
            Element = DockDragPreview.Build(_tab.Name ?? MewUIDockString.TitleUnnamedTab.Value),
            MaxWidth = 240,
            Hotspot = new Point(14, 12),
            Opacity = 0.9,
        };
    }

    protected override void OnDragCompleted(DragCompletedEventArgs e)
    {
        base.OnDragCompleted(e);
        if (!e.WasCanceled && e.FinalEffect != DragDropEffects.Move)
        {
            OnDragOutPopout(e.ScreenPosition);
        }
    }

    // Released over no drop target: the tab pops out into a window of its own.
    private protected virtual void OnDragOutPopout(Point screenPosition)
        => _border.Model.DoAction(DockAction.PopoutTab(_tab.GetId(), position: screenPosition));

    protected override void OnRender(IGraphicsContext context)
    {
        if (IsTemplateApplied)
        {
            return;
        }

        var (corner, thickness) = ButtonChrome();
        DrawBackgroundAndBorder(context, GetSnappedBorderBounds(Bounds),
            GetValue(BackgroundProperty), GetValue(BorderBrushProperty), thickness, corner);
    }

    // While the strip shows a panel the tabs open toward it. The auto-hide strip keeps them closed: its panel
    // floats over the content and does not touch the strip.
    private protected virtual (CornerRadius Corner, Thickness Thickness) ButtonChrome()
    {
        double r = CornerRadius;
        double t = BorderThickness;
        if (_border.Selected == -1)
        {
            return (new CornerRadius(r), new Thickness(t));
        }
        return _border.Location switch
        {
            DockLocation.Top => (new CornerRadius(r, r, 0, 0), new Thickness(t, t, t, 0)),
            DockLocation.Bottom => (new CornerRadius(0, 0, r, r), new Thickness(t, 0, t, t)),
            DockLocation.Left => (new CornerRadius(r, 0, 0, r), new Thickness(t, t, 0, t)),
            _ => (new CornerRadius(0, r, r, 0), new Thickness(0, t, t, t)),
        };
    }
}
