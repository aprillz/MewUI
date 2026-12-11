using Aprillz.MewUI.Controls;
using Aprillz.MewUI.MewDock.Model;
using Aprillz.MewUI.Platform;

using DockModel = Aprillz.MewUI.MewDock.Model.Model;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// The title bar of a tool group and of a revealed auto-hide panel: the title of the shown pane and the menu,
/// pin and close buttons. Dragging it moves what it names. It reports <see cref="VisualStateFlags.Active"/> while
/// its group or panel is the active one.
/// </summary>
/// <remarks>
/// A template shows <see cref="Title"/> and may register <see cref="PART_MENU_BUTTON"/>,
/// <see cref="PART_PIN_BUTTON"/> and <see cref="PART_CLOSE_BUTTON"/>; a button it leaves out is not offered.
/// </remarks>
[TemplatePart(PART_MENU_BUTTON, typeof(Button))]
[TemplatePart(PART_PIN_BUTTON, typeof(Button))]
[TemplatePart(PART_CLOSE_BUTTON, typeof(Button))]
public sealed class DockCaption : ContentControl, IToolHeader
{
    static DockCaption() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DockCaption>(DockStyles.CreateCaptionStyle);

    /// <summary>The name of the optional button that opens the caption's menu.</summary>
    public const string PART_MENU_BUTTON = "PART_MenuButton";

    /// <summary>The name of the optional button that auto-hides a docked group or docks a revealed pane.</summary>
    public const string PART_PIN_BUTTON = "PART_PinButton";

    /// <summary>The name of the optional button that closes the shown pane.</summary>
    public const string PART_CLOSE_BUTTON = "PART_CloseButton";

    private static readonly MewPropertyKey<string> TitlePropertyKey =
        MewProperty<string>.RegisterReadOnly<DockCaption>(nameof(Title), string.Empty, MewPropertyOptions.AffectsLayout);

    /// <summary>Identifies <see cref="Title"/>, for a template binding.</summary>
    public static readonly MewProperty<string> TitleProperty = TitlePropertyKey.Property;

    private static readonly MewPropertyKey<bool> IsAutoHiddenPropertyKey =
        MewProperty<bool>.RegisterReadOnly<DockCaption>(nameof(IsAutoHidden), false, MewPropertyOptions.AffectsRender);

    /// <summary>Identifies <see cref="IsAutoHidden"/>, for a style condition.</summary>
    public static readonly MewProperty<bool> IsAutoHiddenProperty = IsAutoHiddenPropertyKey.Property;

    private readonly DockModel _model;
    private readonly Func<string?> _title;
    private readonly Func<Node?> _dragNode;
    private readonly Func<bool> _isActive;
    private readonly ObservableValue<string> _pinToolTip;
    private readonly Action _onPin;
    private readonly Action _onClose;
    private readonly Action<Point> _floatOut;
    private readonly Action<ContextMenu, CommandScope> _buildMenu;
    private readonly TextBlock _label;
    private readonly Button _menuButton;
    private Button? _menuPart;
    private Button? _pinPart;
    private Button? _closePart;

    private DockCaption(
        DockModel model,
        Func<string?> title,
        Func<Node?> dragNode,
        Func<bool> isActive,
        bool isAutoHidden,
        ObservableValue<string> pinToolTip,
        Action onPin,
        Action onClose,
        Action<ContextMenu, CommandScope> buildMenu,
        Action<Point> floatOut)
    {
        _model = model;
        _title = title;
        _dragNode = dragNode;
        _isActive = isActive;
        _pinToolTip = pinToolTip;
        _onPin = onPin;
        _onClose = onClose;
        _floatOut = floatOut;
        _buildMenu = buildMenu;
        SetValue(IsAutoHiddenPropertyKey, isAutoHidden);

        _label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };

