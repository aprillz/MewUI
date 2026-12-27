namespace Aprillz.MewUI.Controls;

/// <summary>
/// Base class for controls that own a popup: it manages the open state and the popup lifecycle
/// (placement, focus and dismissal) through the <see cref="Popup"/> its template names
/// <see cref="PART_POPUP"/>, and provides the popup content.
/// </summary>
[TemplatePart(PART_POPUP, typeof(Popup), IsRequired = true)]
[TemplatePart(PART_POPUP_HOST, typeof(Border))]
public abstract class PopupOwnerBase : Control
{
    /// <summary>The template part that opens, places and dismisses the drop-down.</summary>
    public const string PART_POPUP = "PART_Popup";

    /// <summary>The optional template part that receives the popup content; without it the content becomes the popup's content.</summary>
    public const string PART_POPUP_HOST = "PART_PopupHost";

    private UIElement? _popup;

    // Content the template placed itself belongs to that template's tree, so it is neither moved nor kept past it.
    private bool _popupFromTemplate;
    private Popup? _popupHost;
    private Border? _popupContentHost;

    public static readonly MewProperty<bool> IsDropDownOpenProperty =
        MewProperty<bool>.Register<PopupOwnerBase>(nameof(IsDropDownOpen), false,
            MewPropertyOptions.AffectsRender | MewPropertyOptions.AffectsVisualState,
            static (self, oldValue, newValue) => self.OnIsDropDownOpenChanged(oldValue, newValue));

    public static readonly MewProperty<double> MaxDropDownHeightProperty =
        MewProperty<double>.Register<PopupOwnerBase>(nameof(MaxDropDownHeight), 240.0, MewPropertyOptions.AffectsLayout,
            static (self, oldValue, newValue) => self.OnMaxDropDownHeightChanged(oldValue, newValue));

    public static readonly MewProperty<SystemBackdrop?> PopupSystemBackdropProperty =
        MewProperty<SystemBackdrop?>.Register<PopupOwnerBase>(nameof(PopupSystemBackdrop), null, MewPropertyOptions.None);

    static PopupOwnerBase()
    {
        FocusableProperty.OverrideDefaultValue<PopupOwnerBase>(true);
    }

    /// <summary>
    /// Gets or sets whether the popup is open.
    /// </summary>
    public bool IsDropDownOpen
    {
        get => GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    /// <summary>
    /// Gets or sets the maximum height of the popup.
    /// </summary>
    public double MaxDropDownHeight
    {
        get => GetValue(MaxDropDownHeightProperty);
        set => SetValue(MaxDropDownHeightProperty, value);
    }

    /// <summary>
    /// Gets or sets the material behind the drop-down; null follows the popup this control is in, and then the
    /// window's <see cref="Window.PopupSystemBackdrop"/>.
    /// </summary>
    public SystemBackdrop? PopupSystemBackdrop
    {
        get => GetValue(PopupSystemBackdropProperty);
        set => SetValue(PopupSystemBackdropProperty, value);
    }

    private void OnMaxDropDownHeightChanged(double oldValue, double newValue)
    {
        _popupHost?.InvalidatePlacement();
    }

    /// <summary>Called when <see cref="IsDropDownOpen"/> changes; the template's popup follows the value on its own.</summary>
    protected virtual void OnIsDropDownOpenChanged(bool oldValue, bool newValue)
    { }

    /// <summary>Prepares the popup content right before the popup opens.</summary>
    private protected virtual void OnDropDownOpening(UIElement popup)
    { }

    internal override void OnAccessKey() { Focus(); CommitTargetValue(IsDropDownOpenProperty, true); }

    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        if (IsDropDownOpen)
            return state with { Flags = state.Flags | VisualStateFlags.Active };
        return state;
    }

    /// <summary>
    /// Creates the popup content (cached and reused).
    /// </summary>
    protected abstract UIElement CreatePopupContent();

    /// <summary>
    /// Gets the popup content the applied template placed itself; null makes the control create it with
    /// <see cref="CreatePopupContent"/>.
    /// </summary>
    private protected virtual UIElement? GetTemplatePopupContent() => null;

    /// <summary>
    /// Updates the popup content before showing/updating bounds (e.g. sync selection).
    /// </summary>
    protected virtual void SyncPopupContent(UIElement popup)
    { }

    /// <summary>
    /// Gets the element to focus when the popup opens. Defaults to the popup itself.
    /// </summary>
    protected virtual UIElement GetPopupFocusTarget(UIElement popup) => popup;

    /// <summary>
    /// Gets whether a click inside the header should toggle the drop-down.
    /// Override to limit toggling to the arrow button area only.
    /// </summary>
    protected virtual bool IsToggleHit(in Rect headerRect, Point positionInControl) => headerRect.Contains(positionInControl);

