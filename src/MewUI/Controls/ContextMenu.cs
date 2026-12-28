using System.ComponentModel;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A context menu popup control for displaying menu items.
/// </summary>
[TemplatePart(PART_ITEMS_HOST, typeof(Border), IsRequired = true)]
public sealed partial class ContextMenu : Control, ICommandSource, IVisualTreeHost
{
    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ContextMenu>(DefaultStyles.CreateContextMenuStyle);

    // Owner context captured at Show (or inherited from the parent menu / preset by MenuBar):
    // command items resolve CanExecute, execution and shortcut labels against it so popup focus
    // never changes the semantic target.
    private CommandTarget _capturedCommandTarget;
    private CommandTarget? _presetCommandTarget;

    // Set for a menu opened for a surface without a window (a tray icon), whose commands resolve as that surface's.
    private CommandRouter? _presetCommandRouter;

    // Operand captured with the target: typed handlers act on the item the menu opened over even
    // after the container it came from is recycled to another item.
    private object? _capturedCommandArgument;

    internal const double SubMenuGlyphAreaWidth = 14;
    internal const double ShortcutColumnGap = 12;
    internal const double IconTextGap = 8;
    private readonly ScrollBar _vBar;
    private readonly ScrollController _scroll = new();
    private readonly MenuTextLayouts _textLayouts = new();
    private double _extentHeight;
    private double _viewportHeight;
    private double _verticalOffset;
    private int _hotIndex = -1;
    private ContextMenu? _openSubMenu;
    private int _openSubMenuIndex = -1;
    private ContextMenu? _parentMenu;

    // The bar this menu drops down from: its left and right keys move to the neighboring drop-down.
    private MenuBar? _dropDownOwner;
    private readonly MenuLetterKeys _letterKeys = new();
    private double _maxTextWidth;

    /// <summary>The caption width measure asked for; the render pass must not grant less.</summary>
    internal double MeasuredCaptionWidth => _maxTextWidth;

    /// <summary>The narrowest caption box the last render granted. Reset before a probe render.</summary>
    internal double LastCaptionWidth { get; set; } = double.PositiveInfinity;
    private double _maxShortcutWidth;
    private bool _hasAnyShortcut;
    private bool _hasAnyIcon;
    private bool _hasAnyCheck;

    // Icons are built when their row is first realized and kept across scrolling until the size changes.
    private readonly Dictionary<MenuItem, FrameworkElement> _icons = new();

    // The rows of the entries in view, by entry index, and the rows released from view for reuse.
    private readonly SortedDictionary<int, MenuRow> _rows = new();
    private readonly Stack<MenuRow> _rowPool = new();

    internal MenuTextLayouts TextLayouts => _textLayouts;

    /// <summary>
    /// Gets the menu model.
    /// </summary>
    public Menu Menu { get; }

    /// <summary>
    /// Gets the menu items collection.
    /// </summary>
    public IList<MenuEntry> Items => Menu.Items;

    /// <summary>
    /// Gets or sets the height of menu items.
    /// </summary>
    public static readonly MewProperty<double> ItemHeightProperty =
        MewProperty<double>.Register<ContextMenu>(nameof(ItemHeight), double.NaN, MewPropertyOptions.AffectsLayout);

    /// <summary>Gets or sets the height of menu items.</summary>
    public double ItemHeight
    {
        get => GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    /// <summary>
    /// Gets or sets the padding around menu items.
    /// </summary>
    public static readonly MewProperty<Thickness> ItemPaddingProperty =
        MewProperty<Thickness>.Register<ContextMenu>(nameof(ItemPadding), default, MewPropertyOptions.AffectsLayout);

    /// <summary>Gets or sets the padding around menu items.</summary>
    public Thickness ItemPadding
    {
        get => GetValue(ItemPaddingProperty);
        set => SetValue(ItemPaddingProperty, value);
    }

    public static readonly MewProperty<double> MaxMenuHeightProperty =
        MewProperty<double>.Register<ContextMenu>(nameof(MaxMenuHeight), double.PositiveInfinity, MewPropertyOptions.AffectsLayout);

    /// <summary>
    /// Gets or sets an upper bound on the menu height; the default is no bound.
    /// </summary>
    /// <remarks>
    /// The menu is never taller than the room on the side it opens toward, and scrolls beyond
    /// either limit.
    /// </remarks>
    public double MaxMenuHeight
    {
        get => GetValue(MaxMenuHeightProperty);
        set => SetValue(MaxMenuHeightProperty, value);
    }

    public static readonly MewProperty<MenuPlacement> PlacementProperty =
        MewProperty<MenuPlacement>.Register<ContextMenu>(nameof(Placement), MenuPlacement.Pointer);

    /// <summary>
    /// Gets or sets where the menu opens relative to its placement target.
    /// </summary>
    public MenuPlacement Placement
    {
        get => GetValue(PlacementProperty);
        set => SetValue(PlacementProperty, value);
    }

    public static readonly MewProperty<Point> PlacementOffsetProperty =
        MewProperty<Point>.Register<ContextMenu>(nameof(PlacementOffset), default);

    /// <summary>
    /// Gets or sets a DIP offset applied to the placement, mirrored on the flipped side.
    /// </summary>
    public Point PlacementOffset
    {
        get => GetValue(PlacementOffsetProperty);
        set => SetValue(PlacementOffsetProperty, value);
    }

    public static readonly MewProperty<UIElement?> PlacementTargetProperty =
        MewProperty<UIElement?>.Register<ContextMenu>(nameof(PlacementTarget), null);

    public static readonly MewProperty<bool> IsOpenProperty =
        MewProperty<bool>.Register<ContextMenu>(nameof(IsOpen), false,
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newValue) => self.OnIsOpenChanged(newValue));

