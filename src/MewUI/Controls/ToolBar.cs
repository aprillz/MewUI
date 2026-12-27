using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Rows of command groups. Rows are the <see cref="Bands"/> themselves, never a consequence of the
/// width: a band that runs out of room hides its trailing groups behind its own overflow button, so the
/// toolbar's height is what the application asked for and does not change as the window resizes.
/// </summary>
[TemplatePart(PART_ITEMS_HOST, typeof(Border), IsRequired = true)]
public sealed partial class ToolBar : Control, IVisualTreeHost, IOwnerStyleSource
{
    static ToolBar() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ToolBar>(DefaultStyles.CreateToolBarStyle);

    /// <summary>Name of the style of a button entry: a style the application defines under it replaces the framework's for a button entry that names no style.</summary>
    public static readonly string ButtonStyleName =
        FrameworkNamedStyles.RegisterName("toolbar-button", DefaultStyles.CreateToolBarButtonStyle);

    /// <summary>Name of the style of a toggle entry: a style the application defines under it replaces the framework's for a toggle entry that names no style.</summary>
    public static readonly string ToggleButtonStyleName =
        FrameworkNamedStyles.RegisterName("toolbar-toggle-button", DefaultStyles.CreateToolBarToggleButtonStyle);

    /// <summary>Name of the style of a label entry: a style the application defines under it replaces the framework's for a label entry that names no style.</summary>
    public static readonly string LabelStyleName =
        FrameworkNamedStyles.RegisterName("toolbar-label", DefaultStyles.CreateToolBarLabelStyle);

    /// <summary>How entries show their commands unless the entry overrides it.</summary>
    public static readonly MewProperty<CommandPresentationMode> ItemPresentationProperty =
        MewProperty<CommandPresentationMode>.Register<ToolBar>(nameof(ItemPresentation),
            CommandPresentationMode.Icon,
            MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.OnBandsChanged());

    /// <summary>
    /// What the entries build a tooltip from when the entry supplies none. Decided here rather than per
    /// entry: a toolbar that says one thing about half its buttons and another about the rest is harder to
    /// read than either. Defaults to everything the command can say, because an icon-only entry shows no
    /// name at all.
    /// </summary>
    public static readonly MewProperty<CommandToolTipMode> ItemToolTipModeProperty =
        MewProperty<CommandToolTipMode>.Register<ToolBar>(nameof(ItemToolTipMode),
            CommandToolTipMode.Text | CommandToolTipMode.Shortcut | CommandToolTipMode.Description,
            MewPropertyOptions.None,
            static (self, _, _) => self.OnBandsChanged());

    public static readonly MewProperty<SystemBackdrop?> PopupSystemBackdropProperty =
        MewProperty<SystemBackdrop?>.Register<ToolBar>(nameof(PopupSystemBackdrop), null, MewPropertyOptions.None,
            static (self, _, _) => self._shownOverflow?.SyncBackdrop());

    // The overflow popup shown last, which follows a change of the material while it is open.
    private OverflowPopup? _shownOverflow;

    /// <summary>
    /// Gets or sets the material behind the overflow popups; null follows the popup this control is in, and then the
    /// window's <see cref="Window.PopupSystemBackdrop"/>.
    /// </summary>
    public SystemBackdrop? PopupSystemBackdrop
    {
        get => GetValue(PopupSystemBackdropProperty);
        set => SetValue(PopupSystemBackdropProperty, value);
    }

    /// <summary>
    /// Whether groups may be dragged into a different place. This is a capability, not a mode: a press
    /// still runs the entry, and only a drag from a group's grip moves it. On by default, as a toolbar
    /// with grips has been since the toolbars this one is modelled on; turn it off for a fixed one and
    /// the grips go with it.
    /// </summary>
    public static readonly MewProperty<bool> CanReorderGroupsProperty =
        MewProperty<bool>.Register<ToolBar>(nameof(CanReorderGroups), true,
            MewPropertyOptions.AffectsLayout);

    /// <summary>Gap between entries inside one group.</summary>
    private const double ENTRY_SPACING = 2;

    /// <summary>Margin between a group's plate and the band around it, and between two plates.</summary>
    private const double GROUP_MARGIN = 2;

    /// <summary>Inset of an entry inside its own plate.</summary>
    private const double GROUP_PADDING = 2;