    /// <summary>
    /// When true, the popup width comes from the popup's own content rather than this control's width,
    /// so the popup manager re-derives that width once the popup is connected and its inherited font
    /// applies. Fixed-width drop-downs (sized to the control) leave this false.
    /// </summary>
    protected virtual bool PopupSizesToContent => false;

    /// <summary>
    /// Resolves the anchor height used to place the popup just below this control. Defaults to the
    /// arranged height so the popup opens right below the trigger.
    /// </summary>
    protected virtual double ResolveAnchorHeight() => Bounds.Height;

    /// <summary>
    /// Calculates the popup bounds. Override for specialized controls (e.g. ComboBox list sizing).
    /// </summary>
    protected virtual Rect CalculatePopupBounds(Window window, UIElement popup)
    {
        var bounds = GetBoundsInRoot();

        double width = Math.Max(0, bounds.Width);
        if (width <= 0)
        {
            width = 120;
        }

        var region = window.GetPopupPlacementRegion(bounds, this);
        double x = PopupPlacement.ClampHorizontal(bounds.X, width, region, floorToLeftEdge: true);

        double maxHeight = Math.Max(0, MaxDropDownHeight);
        if (maxHeight <= 0)
        {
            maxHeight = Math.Max(0, region.Height);
        }

        // Avoid infinite height to keep scrollable content stable.
        var chrome = PopupHostChrome;
        var measured = MeasurePopupInHost(popup, new Size(Math.Max(0, width - chrome.Width), Math.Max(0, maxHeight - chrome.Height)));
        double desiredHeight = Math.Min(Math.Max(0, measured.Height), maxHeight);

        // Open downward when the dropdown fits below the header (standard behavior), flipping up only
        // when it does not fit below - preferring the side with more raw space would open upward for a
        // control low in the window because the native work-area region extends far above it.
        double belowY = GetAnchorInRoot(ResolveAnchorHeight()).Bottom;
        var (y, height) = PopupPlacement.ResolveVerticalPreferBelowIfFits(bounds.Y, belowY, region, desiredHeight);

        return new Rect(x, y, width, height);
    }

    /// <summary>
    /// Measures <paramref name="popup"/> inside the template's popup host with <paramref name="contentConstraint"/>
    /// left for the content, and returns the size the popup takes with the host's border and padding.
    /// </summary>
    private protected Size MeasurePopupInHost(UIElement popup, Size contentConstraint)
    {
        if (_popupContentHost == null || !ReferenceEquals(_popupContentHost.Child, popup))
        {
            popup.Measure(contentConstraint);
            return popup.DesiredSize;
        }

        // The host is what the popup lays out, so measuring it here leaves the popup's own layout an unchanged
        // constraint instead of measuring the content a second time at the placed size.
        var chrome = PopupHostChrome;
        _popupContentHost.Measure(new Size(contentConstraint.Width + chrome.Width, contentConstraint.Height + chrome.Height));
        return _popupContentHost.DesiredSize;
    }

    /// <summary>The border and padding the template's popup host puts around the popup content; empty without a host.</summary>
    private protected Size PopupHostChrome
    {
        get
        {
            if (_popupContentHost == null)
            {
                return Size.Empty;
            }

            double border = Math.Max(0, _popupContentHost.BorderThickness) * 2;
            var padding = _popupContentHost.Padding;
            return new Size(padding.HorizontalThickness + border, padding.VerticalThickness + border);
        }
    }

    /// <summary>The top <paramref name="anchorHeight"/> band of this control where it is drawn, in window coordinates.</summary>
    private protected Rect GetAnchorInRoot(double anchorHeight)
        => TransformToRoot(new Rect(Bounds.X, Bounds.Y, Bounds.Width, anchorHeight));

