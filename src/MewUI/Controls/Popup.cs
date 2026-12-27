using System.ComponentModel;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Which side of the anchor a popup opens on. The placement flips to the opposite side when the
/// preferred one cannot fit the popup.
/// </summary>
public enum PopupAnchorSide
{
    Below,
    Above,
    Right,
    Left,
}

/// <summary>Carries why a popup closed.</summary>
public sealed class PopupClosedEventArgs : EventArgs
{
    public PopupClosedEventArgs(PopupCloseKind kind) => Kind = kind;

    /// <summary>Gets why the popup closed.</summary>
    public PopupCloseKind Kind { get; }
}

/// <summary>
/// Shows its content in a popup surface placed against a target element. The popup itself takes no
/// room where it sits in the tree, draws nothing of its own, so the content carries its own frame, and
/// never moves the keyboard focus, so whoever opens it keeps driving the input.
/// </summary>
public class Popup : FrameworkElement, ILogicalTreeHost
{
    private Window? _hostWindow;
    private bool _isSurfaceOpen;
    private bool _isOpening;
    private bool _isSwappingContent;
    private UIElement? _awaitedTarget;
    private Rect _lastAnchor;
    private Rect _lastRegion;

    public static readonly MewProperty<UIElement?> ContentProperty =
        MewProperty<UIElement?>.Register<Popup>(nameof(Content), null,
            MewPropertyOptions.None,
            static (self, oldValue, newValue) => self.OnContentChanged(oldValue, newValue),
            validate: static (self, value) => self.ValidateLogicalChild(value, allowTransfer: true));

    public static readonly MewProperty<bool> StaysOpenProperty =
        MewProperty<bool>.Register<Popup>(nameof(StaysOpen), false);

    public static readonly MewProperty<SystemBackdrop?> SystemBackdropProperty =
        MewProperty<SystemBackdrop?>.Register<Popup>(nameof(SystemBackdrop), null, MewPropertyOptions.None,
            static (self, _, _) => (self._hostWindow ?? self.FindVisualRoot() as Window)?.RefreshPopupMaterials());

