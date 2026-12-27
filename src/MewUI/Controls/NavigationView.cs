using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A navigation shell: a recessed pane (toggle + <see cref="NavigationList"/>) beside a content region.
/// Fills its slot (no outer border). Supports Expanded / Compact (icon rail) / Minimal (overlay) via
/// <see cref="PaneDisplayMode"/>; <see cref="PaneDisplayMode.Auto"/> resolves from the available width.
/// Minimal is width-driven (the pane collapses to an overlay below a threshold); above it the toggle
/// collapses/expands the inline pane between Expanded and Compact. In Minimal the top-bar hamburger opens
/// the pane as an overlay flyout (item pick or outside click dismisses it).
/// </summary>
/// <remarks>
/// A template places its parts by binding the pane host's width and margin to <see cref="PaneHostWidth"/> and
/// <see cref="PaneHostMargin"/>, the content host's margin to <see cref="ContentHostMargin"/>, and the toggle's
/// visibility to <see cref="IsPaneToggleButtonVisible"/>, with the parts overlapping at the top-left of one panel.
/// </remarks>
[TemplatePart(PART_PANE_HOST, typeof(Border), IsRequired = true)]
[TemplatePart(PART_CONTENT_HOST, typeof(Border), IsRequired = true)]
[TemplatePart(PART_PANE_TOGGLE, typeof(Button))]
public sealed partial class NavigationView : Control, IVisualTreeHost
{
    /// <summary>Name of the required template part that holds the pane lists.</summary>
    public const string PART_PANE_HOST = "PART_PaneHost";

    /// <summary>Name of the required template part that holds the selected content.</summary>
    public const string PART_CONTENT_HOST = "PART_ContentHost";

    /// <summary>Name of the optional template part that opens and closes the pane.</summary>
    public const string PART_PANE_TOGGLE = "PART_PaneToggle";

    static NavigationView() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<NavigationView>(DefaultStyles.CreateNavigationViewStyle);

    // One square slot shared by the item height, the toggle, and the compact rail inside its inset, so compact rows
    // are square and the hamburger has an identical footprint across modes.
    internal const double CompactSlot = 40;
    private const double ToggleSize = CompactSlot;
    // Below this available width the pane collapses to Minimal (overlay); above it the toggle chooses
    // between Expanded and Compact.
    private const double MinimalThreshold = 1000;

    private readonly NavigationList _pane;
    private readonly NavigationList _footerPane;
    private readonly ContentControl _contentHost;
    private readonly Border _paneHost;
    private readonly PaneShadow _paneShadow;
    private readonly Button _paneToggle;
    private readonly DockPanel _paneLayout;
    private Border? _paneHostPart;
    private Border? _contentHostPart;
    private Button? _paneTogglePart;
    private readonly Dictionary<object, Element?> _contentCache = new();
    private Func<object?, Element?>? _contentSelector;
    private Func<object?, Element?>? _footerContentSelector;
    private bool _footerActive;          // true when the selected item lives in the footer region
    private bool _suppressSelectionSync; // guards the two lists clearing each other

    private PaneDisplayMode _effectiveMode = PaneDisplayMode.Inline;
    private bool _effectiveModeChangedPending;
    // The inline pane's open state, parked while the placement is Overlay so it survives the round trip.
    private bool _inlineOpenPreference = true;
    private Rect _paneRect;
    private Rect _contentRect;
    // The material behind the default pane: the window's popup material while the pane overlays the content, else none.
    private SystemBackdrop _paneMaterial = SystemBackdrop.None;

    // Animated inline pane width, tweened on Expanded <-> Compact transitions.
    private double _inlineWidth = double.NaN;
    private double _widthFrom;
    private double _widthTo;
    private AnimationClock? _widthClock;

    // Minimal overlay open fraction (0 = closed/off-screen left, 1 = fully slid in).
    private double _overlayProgress;
    private double _overlayFrom;
    private double _overlayTo;
    private AnimationClock? _overlayClock;

    public static readonly MewProperty<double> PaneWidthProperty =
        MewProperty<double>.Register<NavigationView>(nameof(PaneWidth), 220.0, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.OnInlineTargetWidthChanged());

    // Matches the item height so a compact row is square.
    public static readonly MewProperty<double> CompactPaneWidthProperty =
        MewProperty<double>.Register<NavigationView>(nameof(CompactPaneWidth), CompactSlot, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.OnInlineTargetWidthChanged());

    public static readonly MewProperty<PaneDisplayMode> PaneDisplayModeProperty =
        MewProperty<PaneDisplayMode>.Register<NavigationView>(nameof(PaneDisplayMode), PaneDisplayMode.Auto,
            MewPropertyOptions.AffectsLayout, static (self, _, _) => self.InvalidateMeasure());