    protected override void OnLostFocus()
    {
        base.OnLostFocus();

        if (!IsDropDownOpen)
        {
            return;
        }

        // If focus moved into the popup, FocusWithin stays true (via Window.TryGetPopupOwner chain).
        if (IsFocusWithin)
        {
            return;
        }

        CommitTargetValue(IsDropDownOpenProperty, false);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (!IsEffectivelyEnabled || e.Button != MouseButton.Left || e.Handled)
        {
            return;
        }

        Focus();

        var bounds = Bounds;
        // Use full arranged bounds for hit-testing. The header can be measured smaller than the final layout
        // (e.g. stretch in a panel), but the whole button face should toggle.
        var headerRect = bounds;

        if (IsToggleHit(headerRect, TransformFromRoot(e.Position)))
        {
            CommitTargetValue(IsDropDownOpenProperty, !IsDropDownOpen);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (!IsEffectivelyEnabled || e.Handled)
        {
            return;
        }

        if (e.Key == Key.Space || e.Key == Key.Enter)
        {
            CommitTargetValue(IsDropDownOpenProperty, !IsDropDownOpen);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && IsDropDownOpen)
        {
            CommitTargetValue(IsDropDownOpenProperty, false);
            e.Handled = true;
        }
        else if (e.Key == Key.Down && !IsDropDownOpen)
        {
            CommitTargetValue(IsDropDownOpenProperty, true);
            e.Handled = true;
        }
    }

    private UIElement EnsurePopupContent()
    {
        if (_popup == null)
        {
            _popup = CreatePopupContent();
        }

        if (_popupFromTemplate)
        {
            return _popup;
        }

        if (_popupContentHost != null)
        {
            if (!ReferenceEquals(_popupContentHost.Child, _popup))
            {
                _popupContentHost.Child = _popup;
            }
        }
        else if (_popupHost != null && !ReferenceEquals(_popupHost.Content, _popup))
        {
            _popupHost.Content = _popup;
        }

        return _popup;
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        var popup = GetRequiredTemplateChild<Popup>(PART_POPUP);
        _popupHost = popup;
        _popupContentHost = GetTemplateChild<Border>(PART_POPUP_HOST);
        popup.PlacementTarget = this;
        popup.SizesToContent = PopupSizesToContent;
        popup.CustomPlacement = PlacePopup;
        popup.OwnerCommitsClose = true;
        popup.Opening += OnPopupHostOpening;
        popup.Opened += OnPopupHostOpened;
        popup.Closed += OnPopupHostClosed;

        if (GetTemplatePopupContent() is UIElement templateContent)
        {
            _popup = templateContent;
            _popupFromTemplate = true;
        }

        // Without a host part the popup has no content to open with until it is created here.
        if (_popupContentHost == null)
        {
            EnsurePopupContent();
        }

        var context = AppliedTemplateContext!;
        context.Bind(popup, Popup.IsOpenProperty, IsDropDownOpenProperty, BindingMode.TwoWay);
        context.Bind(popup, Popup.SystemBackdropProperty, PopupSystemBackdropProperty);
    }

    protected override void OnTemplateDetached()
    {
        if (_popupFromTemplate)
        {
            _popup = null;
            _popupFromTemplate = false;
        }

        if (_popupHost != null)
        {
            _popupHost.Opening -= OnPopupHostOpening;
            _popupHost.Opened -= OnPopupHostOpened;
            _popupHost.Closed -= OnPopupHostClosed;
            _popupHost.CustomPlacement = null;
            _popupHost.OwnerCommitsClose = false;
            if (ReferenceEquals(_popupHost.Content, _popup))
            {
                _popupHost.Content = null;
            }
        }

        if (_popupContentHost != null && ReferenceEquals(_popupContentHost.Child, _popup))
        {
            _popupContentHost.Child = null;
        }

        _popupHost = null;
        _popupContentHost = null;
        base.OnTemplateDetached();
    }

    // Measured once the popup is rooted and its style resolves, so the bounds see the styled popup
    // (border, fonts) rather than one whose named style has not resolved yet.
    private Rect PlacePopup(Window window)
    {
        var popup = EnsurePopupContent();
        SyncPopupContent(popup);
        return CalculatePopupBounds(window, popup);
    }

    private void OnPopupHostOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var popup = EnsurePopupContent();
        OnDropDownOpening(popup);
        SyncPopupContent(popup);
    }

    private void OnPopupHostOpened(object? sender, EventArgs e)
    {
        if (_popup != null && FindVisualRoot() is Window window)
        {
            window.FocusManager.SetFocus(GetPopupFocusTarget(_popup));
        }
    }

    private void OnPopupHostClosed(object? sender, PopupClosedEventArgs e)
    {
        // However the popup was closed, this is the one write that reaches an app binding's source.
        CommitTargetValue(IsDropDownOpenProperty, false);

        InvalidateVisual();

        // When the drop-down itself closes (toggle, selection commit), the keyboard stays on the owner
        // so navigation continues. A policy close leaves the focus cleanup to the popup manager.
        if (e.Kind == PopupCloseKind.UserInitiated && FindVisualRoot() is Window window)
        {
            window.FocusManager.SetFocus(this);
        }
    }

    protected override void OnDispose()
    {
        if (_popup != null && !_popupFromTemplate)
        {
            // Ensure popup is detached from any Window.
            if (_popupHost != null)
            {
                _popupHost.IsOpen = false;
                _popupHost.Content = null;
            }

            if (_popupContentHost != null)
            {
                _popupContentHost.Child = null;
            }

            if (_popup is IDisposable d)
            {
                d.Dispose();
            }

            _popup = null;
        }

        base.OnDispose();
    }
}
