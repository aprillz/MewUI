using Aprillz.MewUI.Controls;
using Aprillz.MewUI.MewDock.Model;
using Aprillz.MewUI.Platform;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// A tab on the strip of a dock group. Clicking it selects its pane, dragging it moves the pane, and a document
/// tab carries a close button. It reports <see cref="VisualStateFlags.Selected"/> while its pane is the one the
/// group shows and <see cref="VisualStateFlags.Active"/> while that group is also the active one.
/// </summary>
/// <remarks>
/// Without a template the tab draws itself, open toward the group's frame. A template takes the header through
/// a <see cref="ContentPresenter"/> and may register <see cref="PART_CLOSE_BUTTON"/>.
/// </remarks>
[TemplatePart(PART_CLOSE_BUTTON, typeof(Button))]
public sealed class DockTabButton : Button
{
    static DockTabButton() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DockTabButton>(DockStyles.CreateTabButtonStyle);

    /// <summary>The name of the optional button that closes the tab's pane.</summary>
    public const string PART_CLOSE_BUTTON = "PART_CloseButton";

    private static readonly MewPropertyKey<bool> IsSelectedPropertyKey =
        MewProperty<bool>.RegisterReadOnly<DockTabButton>(nameof(IsSelected), false, MewPropertyOptions.AffectsRender);

    /// <summary>Identifies <see cref="IsSelected"/>, for a style condition.</summary>
    public static readonly MewProperty<bool> IsSelectedProperty = IsSelectedPropertyKey.Property;

    private static readonly MewPropertyKey<bool> IsDocumentPropertyKey =
        MewProperty<bool>.RegisterReadOnly<DockTabButton>(nameof(IsDocument), false, MewPropertyOptions.AffectsRender);

    /// <summary>Identifies <see cref="IsDocument"/>, for a style condition.</summary>
    public static readonly MewProperty<bool> IsDocumentProperty = IsDocumentPropertyKey.Property;

    private readonly TabNode _tab;
    private readonly TabSetNode _tabSet;
    private readonly FlexViewContext _context;
    private readonly TextBlock _label;
    private readonly UIElement _header;
    private readonly UIElement? _hostHeader;
    // The header with the tab's own close button beside it; null when the tab has no close button of its own.
    private readonly DockPanel? _ownLayout;
    private Button? _closePart;
    private TextBox? _renameBox;

    internal DockTabButton(TabNode tab, TabSetNode tabSet, FlexViewContext context)
    {
        _tab = tab;
        _tabSet = tabSet;
        _context = context;

        // A tab click selects the tab; the keyboard focus goes to the tab's content, not the tab.
        Focusable = false;

        _label = new TextBlock { Text = tab.Name ?? MewUIDockString.TitleUnnamedTab.Value };
        // A host header is made once per tab and passes from button to button as the tab moves between groups.
        _hostHeader = context.HeaderFor(tab);
        if (_hostHeader is not null)
        {
            FlexViewContext.DetachHeader(_hostHeader);
        }
        _header = _hostHeader ?? _label;

        if (ShowsCloseButton)
        {
            var closeButton = new DockGlyphButton { Kind = DockGlyphKind.TabClose };
            closeButton.Click += OnCloseClick;
            closeButton.ToolTip = new TextBlock().BindText(MewUIDockString.ToolTipClose);

            // DockPanel: close docked to the trailing edge, header fills the rest.
            _ownLayout = new DockPanel { LastChildFill = true, Spacing = 4 };
            _ownLayout.Add(closeButton.DockRight());
        }

        SetValue(IsDocumentPropertyKey, tabSet.IsDocument);
        SetValue(IsSelectedPropertyKey, ShowsSelected);
        ShowContent();

        Click += () => _tabSet.Model.DoAction(DockAction.SelectTab(_tab.GetId()));
        CanDrag = tab.IsEnableDrag;
    }

    /// <summary>Gets whether the tab's pane is the one its group shows.</summary>
    public bool IsSelected => GetValue(IsSelectedProperty);

    /// <summary>Gets whether the tab belongs to a document group rather than a tool group.</summary>
    public bool IsDocument => GetValue(IsDocumentProperty);

    /// <summary>Gets the pane the tab stands for.</summary>
    public DockPane Pane => _context.PaneFor(_tab);

    internal TabNode Tab => _tab;

    /// <summary>Whether the group shows this tab as its selection right now, a dragged-away selection aside.</summary>
    internal bool ShowsSelected => ReferenceEquals(DockGroupView.EffectiveSelected(_tabSet), _tab);

    // A tool's tab carries no close button: the caption of its group closes the tool.
    private bool ShowsCloseButton => _tab.IsEnableClose && _tabSet.IsDocument;

    /// <summary>Shows the tab's current name in the default label; a host header follows the pane title itself.</summary>
    internal void RefreshName() => _label.Text = _tab.Name ?? MewUIDockString.TitleUnnamedTab.Value;