        _menuButton = new DockGlyphButton { Kind = DockGlyphKind.Menu };
        _menuButton.Click += ShowMenu;
        _menuButton.ToolTip = ToolTipLabel(MewUIDockString.ToolTipOptions);
        var pin = new DockGlyphButton { Kind = isAutoHidden ? DockGlyphKind.Pin : DockGlyphKind.Unpin };
        pin.Click += onPin;
        pin.ToolTip = ToolTipLabel(pinToolTip);
        var close = new DockGlyphButton { Kind = DockGlyphKind.Close };
        close.Click += onClose;
        close.ToolTip = ToolTipLabel(MewUIDockString.ToolTipClose);

        var dock = new DockPanel { LastChildFill = true, Spacing = 2 };
        dock.Add(close.DockRight());
        dock.Add(pin.DockRight());
        dock.Add(_menuButton.DockRight());
        dock.Add(_label);
        Content = dock;

        CanDrag = true;
        Refresh();
    }

    /// <summary>Gets the title of the pane the caption names.</summary>
    public string Title => GetValue(TitleProperty);

    /// <summary>Gets whether the caption belongs to a revealed auto-hide panel rather than a docked or floating tool group.</summary>
    public bool IsAutoHidden => GetValue(IsAutoHiddenProperty);

    /// <summary>Shows the current title and re-reads whether the caption's group is the active one.</summary>
    public void Refresh()
    {
        string title = _title() ?? MewUIDockString.TitleUnnamedTab.Value;
        SetValue(TitlePropertyKey, title);
        _label.Text = title;
        InvalidateVisualState();
    }

    void IToolHeader.Refresh() => Refresh();

    private static TextBlock ToolTipLabel(ObservableValue<string> source) => new TextBlock().BindText(source);

    /// <summary>The caption of a docked or floating tool group: it drags the whole group, and its pin auto-hides the group.</summary>
    internal static DockCaption ForTool(TabSetNode tabSet, Action<TabNode> close) => new(
        tabSet.Model,
        () => tabSet.GetSelectedNode()?.Name,
        () => tabSet,
        () => ReferenceEquals(tabSet.Model.FocusedTabSet, tabSet),
        isAutoHidden: false,
        MewUIDockString.ToolTipAutoHide,
        () => tabSet.Model.DoAction(DockAction.UnpinTool(tabSet.GetId())),
        () => CloseSelected(close, tabSet.GetSelectedNode()),
        (menu, commands) =>
        {
            DockMenuCommands.Add(menu, commands, "floatGroup", MewUIDockString.MenuFloat.Value, () => tabSet.Model.DoAction(DockAction.PopoutTabset(tabSet.GetId())));
            DockMenuCommands.Add(menu, commands, "autoHide", MewUIDockString.MenuAutoHide.Value, () => tabSet.Model.DoAction(DockAction.UnpinTool(tabSet.GetId())));
            DockMenuCommands.Add(menu, commands, "close", MewUIDockString.MenuClose.Value, () => CloseSelected(close, tabSet.GetSelectedNode()),
                tabSet.GetSelectedNode()?.IsEnableClose ?? false);
        },
        position => tabSet.Model.DoAction(DockAction.PopoutTabset(tabSet.GetId(), position: position)));

    /// <summary>The caption of a revealed auto-hide panel: it drags the revealed tool, and its pin docks that tool.</summary>
    internal static DockCaption ForBorder(BorderNode border, Action<TabNode> close) => new(
        border.Model,
        () => border.GetSelectedNode()?.Name,
        () => border.GetSelectedNode(),
        () => border.Selected != -1 && border.Model.FocusedTabSet is null,
        isAutoHidden: true,
        MewUIDockString.ToolTipDock,
        () => Pin(border),
        () => CloseSelected(close, border.GetSelectedNode()),
        (menu, commands) =>
        {
            DockMenuCommands.Add(menu, commands, "dock", MewUIDockString.MemuDock.Value, () => Pin(border));
            DockMenuCommands.Add(menu, commands, "float", MewUIDockString.MenuFloat.Value, () => Float(border));
            DockMenuCommands.Add(menu, commands, "close", MewUIDockString.MenuClose.Value, () => CloseSelected(close, border.GetSelectedNode()),
                border.GetSelectedNode()?.IsEnableClose ?? false);
        },
        position =>
        {
            if (border.GetSelectedNode() is TabNode selected)
            {
                border.Model.DoAction(DockAction.PopoutTab(selected.GetId(), position: position));
            }
        });

    private static void Pin(BorderNode border)
    {
        if (border.GetSelectedNode() is TabNode selected)
        {
            border.Model.DoAction(DockAction.PinTool(selected.GetId()));
        }
    }

    private static void Float(BorderNode border)
    {
        if (border.GetSelectedNode() is TabNode selected)
        {
            border.Model.DoAction(DockAction.PopoutTab(selected.GetId()));
        }
    }

    /// <summary>A tool that does not allow closing stays; the host may also keep one it is asked about.</summary>
    private static void CloseSelected(Action<TabNode> close, TabNode? selected)
    {
        if (selected is not null && selected.IsEnableClose)
        {
            close(selected);
        }
    }

    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        if (_isActive())
        {
            state = state with { Flags = state.Flags | VisualStateFlags.Active };
        }
        return state;
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _menuPart = GetTemplateChild<Button>(PART_MENU_BUTTON);
        if (_menuPart is not null)
        {
            _menuPart.Click += ShowMenu;
            _menuPart.ToolTip ??= ToolTipLabel(MewUIDockString.ToolTipOptions);
        }

        _pinPart = GetTemplateChild<Button>(PART_PIN_BUTTON);
        if (_pinPart is not null)
        {
            _pinPart.Click += _onPin;
            _pinPart.ToolTip ??= ToolTipLabel(_pinToolTip);
        }

        _closePart = GetTemplateChild<Button>(PART_CLOSE_BUTTON);
        if (_closePart is not null)
        {
            _closePart.Click += _onClose;
            _closePart.ToolTip ??= ToolTipLabel(MewUIDockString.ToolTipClose);
        }
    }

    protected override void OnTemplateDetached()
    {
        if (_menuPart is not null)
        {
            _menuPart.Click -= ShowMenu;
            _menuPart = null;
        }
        if (_pinPart is not null)
        {
            _pinPart.Click -= _onPin;
            _pinPart = null;
        }
        if (_closePart is not null)
        {
            _closePart.Click -= _onClose;
            _closePart = null;
        }
        base.OnTemplateDetached();
    }

    protected override void OnDragStarting(DragStartingEventArgs e)
    {
        base.OnDragStarting(e);
        if (_dragNode() is not Node node)
        {
            e.Cancel = true;
            return;
        }
        string title = _title() ?? MewUIDockString.TitleUnnamedTab.Value;
        _model.SetDraggingNode(node); // tear-off: hide the dragged group/tool in place for the duration of the drag
        var data = new DataObject();
        data.SetData(FlexLayoutView.DragFormat, node);
        e.Data = data;
        e.AllowedEffects = DragDropEffects.Move;
        e.Preview = new DragPreviewContent
        {
            Scope = DragPreviewScope.CrossWindow,
            // A whole tool group (the drag node is a tabset) shows its tab count; a single revealed tool shows 1.
            Element = DockDragPreview.BuildGroup(title, node is TabSetNode tabSet ? tabSet.Children.Count : 1),
            MaxWidth = 240,
            Hotspot = new Point(14, 12),
            Opacity = 0.9,
        };
    }

    protected override void OnDragCompleted(DragCompletedEventArgs e)
    {
        base.OnDragCompleted(e);
        _model.SetDraggingNode(null); // stop hiding before any move rebuilds, so the node shows at its new spot
        if (!e.WasCanceled && e.FinalEffect != DragDropEffects.Move)
        {
            _floatOut(e.ScreenPosition);
        }
    }

    private void ShowMenu()
    {
        var menu = new ContextMenu();
        var commands = new CommandScope();
        _buildMenu(menu, commands);
        menu.SetCommandTarget(CommandTarget.From(commands));
        menu.Placement = MenuPlacement.Below;
        menu.Show(_menuPart ?? _menuButton);
    }
}