    public static readonly MewProperty<bool> IsOpenProperty =
        MewProperty<bool>.Register<Popup>(nameof(IsOpen), false,
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newValue) => self.OnIsOpenChanged(newValue));

    public static readonly MewProperty<UIElement?> PlacementTargetProperty =
        MewProperty<UIElement?>.Register<Popup>(nameof(PlacementTarget), null,
            MewPropertyOptions.None,
            static (self, _, _) => self.OnPlacementTargetChanged());

    public static readonly MewProperty<PopupAnchorSide> PlacementProperty =
        MewProperty<PopupAnchorSide>.Register<Popup>(nameof(Placement), PopupAnchorSide.Below,
            MewPropertyOptions.None,
            static (self, _, _) => self.OnPlacementInputChanged());

    public static readonly MewProperty<Rect?> PlacementRectProperty =
        MewProperty<Rect?>.Register<Popup>(nameof(PlacementRect), null,
            MewPropertyOptions.None,
            static (self, _, _) => self.OnPlacementInputChanged());

    public static readonly MewProperty<double> HorizontalOffsetProperty =
        MewProperty<double>.Register<Popup>(nameof(HorizontalOffset), 0.0,
            MewPropertyOptions.None,
            static (self, _, _) => self.OnPlacementInputChanged());

    public static readonly MewProperty<double> VerticalOffsetProperty =
        MewProperty<double>.Register<Popup>(nameof(VerticalOffset), 0.0,
            MewPropertyOptions.None,
            static (self, _, _) => self.OnPlacementInputChanged());

    /// <summary>Gets or sets the element shown in the popup surface.</summary>
    public UIElement? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the popup survives an outside press and a focus change, read when it
    /// opens; only its target leaving the visual tree or <see cref="IsOpen"/> then takes it down.
    /// </summary>
    public bool StaysOpen
    {
        get => GetValue(StaysOpenProperty);
        set => SetValue(StaysOpenProperty, value);
    }

    /// <summary>
    /// Gets or sets the material behind the content; null follows the popup this one opens from, and then the
    /// window's <see cref="Window.PopupSystemBackdrop"/>. A popup in its own window gets the platform's material, one
    /// drawn inside its owner's surface the same look from what that surface holds, and where neither can be shown the
    /// content's <see cref="UIElement.BackdropFallbackBrush"/>, else the theme background, is drawn in its place.
    /// </summary>
    public SystemBackdrop? SystemBackdrop
    {
        get => GetValue(SystemBackdropProperty);
        set => SetValue(SystemBackdropProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the popup is on screen. A value set before the popup or its target is in a
    /// window is kept, and the popup opens once it enters one. A popup the framework closes writes
    /// false back without replacing a binding.
    /// </summary>
    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    /// <summary>
    /// Gets or sets the element the popup is placed against and belongs to; the visual parent when null.
    /// </summary>
    public UIElement? PlacementTarget
    {
        get => GetValue(PlacementTargetProperty);
        set => SetValue(PlacementTargetProperty, value);
    }

    /// <summary>Gets or sets the side of the anchor the popup prefers.</summary>
    public PopupAnchorSide Placement
    {
        get => GetValue(PlacementProperty);
        set => SetValue(PlacementProperty, value);
    }

    /// <summary>
    /// Gets or sets the anchor rectangle, in the coordinates of the target's <see cref="Element.Bounds"/>;
    /// the target's own bounds when null.
    /// </summary>
    public Rect? PlacementRect
    {
        get => GetValue(PlacementRectProperty);
        set => SetValue(PlacementRectProperty, value);
    }

    /// <summary>Gets or sets how far the anchor is shifted horizontally before placement.</summary>
    public double HorizontalOffset
    {
        get => GetValue(HorizontalOffsetProperty);
        set => SetValue(HorizontalOffsetProperty, value);
    }

    /// <summary>Gets or sets how far the anchor is shifted vertically before placement.</summary>
    public double VerticalOffset
    {
        get => GetValue(VerticalOffsetProperty);
        set => SetValue(VerticalOffsetProperty, value);
    }

    /// <summary>
    /// Gets where the content is placed, in the owner window's client coordinates; empty while closed.
    /// </summary>
    public Rect PlacedBounds
    {
        get
        {
            if (_isSurfaceOpen && _hostWindow != null && Content != null)
            {
                return _hostWindow.GetPopupBounds(Content);
            }
            else
            {
                return default;
            }
        }
    }

    /// <summary>Occurs before the popup opens; cancelling keeps it closed and writes false to <see cref="IsOpen"/>.</summary>
    public event EventHandler<CancelEventArgs>? Opening;

    /// <summary>Occurs after the popup opens.</summary>
    public event EventHandler? Opened;

    /// <summary>Occurs after an open popup moved or changed size; not raised for the first placement.</summary>
    public event EventHandler? PlacementUpdated;

    /// <summary>Occurs after the popup closes, with why it closed.</summary>
    public event EventHandler<PopupClosedEventArgs>? Closed;

    /// <summary>Closes the popup. Closing a closed popup is harmless.</summary>
    public void Close()
    {
        if (IsOpen)
        {
            WriteClosed();
        }
    }

    /// <summary>
    /// Whether the control this popup is a part of commits the close itself when <see cref="Closed"/> is raised.
    /// </summary>
    internal bool OwnerCommitsClose { get; set; }

    private void WriteClosed()
    {
        if (OwnerCommitsClose)
        {
            SetCurrentValue(IsOpenProperty, false);
        }
        else
        {
            CommitTargetValue(IsOpenProperty, false);
        }
    }

    /// <summary>Replaces the side-of-anchor placement for owners that compute their own rectangle.</summary>
    internal Func<Window, Rect>? CustomPlacement { get; set; }

    /// <summary>Whether a natively hosted popup stays where it opened while the owner window moves; read when it opens.</summary>
    internal bool PinToScreen { get; set; }

    /// <summary>Whether the width comes from the content once it is connected; read when it opens.</summary>
    internal bool SizesToContent { get; set; }

    /// <summary>Places the open popup again after something its custom placement reads changed.</summary>
    internal void InvalidatePlacement()
    {
        if (_isSurfaceOpen && Content != null)
        {
            _hostWindow?.RefreshPopupPlacement(Content, force: true);
        }
    }

    private UIElement? ResolveOwner() => PlacementTarget ?? Parent as UIElement;

    private void OnPlacementTargetChanged()
    {
        if (!_isSurfaceOpen || Content == null || _hostWindow == null)
        {
            OnPlacementInputChanged();
            UpdateAwaitedTarget();
            return;
        }

        var owner = ResolveOwner();
        if (owner != null && ReferenceEquals(owner.FindVisualRoot(), _hostWindow))
        {
            _hostWindow.RetargetPopup(Content, owner);
            _hostWindow.RefreshPopupPlacement(Content, force: true);
        }
        else
        {
            // Nothing in the owner window is left to place against.
            _hostWindow.ClosePopup(Content, PopupCloseKind.Lifecycle);
        }
    }

    private void OnIsOpenChanged(bool newValue)
    {
        if (newValue)
        {
            TryOpen(raiseEvents: true);
        }
        else if (_isSurfaceOpen && Content != null)
        {
            _hostWindow?.ClosePopup(Content, PopupCloseKind.UserInitiated);
        }

        UpdateAwaitedTarget();
    }

    // A popup outside the tree hears nothing when its target enters a window, so a value that is
    // waiting for one listens on the target itself.
    private void UpdateAwaitedTarget()
    {
        var target = IsOpen && !_isSurfaceOpen ? PlacementTarget : null;
        if (ReferenceEquals(target, _awaitedTarget))
        {
            return;
        }

        if (_awaitedTarget != null)
        {
            _awaitedTarget.VisualRootChanged -= OnAwaitedTargetRootChanged;
        }

        _awaitedTarget = target;
        if (target != null)
        {
            target.VisualRootChanged += OnAwaitedTargetRootChanged;
        }
    }

    private void OnAwaitedTargetRootChanged(Element? oldRoot, Element? newRoot)
    {
        if (newRoot is Window window && IsOpen && !_isSurfaceOpen)
        {
            window.QueuePopupOpen(this);
        }
    }

    private void TryOpen(bool raiseEvents)
    {
        if (_isSurfaceOpen || _isOpening || Content == null)
        {
            return;
        }

        if (ResolveOwner()?.FindVisualRoot() is not Window { IsClosed: false })
        {
            return;
        }

        _isOpening = true;
        try
        {
            if (raiseEvents)
            {
                var args = new CancelEventArgs();
                Opening?.Invoke(this, args);
                if (args.Cancel)
                {
                    CommitTargetValue(IsOpenProperty, false);
                    return;
                }
            }

            // A handler can close the popup again, clear its content or take its target out of the window.
            var content = Content;
            var owner = ResolveOwner();
            if (!IsOpen || content == null || owner?.FindVisualRoot() is not Window { IsClosed: false } window)
            {
                return;
            }

            window.ShowPopup(owner, content, ComputePlacement, SizesToContent, StaysOpen, PinToScreen, this);
            _hostWindow = window;
            _isSurfaceOpen = true;
        }
        finally
        {
            _isOpening = false;
            UpdateAwaitedTarget();
        }

        if (raiseEvents)
        {
            Opened?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Opens a popup whose <see cref="IsOpen"/> was already true when it entered the window.</summary>
    internal void OpenPending()
    {
        if (IsOpen)
        {
            TryOpen(raiseEvents: true);
        }
    }

    /// <summary>Records that the popup manager took the surface down, whoever asked for it.</summary>
    internal void NotifySurfaceClosed(PopupCloseKind kind)
    {
        if (!_isSurfaceOpen)
        {
            return;
        }

        _isSurfaceOpen = false;
        _hostWindow = null;
        if (_isSwappingContent)
        {
            return;
        }

        if (IsOpen)
        {
            WriteClosed();
        }

        UpdateAwaitedTarget();
        Closed?.Invoke(this, new PopupClosedEventArgs(kind));
    }

    internal void RaisePlacementUpdated() => PlacementUpdated?.Invoke(this, EventArgs.Empty);

    private void OnPlacementInputChanged()
    {
        if (_isSurfaceOpen && Content != null)
        {
            _hostWindow?.RefreshPopupPlacement(Content, force: true);
        }
        else if (IsOpen)
        {
            // The value was waiting for a target in a window.
            TryOpen(raiseEvents: true);
        }
    }

    /// <summary>The anchor where it is drawn, in the owner window's client coordinates.</summary>
    private Rect ResolveAnchor()
    {
        var target = ResolveOwner();
        if (target == null)
        {
            return default;
        }

        var anchor = target.TransformToRoot(PlacementRect ?? target.Bounds);
        return new Rect(anchor.X + HorizontalOffset, anchor.Y + VerticalOffset, anchor.Width, anchor.Height);
    }

    private Rect ComputePlacement(Window window)
    {
        var anchor = ResolveAnchor();
        var region = window.GetPopupPlacementRegion(anchor, ResolveOwner());
        _lastAnchor = anchor;
        _lastRegion = region;
        if (CustomPlacement != null)
        {
            return CustomPlacement(window);
        }
        else
        {
            return Place(anchor, region, Placement);
        }
    }

    /// <summary>
    /// Places the open popup again and returns true with the new rectangle, or false when nothing the
    /// placement reads has changed since the last one.
    /// </summary>
    internal bool TryRecomputePlacement(Window window, bool force, out Rect bounds)
    {
        var anchor = ResolveAnchor();
        var region = window.GetPopupPlacementRegion(anchor, ResolveOwner());
        if (!force && anchor.Equals(_lastAnchor) && region.Equals(_lastRegion))
        {
            bounds = default;
            return false;
        }

        _lastAnchor = anchor;
        _lastRegion = region;
        bounds = CustomPlacement != null ? CustomPlacement(window) : Place(anchor, region, Placement);
        return true;
    }

    /// <summary>
    /// Resolves the placement rectangle. The content measures against the region it may occupy, then
    /// takes the preferred side unless the opposite one has room the preferred one lacks.
    /// </summary>
    private Rect Place(Rect anchorInWindow, Rect region, PopupAnchorSide side)
    {
        var content = Content;
        if (content == null)
        {
            return default;
        }

        // Always the whole region: a constraint taken from the current placement would keep grown content from growing the popup.
        content.Measure(new Size(Math.Max(0, region.Width), Math.Max(0, region.Height)));
        double width = Math.Max(0, content.DesiredSize.Width);
        double height = Math.Max(0, content.DesiredSize.Height);

        if (side == PopupAnchorSide.Below || side == PopupAnchorSide.Above)
        {
            double x = PopupPlacement.ClampHorizontal(anchorInWindow.X, width, region, floorToLeftEdge: false);
            if (side == PopupAnchorSide.Below)
            {
                var (y, placedHeight) = PopupPlacement.ResolveVerticalPreferBelowIfFits(
                    anchorInWindow.Y, anchorInWindow.Bottom, region, height);
                return new Rect(x, y, width, placedHeight);
            }
            else
            {
                var (y, placedHeight) = ResolveVerticalPreferAbove(anchorInWindow, region, height);
                return new Rect(x, y, width, placedHeight);
            }
        }
        else
        {
            double y = Math.Min(anchorInWindow.Y, Math.Max(region.Y, region.Bottom - height));
            double placedHeight = Math.Min(height, Math.Max(0, region.Bottom - y));
            double x = ResolveHorizontalSide(anchorInWindow, region, width, side == PopupAnchorSide.Right);
            return new Rect(x, y, width, placedHeight);
        }
    }

    private static (double y, double height) ResolveVerticalPreferAbove(Rect anchor, Rect region, double desiredHeight)
    {
        double availableAbove = Math.Max(0, anchor.Y - region.Y);
        double availableBelow = Math.Max(0, region.Bottom - anchor.Bottom);
        if (availableAbove >= desiredHeight || availableAbove >= availableBelow)
        {
            double height = Math.Min(desiredHeight, availableAbove);
            return (anchor.Y - height, height);
        }
        return (anchor.Bottom, Math.Min(desiredHeight, availableBelow));
    }

    private static double ResolveHorizontalSide(Rect anchor, Rect region, double width, bool preferRight)
    {
        double availableRight = Math.Max(0, region.Right - anchor.Right);
        double availableLeft = Math.Max(0, anchor.X - region.X);
        bool right = preferRight ? availableRight >= width || availableRight >= availableLeft
                                 : !(availableLeft >= width || availableLeft >= availableRight);
        return right
            ? Math.Max(region.X, Math.Min(anchor.Right, region.Right - width))
            : Math.Max(region.X, anchor.X - width);
    }

    private void OnContentChanged(UIElement? oldValue, UIElement? newValue)
    {
        bool wasOpen = _isSurfaceOpen;
        if (wasOpen && oldValue != null)
        {
            // A replacement takes over the open state without a close and an open being reported.
            _isSwappingContent = newValue != null;
            try
            {
                _hostWindow?.ClosePopup(oldValue, PopupCloseKind.UserInitiated);
            }
            finally
            {
                _isSwappingContent = false;
            }
        }

        if (oldValue != null)
        {
            DetachLogicalChild(oldValue);
        }

        if (newValue != null)
        {
            if (newValue.LogicalParent != this)
            {
                newValue.DetachFromCurrentLogicalOwner();
            }

            AttachLogicalChild(newValue);
        }

        if (IsOpen)
        {
            TryOpen(raiseEvents: !wasOpen);
        }
    }

    protected override void OnLogicalChildTaken(Element child)
    {
        base.OnLogicalChildTaken(child);

        if (ReferenceEquals(Content, child))
        {
            SetCurrentValue(ContentProperty, null);
        }
    }

    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);

        if (newRoot is Window window)
        {
            if (IsOpen && !_isSurfaceOpen)
            {
                // The target has no arranged bounds yet, so the open waits for the window's layout pass.
                window.QueuePopupOpen(this);
            }
        }
        else if (_isSurfaceOpen && Content != null)
        {
            _hostWindow?.ClosePopup(Content, PopupCloseKind.Lifecycle);
        }
    }

    protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        base.OnThemeChanged(oldTheme, newTheme);

        // Closed content has no parent, so no window broadcast reaches it.
        if (Content is UIElement content && content.Parent == null)
        {
            NotifyThemeChangedDeep(content, oldTheme, newTheme);
        }
    }

    protected override Size MeasureContent(Size availableSize) => default;

    protected override UIElement? OnHitTest(Point point) => null;

    bool ILogicalTreeHost.VisitLogicalChildren(Func<Element, bool> visitor)
        => Content == null || visitor(Content);
}