    public static readonly MewProperty<bool> IsPaneOpenProperty =
        MewProperty<bool>.Register<NavigationView>(nameof(IsPaneOpen), true,
            MewPropertyOptions.AffectsLayout, static (self, _, _) => self.OnIsPaneOpenChanged());

    public static readonly MewProperty<bool> IsPaneToggleButtonVisibleProperty =
        MewProperty<bool>.Register<NavigationView>(nameof(IsPaneToggleButtonVisible), true,
            MewPropertyOptions.AffectsLayout, static (self, _, _) => self.SyncToggleVisibility());

    private static readonly MewPropertyKey<double> PaneHostWidthPropertyKey =
        MewProperty<double>.RegisterReadOnly<NavigationView>(nameof(PaneHostWidth), 0.0);

    /// <summary>Identifies the <see cref="PaneHostWidth"/> property.</summary>
    public static readonly MewProperty<double> PaneHostWidthProperty = PaneHostWidthPropertyKey.Property;

    private static readonly MewPropertyKey<Thickness> PaneHostMarginPropertyKey =
        MewProperty<Thickness>.RegisterReadOnly<NavigationView>(nameof(PaneHostMargin), Thickness.Zero);

    /// <summary>Identifies the <see cref="PaneHostMargin"/> property.</summary>
    public static readonly MewProperty<Thickness> PaneHostMarginProperty = PaneHostMarginPropertyKey.Property;

    private static readonly MewPropertyKey<Thickness> ContentHostMarginPropertyKey =
        MewProperty<Thickness>.RegisterReadOnly<NavigationView>(nameof(ContentHostMargin), Thickness.Zero);

    /// <summary>Identifies the <see cref="ContentHostMargin"/> property.</summary>
    public static readonly MewProperty<Thickness> ContentHostMarginProperty = ContentHostMarginPropertyKey.Property;

    /// <summary>Name of the style a selectable row of the pane wears, which an application style sheet can redefine.</summary>
    public static readonly string ItemStyleName = NavigationList.RegisterItemStyle("navigation-view-item", static _ => CompactSlot, statesCornerRadius: true);

    private static readonly string _paneListStyleName = RegisterPaneListStyle("navigation-view-pane-list");
    private static readonly string _inlinePaneStyleName = RegisterPaneStyle("navigation-view-pane", overlay: false, onMaterial: false);
    private static readonly string _overlayPaneStyleName = RegisterPaneStyle("navigation-view-pane-overlay", overlay: true, onMaterial: false);
    private static readonly string _materialPaneStyleName = RegisterPaneStyle("navigation-view-pane-material", overlay: true, onMaterial: true);

    public NavigationView()
    {
        _pane = new NavigationList { StyleName = _paneListStyleName, ItemContainerStyleName = ItemStyleName };
        _pane.SelectionChanged += OnMainSelectionChanged;

        _footerPane = new NavigationList { StyleName = _paneListStyleName, ItemContainerStyleName = ItemStyleName };
        _footerPane.SelectionChanged += OnFooterSelectionChanged;

        // The hamburger is a standalone element pinned to the top-left in every mode, so the pane can slide
        // (Minimal overlay) or resize (Expanded/Compact) underneath it without the toggle ever moving.
        _paneToggle = MakeToggle();
        RecordTemplatedParent(_paneToggle, this);
        _paneToggle.Parent = this;

        // Pane: scrolling main list fills, footer list pinned at the bottom; a top inset clears the toggle.
        _paneShadow = new PaneShadow { IsHitTestVisible = false };
        RecordTemplatedParent(_paneShadow, this);
        _paneShadow.Parent = this;

        _paneLayout = new DockPanel();
        _paneLayout.Children(_footerPane.DockBottom(), _pane);
        _paneHost = new Border { Child = _paneLayout, StyleName = _inlinePaneStyleName };
        _paneHost.WithTheme((t, _) => ApplyPaneLook(t));
        // A style sheet may round the overlay card differently from the theme; its shadow follows.
        _paneHost.ObserveProperty(CornerRadiusProperty, _ => SyncPaneShadowRadius());
        _paneHost.ObserveProperty(Border.NonUniformCornerRadiusProperty, _ => SyncPaneShadowRadius());
        RecordTemplatedParent(_paneHost, this);
        _paneHost.Parent = this;

        _contentHost = new ContentControl { BorderThickness = 0 };
        RecordTemplatedParent(_contentHost, this);
        _contentHost.Parent = this;
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _paneHostPart = GetRequiredTemplateChild<Border>(PART_PANE_HOST);
        _contentHostPart = GetRequiredTemplateChild<Border>(PART_CONTENT_HOST);
        _paneTogglePart = GetTemplateChild<Button>(PART_PANE_TOGGLE);

        _paneHost.Child = null;
        _paneHostPart.Child = _paneLayout;
        _contentHost.Parent = null;
        _contentHostPart.Child = _contentHost;
        if (_paneTogglePart != null)
        {
            _paneTogglePart.Click += OnToggle;
        }

    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();
        if (_paneHostPart == null || _contentHostPart == null)
        {
            return;
        }

        if (ReferenceEquals(_paneHostPart.Child, _paneLayout))
        {
            _paneHostPart.Child = null;
        }

        if (ReferenceEquals(_contentHostPart.Child, _contentHost))
        {
            _contentHostPart.Child = null;
        }

        if (_paneTogglePart != null)
        {
            _paneTogglePart.Click -= OnToggle;
        }

        _paneHostPart = null;
        _contentHostPart = null;
        _paneTogglePart = null;
        _paneHost.Child = _paneLayout;
        _contentHost.Parent = this;
        InvalidateMeasure();
    }