    /// <summary>
    /// Width of a band's overflow button. Narrower than an entry because it carries an 8 DIP glyph and
    /// nothing else; its height is the entry height, so it lines up with the entries beside it.
    /// </summary>
    private const double OVERFLOW_BUTTON_WIDTH = 12;

    // 4 DIPs, the same gesture threshold the drag/drop router uses.
    private const double DRAG_THRESHOLD = 4.0;

    // An entry that cannot run shows its icon faded, as a menu row does; a coloured icon does not follow the text colour.
    private const double DISABLED_ICON_OPACITY = 0.5;

    private readonly List<ToolBarBand> _bands = new();
    private readonly List<BandVisual> _visuals = new();
    private bool _visualsValid;

    /// <summary>Gets the bands, top to bottom.</summary>
    public IList<ToolBarBand> Bands => _bandsView ??= new BandCollection(this);

    private BandCollection? _bandsView;

    /// <inheritdoc cref="ItemPresentationProperty"/>
    public CommandPresentationMode ItemPresentation
    {
        get => GetValue(ItemPresentationProperty);
        set => SetValue(ItemPresentationProperty, value);
    }

    /// <inheritdoc cref="ItemToolTipModeProperty"/>
    public CommandToolTipMode ItemToolTipMode
    {
        get => GetValue(ItemToolTipModeProperty);
        set => SetValue(ItemToolTipModeProperty, value);
    }

    /// <inheritdoc cref="CanReorderGroupsProperty"/>
    public bool CanReorderGroups
    {
        get => GetValue(CanReorderGroupsProperty);
        set => SetValue(CanReorderGroupsProperty, value);
    }

    /// <summary>Raised after a drag has moved a group, once <see cref="Bands"/> holds the new layout.</summary>
    public event Action? GroupsReordered;

    private static readonly MewPropertyKey<bool> IsReorderingPropertyKey =
        MewProperty<bool>.RegisterReadOnly<ToolBar>(nameof(IsReordering), false);

    /// <summary>Whether a group is currently being dragged.</summary>
    public static readonly MewProperty<bool> IsReorderingProperty = IsReorderingPropertyKey.Property;

    /// <inheritdoc cref="IsReorderingProperty"/>
    public bool IsReordering => GetValue(IsReorderingProperty);

    /// <summary>
    /// Height of a group's plate: an entry of the standard control height, plus the plate's own padding.
    /// The plate is what surrounds an entry, so its height is that entry's and not a metric of its own.
    /// </summary>
    private double GroupHeight => Theme.Metrics.BaseControlHeight + (GROUP_PADDING * 2);

    /// <summary>Height of one band: a plate plus the margin above and below it.</summary>
    private double BandHeight => GroupHeight + (GROUP_MARGIN * 2);

    /// <summary>
    /// Whether the current drag is aimed past the last band. The toolbar then makes room for the band the
    /// drop would open, so the mark stands on a row that is actually there.
    /// </summary>
    private bool HasPendingBand => _drag.Group != null && _drag.Target.Band >= _visuals.Count;

    internal IReadOnlyList<BandVisual> VisualsInternal => _visuals;

    internal void OnBandsChanged()
    {
        _visualsValid = false;
        InvalidateMeasure();
        InvalidateVisual();
    }

    #region Materialization

    /// <summary>
    /// The host part of a template: a <see cref="Border"/> the toolbar puts its bands into. The bands are the toolbar's
    /// own working elements, so a template without this part cannot show the entries.
    /// </summary>
    public const string PART_ITEMS_HOST = "PART_ItemsHost";

    private BandsArea? _bandsArea;

    internal override Element? TemplateLayoutArea => _bandsArea;
    private Border? _itemsHost;

    /// <summary>The visual parent of the band parts: the toolbar, or the host part's area under a template.</summary>
    internal Element PartsParent => _bandsArea != null ? _bandsArea : this;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _itemsHost = GetRequiredTemplateChild<Border>(PART_ITEMS_HOST);
        DetachVisuals();
        _bandsArea = new BandsArea(this);
        _itemsHost.Child = _bandsArea;
    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();
        if (_itemsHost == null || _bandsArea == null)
        {
            return;
        }