    /// <summary>
    /// Gets or sets the element the menu opens on. <see cref="Show(UIElement)"/> sets it, and it is kept
    /// after the menu closes, so a handler that runs then can still read it.
    /// </summary>
    public UIElement? PlacementTarget
    {
        get => GetValue(PlacementTargetProperty);
        set => SetValue(PlacementTargetProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the menu is on screen. Writing true opens it on <see cref="PlacementTarget"/>
    /// as <see cref="Placement"/> directs; a menu the framework closes writes false back without
    /// replacing a binding.
    /// </summary>
    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    /// <summary>Occurs before the menu opens; cancelling keeps it closed.</summary>
    public event EventHandler<CancelEventArgs>? Opening;

    /// <summary>Occurs after the menu opens.</summary>
    public event EventHandler? Opened;

    /// <summary>Occurs after the menu closes, with why it closed.</summary>
    public event EventHandler<PopupClosedEventArgs>? Closed;

    private Popup? _rootPopup;
    private ContextMenu? _subMenuOwner;
    // The style this menu gives the submenus it opens, rebuilt when its item metrics change.
    private MenuStyleSource? _subMenuStyleSource;
    private Func<Window, Rect>? _subMenuPlacement;
    private Rect? _explicitAnchor;
    private MenuPlacement _activePlacement;
    private bool _pinToScreen;
    private bool _showConfigured;
    private bool _syncingOpenState;

    static ContextMenu()
    {
        FocusableProperty.OverrideDefaultValue<ContextMenu>(true);
    }

    /// <summary>
    /// Initializes a new instance of the ContextMenu class.
    /// </summary>
    public ContextMenu()
        : this(new Menu())
    {
    }

    /// <summary>
    /// Initializes a new instance of the ContextMenu class with a menu model.
    /// </summary>
    /// <param name="menu">The menu model.</param>
    public ContextMenu(Menu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        Menu = menu;
        Menu.Changed += OnMenuChanged;
        if (!double.IsNaN(menu.ItemHeight) && menu.ItemHeight > 0)
        {
            ItemHeight = menu.ItemHeight;
        }
        if (menu.ItemPadding is Thickness itemPadding)
        {
            ItemPadding = itemPadding;
        }
        _vBar = new ScrollBar { Orientation = Orientation.Vertical, IsVisible = false, Parent = this };
        _vBar.ValueChanged += v =>
        {
            UpdateScrollFromBar(v);
        };
    }

    private void OnMenuChanged(MenuItem? item, MenuModelChange change)
    {
        if ((change & MenuModelChange.Structure) != 0)
        {
            if (FindVisualRoot() is Window structureWindow)
            {
                CloseDescendants(structureWindow);
            }

            _hotIndex = -1;
            ReleaseRows();
        }

        if ((change & (MenuModelChange.Structure | MenuModelChange.Text |
            MenuModelChange.Command | MenuModelChange.Shortcut)) != 0)
        {
            _textLayouts.Invalidate();
            InvalidateMeasure();
        }

        if ((change & MenuModelChange.Checkable) != 0)
        {
            // A checkable item shows its check where its icon would be, and may be the only reason for that column.
            ResetIcons();
            InvalidateMeasure();
        }

        if ((change & (MenuModelChange.Structure | MenuModelChange.Icon |
            MenuModelChange.Command)) != 0 && FindVisualRoot() is Window window)
        {
            if ((change & (MenuModelChange.Structure | MenuModelChange.Command)) != 0 &&
                !_capturedCommandTarget.IsEmpty)
            {
                UpdateCommandPresentation(window);
            }

            ResetIcons();
            if (HasCommandItems()) window.RegisterCommandSource(this);
            else window.UnregisterCommandSource(this);
            InvalidateMeasure();
        }

        if (item != null && FindRow(item) is MenuRow row)
        {
            row.OnEntryChanged(change);
        }
    }

    private MenuRow? FindRow(MenuItem item)
    {
        foreach (var row in _rows.Values)
        {
            if (ReferenceEquals(row.Entry, item))
            {
                return row;
            }
        }

        return null;
    }

    /// <summary>Adds a command item that uses the command's presentation.</summary>
    public void AddItem(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        Menu.Items.Add(new MenuItem(command));
        _textLayouts.Invalidate();
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Adds a non-executable presentation item.</summary>
    public void AddItem(string text, bool isEnabled = true)
    {
        Menu.Items.Add(new MenuItem(text) { IsEnabled = isEnabled });
        _textLayouts.Invalidate();
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Adds a command item with a presentation and access-key override.</summary>
    public void AddItem(string text, Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        Menu.Items.Add(new MenuItem(text, command));
        _textLayouts.Invalidate();
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>
    /// Adds a command item that passes <paramref name="data"/> as the invocation argument.
    /// </summary>
    public void AddItem(string text, Command command, object? data)
    {
        ArgumentNullException.ThrowIfNull(command);
        Menu.Items.Add(new MenuItem(text, command, data));
        _textLayouts.Invalidate();
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Adds a submenu item.</summary>
    public void AddSubMenu(string text, Menu subMenu, bool isEnabled = true)
    {
        ArgumentNullException.ThrowIfNull(subMenu);
        Menu.SubMenu(text, subMenu, isEnabled);
        _textLayouts.Invalidate();
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Adds an entry built beforehand after the existing items.</summary>
    public void AddEntry(MenuEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Menu.Add(entry);
        _textLayouts.Invalidate();
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Replaces the menu items.</summary>
    public void SetItems(params MenuEntry[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        Items.Clear();
        for (int i = 0; i < items.Length; i++)
        {
            AddEntry(items[i]);
        }
    }

    /// <summary>Adds a separator.</summary>
    public void AddSeparator()
    {
        Menu.Separator();
        _textLayouts.Invalidate();
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>
    /// Presets the command target snapshot the next <see cref="Show(UIElement)"/> resolves against.
    /// Use this for menus whose commands are bound to a standalone scope rather than the visual owner.
    /// </summary>
    public void SetCommandTarget(CommandTarget target)
    {
        if (target.IsEmpty)
            throw new ArgumentException("The command target cannot be empty.", nameof(target));

        _presetCommandTarget = target;
    }

    /// <summary>Marks the menu as the drop-down of a menu bar item, which takes the font of the bar.</summary>
    internal void SetDropDownOwner(MenuBar menuBar)
    {
        _dropDownOwner = menuBar;
        StyleSource = MenuStyleSource.DropDown;
    }

    /// <summary>
    /// The default style of a menu opened from a menu bar or from another menu: the menu style with the theme font
    /// taken out, so the font comes from the owner, and for a submenu also the foreground of its menu and over it
    /// the item metrics of that menu. An application rule for menus goes over both, and a menu opened on any
    /// other element keeps the theme font whatever the font of that element.
    /// </summary>
    private sealed class MenuStyleSource : IOwnerStyleSource
    {
        public static readonly MenuStyleSource DropDown = new(null);

        // The menu whose submenus take its foreground and item metrics; null for a menu bar drop-down.
        private readonly ContextMenu? _menu;
        // By the layers of the default style that lie under them.
        private readonly Style?[] _styles = new Style?[3];

        public MenuStyleSource(ContextMenu? menu) => _menu = menu;

        public Style? GetDefaultStyle(FrameworkElement element, DefaultStyleLayers layers)
        {
            var basedOn = layers == DefaultStyleLayers.None ? null : DefaultStyles.GetStyleForTypeChain(element.GetType());
            if (_menu == null && layers != DefaultStyleLayers.Full)
            {
                return basedOn;
            }

            var cached = _styles[(int)layers];
            if (cached != null && cached.BasedOn == basedOn)
            {
                return cached;
            }

            var setters = new List<SetterBase>(7);
            if (layers == DefaultStyleLayers.Full)
            {
                setters.Add(Setter.Unset(TextElement.FontFamilyProperty));
                setters.Add(Setter.Unset(TextElement.FontSizeProperty));
                setters.Add(Setter.Unset(TextElement.FontWeightProperty));
                if (_menu != null)
                {
                    // A submenu shares the background of its menu, so it takes the foreground that pairs with it.
                    setters.Add(Setter.Unset(TextElement.ForegroundProperty));
                }
            }

            if (_menu != null)
            {
                setters.Add(Setter.Create(ItemHeightProperty, _menu.ItemHeight));
                setters.Add(Setter.Create(ItemPaddingProperty, _menu.ItemPadding));
                setters.Add(Setter.Create(MaxMenuHeightProperty, _menu.MaxMenuHeight));
            }

            var style = new Style(typeof(ContextMenu))
            {
                BasedOn = basedOn,
                Setters = setters,
            };
            style.MarkAsDefaultStyle();
            return _styles[(int)layers] = style;
        }

        public string? GetStyleName(FrameworkElement element) => null;

        public void Clear() => Array.Clear(_styles);
    }

    /// <summary>Makes the menu and its submenus resolve commands through <paramref name="router"/> instead of the hosting window's.</summary>
    internal void SetCommandRouter(CommandRouter router) => _presetCommandRouter = router;

    private CommandRouter RouterFor(Window window) => _presetCommandRouter ?? window.CommandRouter;

    private void UpdateCommandPresentation(Window window)
    {
        foreach (var entry in Menu.Items)
        {
            if (entry is not MenuItem item)
            {
                continue;
            }

            // Predicates answer for rows with no command too, so this runs outside the command branch.
            item.ReevaluateCanClick();

            if (item.Command is Command command)
            {
                bool enabled = RouterFor(window).CanExecute(command, _capturedCommandTarget, ArgumentFor(item));
                string? shortcutText = InputMapResolver.GetEffectiveGestureText(
                    window, command, _capturedCommandTarget.OriginElement, item.CommandData);
                item.ApplyCommandState(enabled, shortcutText);
            }
        }
    }

    /// <summary>
    /// The argument an item invokes with: the value it declares, else the one captured when the
    /// menu opened.
    /// </summary>
    private object? ArgumentFor(MenuItem item) => item.CommandData ?? _capturedCommandArgument;

    private bool HasCommandItems()
    {
        foreach (var entry in Menu.Items)
        {
            if (entry is MenuItem item && item.Command != null)
                return true;
        }

        return false;
    }

    private double ResolveIconSize()
    {
        double size = Theme.Metrics.CommandIconSize;
        return double.IsFinite(size) && size > 0 ? size : 16;
    }

    private bool HasAnyIcon()
    {
        foreach (var entry in Items)
        {
            if (entry is MenuItem item && !item.IsCheckable && item.ResolveIconTemplate() != null)
            {
                return true;
            }
        }

        return false;
    }

    private bool HasAnyCheckable()
    {
        foreach (var entry in Items)
        {
            if (entry is MenuItem item && item.IsCheckable)
            {
                return true;
            }
        }

        return false;
    }

    private FrameworkElement? IconFor(MenuEntry entry)
    {
        // A checkable item keeps the column for its check, so its icon is not shown.
        if (entry is not MenuItem item || item.IsCheckable || item.ResolveIconTemplate() is not IconTemplate template)
        {
            return null;
        }

        if (!_icons.TryGetValue(item, out var icon))
        {
            var size = IconTemplate.ResolveSize(ResolveIconSize(), GetDpi() / 96.0);
            icon = template.Build(size);
            RecordTemplatedParent(icon, this);
            icon.Width = size.Dip;
            icon.Height = size.Dip;
            icon.IsHitTestVisible = false;
            _icons.Add(item, icon);
        }

        return icon;
    }

    /// <summary>Drops the built icons, for a new size or template, and gives the rows in view new ones.</summary>
    private void ResetIcons()
    {
        _icons.Clear();
        foreach (var row in _rows.Values)
        {
            row.Bind(row.Entry, row.Entry is MenuEntry entry ? IconFor(entry) : null);
        }
    }

    /// <summary>
    /// The host part of a template: a <see cref="Border"/> the menu puts its entry rows and scroll bar into. They are
    /// the menu's own working elements, so a template without this part cannot show the entries.
    /// </summary>
    public const string PART_ITEMS_HOST = "PART_ItemsHost";

    private RowsArea? _rowsArea;

    internal override Element? TemplateLayoutArea => _rowsArea;
    private Border? _itemsHost;
    private IDisposable? _itemsHostCorner;

    private Element RowParent => _rowsArea != null ? _rowsArea : this;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _itemsHost = GetRequiredTemplateChild<Border>(PART_ITEMS_HOST);
        _rowsArea = new RowsArea(this);
        MoveRowsTo(_rowsArea);
        _itemsHost.Child = _rowsArea;
        _itemsHostCorner = _itemsHost.ObserveProperty(CornerRadiusProperty, _ => _rowsArea?.InvalidateArrange());
    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();
        if (_itemsHost == null || _rowsArea == null)
        {
            return;
        }

        _itemsHostCorner?.Dispose();
        _itemsHostCorner = null;
        MoveRowsTo(null);
        if (ReferenceEquals(_itemsHost.Child, _rowsArea))
        {
            _itemsHost.Child = null;
        }

        _rowsArea = null;
        _itemsHost = null;
        MoveRowsTo(this);
        InvalidateMeasure();
    }

    private void MoveRowsTo(Element? parent)
    {
        foreach (var row in _rows.Values)
        {
            row.Parent = parent;
        }

        _vBar.Parent = parent;
    }

    /// <summary>Holds the entry rows and the scroll bar in the host part, laying them out as the menu does without a template.</summary>
    private sealed class RowsArea : FrameworkElement, IVisualTreeHost
    {
        private readonly ContextMenu _owner;

        public RowsArea(ContextMenu owner) => _owner = owner;

        protected override Size MeasureContent(Size availableSize) => _owner.MeasureMenu(0);

        protected override void ArrangeContent(Rect bounds) => _owner.ArrangeMenu();

        protected override UIElement? OnHitTest(Point point)
        {
            if (!IsVisible || !IsHitTestVisible || !IsEffectivelyEnabled)
            {
                return null;
            }

            if (_owner._vBar.IsVisible && _owner._vBar.Bounds.Contains(point))
            {
                return _owner._vBar;
            }

            return base.OnHitTest(point);
        }

        protected override ChildClip? GetChildClip(UIElement child) => _owner.GetRowsChildClip(child);

        bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor) => _owner.VisitRows(visitor);
    }

    private void ReleaseRows()
    {
        foreach (var row in _rows.Values)
        {
            ReleaseRow(row);
        }

        _rows.Clear();
    }

    private void ReleaseRow(MenuRow row)
    {
        row.Bind(null, null);
        row.SetIsHighlighted(false);
        row.Parent = null;
        _rowPool.Push(row);
    }

    /// <summary>
    /// Opens the menu on the target as <see cref="Placement"/> directs. Pointer placement opens at
    /// the current pointer position.
    /// </summary>
    public void Show(UIElement placementTarget)
    {
        ArgumentNullException.ThrowIfNull(placementTarget);
        ShowCore(placementTarget, null, Placement, pinToScreen: Placement == MenuPlacement.Pointer);
    }

    /// <summary>
    /// Opens the menu at an explicit window position (a caret, a stored press point), regardless of
    /// <see cref="Placement"/>. The menu and its submenus stay where they opened if the window moves.
    /// </summary>
    public void Show(UIElement placementTarget, Point positionInWindow)
    {
        ArgumentNullException.ThrowIfNull(placementTarget);
        ShowCore(placementTarget, new Rect(positionInWindow.X, positionInWindow.Y, 0, 0), MenuPlacement.Pointer, pinToScreen: true);
    }

    /// <summary>
    /// Opens the menu against an anchor rectangle that is not the target's own bounds (a MenuBar
    /// item cell). Placement follows <see cref="Placement"/>.
    /// </summary>
    internal void Show(UIElement placementTarget, Rect anchorInWindow)
        => ShowCore(placementTarget, anchorInWindow, Placement, pinToScreen: false);

    /// <summary>Closes the menu and the submenus it opened. Closing a closed menu is harmless.</summary>
    public void Close()
    {
        if (IsOpen)
        {
            CommitTargetValue(IsOpenProperty, false);
        }
    }

    /// <summary>Whether the menu was last opened at a point rather than against an anchor.</summary>
    internal bool OpenedAtPoint { get; private set; }

    private void ShowCore(UIElement placementTarget, Rect? anchorInWindow, MenuPlacement placement, bool pinToScreen)
    {
        // Showing an open menu again moves it: the open state is one value, so it closes first.
        Close();

        _explicitAnchor = anchorInWindow;
        _activePlacement = placement;
        _pinToScreen = pinToScreen;
        _showConfigured = true;
        try
        {
            PlacementTarget = placementTarget;
            CommitTargetValue(IsOpenProperty, true);
        }
        finally
        {
            _showConfigured = false;
        }
    }

    private Popup EnsureRootPopup()
    {
        if (_rootPopup == null)
        {
            _rootPopup = new Popup { CustomPlacement = PlaceRootPopup };
            _rootPopup.Opening += OnRootPopupOpening;
            _rootPopup.Opened += OnRootPopupOpened;
            _rootPopup.Closed += OnRootPopupClosed;
        }

        if (!ReferenceEquals(_rootPopup.Content, this))
        {
            _rootPopup.Content = this;
        }

        return _rootPopup;
    }

    private void OnIsOpenChanged(bool newValue)
    {
        if (_syncingOpenState)
        {
            return;
        }

        if (newValue)
        {
            if (!_showConfigured)
            {
                _explicitAnchor = null;
                _activePlacement = Placement;
                _pinToScreen = Placement == MenuPlacement.Pointer;
            }

            var popup = EnsureRootPopup();
            // A submenu stays with the menu it opens from, which may have been left behind by the window.
            popup.PinToScreen = _subMenuOwner == null && _pinToScreen;
            popup.PlacementTarget = _subMenuOwner ?? PlacementTarget;
            popup.IsOpen = true;
        }
        else if (_rootPopup != null)
        {
            _rootPopup.IsOpen = false;
        }
    }

    private void WriteIsOpen(bool value)
    {
        if (IsOpen == value)
        {
            return;
        }

        _syncingOpenState = true;
        try
        {
            CommitTargetValue(IsOpenProperty, value);
        }
        finally
        {
            _syncingOpenState = false;
        }
    }

    private void OnRootPopupOpening(object? sender, CancelEventArgs e)
    {
        var args = new CancelEventArgs();
        Opening?.Invoke(this, args);
        var target = _subMenuOwner ?? PlacementTarget;
        if (args.Cancel || target?.FindVisualRoot() is not Window window)
        {
            e.Cancel = true;
            WriteIsOpen(false);
            return;
        }

        if (_subMenuOwner != null)
        {
            return;
        }

        if (_activePlacement == MenuPlacement.Pointer && _explicitAnchor == null)
        {
            var pointer = window.LastMousePositionDip;
            _explicitAnchor = new Rect(pointer.X, pointer.Y, 0, 0);
        }

        OpenedAtPoint = _pinToScreen;
        _capturedCommandTarget = _presetCommandTarget ?? CommandTarget.From(target);
        _capturedCommandArgument = CommandRouter.ResolveArgument(target);

        UpdateCommandPresentation(window);
        ResetIcons();
        CloseDescendants(window);
        _parentMenu = null;
    }

    private void OnRootPopupOpened(object? sender, EventArgs e)
    {
        if (_subMenuOwner == null && FindVisualRoot() is Window window)
        {
            window.FocusManager.SetFocus(this);
        }

        Opened?.Invoke(this, EventArgs.Empty);
    }

    private void OnRootPopupClosed(object? sender, PopupClosedEventArgs e)
    {
        WriteIsOpen(false);
        Closed?.Invoke(this, e);
    }

    // Measured once the menu is rooted and its style resolves: an unstyled measure sees a zero border,
    // and the caption, the only elastic column, loses its last glyph to the difference.
    private Rect PlaceRootPopup(Window window)
    {
        if (_subMenuPlacement != null)
        {
            return _subMenuPlacement(window);
        }

        var anchor = _explicitAnchor ?? PlacementTarget?.GetBoundsInRoot() ?? default;
        return MeasurePlacement(window, anchor, _activePlacement);
    }

    private Rect MeasurePlacement(Window window, Rect anchor, MenuPlacement placement)
    {
        // Measure without passing infinity into backends that may convert widths to ints.
        var region = window.GetPopupPlacementRegion(anchor, this);
        Measure(new Size(Math.Max(0, region.Width), Math.Max(0, region.Height)));
        var desired = DesiredSize;

        double width = Math.Max(0, desired.Width);
        double height = Math.Max(0, desired.Height);

        double maxH = Math.Max(0, MaxMenuHeight);
        if (maxH > 0)
        {
            height = Math.Min(height, maxH);
        }

        var offset = PlacementOffset;
        double x;
        double y;

        switch (placement)
        {
            case MenuPlacement.Below:
                x = PopupPlacement.ClampHorizontal(anchor.X + offset.X, width, region, floorToLeftEdge: false);
                (y, height) = FitVertically(height, anchor.Bottom + offset.Y, anchor.Y - offset.Y, preferBelow: true, region.Y, region.Bottom);
                break;
            case MenuPlacement.Above:
                x = PopupPlacement.ClampHorizontal(anchor.X + offset.X, width, region, floorToLeftEdge: false);
                (y, height) = FitVertically(height, anchor.Bottom + offset.Y, anchor.Y - offset.Y, preferBelow: false, region.Y, region.Bottom);
                break;
            case MenuPlacement.Right:
                height = Math.Min(height, Math.Max(0, region.Height));
                x = ResolveMainAxis(anchor.Right + offset.X, anchor.X - offset.X - width, width, region.X, region.Right);
                y = ClampCrossAxis(anchor.Y + offset.Y, height, region.Y, region.Bottom);
                break;
            case MenuPlacement.Left:
                height = Math.Min(height, Math.Max(0, region.Height));
                x = ResolveMainAxis(anchor.X - offset.X - width, anchor.Right + offset.X, width, region.X, region.Right);
                y = ClampCrossAxis(anchor.Y + offset.Y, height, region.Y, region.Bottom);
                break;
            default:
                // At the pointer: below it, flipped above it when there is no room below.
                x = PopupPlacement.ClampHorizontal(anchor.X + offset.X, width, region, floorToLeftEdge: false);
                (y, height) = FitVertically(height, anchor.Y + offset.Y, anchor.Y - offset.Y, preferBelow: true, region.Y, region.Bottom);
                break;
        }

        return new Rect(x, y, width, height);
    }

    // The preferred start along the placement axis, the flipped start when the extent runs past the
    // far edge, and the far-edge fallback when the flip runs past the near edge.
    private static double ResolveMainAxis(double preferred, double flipped, double extent, double nearEdge, double farEdge)
    {
        if (preferred + extent <= farEdge)
        {
            return Math.Max(nearEdge, preferred);
        }

        return flipped >= nearEdge ? flipped : Math.Max(nearEdge, farEdge - extent);
    }

    /// <summary>
    /// Places a menu of <paramref name="height"/> below <paramref name="belowStart"/> or above
    /// <paramref name="aboveEnd"/>: the preferred side when it fits, the other side when that fits, and
    /// otherwise the roomier side with the height cut to its room.
    /// </summary>
    private static (double Y, double Height) FitVertically(double height, double belowStart, double aboveEnd, bool preferBelow, double top, double bottom)
    {
        belowStart = Math.Max(top, belowStart);
        aboveEnd = Math.Min(bottom, aboveEnd);
        double roomBelow = Math.Max(0, bottom - belowStart);
        double roomAbove = Math.Max(0, aboveEnd - top);

        bool below;
        if (height <= (preferBelow ? roomBelow : roomAbove))
        {
            below = preferBelow;
        }
        else if (height <= (preferBelow ? roomAbove : roomBelow))
        {
            below = !preferBelow;
        }
        else
        {
            below = preferBelow ? roomBelow >= roomAbove : roomBelow > roomAbove;
            height = below ? roomBelow : roomAbove;
        }

        if (below)
        {
            return (belowStart, height);
        }
        else
        {
            return (aboveEnd - height, height);
        }
    }

    private static double ClampCrossAxis(double preferred, double extent, double nearEdge, double farEdge)
    {
        if (preferred + extent > farEdge)
        {
            preferred = farEdge - extent;
        }

        return Math.Max(nearEdge, preferred);
    }

    // Whole device pixels, like ResolveSeparatorHeight: a row height that covers a fractional pixel
    // puts successive row boundaries on half-pixels, so rows come out a pixel apart from each other
    // and the last one stops short of the content box.
    private double ResolveItemHeight()
    {
        double height = !double.IsNaN(ItemHeight) && ItemHeight > 0
            ? ItemHeight
            : Math.Max(18, Theme.Metrics.BaseControlHeight - 2);

        double dpiScale = GetDpi() / 96.0;
        return Math.Max(1, LayoutRounding.RoundToPixelInt(height, dpiScale)) / dpiScale;
    }

    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);

        // While shown (attached to a window's popup layer), an open menu with command items is a
        // tracked command source so state changes refresh its enabled visuals.
        (oldRoot as Window)?.UnregisterCommandSource(this);
        if (newRoot is Window window && HasCommandItems())
        {
            window.RegisterCommandSource(this);
        }

        if (oldRoot != null && newRoot == null)
        {
            ReleaseRows();
            _icons.Clear();
        }
    }

    void ICommandSource.EvaluateCommandState()
    {
        if (FindVisualRoot() is not Window window)
        {
            return;
        }

        // A row whose item moved hears of it through the model's change notification.
        foreach (var entry in Menu.Items)
        {
            if (entry is not MenuItem item)
            {
                continue;
            }

            item.ReevaluateCanClick();

            if (item.Command is Command command)
            {
                bool enabled = RouterFor(window).CanExecute(command, _capturedCommandTarget, ArgumentFor(item));
                string? shortcutText = InputMapResolver.GetEffectiveGestureText(
                    window, command, _capturedCommandTarget.OriginElement, item.CommandData);
                item.ApplyCommandState(enabled, shortcutText);
            }
        }
    }

    protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        base.OnThemeChanged(oldTheme, newTheme);
        _textLayouts.Invalidate();

        if (oldTheme.Metrics.CommandIconSize != newTheme.Metrics.CommandIconSize &&
            FindVisualRoot() is Window)
        {
            ResetIcons();
            InvalidateMeasure();
        }
    }

    protected override void OnDpiChanged(uint oldDpi, uint newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _textLayouts.Invalidate();
        if (FindVisualRoot() is Window)
        {
            ResetIcons();
            InvalidateMeasure();
        }
    }

    private double GetEntryHeight(MenuEntry entry)
    {
        if (entry is MenuSeparator)
        {
            return ResolveSeparatorHeight();
        }

        return ResolveItemHeight();
    }

    // The margins are rounded to device pixels one by one, so the 1px line sits exactly between them at
    // any scale instead of taking the leftover of a rounded band.
    private double ResolveSeparatorHeight()
    {
        double dpiScale = GetDpi() / 96.0;
        var margin = Theme.Metrics.ItemsContainerPadding;
        int topPx = Math.Max(0, LayoutRounding.RoundToPixelInt(margin.Top, dpiScale));
        int bottomPx = Math.Max(0, LayoutRounding.RoundToPixelInt(margin.Bottom, dpiScale));
        return (topPx + 1 + bottomPx) / dpiScale;
    }

    /// <summary>
    /// Gets the distance from the top of a separator row to its line, in whole device pixels.
    /// </summary>
    internal double ResolveSeparatorLineOffset()
    {
        double dpiScale = GetDpi() / 96.0;
        return Math.Max(0, LayoutRounding.RoundToPixelInt(Theme.Metrics.ItemsContainerPadding.Top, dpiScale)) / dpiScale;
    }

    private void UpdateScrollFromBar(double valueDip)
    {
        if (!_vBar.IsVisible)
        {
            return;
        }

        var dpiScale = GetDpi() / 96.0;
        _scroll.DpiScale = dpiScale;
        _scroll.SetMetricsDip(1, _extentHeight, _viewportHeight);
        if (_scroll.SetOffsetDip(1, valueDip))
        {
            _verticalOffset = _scroll.GetOffsetDip(1);
            ArrangeRows();
            CloseSubMenu();
        }
    }

    private Rect GetContentViewportBounds()
    {
        var dpiScale = GetDpi() / 96.0;
        var innerBounds = _rowsArea != null
            ? _rowsArea.Bounds
            : GetSnappedBorderBounds(Bounds).Deflate(new Thickness(GetBorderVisualInset()));
        // Viewport/clip rect should not shrink due to edge rounding; snap outward.
        return LayoutRounding.SnapViewportRectToPixels(innerBounds.Deflate(Padding), dpiScale);
    }

    private Rect GetItemViewportBounds() => GetContentViewportBounds();

    protected override Size MeasureContent(Size availableSize)
        => IsTemplateApplied ? base.MeasureContent(availableSize) : MeasureMenu(GetBorderVisualInset());

    private Size MeasureMenu(double borderInset)
    {
        double height = 0;
        double itemHeight = ResolveItemHeight();


        var factory = GetGraphicsFactory();
        var style = GetTextRunStyle();
        uint dpi = GetDpi();

        _maxTextWidth = 0;
        _maxShortcutWidth = 0;
        _hasAnyShortcut = false;
        bool hasAnySubMenu = false;
        _hasAnyIcon = HasAnyIcon();
        _hasAnyCheck = HasAnyCheckable();

        foreach (var entry in Items)
        {
            if (entry is MenuSeparator)
            {
                height += ResolveSeparatorHeight();
                continue;
            }

            if (entry is MenuItem item)
            {
                var text = GetDisplayText(item);
                var size = _textLayouts.Measure(factory, text, dpi, in style, letterSpacing: LetterSpacing);
                _maxTextWidth = Math.Max(_maxTextWidth, size.Width);

                var shortcutText = item.GetShortcutDisplayText();
                if (!string.IsNullOrEmpty(shortcutText))
                {
                    _hasAnyShortcut = true;
                    var shortcutSize = _textLayouts.Measure(
                        factory, shortcutText, dpi, in style, TextAlignment.Right, LetterSpacing);
                    _maxShortcutWidth = Math.Max(_maxShortcutWidth, shortcutSize.Width);
                }

                hasAnySubMenu |= item.SubMenu != null;

                height += itemHeight;
            }
        }

        double maxWidth = Math.Ceiling(_maxTextWidth) + ItemPadding.HorizontalThickness;

        if (_hasAnyIcon || _hasAnyCheck)
        {
            maxWidth += ResolveIconSize() + IconTextGap;
        }

        if (_hasAnyShortcut)
        {
            maxWidth += ShortcutColumnGap + Math.Ceiling(_maxShortcutWidth);
        }

        if (hasAnySubMenu)
        {
            maxWidth += SubMenuGlyphAreaWidth;
        }

        double contentW = maxWidth + Padding.HorizontalThickness;
        double contentH = height + Padding.VerticalThickness;

        _extentHeight = height;

        // Placement also cuts the height to the room on the opening side; the rest scrolls.
        double maxH = Math.Max(0, MaxMenuHeight);
        if (maxH > 0)
        {
            contentH = Math.Min(contentH, maxH);
        }

        _viewportHeight = Math.Max(0, contentH - Padding.VerticalThickness);

        var desired = new Size(contentW, contentH).Inflate(new Thickness(borderInset));

        // Popup placement snaps the origin to a device pixel, so a fractional width puts the right
        // edge off the grid and the arrange-time border snap rounds it back inward. The caption is the
        // only elastic column, so it would pay that pixel; a whole-pixel width makes the snap a no-op.
        double dpiScale = GetDpi() / 96.0;
        double snappedW = LayoutRounding.CeilToPixelInt(desired.Width, dpiScale) / dpiScale;
        return new Size(snappedW, desired.Height);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        base.ArrangeContent(bounds);
        if (!IsTemplateApplied)
        {
            ArrangeMenu();
        }
    }

    private void ArrangeMenu()
    {
        var dpiScale = GetDpi() / 96.0;
        var contentBounds = GetContentViewportBounds();
        _viewportHeight = Math.Max(0, contentBounds.Height);

        // The viewport was snapped outward to whole pixels while the extent is the raw measured sum,
        // so the two have to be brought onto the same pixel grid before they are compared. Comparing
        // across grids leaves a residue in DIPs that does not shrink as the scale factor grows, and
        // past roughly 2x it exceeds the one pixel of slack and a menu that fits reports a scroll bar.
        int extentPx = LayoutRounding.CeilToPixelInt(_extentHeight, dpiScale);
        int viewportPx = LayoutRounding.CeilToPixelInt(_viewportHeight, dpiScale);
        bool needV = extentPx > viewportPx + 1;
        _vBar.IsVisible = needV;

        if (!needV)
        {
            _verticalOffset = 0;
            _vBar.Value = 0;
            _vBar.Arrange(Rect.Empty);
            ArrangeRows();
            return;
        }

        _scroll.DpiScale = dpiScale;
        _scroll.SetMetricsDip(1, _extentHeight, _viewportHeight);
        _scroll.SetOffsetDip(1, _verticalOffset);
        _verticalOffset = _scroll.GetOffsetDip(1);

        _vBar.Minimum = 0;
        _vBar.Maximum = _scroll.GetMaxDip(1);
        _vBar.ViewportSize = _viewportHeight;
        _vBar.SmallChange = Theme.Metrics.ScrollBarSmallChange;
        _vBar.LargeChange = Theme.Metrics.ScrollBarLargeChange;
        _vBar.Value = _verticalOffset;

        // Overlay: scrollbar sits on top of content at the right edge.
        double t = Theme.Metrics.ScrollBarHitThickness;
        _vBar.Arrange(new Rect(
            contentBounds.Right - t,
            contentBounds.Y,
            t,
            contentBounds.Height));
        ArrangeRows();
    }

    /// <summary>
    /// Gives each entry in view a row and lays it out, and releases the rows of entries that left the view.
    /// </summary>
    private void ArrangeRows()
    {
        if (Bounds.IsEmpty)
        {
            return;
        }

        var contentBounds = GetItemViewportBounds();
        double dpiScale = GetDpi() / 96.0;
        double radius = CornerRadius;
        double borderInset = GetBorderVisualInset();
        if (_itemsHost != null)
        {
            radius = _itemsHost.CornerRadius;
            borderInset = _itemsHost.BorderThickness <= 0 ? 0 : LayoutRounding.SnapThicknessToPixels(_itemsHost.BorderThickness, dpiScale, 1);
        }

        double itemRadius = Math.Max(0, LayoutRounding.RoundToPixel(radius, dpiScale) - borderInset);
        var columns = new MenuRowColumns(
            ResolveIconSize(), _hasAnyIcon || _hasAnyCheck, _maxShortcutWidth, _hasAnyShortcut, ItemPadding, itemRadius);

        int first = -1;
        int last = -2;
        double y = contentBounds.Y - _verticalOffset;
        for (int index = 0; index < Items.Count; index++)
        {
            double height = GetEntryHeight(Items[index]);
            double rowTop = LayoutRounding.RoundToPixel(y, dpiScale);
            double rowBottom = LayoutRounding.RoundToPixel(y + height, dpiScale);
            if (rowTop >= contentBounds.Bottom)
            {
                break;
            }

            if (rowBottom > contentBounds.Y)
            {
                if (first < 0)
                {
                    first = index;
                }

                last = index;
            }

            y += height;
        }

        List<int>? leaving = null;
        foreach (var (index, row) in _rows)
        {
            if (index < first || index > last || !ReferenceEquals(row.Entry, Items[index]))
            {
                (leaving ??= []).Add(index);
            }
        }

        if (leaving != null)
        {
            foreach (int index in leaving)
            {
                ReleaseRow(_rows[index]);
                _rows.Remove(index);
            }
        }

        y = contentBounds.Y - _verticalOffset;
        for (int index = 0; index <= last; index++)
        {
            var entry = Items[index];
            double height = GetEntryHeight(entry);
            if (index >= first)
            {
                // Snapped as the menu once snapped the rows it drew itself, so they tile without a seam.
                double rowTop = LayoutRounding.RoundToPixel(y, dpiScale);
                double rowBottom = LayoutRounding.RoundToPixel(y + height, dpiScale);
                if (!_rows.TryGetValue(index, out var row))
                {
                    row = _rowPool.Count > 0 ? _rowPool.Pop() : new MenuRow(this);
                    row.Parent = RowParent;
                    row.Bind(entry, IconFor(entry));
                    _rows.Add(index, row);
                }

                row.Columns = columns;
                row.SetIsHighlighted(IsHighlighted(index));
                var rect = new Rect(contentBounds.X, rowTop, contentBounds.Width, rowBottom - rowTop);
                row.Measure(rect.Size);
                row.Arrange(rect);
            }

            y += height;
        }
    }

    private bool IsHighlighted(int index) => index >= 0 && (index == _hotIndex || index == _openSubMenuIndex);

    private void UpdateRowHighlight(int index)
    {
        if (index >= 0 && _rows.TryGetValue(index, out var row))
        {
            row.SetIsHighlighted(IsHighlighted(index));
        }
    }

    private void SetHotIndex(int index)
    {
        if (_hotIndex != index)
        {
            int previous = _hotIndex;
            _hotIndex = index;
            UpdateRowHighlight(previous);
            UpdateRowHighlight(index);
        }
    }

    private void SetOpenSubMenuIndex(int index)
    {
        if (_openSubMenuIndex != index)
        {
            int previous = _openSubMenuIndex;
            _openSubMenuIndex = index;
            UpdateRowHighlight(previous);
            UpdateRowHighlight(index);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!e.Handled)
        {
            // Prevent bubbling to the popup owner (e.g. text inputs capture the mouse on left-click,
            // which would swallow the subsequent mouse-up that activates the menu item).
            e.Handled = true;
        }
    }

    private protected override void OnMouseLeaveCore(ref PointerInput input)
    {
        base.OnMouseLeaveCore(ref input);
        SetHotIndex(-1);
    }

    private protected override void OnMouseWheelCore(ref PointerInput input)
    {
        base.OnMouseWheelCore(ref input);
        if (input.Handled || !_vBar.IsVisible)
        {
            return;
        }

        double scrollDip = -input.Delta.Y * Theme.Metrics.ScrollWheelStep;
        if (Math.Abs(scrollDip) < 0.5)
        {
            return;
        }

        var dpiScale = GetDpi() / 96.0;
        _scroll.DpiScale = dpiScale;
        _scroll.SetMetricsDip(1, _extentHeight, _viewportHeight);
        if (_scroll.ScrollByDip(1, scrollDip))
        {
            _verticalOffset = _scroll.GetOffsetDip(1);
            _vBar.Value = _verticalOffset;
            ArrangeRows();
            CloseSubMenu();
            input.Handled = true;
        }
    }

    private protected override void OnMouseMoveCore(ref PointerInput input)
    {
        if (Automation.AutomationGate.IsSupported)
        {
            QueueHotEntryAnnouncement(input.Position);
        }

        base.OnMouseMoveCore(ref input);
        if (input.Handled)
        {
            return;
        }

        int index = HitTestEntryIndex(TransformFromRoot(input.Position));

        // The menu under the pointer takes the keys, except over the row whose submenu is open, so the
        // pointer passing back over that row leaves the submenu open.
        if (index >= 0 && index != _openSubMenuIndex && !IsFocused)
        {
            Focus();
        }

        SetHotIndex(index);

        if (index >= 0 && index < Items.Count && Items[index] is MenuItem item && item.SubMenu != null && item.IsEffectivelyEnabled)
        {
            if (_openSubMenuIndex != index)
            {
                if (TryGetEntryRowBounds(index, out var rowBounds))
                {
                    OpenSubMenu(index, item.SubMenu, rowBounds);
                }
            }
        }
        else
        {
            // If the user hovers a non-submenu item inside this menu, close the currently open submenu.
            if (index != -1)
            {
                CloseSubMenu();
            }
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (!IsEffectivelyEnabled || e.Handled || e.Button != MouseButton.Left)
        {
            return;
        }

        int index = HitTestEntryIndex(TransformFromRoot(e.Position));
        if (index < 0 || index >= Items.Count)
        {
            return;
        }

        if (Items[index] is MenuItem item && item.IsEffectivelyEnabled)
        {
            if (item.SubMenu != null)
            {
                if (TryGetEntryRowBounds(index, out var rowBounds))
                {
                    OpenSubMenu(index, item.SubMenu, rowBounds);
                    e.Handled = true;
                }

                return;
            }

            InvokeItem(item);

            var root = FindVisualRoot();
            if (root is Window window)
            {
                CloseHierarchy(window);
            }

            e.Handled = true;
        }
    }

    private void InvokeItem(MenuItem item)
    {
        if (item.Command is Command command)
        {
            if (FindVisualRoot() is Window window)
            {
                RouterFor(window).TryExecuteFromInput(command, _capturedCommandTarget, this, ArgumentFor(item));
            }

        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Automation.AutomationGate.IsSupported)
        {
            QueueHotEntryAnnouncementAfterKey();
        }

        base.OnKeyDown(e);

        // A key an open submenu left unhandled bubbles here; only the menu that has the focus answers.
        if (e.Handled || !IsFocused || e.AltKey || e.ControlKey || e.MetaKey || FindVisualRoot() is not Window window)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                CloseLevelFromKeyboard(window);
                break;
            case Key.Down:
                MoveHotFromKeyboard(_hotIndex, 1);
                break;
            case Key.Up:
                MoveHotFromKeyboard(_hotIndex, -1);
                break;
            case Key.Tab:
                // As in Qt menus outside Apple platforms; left to the window, Tab would move the focus out
                // and close the menu.
                MoveHotFromKeyboard(_hotIndex, e.ShiftKey ? -1 : 1);
                break;
            case Key.Home:
                MoveHotFromKeyboard(-1, 1);
                break;
            case Key.End:
                MoveHotFromKeyboard(Items.Count, -1);
                break;
            case Key.Right:
                if (!TryEnterSubMenuFromKeyboard(_hotIndex))
                {
                    RootMenu()._dropDownOwner?.MoveDropDownFromKeyboard(1);
                }

                break;
            case Key.Left:
                if (_parentMenu != null)
                {
                    _parentMenu.CloseSubMenuFromKeyboard();
                }
                else
                {
                    _dropDownOwner?.MoveDropDownFromKeyboard(-1);
                }

                break;
            case Key.Enter:
                ActivateHotFromKeyboard(window);
                break;
            default:
                HandleLetterKey(e, window);
                return;
        }

        // Handled even when nothing moved, so the keys never reach the element the menu opened on.
        e.Handled = true;
    }

    /// <summary>
    /// Escape backs out one level: an open submenu, else this menu, handing the keys to whatever opened it.
    /// </summary>
    private void CloseLevelFromKeyboard(Window window)
    {
        if (_openSubMenu != null)
        {
            CloseSubMenuFromKeyboard();
        }
        else if (_parentMenu != null)
        {
            _parentMenu.CloseSubMenuFromKeyboard();
        }
        else if (_dropDownOwner != null)
        {
            _dropDownOwner.CloseDropDownFromKeyboard();
        }
        else
        {
            window.ClosePopup(this);
        }
    }

    private ContextMenu RootMenu()
    {
        var menu = this;
        while (menu._parentMenu != null)
        {
            menu = menu._parentMenu;
        }

        return menu;
    }

    /// <summary>
    /// Takes the keys and highlights the first selectable entry, or the last when <paramref name="fromEnd"/>.
    /// </summary>
    internal void EnterFromKeyboard(bool fromEnd)
    {
        Focus();
        MoveHotFromKeyboard(fromEnd ? Items.Count : -1, fromEnd ? -1 : 1);
    }

    /// <summary>
    /// Highlights the next selectable entry past <paramref name="from"/> in <paramref name="direction"/>,
    /// wrapping around the ends; an index outside the items starts from the end the direction leaves.
    /// </summary>
    private void MoveHotFromKeyboard(int from, int direction)
    {
        int count = Items.Count;
        if (from < 0 || from >= count)
        {
            from = direction > 0 ? -1 : count;
        }

        for (int step = 1; step <= count; step++)
        {
            int index = (((from + (step * direction)) % count) + count) % count;
            if (Items[index] is not MenuItem item || !item.IsEffectivelyEnabled)
            {
                continue;
            }

            if (_openSubMenu != null && index != _openSubMenuIndex)
            {
                CloseSubMenu();
            }

            EnsureEntryVisible(index);
            SetHotIndex(index);
            return;
        }
    }

    /// <summary>Opens the submenu of the entry at <paramref name="index"/> and gives it the keys.</summary>
    private bool TryEnterSubMenuFromKeyboard(int index)
    {
        if (index < 0 || index >= Items.Count || Items[index] is not MenuItem item ||
            item.SubMenu == null || !item.IsEffectivelyEnabled)
        {
            return false;
        }

        if (_openSubMenu == null || _openSubMenuIndex != index)
        {
            EnsureEntryVisible(index);
            if (!TryGetEntryRowBounds(index, out var rowBounds))
            {
                return false;
            }

            OpenSubMenu(index, item.SubMenu, rowBounds);
        }

        SetHotIndex(index);
        _openSubMenu?.EnterFromKeyboard(fromEnd: false);
        return true;
    }

    /// <summary>Closes the open submenu and takes the keys back with its row highlighted.</summary>
    private void CloseSubMenuFromKeyboard()
    {
        int index = _openSubMenuIndex;
        CloseSubMenu();
        Focus();
        SetHotIndex(index);
    }

    private void ActivateHotFromKeyboard(Window window)
    {
        // With nothing highlighted, Enter highlights the first item, as Qt menus do.
        if (_hotIndex < 0)
        {
            MoveHotFromKeyboard(-1, 1);
            return;
        }

        if (_hotIndex >= Items.Count || Items[_hotIndex] is not MenuItem item || !item.IsEffectivelyEnabled)
        {
            return;
        }

        if (item.SubMenu != null)
        {
            TryEnterSubMenuFromKeyboard(_hotIndex);
            return;
        }

        InvokeItem(item);
        CloseHierarchy(window);
    }

    /// <summary>Scrolls the menu so the whole row of the entry at <paramref name="index"/> is in view.</summary>
    private void EnsureEntryVisible(int index)
    {
        if (!_vBar.IsVisible || index < 0 || index >= Items.Count)
        {
            return;
        }

        double top = 0;
        for (int entryIndex = 0; entryIndex < index; entryIndex++)
        {
            top += GetEntryHeight(Items[entryIndex]);
        }

        double bottom = top + GetEntryHeight(Items[index]);
        double offset;
        if (top < _verticalOffset)
        {
            offset = top;
        }
        else if (bottom > _verticalOffset + _viewportHeight)
        {
            offset = bottom - _viewportHeight;
        }
        else
        {
            return;
        }

        _scroll.DpiScale = GetDpi() / 96.0;
        _scroll.SetMetricsDip(1, _extentHeight, _viewportHeight);
        if (_scroll.SetOffsetDip(1, offset))
        {
            _verticalOffset = _scroll.GetOffsetDip(1);
            _vBar.Value = _verticalOffset;
            ArrangeRows();
        }
    }

    private static string GetDisplayText(MenuItem item)
        => item.GetParsedText().displayText;

    /// <summary>
    /// Highlights the item a letter key selects, and activates it when the letter is its own access key.
    /// </summary>
    private void HandleLetterKey(KeyEventArgs e, Window window)
    {
        if (!_letterKeys.TryFind(Items, e.Key, _hotIndex, out int index, out bool activate))
        {
            return;
        }

        e.Handled = true;
        if (_openSubMenu != null && index != _openSubMenuIndex)
        {
            CloseSubMenu();
        }

        EnsureEntryVisible(index);
        SetHotIndex(index);
        if (activate)
        {
            ActivateHotFromKeyboard(window);
        }
    }

    private void OnSubMenuClosed(object? sender, PopupClosedEventArgs e)
    {
        if (_openSubMenu != null && ReferenceEquals(sender, _openSubMenu))
        {
            _openSubMenu = null;
            SetOpenSubMenuIndex(-1);
        }
    }

    private void OpenSubMenu(int index, Menu subMenu, Rect ownerRowBounds)
    {
        var root = FindVisualRoot();
        if (root is not Window window)
        {
            return;
        }

        CloseSubMenu();

        // The submenu's own item metrics, set from its model, go over those of this menu.
        var subMenuPopup = new ContextMenu(subMenu) { StyleSource = _subMenuStyleSource ??= new MenuStyleSource(this) };
        CopyBackdropLookTo(subMenuPopup);
        subMenuPopup._parentMenu = this;

        // Sub-menus inherit the same target snapshot so nesting never re-targets commands.
        subMenuPopup._capturedCommandTarget = _capturedCommandTarget;
        subMenuPopup._capturedCommandArgument = _capturedCommandArgument;
        subMenuPopup._presetCommandRouter = _presetCommandRouter;
        subMenuPopup.PlacementTarget = PlacementTarget;
        subMenuPopup.UpdateCommandPresentation(window);

        // The submenu's popup belongs to this menu, while PlacementTarget stays what the root opened on.
        subMenuPopup._subMenuOwner = this;
        subMenuPopup._subMenuPlacement = placementWindow => MeasureSubMenuPlacement(placementWindow, subMenuPopup, ownerRowBounds);
        subMenuPopup.Closed += OnSubMenuClosed;
        subMenuPopup.IsOpen = true;
        if (subMenuPopup.IsOpen)
        {
            _openSubMenu = subMenuPopup;
            SetOpenSubMenuIndex(index);
        }
    }

    private Rect MeasureSubMenuPlacement(Window window, ContextMenu subMenuPopup, Rect ownerRowBounds)
    {
        var region = window.GetPopupPlacementRegion(ownerRowBounds, this);
        subMenuPopup.Measure(new Size(Math.Max(0, region.Width), Math.Max(0, region.Height)));
        var desired = subMenuPopup.DesiredSize;

        double width = Math.Max(0, desired.Width);
        double height = Math.Max(0, desired.Height);
        double maxH = Math.Max(0, subMenuPopup.MaxMenuHeight);
        if (maxH > 0)
        {
            height = Math.Min(height, maxH);
        }
        height = Math.Min(height, Math.Max(0, region.Height));

        // Place to the right of the row (WPF-like), clamped to the placement region.
        const double horizontalOffset = 2;
        double verticalOffset = -(BorderThickness + Padding.Top);
        double x = ownerRowBounds.Right + horizontalOffset;
        double y = ownerRowBounds.Y + verticalOffset;

        if (x + width > region.Right)
        {
            x = Math.Max(region.X, ownerRowBounds.X - horizontalOffset - width);
        }

        if (y + height > region.Bottom)
        {
            y = Math.Max(region.Y, region.Bottom - height);
        }

        return new Rect(x, y, width, height);
    }

    private void CloseSubMenu()
    {
        if (_openSubMenu == null)
        {
            return;
        }

        var root = FindVisualRoot();
        if (root is Window window)
        {
            _openSubMenu.CloseDescendants(window);
            window.ClosePopup(_openSubMenu);
        }

        _openSubMenu = null;
        SetOpenSubMenuIndex(-1);
    }

    private void CloseDescendants(Window window)
    {
        if (_openSubMenu == null)
        {
            return;
        }

        _openSubMenu.CloseDescendants(window);
        window.ClosePopup(_openSubMenu);
        _openSubMenu = null;
        SetOpenSubMenuIndex(-1);
    }

    internal void CloseTree(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        CloseDescendants(window);
        window.ClosePopup(this);
    }

    private void CloseHierarchy(Window window)
    {
        for (ContextMenu? current = this; current != null; current = current._parentMenu)
        {
            current.CloseDescendants(window);
            window.ClosePopup(current);
        }
    }

    private int HitTestEntryIndex(Point position)
    {
        if (_vBar.IsVisible && _vBar.Bounds.Contains(position))
        {
            return -1;
        }

        var contentBounds = GetItemViewportBounds();

        if (!contentBounds.Contains(position))
        {
            return -1;
        }

        double y = (position.Y - contentBounds.Y) + _verticalOffset;
        double acc = 0;
        for (int i = 0; i < Items.Count; i++)
        {
            double h = GetEntryHeight(Items[i]);
            if (y >= acc && y < acc + h)
            {
                return i;
            }
            acc += h;
        }

        return -1;
    }

    private bool TryGetEntryRowBounds(int index, out Rect rowBounds)
    {
        rowBounds = Rect.Empty;

        if (index < 0 || index >= Items.Count)
        {
            return false;
        }

        var contentBounds = GetItemViewportBounds();

        double y = contentBounds.Y - _verticalOffset;
        for (int i = 0; i < Items.Count; i++)
        {
            double h = GetEntryHeight(Items[i]);
            if (i == index)
            {
                rowBounds = new Rect(contentBounds.X, y, contentBounds.Width, h);
                return true;
            }

            y += h;
        }

        return false;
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

        return base.OnHitTest(point);
    }

    protected override void OnRender(IGraphicsContext context)
    {
        // The rows draw the entries; the menu draws only what surrounds them, and under a template nothing.
        if (IsTemplateApplied)
        {
            return;
        }

        var bounds = GetSnappedBorderBounds(Bounds);
        DrawBackgroundAndBorder(context, bounds, Background, BorderBrush, BorderThickness, CornerRadius);
    }

    /// <summary>The clip the rows are drawn under, or null when the viewport has no area.</summary>
    private Rect? GetRowClip()
    {
        var contentBounds = GetContentViewportBounds();
        if (contentBounds.Width <= 0 || contentBounds.Height <= 0)
        {
            return null;
        }

        return LayoutRounding.MakeClipRect(contentBounds, GetDpi() / 96.0);
    }

    protected override ChildClip? GetChildClip(UIElement child)
        => IsTemplateApplied ? base.GetChildClip(child) : GetRowsChildClip(child);

    private ChildClip? GetRowsChildClip(UIElement child)
    {
        // A viewport without area shows neither rows nor bar; otherwise the bar draws over the rows unclipped.
        if (GetRowClip() is not Rect clip)
        {
            return new ChildClip(Rect.Empty);
        }

        if (ReferenceEquals(child, _vBar))
        {
            return null;
        }

        return new ChildClip(clip);
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
        => TemplateVisualRoot is Element root ? visitor(root) : VisitRows(visitor);

    private bool VisitRows(Func<Element, bool> visitor)
    {
        foreach (var row in _rows.Values)
        {
            if (!visitor(row))
            {
                return false;
            }
        }

        return visitor(_vBar);
    }

    protected override void OnDispose()
    {
        Menu.Changed -= OnMenuChanged;
        ReleaseRows();
        _icons.Clear();
        base.OnDispose();
    }

    protected override void OnMewPropertyChanged(MewProperty property)
    {
        if (property.Id == FontFamilyProperty.Id ||
            property.Id == FontSizeProperty.Id ||
            property.Id == FontWeightProperty.Id)
        {
            _textLayouts.Invalidate();
        }
        else if (_subMenuStyleSource != null &&
            (property.Id == ItemHeightProperty.Id ||
             property.Id == ItemPaddingProperty.Id ||
             property.Id == MaxMenuHeightProperty.Id))
        {
            _subMenuStyleSource.Clear();
            _openSubMenu?.ResolveAndApplyStyle();
        }

        base.OnMewPropertyChanged(property);
    }

    protected override void OnFontCacheInvalidated(MewProperty property)
    {
        base.OnFontCacheInvalidated(property);
        _textLayouts.Invalidate();
    }
}