    private void SyncToggleVisibility() => _paneToggle.IsVisible = IsPaneToggleButtonVisible;

    private Button MakeToggle()
    {
        var button = new Button
        {
            BorderThickness = 0,
            Background = Color.Transparent,
            MinWidth = ToggleSize
        };
        button.Content(new GlyphElement
        {
            Kind = GlyphKind.Hamburger,
            GlyphSize = 8,
        });
        button.Click += OnToggle;
        return button;
    }

    /// <summary>Gets the navigation pane list. Prefer the typed <see cref="ControlExtensions.Items{T}(NavigationView, IReadOnlyList{T}, Func{T, string}, Func{T, PathGeometry}, Func{T, Element}, Func{T, NavigationItemKind}, Func{T, object})"/> extension.</summary>
    public NavigationList Pane => _pane;

    /// <summary>Gets the bottom-pinned footer list. Prefer the typed <see cref="ControlExtensions.FooterItems{T}(NavigationView, IReadOnlyList{T}, Func{T, string}, Func{T, PathGeometry}, Func{T, Element}, Func{T, NavigationItemKind}, Func{T, object})"/> extension.</summary>
    public NavigationList FooterPane => _footerPane;

    /// <summary>Gets or sets the expanded pane width.</summary>
    public double PaneWidth
    {
        get => GetValue(PaneWidthProperty);
        set => SetValue(PaneWidthProperty, value);
    }

    /// <summary>Gets or sets the pane width in the compact icon rail.</summary>
    public double CompactPaneWidth
    {
        get => GetValue(CompactPaneWidthProperty);
        set => SetValue(CompactPaneWidthProperty, value);
    }

    /// <summary>
    /// Gets or sets the requested pane placement; <see cref="PaneDisplayMode.Auto"/> resolves from
    /// the width.
    /// </summary>
    public PaneDisplayMode PaneDisplayMode
    {
        get => GetValue(PaneDisplayModeProperty);
        set => SetValue(PaneDisplayModeProperty, value);
    }

    /// <summary>
    /// Gets the placement in effect, with <see cref="PaneDisplayMode.Auto"/> already resolved: never
    /// returns Auto. Raises <see cref="EffectivePaneDisplayModeChanged"/> when it changes.
    /// </summary>
    public PaneDisplayMode EffectivePaneDisplayMode => _effectiveMode;