        DetachVisuals();
        if (ReferenceEquals(_itemsHost.Child, _bandsArea))
        {
            _itemsHost.Child = null;
        }

        _bandsArea = null;
        _itemsHost = null;
        InvalidateMeasure();
    }

    /// <summary>Releases the band parts from their current parent; the next layout builds them again.</summary>
    private void DetachVisuals()
    {
        foreach (var visual in _visuals)
        {
            visual.Detach(this);
        }

        if (_dropIndicator != null && ReferenceEquals(_dropIndicator.Parent, PartsParent))
        {
            _dropIndicator.Parent = null;
        }

        _visuals.Clear();
        _visualsValid = false;
    }

    /// <summary>Holds the bands in the host part, laying them out as the toolbar does without a template.</summary>
    private sealed class BandsArea : FrameworkElement, IVisualTreeHost
    {
        private readonly ToolBar _owner;

        public BandsArea(ToolBar owner) => _owner = owner;

        protected override Size MeasureContent(Size availableSize) => _owner.MeasureBands();

        protected override void ArrangeContent(Rect bounds) => _owner.ArrangeBands(bounds);

        protected override UIElement? OnHitTest(Point point)
            => IsVisible && IsHitTestVisible && IsEffectivelyEnabled ? _owner.HitTestBands(point) ?? base.OnHitTest(point) : null;

        bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor) => _owner.VisitBands(visitor);
    }

    private void EnsureVisuals()
    {
        if (_visualsValid)
        {
            return;
        }

        DetachVisuals();

        DropIndicator.Parent = PartsParent;

        foreach (var band in _bands)
        {
            var visual = new BandVisual(band);
            visual.Build(this);
            _visuals.Add(visual);
        }

        UpdateTrackedPresentations();

        _visualsValid = true;
    }

    private CommandPresentationMode ResolvePresentation(ToolBarItem item)
        => item.Presentation ?? ItemPresentation;

    private readonly HashSet<CommandPresentation> _trackedPresentations = new();
    private readonly HashSet<CommandPresentation> _presentationScratch = new();

    /// <summary>
    /// Follows the presentations the bands currently draw from. An entry's content is built here rather
    /// than by the button, which prefers a content it was handed, so a presentation that changes has to
    /// reach the toolbar for the entry to show it. One registration per presentation, because two entries
    /// may run the same command; weak, because a command outlives the toolbar.
    /// </summary>
    private void UpdateTrackedPresentations()
    {
        _presentationScratch.Clear();
        foreach (var band in _bands)
        {
            foreach (var group in band.GroupsInternal)
            {
                foreach (var entry in group.ItemsInternal)
                {
                    if (entry is ToolBarItem item && item.Command is Command command)
                    {
                        _presentationScratch.Add(command.Presentation);
                    }
                }
            }
        }

        foreach (var presentation in _trackedPresentations)
        {
            if (!_presentationScratch.Contains(presentation))
            {
                WeakEventManager.RemoveHandler(
                    CommandPresentationWeakEvents.Invalidated, presentation, this);
            }
        }

        foreach (var presentation in _presentationScratch)
        {
            if (!_trackedPresentations.Contains(presentation))
            {
                WeakEventManager.AddHandler(
                    CommandPresentationWeakEvents.Invalidated,
                    presentation,
                    this,
                    static bar => bar.OnBandsChanged());
            }
        }

        _trackedPresentations.Clear();
        foreach (var presentation in _presentationScratch)
        {
            _trackedPresentations.Add(presentation);
        }
    }

    private Element CreateEntryControl(ToolBarEntry entry)
    {
        var control = CreateEntryControlCore(entry);
        if (entry is not ToolBarHost)
        {
            RecordTemplatedParent(control, this);
        }

        // A hosted element is the application's own; the toolbar states nothing about it, tooltip
        // included, the same way it leaves the style the application gave it alone.
        if (entry is not ToolBarHost && control is Control target)
        {
            target.ToolTip = entry.ToolTipIsText && entry.ToolTip != null
                ? Owned(entry.ToolTip, target)
                : entry.ToolTip;
            if (target is CommandSourceControl source)
            {
                source.CommandToolTipMode = ItemToolTipMode;
            }
        }

        return control;
    }

    private Element CreateEntryControlCore(ToolBarEntry entry)
    {
        switch (entry)
        {
            case ToolBarToggleItem toggle:
                // A toggle carries no CommandPresentationMode, which lives on Button, so its content is
                // materialized here from the same command presentation a button would have used.
                var toggleButton = new ToggleButton
                {
                    StyleSource = this,
                    Command = toggle.Command,
                    CommandData = toggle.CommandData,
                    Content = BuildCommandContent(toggle),
                    IsChecked = toggle.IsChecked,
                };
                toggleButton.CheckedChanged += isChecked => toggle.IsChecked = isChecked;
                return toggleButton;

            case ToolBarSplitItem split:
                return new SplitButton
                {
                    Command = split.Command,
                    CommandData = split.CommandData,
                    Content = BuildCommandContent(split),
                    DropDownMenu = split.DropDownMenu,
                };

            case ToolBarMenuItem menu:
                return new DropDownButton
                {
                    DropDownMenu = menu.DropDownMenu,
                    Content = BuildIconTextContent(menu.Icon, menu.Text),
                };

            case ToolBarItem item:
                // Built here rather than through the button's own CommandPresentationMode: the mode comes
                // from the entry or the toolbar, and an entry with no icon has to fall back to text.
                return new Button
                {
                    StyleSource = this,
                    Command = item.Command,
                    CommandData = item.CommandData,
                    Content = BuildCommandContent(item),
                };

            case ToolBarSeparator:
                return new Separator();

            case ToolBarLabelItem label:
                return new Label
                {
                    StyleSource = this,
                    Text = label.Text,

                    // A label runs nothing, so a press on it belongs to the group under it: that is what
                    // starts a reorder drag.
                    IsHitTestVisible = false,
                };

            case ToolBarHost host:
                if (host.TakesToolBarStyle && host.Content is FrameworkElement hosted)
                {
                    hosted.StyleSource = this;
                }

                return host.Content ?? new Border();

            default:
                return new Border();
        }
    }

    // The style of each kind of entry, as the default style it is: apart from the style of the same name, which a
    // control selects.
    private static Style? _buttonDefaultStyle;
    private static Style? _toggleButtonDefaultStyle;
    private static Style? _labelDefaultStyle;

    Style? IOwnerStyleSource.GetDefaultStyle(FrameworkElement element, DefaultStyleLayers layers)
    {
        if (layers == DefaultStyleLayers.Full)
        {
            return element switch
            {
                ToggleButton => DefaultStyles.OwnerDefaultStyle(ref _toggleButtonDefaultStyle, DefaultStyles.CreateToolBarToggleButtonStyle, element.GetType()),
                Button => DefaultStyles.OwnerDefaultStyle(ref _buttonDefaultStyle, DefaultStyles.CreateToolBarButtonStyle, element.GetType()),
                Label => DefaultStyles.OwnerDefaultStyle(ref _labelDefaultStyle, DefaultStyles.CreateToolBarLabelStyle, element.GetType()),
                _ => DefaultStyles.GetStyleForTypeChain(element.GetType()),
            };
        }
        else
        {
            return layers == DefaultStyleLayers.None ? null : DefaultStyles.GetStyleForTypeChain(element.GetType());
        }
    }

    string? IOwnerStyleSource.GetStyleName(FrameworkElement element) => element switch
    {
        ToggleButton => ToggleButtonStyleName,
        Button => ButtonStyleName,
        Label => LabelStyleName,
        _ => null,
    };

    private Element? BuildCommandContent(ToolBarItem item)
    {
        var command = item.Command;
        var presentation = ResolvePresentation(item);
        if (command == null || presentation == CommandPresentationMode.None)
        {
            return null;
        }

        // The entry's own text and icon win over the command's: entries that share a command and
        // differ by data have nothing else to tell them apart.
        var icon = item.Icon ?? command.Icon;
        var text = item.Text ?? command.Text;

        bool showIcon = presentation is CommandPresentationMode.Icon or CommandPresentationMode.TextAndIcon;
        bool showText = presentation is CommandPresentationMode.Text or CommandPresentationMode.TextAndIcon;

        // An icon-only entry with no icon would render empty, so it falls back to text.
        if (showIcon && icon == null)
        {
            showText = true;
        }

        return BuildIconTextContent(showIcon ? icon : null, showText ? text : null);
    }

    private Element BuildIconTextContent(IconTemplate? icon, string? text)
    {
        var panel = new EntryContent { Orientation = Orientation.Horizontal, Spacing = 4 };
        if (icon is IconTemplate template)
        {
            var size = IconTemplate.ResolveSize(Theme.Metrics.CommandIconSize, GetDpi() / 96.0);
            var built = template.Build(size);
            RecordTemplatedParent(built, this);
            built.Width = size.Dip;
            built.Height = size.Dip;

            // Centred, not stretched: a template whose shape scales to its box grows past the requested
            // size when the row hands it the whole height.
            built.HorizontalAlignment = HorizontalAlignment.Center;
            built.VerticalAlignment = VerticalAlignment.Center;
            panel.Add(built);
            panel.Icon = built;
        }

        if (!string.IsNullOrEmpty(text))
        {
            panel.Add(new TextBlock { Text = text }.CenterVertical());
        }

        return panel;
    }

    #endregion

    /// <summary>An entry's icon and text. The icon fades while the entry cannot run.</summary>
    private sealed class EntryContent : StackPanel
    {
        internal FrameworkElement? Icon
        {
            get => field;
            set
            {
                field = value;
                UpdateIconOpacity();
            }
        }

        protected override void OnEnabledChanged()
        {
            base.OnEnabledChanged();
            UpdateIconOpacity();
        }

        private void UpdateIconOpacity()
        {
            if (Icon != null)
            {
                Icon.Opacity = IsEffectivelyEnabled ? 1 : DISABLED_ICON_OPACITY;
            }
        }
    }

    #region Layout

    protected override Size MeasureContent(Size availableSize)
        => IsTemplateApplied ? base.MeasureContent(availableSize) : MeasureBands();

    private Size MeasureBands()
    {
        EnsureVisuals();

        double bandHeight = BandHeight;
        double entryHeight = Math.Max(0, GroupHeight - (GROUP_PADDING * 2));
        double widest = 0;

        foreach (var visual in _visuals)
        {
            widest = Math.Max(widest, visual.Measure(entryHeight));
        }

        // The bands are arranged inside the padding; without it here the last band runs past the toolbar and under whatever follows.
        return new Size(
            widest + Padding.HorizontalThickness,
            ((_visuals.Count + (HasPendingBand ? 1 : 0)) * bandHeight) + Padding.VerticalThickness);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        if (IsTemplateApplied)
        {
            base.ArrangeContent(bounds);
            return;
        }

        ArrangeBands(bounds);
    }

    private void ArrangeBands(Rect bounds)
    {
        EnsureVisuals();

        var content = bounds.Deflate(Padding);
        double bandHeight = BandHeight;
        double y = content.Y;

        foreach (var visual in _visuals)
        {
            visual.Arrange(new Rect(content.X, y, content.Width, bandHeight), GROUP_MARGIN, GROUP_PADDING, ENTRY_SPACING);
            y += bandHeight;
        }

        DropIndicator.Measure(new Size(bounds.Width, bounds.Height));
        DropIndicator.Arrange(bounds);
    }

    #endregion

    protected override void OnRender(IGraphicsContext context)
    {
        // A template owns the toolbar's entire visuals.
        if (IsTemplateApplied)
        {
            return;
        }

        DrawBackgroundAndBorder(context, GetSnappedBorderBounds(Bounds), Background, BorderBrush,
            BorderThickness, CornerRadius);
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

        return HitTestBands(point) ?? base.OnHitTest(point);
    }

    private UIElement? HitTestBands(Point point)
    {
        // While a group is being dragged the toolbar is a drop surface, not a set of buttons: letting the
        // pointer light entries up on the way past says they are being pressed when they are not.
        if (IsReordering)
        {
            return this;
        }

        for (int i = _visuals.Count - 1; i >= 0; i--)
        {
            if (_visuals[i].HitTest(point) is UIElement hit)
            {
                return hit;
            }
        }

        return null;
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
        => TemplateVisualRoot is Element root ? visitor(root) : VisitBands(visitor);

    private bool VisitBands(Func<Element, bool> visitor)
    {
        foreach (var visual in _visuals)
        {
            if (!visual.VisitChildren(visitor))
            {
                return false;
            }
        }

        // Last, so the mark is drawn over the groups.
        return visitor(DropIndicator);
    }
}