    /// <summary>Brings the selection and group kind the styles see in step with the model.</summary>
    internal void RefreshState()
    {
        SetValue(IsDocumentPropertyKey, _tabSet.IsDocument);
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

    /// <summary>Puts the rename box, the bare header a template presents, or the header with the tab's own close button in the content slot.</summary>
    private void ShowContent()
    {
        if (_renameBox is not null)
        {
            Content = _renameBox;
        }
        else if (Template is not null || _ownLayout is null)
        {
            if (_ownLayout is not null && ReferenceEquals(_header.Parent, _ownLayout))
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

    // The base reports Focused from keyboard focus; a tab never takes it, and the group's activity is Active.
    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        var flags = state.Flags & ~VisualStateFlags.Focused;
        if (ShowsSelected)
        {
            flags |= VisualStateFlags.Selected;
            if (ReferenceEquals(_tabSet.Model.FocusedTabSet, _tabSet))
            {
                flags |= VisualStateFlags.Active;
            }
        }
        return state with { Flags = flags };
    }

    private void OnCloseClick() => _context.Close(_tab);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        // Middle-click closes a closable tab (port of the golden tab middle-button close). Left click/drag is
        // handled by the base Button (Click) + the framework drag-and-drop (CanDrag).
        if (e.Button == MouseButton.Middle && _tab.IsEnableClose)
        {
            OnCloseClick();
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

    private void ShowContextMenu(Point localPosition)
    {
        var menu = new ContextMenu();
        var commands = new CommandScope();
        BuildDefaultMenu(menu, commands);
        _context.ConfigureTabMenu?.Invoke(_tab, menu, commands); // host appends app commands
        menu.SetCommandTarget(CommandTarget.From(commands));
        menu.Show(this, new Point(Bounds.X + localPosition.X, Bounds.Y + localPosition.Y));
    }

    // Default items differ by kind: a document tab gets close-variants / split / maximize; a (pinned) tool tab
    // mirrors the caption menu (float / auto-hide / close).
    private void BuildDefaultMenu(ContextMenu menu, CommandScope commands)
    {
        var model = _tabSet.Model;
        string tabId = _tab.GetId();
        string setId = _tabSet.GetId();
        int tabCount = _tabSet.Children.Count;

        if (_tabSet.IsDocument)
        {
            bool othersClosable = _tabSet.Children.Any(c => c is TabNode other && !ReferenceEquals(other, _tab) && other.IsEnableClose);
            bool anyClosable = _tabSet.Children.Any(c => c is TabNode closable && closable.IsEnableClose);
            DockMenuCommands.Add(menu, commands, "close", MewUIDockString.MenuClose.Value, OnCloseClick, _tab.IsEnableClose);
            DockMenuCommands.Add(menu, commands, "closeOthers", MewUIDockString.MenuCloseOthers.Value, CloseOthers, othersClosable);
            DockMenuCommands.Add(menu, commands, "closeAll", MewUIDockString.MenuCloseAll.Value, CloseAll, anyClosable);
            menu.AddSeparator();
            DockMenuCommands.Add(menu, commands, "float", MewUIDockString.MenuFloat.Value, () => model.DoAction(DockAction.PopoutTab(tabId)), _tab.IsEnablePopout);
            // Vertical group = a side-by-side split (vertical splitter); horizontal group = a stacked split.
            DockMenuCommands.Add(menu, commands, "newVerticalGroup", MewUIDockString.MenuNewVerticalTabGroup.Value,
                () => model.DoAction(DockAction.MoveNode(tabId, setId, DockLocation.Right, -1)), tabCount > 1);
            DockMenuCommands.Add(menu, commands, "newHorizontalGroup", MewUIDockString.MenuNewHorizontalTabGroup.Value,
                () => model.DoAction(DockAction.MoveNode(tabId, setId, DockLocation.Bottom, -1)), tabCount > 1);
            DockMenuCommands.Add(menu, commands, "moveToNextGroup", MewUIDockString.MenuMoveToNextTabGroup.Value,
                () => MoveToAdjacentGroup(1), AdjacentDocumentTabSet(1) is not null);
            DockMenuCommands.Add(menu, commands, "moveToPreviousGroup", MewUIDockString.MenuMoveToPreviousTabGroup.Value,
                () => MoveToAdjacentGroup(-1), AdjacentDocumentTabSet(-1) is not null);
            if (_tabSet.IsEnableMaximize)
            {
                menu.AddSeparator();
                var label = _tabSet.IsMaximized ? MewUIDockString.MenuRestore.Value : MewUIDockString.MenuMaximize.Value;
                DockMenuCommands.Add(menu, commands, "toggleMaximize", label, () => model.DoAction(DockAction.MaximizeToggle(setId)));
            }
        }
        else
        {
            DockMenuCommands.Add(menu, commands, "floatGroup", MewUIDockString.MenuFloat.Value, () => model.DoAction(DockAction.PopoutTabset(setId)));
            DockMenuCommands.Add(menu, commands, "autoHide", MewUIDockString.MenuAutoHide.Value, () => model.DoAction(DockAction.UnpinTool(setId)));
            DockMenuCommands.Add(menu, commands, "close", MewUIDockString.MenuClose.Value, OnCloseClick, _tab.IsEnableClose);
        }
    }

    private void CloseOthers()
    {
        foreach (var child in _tabSet.Children.ToList())
        {
            if (child is TabNode other && !ReferenceEquals(other, _tab) && other.IsEnableClose)
            {
                _context.Close(other);
            }
        }
    }

    private void CloseAll()
    {
        foreach (var child in _tabSet.Children.ToList())
        {
            if (child is TabNode tab && tab.IsEnableClose)
            {
                _context.Close(tab);
            }
        }
    }

    // The next / previous document group in traversal (spatial) order, or null at the ends.
    private TabSetNode? AdjacentDocumentTabSet(int direction)
    {
        var groups = new List<TabSetNode>();
        _tabSet.Model.GetRootRow(_tabSet.LayoutId).ForEachNode((node, level) =>
        {
            if (node is TabSetNode tabSet && tabSet.IsDocument)
            {
                groups.Add(tabSet);
            }
        }, 0);
        int index = groups.IndexOf(_tabSet);
        int target = index + direction;
        return index >= 0 && target >= 0 && target < groups.Count ? groups[target] : null;
    }

    private void MoveToAdjacentGroup(int direction)
    {
        if (AdjacentDocumentTabSet(direction) is TabSetNode target)
        {
            _tabSet.Model.DoAction(DockAction.MoveNode(_tab.GetId(), target.GetId(), DockLocation.Center, -1));
        }
    }

    // Double-click the tab to rename it inline (port of the FlexLayout tab rename gesture).
    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButton.Left && _tab.IsEnableRename && _renameBox is null)
        {
            BeginRename();
            e.Handled = true;
        }
    }

    private void BeginRename()
    {
        _renameBox = new TextBox { Text = _tab.Name ?? string.Empty, MinWidth = 80 };
        _renameBox.KeyDown += OnRenameKeyDown;
        _renameBox.LostFocus += CommitRename;
        ShowContent();
        _renameBox.Focus();
        _renameBox.SelectAll();
    }

    private void OnRenameKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitRename();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelRename();
            e.Handled = true;
        }
    }

    private void CommitRename()
    {
        if (_renameBox is null)
        {
            return;
        }
        var name = _renameBox.Text;
        _renameBox = null;
        ShowContent();
        // The rename updates this button in place (RefreshName), so the label must be back before it does.
        _tabSet.Model.DoAction(DockAction.RenameTab(_tab.GetId(), name));
    }

    private void CancelRename()
    {
        if (_renameBox is null)
        {
            return;
        }
        _renameBox = null;
        ShowContent();
    }

    protected override void OnDragStarting(DragStartingEventArgs e)
    {
        base.OnDragStarting(e);

        var data = new DataObject();
        data.SetData(FlexLayoutView.DragFormat, _tab);
        e.Data = data;
        e.AllowedEffects = DragDropEffects.Move;

        // Grip the chip where the tab was grabbed, clamped into the chip (which is narrower than a wide tab).
        const double maxWidth = 240;
        var chip = DockDragPreview.Build(_tab.Name ?? MewUIDockString.TitleUnnamedTab.Value);
        chip.Measure(new Size(maxWidth, double.PositiveInfinity));
        var grab = e.StartPositionInElement;
        var hotspot = new Point(
            Math.Clamp(grab.X, 0, chip.DesiredSize.Width),
            Math.Clamp(grab.Y, 0, chip.DesiredSize.Height));

        e.Preview = new DragPreviewContent
        {
            Scope = DragPreviewScope.CrossWindow,
            Element = chip,
            MaxWidth = maxWidth,
            Hotspot = hotspot,
            Opacity = 0.9,
        };

        _tabSet.Model.SetDraggingNode(_tab); // tear-off: hide this tab from the strip until drop / cancel
    }

    // Released over no drop target (empty space / outside all windows): pop the tab out into a new window
    // (port of golden DockTab.OnDragCompleted's PopOutDetachedComponent path).
    protected override void OnDragCompleted(DragCompletedEventArgs e)
    {
        base.OnDragCompleted(e);
        _tabSet.Model.SetDraggingNode(null); // commit/popout/ESC all stop hiding (cancel restores the tab)
        if (!e.WasCanceled && e.FinalEffect != DragDropEffects.Move)
        {
            // Pass the PHYSICAL cursor position; SyncPopouts converts it to DIPs at placement (mixed-DPI safe).
            _tabSet.Model.DoAction(DockAction.PopoutTab(_tab.GetId(), position: e.ScreenPosition));
        }
    }

    protected override void OnRender(IGraphicsContext context)
    {
        if (IsTemplateApplied)
        {
            return;
        }

        // A document tab opens down into the frame below it; a tool tab, on the strip under its frame, opens up.
        var background = GetValue(BackgroundProperty);
        var borderBrush = GetValue(BorderBrushProperty);
        double r = CornerRadius;
        double t = BorderThickness;

        var (thickness, corner) = _tabSet.IsDocument
            ? (new Thickness(t, t, t, 0), new CornerRadius(r, r, 0, 0))
            : (new Thickness(t, 0, t, t), new CornerRadius(0, 0, r, r));
        DrawBackgroundAndBorder(context, GetSnappedBorderBounds(Bounds), background, borderBrush, thickness, corner);
    }
}