    /// <summary>Gets or sets whether the pane is expanded (an icon rail when inline, hidden when overlaid).</summary>
    public bool IsPaneOpen
    {
        get => GetValue(IsPaneOpenProperty);
        set => SetValue(IsPaneOpenProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the toggle button is shown; hiding it pins the pane to its current
    /// state.
    /// </summary>
    public bool IsPaneToggleButtonVisible
    {
        get => GetValue(IsPaneToggleButtonVisibleProperty);
        set => SetValue(IsPaneToggleButtonVisibleProperty, value);
    }

    /// <summary>Gets the width a template gives its pane host: the animated inline width, or the open width when overlaid.</summary>
    public double PaneHostWidth => GetValue(PaneHostWidthProperty);

    /// <summary>Gets the margin a template gives its pane host, which carries the overlay's slide from the left.</summary>
    public Thickness PaneHostMargin => GetValue(PaneHostMarginProperty);

    /// <summary>Gets the margin a template gives its content host: the inline pane width, or the toggle bar height when overlaid.</summary>
    public Thickness ContentHostMargin => GetValue(ContentHostMarginProperty);

    /// <summary>
    /// Occurs after <see cref="EffectivePaneDisplayMode"/> changes, once the layout pass that
    /// resolved it has finished, so a handler may invalidate layout without re-entering it.
    /// </summary>
    public event Action? EffectivePaneDisplayModeChanged;

    /// <summary>Gets or sets the selected item index (-1 = none).</summary>
    public int SelectedIndex
    {
        get => _pane.SelectedIndex;
        set => _pane.SelectedIndex = value;
    }

    /// <summary>Gets the selected item object (from either the main or footer region), or <see langword="null"/>.</summary>
    public object? SelectedItem => _footerActive ? _footerPane.SelectedItem : _pane.SelectedItem;

    /// <summary>Gets whether the pane currently shows item text.</summary>
    public bool PaneShowsText => IsPaneOpen;

    /// <summary>Gets whether the pane is a closed inline pane, that is an icon-only rail.</summary>
    public bool PaneIsRail => _effectiveMode == PaneDisplayMode.Inline && !IsPaneOpen;

    /// <summary>
    /// Gets or sets the selector mapping the selected item to its content element, which is cached
    /// per item.
    /// </summary>
    /// <remarks>
    /// Prefer supplying this via the typed
    /// <see cref="ControlExtensions.Items{T}(NavigationView, IReadOnlyList{T}, Func{T, string}, Func{T, PathGeometry}, Func{T, Element}, Func{T, NavigationItemKind}, Func{T, object})"/>
    /// extension.
    /// </remarks>
    public Func<object?, Element?>? ContentSelector
    {
        get => _contentSelector;
        set
        {
            _contentSelector = value;
            _contentCache.Clear();
            UpdateContent();
        }
    }

    /// <summary>
    /// Gets or sets the selector mapping a selected footer item to its content element.
    /// </summary>
    /// <remarks>
    /// Prefer supplying this via the typed
    /// <see cref="ControlExtensions.FooterItems{T}(NavigationView, IReadOnlyList{T}, Func{T, string}, Func{T, PathGeometry}, Func{T, Element}, Func{T, NavigationItemKind}, Func{T, object})"/>
    /// extension.
    /// </remarks>
    public Func<object?, Element?>? FooterContentSelector
    {
        get => _footerContentSelector;
        set
        {
            _footerContentSelector = value;
            _contentCache.Clear();
            UpdateContent();
        }
    }

    /// <summary>Occurs when the selection changes.</summary>
    public event Action<object?>? SelectionChanged;

    private void OnToggle() => CommitTargetValue(IsPaneOpenProperty, !IsPaneOpen);

    private void OnIsPaneOpenChanged()
    {
        // Rows differ between the open pane and the rail, so rebuild them before the pane is measured.
        _pane.RefreshItems();
        _footerPane.RefreshItems();

        if (_effectiveMode == PaneDisplayMode.Overlay)
        {
            AnimateOverlay(IsPaneOpen ? 1.0 : 0.0);
        }
        else
        {
            AnimateInlineWidth();
        }

        InvalidateMeasure();
        InvalidateVisual();
    }

    private void OnMainSelectionChanged(object? item)
    {
        if (!_suppressSelectionSync)
        {
            HandleSelection(fromFooter: false, item);
        }
    }

    private void OnFooterSelectionChanged(object? item)
    {
        if (!_suppressSelectionSync)
        {
            HandleSelection(fromFooter: true, item);
        }
    }

    private void HandleSelection(bool fromFooter, object? item)
    {
        // A pick in one region clears the other, so the whole pane has a single selection.
        if (item != null)
        {
            _footerActive = fromFooter;
            _suppressSelectionSync = true;
            try
            {
                if (fromFooter)
                {
                    _pane.SelectedIndex = -1;
                }
                else
                {
                    _footerPane.SelectedIndex = -1;
                }
            }
            finally
            {
                _suppressSelectionSync = false;
            }
        }

        if (_effectiveMode == PaneDisplayMode.Overlay && IsPaneOpen)
        {
            CommitTargetValue(IsPaneOpenProperty, false);   // dismiss the overlay after a pick
        }
        UpdateContent();
        SelectionChanged?.Invoke(item);
    }

    private void UpdateContent()
    {
        var selector = _footerActive ? _footerContentSelector : _contentSelector;
        if (selector == null)
        {
            return;
        }

        var item = _footerActive ? _footerPane.SelectedItem : _pane.SelectedItem;
        Element? content;
        if (item != null)
        {
            if (!_contentCache.TryGetValue(item, out content))
            {
                content = selector(item);
                _contentCache[item] = content;
            }
        }
        else
        {
            content = selector(null);
        }

        _contentHost.Content = content;
    }

    private PaneDisplayMode ResolveMode(double width)
    {
        if (PaneDisplayMode != PaneDisplayMode.Auto)
        {
            return PaneDisplayMode;
        }

        return !double.IsPositiveInfinity(width) && width < MinimalThreshold
            ? PaneDisplayMode.Overlay
            : PaneDisplayMode.Inline;
    }

    // Target width the pane occupies inline (0 when overlaid, since it covers the content instead).
    private double InlinePaneWidth()
    {
        if (_effectiveMode == PaneDisplayMode.Overlay)
        {
            return 0;
        }

        return IsPaneOpen ? PaneWidth : CompactPaneWidth;
    }

    private void OnInlineTargetWidthChanged()
    {
        // A new size is not a transition: the pane takes it at once, on the next measure.
        _widthClock?.Stop();
        _inlineWidth = double.NaN;
    }

    // Tweens the inline width toward the current target (Expanded <-> Compact); snaps on first layout.
    private void AnimateInlineWidth()
    {
        double target = InlinePaneWidth();
        if (double.IsNaN(_inlineWidth) || Math.Abs(_inlineWidth - target) < 0.5)
        {
            _inlineWidth = target;
            _widthClock?.Stop();
            return;
        }

        _widthFrom = _inlineWidth;
        _widthTo = target;
        _widthClock ??= CreateWidthClock();
        _widthClock.Stop();
        _widthClock.Start();
    }

    private AnimationClock CreateWidthClock()
    {
        var clock = new AnimationClock(TimeSpan.FromMilliseconds(200), Easing.EaseOutCubic)
            .AttachTo(this);
        clock.TickCallback = progress =>
        {
            _inlineWidth = _widthFrom + (_widthTo - _widthFrom) * progress;
            InvalidateMeasure();
        };
        return clock;
    }

    // Slides the Minimal overlay in (target 1) or out (target 0).
    private void AnimateOverlay(double target)
    {
        if (Math.Abs(_overlayProgress - target) < 0.001)
        {
            _overlayProgress = target;
            return;
        }

        _overlayFrom = _overlayProgress;
        _overlayTo = target;
        _overlayClock ??= CreateOverlayClock();
        _overlayClock.Stop();
        _overlayClock.Duration = TimeSpan.FromMilliseconds(target > _overlayFrom ? 200 : 170);
        _overlayClock.Start();
    }

    private AnimationClock CreateOverlayClock()
    {
        var clock = new AnimationClock(TimeSpan.FromMilliseconds(200), Easing.EaseOutCubic)
            .AttachTo(this);
        clock.TickCallback = progress =>
        {
            _overlayProgress = _overlayFrom + (_overlayTo - _overlayFrom) * progress;
            // Under a template the slide is the pane host's margin, which measure recomputes.
            if (_paneHostPart != null)
            {
                InvalidateMeasure();
            }
            else
            {
                InvalidateArrange();
            }

            InvalidateVisual();
        };
        return clock;
    }

    private void ResolveLayoutMode(double width)
    {
        var mode = ResolveMode(width);
        if (mode != _effectiveMode)
        {
            _effectiveMode = mode;
            _effectiveModeChangedPending = true;

            if (mode == PaneDisplayMode.Overlay)
            {
                // The overlay always enters closed. The open flag carried over from the inline pane
                // would disagree with the collapsed overlay, and the first toggle would spend itself
                // closing a pane that was never visible. The inline preference is parked and restored
                // on the way back, so it still outlives a width-driven placement change.
                _inlineOpenPreference = IsPaneOpen;
                if (IsPaneOpen)
                {
                    SetCurrentValue(IsPaneOpenProperty, false);
                }

                // The slide fraction parked by an earlier stay in this placement would otherwise
                // leave the overlay sitting fully slid in.
                _overlayProgress = 0;
                _overlayClock?.Stop();
            }
            else
            {
                if (IsPaneOpen != _inlineOpenPreference)
                {
                    SetCurrentValue(IsPaneOpenProperty, _inlineOpenPreference);
                }

                // The overlay slide only means anything while overlaid; leaving that placement snaps
                // it away so an inline pane never renders shifted.
                _overlayProgress = IsPaneOpen ? 1.0 : 0.0;
                _overlayClock?.Stop();
            }

            // Rebind rows for the new mode here, before measuring the pane, so the rebind and the
            // re-arrange complete within this same layout pass. Deferring to ArrangeContent would issue
            // the invalidation mid-arrange, where it can be dropped, leaving the previous mode's rows
            // visible until a manual scroll re-arranges.
            _pane.RefreshItems();
            _footerPane.RefreshItems();
            AnimateInlineWidth();
        }

        if (double.IsNaN(_inlineWidth))
        {
            _inlineWidth = InlinePaneWidth();
        }
    }

    /// <summary>
    /// Gives the default pane, while it overlays the content, the material the window's popups take, drawn from what
    /// the content shows under it.
    /// </summary>
    internal void UpdatePaneMaterial()
    {
        var material = _effectiveMode == PaneDisplayMode.Overlay && FindVisualRoot() is Window window
            ? window.DefaultPopupMaterial
            : SystemBackdrop.None;
        if (material == _paneMaterial)
        {
            return;
        }

        _paneMaterial = material;
        _paneHost.BackdropFilter = PopupChrome.OverlayFilterFor(material);
        ApplyPaneLook(Theme);
    }

    private void ApplyPaneLook(Theme theme)
    {
        // The look itself lives in the named styles, so a theme or a style sheet can restyle each placement.
        if (_effectiveMode != PaneDisplayMode.Overlay)
        {
            _paneHost.StyleName = _inlinePaneStyleName;
        }
        else if (_paneMaterial.Kind == SystemMaterial.None)
        {
            _paneHost.StyleName = _overlayPaneStyleName;
        }
        else
        {
            _paneHost.StyleName = _materialPaneStyleName;
        }

        _paneShadow.SetColor(Color.FromArgb(theme.IsDark ? (byte)128 : (byte)64, 0, 0, 0));
        SyncPaneShadowRadius();
    }

    private void SyncPaneShadowRadius() => _paneShadow.SetRadius(_paneHost.BackdropCornerRadius.TopLeft);

    private static string RegisterPaneListStyle(string name)
    {
        // The lists lie on the pane's own surface, so they draw no chrome of their own.
        FrameworkNamedStyles.Register(name, static () => Style.DeriveFromRegisteredDefault(typeof(NavigationList),
            setters: [Setter.Create(BorderThicknessProperty, 0.0)],
            // No condition: the lists stay clear in every state, the disabled one included.
            triggers: [new StateTrigger { Setters = [Setter.Create(BackgroundProperty, Color.Transparent)] }]));
        return name;
    }

    private static string RegisterPaneStyle(string name, bool overlay, bool onMaterial)
    {
        FrameworkNamedStyles.Register(name, () =>
        {
            DefaultStyles.EnsureRegistered<Border>(DefaultStyles.CreateBorderStyle);
            // The top inset clears the toggle; as a card the pane is rounded and outlined.
            var setters = new List<SetterBase> { Setter.Create(PaddingProperty, new Thickness(0, CompactSlot, 0, 0)) };
            if (overlay)
            {
                setters.Add(Setter.Create(CornerRadiusProperty, static theme => theme.Metrics.ControlCornerRadius));
                setters.Add(Setter.Create(BorderThicknessProperty, static theme => theme.Metrics.ControlBorderThickness));
                setters.Add(Setter.Create(BorderBrushProperty, static theme => ThemeColors.AccentTintedBorder(theme)));
            }

            if (onMaterial)
            {
                setters.Add(Setter.Create(BackgroundProperty, static theme => ThemeColors.MaterialTint(theme, theme.Palette.ContainerBackground)));
                // Where the surface cannot be read the pane stays as solid as it is without a material.
                setters.Add(Setter.Create<Brush?>(BackdropFallbackBrushProperty, static theme => theme.Palette.ContainerBackground));
            }
            else
            {
                setters.Add(Setter.Create(BackgroundProperty, static theme => theme.Palette.ContainerBackground));
            }

            return Style.DeriveFromRegisteredDefault(typeof(Border), setters: setters);
        });
        return name;
    }

    private void UpdatePartLayout(double width)
    {
        // Set before the template is measured, so its bindings carry the new geometry into this same pass.
        double inlinePane = double.IsPositiveInfinity(width) ? _inlineWidth : Math.Min(_inlineWidth, width);
        bool minimal = _effectiveMode == PaneDisplayMode.Overlay;
        double paneX = minimal ? -(1 - _overlayProgress) * PaneWidth : 0;
        SetValue(PaneHostWidthPropertyKey, minimal ? PaneWidth : Math.Max(0, inlinePane));
        SetValue(PaneHostMarginPropertyKey, new Thickness(paneX, 0, 0, 0));
        SetValue(ContentHostMarginPropertyKey, new Thickness(minimal ? 0 : inlinePane, minimal ? MinimalBarHeight : 0, 0, 0));
    }

    protected override Size MeasureContent(Size availableSize)
    {
        if (_paneHostPart != null && _contentHostPart != null)
        {
            ResolveLayoutMode(availableSize.Width);
            UpdatePartLayout(availableSize.Width);
            return base.MeasureContent(availableSize);
        }

        var borderInset = GetBorderVisualInset();
        var border = borderInset > 0 ? new Thickness(borderInset) : Thickness.Zero;
        var inner = availableSize.Deflate(border).Deflate(Padding);

        ResolveLayoutMode(inner.Width);
        UpdatePaneMaterial();
        // The card look follows the placement, which only measure resolves.
        ApplyPaneLook(Theme);

        double inlinePane = double.IsPositiveInfinity(inner.Width) ? _inlineWidth : Math.Min(_inlineWidth, inner.Width);
        bool minimal = _effectiveMode == PaneDisplayMode.Overlay;
        // Minimal: content is full width below a top bar holding the hamburger. Inline modes: content sits
        // right of the pane.
        double leftInset = minimal ? 0 : inlinePane;
        double topInset = minimal ? MinimalBarHeight : 0;
        double contentWidth = double.IsPositiveInfinity(inner.Width) ? double.PositiveInfinity : Math.Max(0, inner.Width - leftInset);
        double contentHeight = double.IsPositiveInfinity(inner.Height) ? double.PositiveInfinity : Math.Max(0, inner.Height - topInset);

        _paneToggle.Measure(new Size(CompactSlot, CompactSlot));
        _paneHost.Measure(new Size(minimal ? PaneWidth : Math.Max(0, inlinePane),
            minimal ? Math.Max(0, inner.Height - SlotInset.VerticalThickness) : inner.Height));
        _paneShadow.Measure(Size.Empty);
        _contentHost.Measure(new Size(contentWidth, contentHeight));

        double desiredWidth = double.IsPositiveInfinity(inner.Width) ? inlinePane + _contentHost.DesiredSize.Width : inner.Width;
        double desiredHeight = double.IsPositiveInfinity(inner.Height)
            ? Math.Max(_paneHost.DesiredSize.Height, _contentHost.DesiredSize.Height)
            : inner.Height;

        return new Size(desiredWidth, desiredHeight).Inflate(Padding).Inflate(border);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        if (_paneHostPart != null)
        {
            base.ArrangeContent(bounds);
            _paneRect = _paneHostPart.Bounds;
            _paneHostPart.IsHeldOutOfView = !IsPaneDrawn;
            ReportModeChange();
            return;
        }

        var borderInset = GetBorderVisualInset();
        var border = borderInset > 0 ? new Thickness(borderInset) : Thickness.Zero;
        var inner = bounds.Deflate(border).Deflate(Padding);

        double inlinePane = Math.Min(double.IsNaN(_inlineWidth) ? InlinePaneWidth() : _inlineWidth, inner.Width);
        bool minimal = _effectiveMode == PaneDisplayMode.Overlay;
        double leftInset = minimal ? 0 : inlinePane;
        double topInset = minimal ? MinimalBarHeight : 0;
        _contentRect = new Rect(inner.X + leftInset, inner.Y + topInset,
            Math.Max(0, inner.Width - leftInset), Math.Max(0, inner.Height - topInset));
        _contentHost.Arrange(_contentRect);

        // Minimal slides the card in from the left (progress 0 = off-screen) inset from the edges; others sit inline.
        if (minimal)
        {
            var margin = SlotInset;
            double paneX = inner.X + margin.Left - (1 - _overlayProgress) * (PaneWidth + margin.Left);
            _paneRect = new Rect(paneX, inner.Y + margin.Top, PaneWidth, Math.Max(0, inner.Height - margin.VerticalThickness));
        }
        else
        {
            _paneRect = new Rect(inner.X, inner.Y, inlinePane, inner.Height);
        }

        // A closed overlay keeps its off-screen place, so toggling does not re-lay out every row at zero size.
        _paneHost.Arrange(_paneRect);
        _paneHost.IsHeldOutOfView = !IsPaneDrawn;
        _paneShadow.Arrange(minimal && IsPaneDrawn ? _paneRect.Inflate(PopupChrome.ShadowPadding) : Rect.Empty);

        // The hamburger stays pinned to the top-left in every mode.
        _paneToggle.Arrange(new Rect(inner.X + SlotInset.Left, inner.Y + SlotInset.Top, CompactSlot, CompactSlot));

        ReportModeChange();
    }

    private void ReportModeChange()
    {
        // Measure resolved a new placement. Report it only now that the pass is over, so a handler is
        // free to invalidate layout without re-entering the pass that produced the change.
        if (_effectiveModeChangedPending)
        {
            _effectiveModeChangedPending = false;
            EffectivePaneDisplayModeChanged?.Invoke();
        }
    }

    protected override void OnRender(IGraphicsContext context)
    {
        // A template owns the chrome and the pane separator.
        if (IsTemplateApplied)
        {
            return;
        }

        var bounds = GetSnappedBorderBounds(Bounds);
        DrawBackgroundAndBorder(context, bounds, GetValue(BackgroundProperty), GetValue(BorderBrushProperty),
            BorderThickness, CornerRadius);
    }

    // How far the toggle and the overlay card stand in from the edges, the same inset a list gives its rows, so the
    // toggle lines up with the rail's rows.
    private Thickness SlotInset => Theme.Metrics.ItemsContainerPadding;

    // Top bar reserved in Minimal for the hamburger, so content sits below it (no left rail).
    private double MinimalBarHeight => CompactSlot + SlotInset.VerticalThickness;

    /// <summary>Whether the pane is on screen: an inline pane, or the Minimal overlay while it is (partly) slid in.</summary>
    private bool IsPaneDrawn => _effectiveMode != PaneDisplayMode.Overlay || _overlayProgress > 0.001;

    protected override void OnRenderOverlay(IGraphicsContext context)
    {
        // The overlay card has its own outline.
        if (!IsTemplateApplied && IsPaneDrawn && _effectiveMode != PaneDisplayMode.Overlay)
        {
            DrawPaneSeparator(context);
        }
    }

    private void DrawPaneSeparator(IGraphicsContext context)
    {
        if (_paneRect.Width <= 0 || _paneRect.Height <= 0)
        {
            return;
        }
        double x = _paneRect.Right;
        context.DrawLine(new Point(x, _paneRect.Top), new Point(x, _paneRect.Bottom), BorderBrush, Theme.Metrics.ControlBorderThickness, true);
    }

    protected override UIElement? OnHitTest(Point point)
    {
        if (!IsVisible || !IsHitTestVisible || !IsEffectivelyEnabled)
        {
            return null;
        }

        if (_paneHostPart != null)
        {
            // An open overlay grabs its hits; anywhere else light-dismisses it (handled in OnMouseDown).
            if (_effectiveMode == PaneDisplayMode.Overlay && IsPaneOpen)
            {
                return _paneTogglePart?.HitTest(point)
                    ?? _paneHostPart.HitTest(point)
                    ?? (Bounds.Contains(point) ? this : null);
            }

            return base.OnHitTest(point);
        }

        // The pinned hamburger is top-most in every mode.
        var toggleHit = _paneToggle.HitTest(point);
        if (toggleHit != null)
        {
            return toggleHit;
        }

        if (_effectiveMode == PaneDisplayMode.Overlay)
        {
            if (IsPaneOpen)
            {
                // Overlay grabs its hits; anywhere else light-dismisses it (handled in OnMouseDown).
                return _paneHost.HitTest(point) ?? (Bounds.Contains(point) ? this : null);
            }

            return _contentHost.HitTest(point) ?? (Bounds.Contains(point) ? this : null);
        }

        var paneHit = _paneHost.HitTest(point) ?? _contentHost.HitTest(point);
        return paneHit ?? (Bounds.Contains(point) ? this : null);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        // Click outside the open overlay dismisses it.
        if (!e.Handled && _effectiveMode == PaneDisplayMode.Overlay && IsPaneOpen && !_paneRect.Contains(e.GetPosition(this)))
        {
            CommitTargetValue(IsPaneOpenProperty, false);
            e.Handled = true;
        }
    }

    /// <summary>Visits in drawing order: the pane lies over the content, and the pinned hamburger over both.</summary>
    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
        => TemplateVisualRoot is Element root
            ? visitor(root)
            : visitor(_contentHost) && visitor(_paneShadow) && visitor(_paneHost) && visitor(_paneToggle);

    /// <summary>The overlay card's drop shadow, drawn around the box it is arranged about and kept out of that box.</summary>
    private sealed class PaneShadow : FrameworkElement
    {
        private double _radius;
        private Color _color;
        internal void SetRadius(double radius)
        {
            if (radius == _radius)
            {
                return;
            }

            _radius = radius;
            InvalidateVisual();
        }

        internal void SetColor(Color color)
        {
            if (color == _color)
            {
                return;
            }

            _color = color;
            InvalidateVisual();
        }

        protected override Size MeasureContent(Size availableSize) => Size.Empty;

        protected override void OnRender(IGraphicsContext context)
        {
            var box = Bounds.Deflate(PopupChrome.ShadowPadding);
            if (box.Width <= 0 || box.Height <= 0)
            {
                return;
            }

            double radius = LayoutRounding.RoundToPixel(_radius, GetDpi() / 96.0);
            var shadowBounds = new Rect(box.X, box.Y + PopupChrome.ShadowOffsetY, box.Width, box.Height - PopupChrome.ShadowOffsetY);
            OuterBoxShadow.Draw(context, box, radius, shadowBounds, radius, PopupChrome.ShadowBlurRadius, _color);
        }
    }
}

/// <summary>
/// How a <see cref="NavigationView"/> pane is placed. Whether the pane is currently expanded is a
/// separate axis, <see cref="NavigationView.IsPaneOpen"/>.
/// </summary>
public enum PaneDisplayMode
{
    /// <summary>Resolve the placement from the available width.</summary>
    Auto,

    /// <summary>The pane sits beside the content; closed, it stays as an icon rail.</summary>
    Inline,

    /// <summary>The pane floats over the content; closed, it is hidden behind the toggle.</summary>
    Overlay,
}
