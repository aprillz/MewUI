using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI;

/// <summary>
/// Per-window popup policy layer: owns the open-popup list, close policy, owner
/// notification, focus restoration, and tooltip caching, and delegates the actual
/// visual hosting to an <see cref="IPopupHost"/>.
/// </summary>
internal sealed class PopupManager
{
    /// <summary>
    /// Host popups in their own OS windows instead of the owner surface; headless tests set it false.
    /// </summary>
    internal static bool PreferNativePopups = true;

    private readonly Window _window;
    private readonly List<PopupEntry> _popups = new();
    private InSurfacePopupHost? _inSurfaceHost;
    private NativePopupHost? _nativeHost;

    private ToolTip? _toolTip;
    private Popup? _toolTipPopup;
    private UIElement? _toolTipOwner;

    private bool _isClosingPopups;

    // The popup whose placement callback is running, so placement regions use that popup's origin.
    private PopupEntry? _placingEntry;

    // Popups whose IsOpen was already true when they entered this window; they open on the next layout pass.
    private List<Popup>? _pendingOpens;

    public PopupManager(Window window)
    {
        _window = window;
    }

    private IPopupHost ResolveHost()
    {
        if (PreferNativePopups)
        {
            return _nativeHost ??= new NativePopupHost(_window, _popups);
        }

        return _inSurfaceHost ??= new InSurfacePopupHost(_window, _popups);
    }

    internal int Count => _popups.Count;

    internal UIElement ElementAt(int index) => _popups[index].Element;

    internal bool HasAny => _popups.Count > 0;

    internal bool HasLayoutDirty() => _inSurfaceHost?.HasLayoutDirty() == true || _nativeHost?.HasLayoutDirty() == true;

    internal void LayoutDirtyPopups()
    {
        OpenPendingPopups();
        var moved = RefreshPopupPlacements();
        _inSurfaceHost?.LayoutDirty();
        _nativeHost?.LayoutDirty();

        // Raised once the walk is over, so a handler may open and close popups.
        if (moved != null)
        {
            for (int index = 0; index < moved.Count; index++)
            {
                moved[index].RaisePlacementUpdated();
            }
        }
    }

    internal void QueuePopupOpen(Popup popup)
    {
        _pendingOpens ??= new List<Popup>();
        if (!_pendingOpens.Contains(popup))
        {
            _pendingOpens.Add(popup);
        }
    }

    private void OpenPendingPopups()
    {
        if (_pendingOpens == null || _pendingOpens.Count == 0)
        {
            return;
        }

        var pending = _pendingOpens.ToArray();
        _pendingOpens.Clear();
        for (int index = 0; index < pending.Length; index++)
        {
            pending[index].OpenPending();
        }
    }

    private List<Popup>? RefreshPopupPlacements()
    {
        List<Popup>? moved = null;
        for (int index = 0; index < _popups.Count; index++)
        {
            var entry = _popups[index];
            if (entry.PopupElement != null && RefreshPlacement(entry, force: false))
            {
                (moved ??= new List<Popup>()).Add(entry.PopupElement);
            }
        }

        return moved;
    }

    /// <summary>Places a <see cref="Popup"/>'s entry again; true when its rectangle changed.</summary>
    private bool RefreshPlacement(PopupEntry entry, bool force)
    {
        var popup = entry.PopupElement!;
        bool contentDirty = false;
        if (entry.Chrome != null)
        {
            contentDirty = entry.Chrome.ContentMeasureInvalidated;
            entry.Chrome.ContentMeasureInvalidated = false;
        }

        Rect bounds;
        var previous = _placingEntry;
        _placingEntry = entry;
        try
        {
            if (!popup.TryRecomputePlacement(_window, force || contentDirty, out bounds))
            {
                return false;
            }
        }
        finally
        {
            _placingEntry = previous;
        }

        bounds = SnapPlacementToDevicePixels(bounds);
        if (bounds.Equals(entry.PlacementBounds))
        {
            return false;
        }

        entry.Host?.UpdateBounds(entry, bounds);
        _window.Invalidate();
        return true;
    }

    /// <summary>Places an open <see cref="Popup"/> again because one of its placement inputs changed.</summary>
    internal void RefreshPopupPlacement(UIElement element, bool force)
    {
        for (int index = 0; index < _popups.Count; index++)
        {
            var entry = _popups[index];
            if (ReferenceEquals(entry.Element, element) && entry.PopupElement != null)
            {
                if (RefreshPlacement(entry, force))
                {
                    entry.PopupElement.RaisePlacementUpdated();
                }

                return;
            }
        }
    }

    /// <summary>Hands an open popup to another owner in this window.</summary>
    /// <summary>
    /// Resolves the material of every open popup again, in the order they opened, so a popup opened from another
    /// follows a change to that one.
    /// </summary>
    internal void RefreshMaterials()
    {
        for (int index = 0; index < _popups.Count; index++)
        {
            var entry = _popups[index];
            if (entry.Chrome != null)
            {
                entry.Chrome.Material = ResolveMaterial(entry);
            }
        }
    }

    /// <summary>
    /// The popup's own material, else that of the popup its target is in, else the window's popup default, else the theme's.
    /// </summary>
    private SystemBackdrop ResolveMaterial(PopupEntry entry)
    {
        if (entry.PopupElement?.SystemBackdrop is SystemBackdrop own)
        {
            return own;
        }

        for (Element? current = entry.Owner; current != null; current = current.Parent)
        {
            if (current is PopupChrome enclosing)
            {
                return enclosing.Material;
            }
        }

        return _window.DefaultPopupMaterial;
    }

    internal void RetargetPopup(UIElement element, UIElement owner)
    {
        for (int index = 0; index < _popups.Count; index++)
        {
            var entry = _popups[index];
            if (ReferenceEquals(entry.Element, element))
            {
                entry.Owner = owner;
                entry.Host?.OnOwnerChanged(entry);
                entry.PinnedClientOrigin = ResolvePinnedClientOrigin(owner, entry.Host, entry.PopupElement?.PinToScreen ?? false);
                RefreshMaterials();
                return;
            }
        }
    }

    /// <summary>Where an open popup's content is arranged, in owner-client DIPs; empty when it is not open.</summary>
    internal Rect GetPopupBounds(UIElement element)
    {
        for (int index = 0; index < _popups.Count; index++)
        {
            if (ReferenceEquals(_popups[index].Element, element))
            {
                return _popups[index].Bounds;
            }
        }

        return default;
    }

    // Native popups draw into their own windows, so only the in-surface host paints/hit-tests the owner surface.
    internal void Render(IGraphicsContext context) => _inSurfaceHost?.Render(context);

    /// <summary>Adds what each popup shown inside the owner surface draws, in the order they are drawn.</summary>
    internal void CollectInSurfaceRoots(List<UIElement> roots)
    {
        if (_inSurfaceHost == null)
        {
            return;
        }

        for (int index = 0; index < _popups.Count; index++)
        {
            var entry = _popups[index];
            if (ReferenceEquals(entry.Host, _inSurfaceHost))
            {
                roots.Add(entry.Chrome ?? entry.Element);
            }
        }
    }

    internal UIElement? HitTest(Point point) => _inSurfaceHost?.HitTest(point);

    /// <summary>Follows a theme change the popups' own elements have already been told of.</summary>
    internal void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        if (oldTheme.Metrics.PreferredPopupBackdrop != newTheme.Metrics.PreferredPopupBackdrop)
        {
            RefreshMaterials();
        }
    }

    /// <summary>Follows a DPI change the popups' own elements have already been told of.</summary>
    internal void OnDpiChanged()
    {
        _inSurfaceHost?.OnDpiChanged();
        _nativeHost?.OnDpiChanged();
    }

    internal void CollectRoots(List<Element> roots)
    {
        for (int i = 0; i < _popups.Count; i++)
        {
            roots.Add(_popups[i].Chrome ?? _popups[i].Element);
        }
    }

    internal void Dispose()
    {
        _toolTipOwner = null;
        if (_toolTip != null)
        {
            // The drain below disposes what the popups show, and a tooltip only borrows its content.
            _toolTip.Content = null;
            _toolTip = null;
        }

        // Detaching closes the popup surface, whose close policy re-enters this manager and removes
        // entries; take each one out before running its side effects, the way CloseAndDetachEntry
        // does. Draining from the end also closes submenus before the popups that opened them.
        while (_popups.Count > 0)
        {
            int last = _popups.Count - 1;
            var entry = _popups[last];
            _popups.RemoveAt(last);

            Window.DisposeDeep(entry.Element);
            entry.Host?.Detach(entry);
            entry.PopupElement?.NotifySurfaceClosed(PopupCloseKind.Lifecycle);
        }

        _pendingOpens?.Clear();
    }

    internal void CloseAllPopups()
    {
        if (_isClosingPopups)
        {
            return;
        }

        // Guard against re-entrant closes: detaching a popup can clear focus, which may request another
        // close sweep. The guard keeps that sweep from mutating _popups while this loop walks it by index.
        _isClosingPopups = true;
        try
        {
            // One close can take several entries with it (the popups opened from inside it), so drain
            // from the end instead of walking indices.
            while (_popups.Count > 0)
            {
                CloseAndDetachEntry(_popups.Count - 1, PopupCloseKind.Lifecycle);
            }
        }
        finally
        {
            _isClosingPopups = false;
        }

        _window.Invalidate();
    }

    /// <summary>
    /// Opens <paramref name="popup"/>, computing its placement via <paramref name="measureBounds"/> only
    /// after the popup is rooted in this window (chrome attached, style/inherited/DPI/theme resolved), so
    /// placement measures the fully-styled popup instead of a pre-attach one whose named style and fonts
    /// have not resolved yet. Returns the measured placement bounds.
    /// Placement is a callback rather than a ready-made rectangle because a caller that measured the popup
    /// first would size it from registered defaults, and nothing downstream corrects a rectangle already
    /// computed from those.
    /// </summary>
    /// <remarks>
    /// <paramref name="pinToScreen"/> keeps a natively hosted popup where it opened while the owner window
    /// moves. A popup opened from inside a pinned popup stays with it whatever this flag says.
    /// </remarks>
    internal Rect ShowPopup(UIElement owner, UIElement popup, Func<Window, Rect> measureBounds, bool sizeToContent = false, bool staysOpen = false, bool pinToScreen = false, Popup? popupElement = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(popup);

        // A closed window has released its popup hosts; a surface opened now would outlive it.
        if (_window.IsClosed)
        {
            return default;
        }

        // Opening an interactive popup is a user interaction with this window, but not every platform
        // activates an inactive window on the triggering click (e.g. right-click), so anchor activation
        // here: keyboard focus and the deactivation-close policy both depend on the owner being active.
        // Hover popups (ToolTip, hit-test-invisible) must not steal activation.
        if (popup.IsHitTestVisible && !_window.IsActive)
        {
            _window.Activate();
        }

        // An interactive popup supersedes the hover tooltip; leaving it up would also let its surface
        // churn hover state against the popup's own (see the suppression in ShowToolTip).
        if (popup.IsHitTestVisible)
        {
            CloseToolTip();
        }

        // Replace if already present.
        for (int i = 0; i < _popups.Count; i++)
        {
            if (_popups[i].Element == popup)
            {
                var existing = _popups[i];
                existing.Owner = owner;
                existing.Host?.OnOwnerChanged(existing);
                existing.PinnedClientOrigin = ResolvePinnedClientOrigin(owner, existing.Host, pinToScreen);
                RefreshMaterials();
                var updatedBounds = SnapPlacementToDevicePixels(MeasurePlacement(existing, measureBounds));
                UpdatePopup(popup, updatedBounds);
                return updatedBounds;
            }
        }

        var host = ResolveHost();
        var entry = new PopupEntry
        {
            Owner = owner,
            Element = popup,
            StaysOpen = staysOpen,
            Host = host,
            PopupElement = popupElement,
            ContextOwner = popupElement != null && popupElement.FindVisualRoot() is Window ? popupElement : null,
            PinnedClientOrigin = ResolvePinnedClientOrigin(owner, host, pinToScreen),
        };

        // Root the popup before measuring it for placement: its named style (e.g. ComboBoxPopup) and
        // inherited properties (fonts) only resolve once its context chain reaches this window's
        // stylesheet, which is what attaching the chrome establishes. Measuring first (as callers used
        // to) sized the popup from unstyled metrics - a zero border thickness that forced a spurious
        // scrollbar, or a fallback font that clipped content.
        PopupHostSupport.AttachChrome(_window, entry);
        if (entry.Chrome != null)
        {
            entry.Chrome.Material = ResolveMaterial(entry);
        }

        var measuredBounds = SnapPlacementToDevicePixels(MeasurePlacement(entry, measureBounds));
        entry.PlacementBounds = measuredBounds;
        entry.Bounds = measuredBounds;
        // Register before showing the native surface: when a sibling popup (submenu) shows and takes
        // the platform watch during ShowSurface, the parent's watch-transfer check scans _popups to
        // recognize it as a popup surface. If the new popup is not yet listed, the parent gets a
        // spurious dismiss and the whole chain closes.
        _popups.Add(entry);
        host.Attach(entry, sizeToContent);
        host.Layout(entry);
        if (entry.Chrome != null)
        {
            entry.Chrome.ContentMeasureInvalidated = false;
        }

        _window.Invalidate();
        return measuredBounds;
    }

    internal void UpdatePopup(UIElement popup, Rect bounds)
    {
        bounds = SnapPlacementToDevicePixels(bounds);
        for (int i = 0; i < _popups.Count; i++)
        {
            if (_popups[i].Element != popup)
            {
                continue;
            }

            _popups[i].Host?.UpdateBounds(_popups[i], bounds);
            _window.Invalidate();
            return;
        }
    }

    private Rect MeasurePlacement(PopupEntry entry, Func<Window, Rect> measureBounds)
    {
        var previous = _placingEntry;
        _placingEntry = entry;
        try
        {
            return measureBounds(_window);
        }
        finally
        {
            _placingEntry = previous;
        }
    }

    /// <summary>
    /// The owner client origin a new popup stays placed against: the current one when pinning, the
    /// enclosing pinned popup's when opened from inside one, otherwise none.
    /// </summary>
    private Point? ResolvePinnedClientOrigin(UIElement owner, IPopupHost? host, bool pinToScreen)
    {
        // A popup drawn inside the owner surface moves with the owner whatever is remembered.
        if (_nativeHost == null || !ReferenceEquals(host, _nativeHost) || _window.Handle == 0)
        {
            return null;
        }

        if (pinToScreen)
        {
            return _window.ClientToScreen(Point.Zero);
        }
        else
        {
            return FindPinnedClientOrigin(owner);
        }
    }

    /// <summary>
    /// The origin placement math should convert with: the popup being placed when called from its
    /// placement callback, else the pinned popup enclosing <paramref name="anchorElement"/>, else none.
    /// </summary>
    internal Point? ResolvePlacementClientOrigin(UIElement? anchorElement)
    {
        if (_placingEntry != null)
        {
            return _placingEntry.PinnedClientOrigin;
        }

        if (anchorElement != null)
        {
            return FindPinnedClientOrigin(anchorElement);
        }
        else
        {
            return null;
        }
    }

    private Point? FindPinnedClientOrigin(UIElement element)
    {
        for (Element? current = element; current != null; current = current.Parent)
        {
            for (int index = 0; index < _popups.Count; index++)
            {
                if (ReferenceEquals(_popups[index].Element, current))
                {
                    return _popups[index].PinnedClientOrigin;
                }
            }
        }

        return null;
    }

    /// <summary>Snaps a popup's placement origin to the device-pixel grid; the size is left as measured.</summary>
    private Rect SnapPlacementToDevicePixels(Rect bounds)
    {
        double dpiScale = _window.DpiScale;
        return new Rect(
            LayoutRounding.RoundToPixel(bounds.X, dpiScale),
            LayoutRounding.RoundToPixel(bounds.Y, dpiScale),
            bounds.Width,
            bounds.Height);
    }

    internal void ClosePopup(UIElement popup)
    {
        ClosePopup(popup, PopupCloseKind.UserInitiated);
    }

    internal void ClosePopup(UIElement popup, PopupCloseKind kind)
    {
        for (int i = 0; i < _popups.Count; i++)
        {
            if (_popups[i].Element != popup)
            {
                continue;
            }

            CloseAndDetachEntry(i, kind);
            _window.Invalidate();
            return;
        }
    }

    /// <summary>
    /// Applies <paramref name="request"/>'s close policy. Returns true when a press closed a popup by
    /// landing on that popup's own trigger: the press did the closing, so the caller must not also
    /// route it (the trigger would reopen what it just closed).
    /// </summary>
    internal bool RequestClosePopups(PopupCloseRequest request)
    {
        if (_popups.Count == 0 || _isClosingPopups)
        {
            return false;
        }

        switch (request.TriggerKind)
        {
            case PopupCloseRequest.Trigger.PointerDown:
            {
                var leaf = request.PointerLeaf;
                if (leaf == null)
                {
                    CloseTransientPopups(shouldKeep: null);
                    break;
                }

                bool pressedOwnTrigger = false;
                CloseTransientPopups(entry =>
                {
                    // Hit-test-invisible popups (e.g. ToolTip) are never "related" - always close on any click.
                    if (!entry.Element.IsHitTestVisible)
                    {
                        return false;
                    }

                    if (IsRelated(leaf, entry, applyContextMenuOwnerPolicy: true))
                    {
                        return true;
                    }

                    // Kept out by the toggle policy alone, so this press is on the trigger of the very
                    // popup it is closing.
                    // A right press on a menu opened at a point asks for the menu at the new point, so it goes on.
                    pressedOwnTrigger |= IsRelated(leaf, entry, applyContextMenuOwnerPolicy: false)
                        && !(request.Button == MouseButton.Right && entry.Element is ContextMenu { OpenedAtPoint: true });
                    return false;
                });

                return pressedOwnTrigger;
            }
            case PopupCloseRequest.Trigger.FocusChanged:
            {
                var focused = request.NewFocusedElement;
                CloseTransientPopups(focused == null
                    ? null
                    : entry => IsRelated(focused, entry, applyContextMenuOwnerPolicy: false));
                break;
            }
            case PopupCloseRequest.Trigger.Explicit:
                CloseTransientPopups(shouldKeep: null);
                break;
            case PopupCloseRequest.Trigger.Lifecycle:
                CloseAllPopups();
                break;
            case PopupCloseRequest.Trigger.Scroll:
            {
                var src = request.Source;
                // The popup itself lives in the popup layer and is never inside the scrolled subtree;
                // what moved is its owner. A popup anchored elsewhere has no reason to close.
                CloseTransientPopups(src == null
                    ? null
                    : entry => !ReferenceEquals(entry.Owner, src) && !IsAncestor(src, entry.Owner));
                break;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns true when <paramref name="possibleAncestor"/> appears in the visual parent chain of <paramref name="descendant"/>.
    /// </summary>
    private static bool IsAncestor(UIElement possibleAncestor, UIElement descendant)
    {
        for (var p = descendant.Parent as UIElement; p != null; p = p.Parent as UIElement)
        {
            if (ReferenceEquals(p, possibleAncestor)) return true;
        }
        return false;
    }

    /// <summary>
    /// Walks the popup owner chain (via <see cref="WindowInputRouter.GetInputBubbleParent"/>)
    /// to determine whether <paramref name="leaf"/> is logically related to <paramref name="entry"/>.
    /// </summary>
    /// <param name="leaf">The element to start walking the popup owner chain from.</param>
    /// <param name="entry">The popup entry to check against.</param>
    /// <param name="applyContextMenuOwnerPolicy">
    /// When true (pointer-triggered close), context menus close when clicking their non-ContextMenu owner
    /// (common desktop UX: click to toggle). When false (focus-triggered close), the owner always counts as related.
    /// </param>
    private bool IsRelated(UIElement leaf, PopupEntry entry, bool applyContextMenuOwnerPolicy)
    {
        bool ownerCounts = !applyContextMenuOwnerPolicy
            || entry.Element is not ContextMenu
            || entry.Owner is ContextMenu;

        for (var current = leaf; current != null; current = WindowInputRouter.GetInputBubbleParent(_window, current))
        {
            if (ReferenceEquals(current, entry.Element) || (ownerCounts && ReferenceEquals(current, entry.Owner)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Closes every popup opened by <paramref name="owner"/>, including popups that stay open by policy.
    /// </summary>
    internal void ClosePopupsOwnedBy(UIElement owner)
    {
        if (_popups.Count == 0 || _isClosingPopups)
        {
            return;
        }

        // The owner is leaving this window, so its popups can no longer be placed or dismissed through it.
        // StaysOpen is a policy about user input, not about the owner still existing.
        _isClosingPopups = true;
        try
        {
            bool removedAny = false;
            var entries = _popups.ToArray();
            for (int i = entries.Length - 1; i >= 0; i--)
            {
                var entry = entries[i];
                if (!ReferenceEquals(entry.Owner, owner))
                {
                    continue;
                }

                // Gone already when it closed along with a popup it was opened from.
                int index = _popups.IndexOf(entry);
                if (index < 0)
                {
                    continue;
                }

                CloseAndDetachEntry(index, PopupCloseKind.Lifecycle);
                removedAny = true;
            }

            if (removedAny)
            {
                _window.Invalidate();
            }
        }
        finally
        {
            _isClosingPopups = false;
        }
    }

    /// <summary>Closes the popups pinned to the screen: their origin was taken at the scale the window is leaving.</summary>
    internal void ClosePinnedPopups()
    {
        if (_popups.Count == 0 || _isClosingPopups)
        {
            return;
        }

        _isClosingPopups = true;
        try
        {
            bool removedAny = false;
            var entries = _popups.ToArray();
            for (int i = entries.Length - 1; i >= 0; i--)
            {
                var entry = entries[i];
                if (!entry.PinnedClientOrigin.HasValue)
                {
                    continue;
                }

                // Gone already when it closed along with a popup it was opened from.
                int index = _popups.IndexOf(entry);
                if (index < 0)
                {
                    continue;
                }

                CloseAndDetachEntry(index, PopupCloseKind.Lifecycle);
                removedAny = true;
            }

            if (removedAny)
            {
                _window.Invalidate();
            }
        }
        finally
        {
            _isClosingPopups = false;
        }
    }

    private void CloseTransientPopups(Func<PopupEntry, bool>? shouldKeep)
    {
        if (_popups.Count == 0 || _isClosingPopups)
        {
            return;
        }

        _isClosingPopups = true;
        try
        {
            bool removedAny = false;
            var entries = _popups.ToArray();
            for (int i = entries.Length - 1; i >= 0; i--)
            {
                var entry = entries[i];
                if (entry.StaysOpen)
                {
                    continue;
                }

                if (shouldKeep != null && shouldKeep(entry))
                {
                    continue;
                }

                // Gone already when it closed along with a popup it was opened from.
                int index = _popups.IndexOf(entry);
                if (index < 0)
                {
                    continue;
                }

                CloseAndDetachEntry(index, PopupCloseKind.Policy);
                removedAny = true;
            }

            if (removedAny)
            {
                _window.Invalidate();
            }
        }
        finally
        {
            _isClosingPopups = false;
        }
    }

    private void CloseAndDetachEntry(int index, PopupCloseKind kind)
    {
        var entry = _popups[index];

        // Popups opened from inside this one close first, even when they stay open by policy: a close sweep suppresses the owner-detach path, and after the detach their owner no longer reaches this popup.
        for (int nested = LastPopupOpenedFrom(entry.Element); nested >= 0; nested = LastPopupOpenedFrom(entry.Element))
        {
            CloseAndDetachEntry(nested, kind);
        }

        RetireHoverInside(entry);

        // Remove from the list before the side-effecting detach: severing the popup's Parent can run
        // focus/close side effects that re-enter this manager, and a stale index would strand RemoveAt.
        index = _popups.IndexOf(entry);
        if (index < 0)
        {
            return;
        }

        _popups.RemoveAt(index);

        // Restore focus before the detach: severing a focused popup's Parent trips the single-focus
        // invariant (OnDetaching clears focus), which would leave nothing for the restore to act on.
        EnsureFocusNotInClosedPopup(entry.Element, entry.Owner);

        entry.Host?.Detach(entry);

        entry.PopupElement?.NotifySurfaceClosed(kind);

        if (ReferenceEquals(entry.Element, _toolTip))
        {
            _toolTipOwner = null;
            // The content is the owner's ToolTip element, only borrowed while shown; returning it lets any tooltip show it again.
            _toolTip!.Content = null;
        }
    }

    /// <summary>
    /// Takes hover off the closing popup's content while it is still attached, so an element the popup
    /// returns to its owner (a borrowed toolbar entry) does not keep a hover no move will end.
    /// </summary>
    private void RetireHoverInside(PopupEntry entry)
    {
        if (entry.NativeWindow is Window surface && surface.MouseOverElement is UIElement hoveredOnSurface
            && IsWithin(hoveredOnSurface, entry.Element))
        {
            surface.ClearMouseOverState();
        }

        if (_window.MouseOverElement is UIElement hovered && IsWithin(hovered, entry.Element))
        {
            _window.ClearMouseOverState();
            // Whatever the popup uncovered under the pointer takes the hover without waiting for a move.
            _window.ReevaluateMouseOver();
        }
    }

    /// <summary>Index of the most recently opened popup whose owner is <paramref name="popup"/> or inside it, or -1.</summary>
    private int LastPopupOpenedFrom(UIElement popup)
    {
        for (int i = _popups.Count - 1; i >= 0; i--)
        {
            var entry = _popups[i];
            if (!ReferenceEquals(entry.Element, popup) && IsWithin(entry.Owner, popup))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Whether <paramref name="element"/> is <paramref name="root"/> or in its subtree.</summary>
    private static bool IsWithin(UIElement element, UIElement root)
    {
        for (Element? current = element; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current, root))
            {
                return true;
            }
        }

        return false;
    }

    internal bool TryGetPopupOwner(UIElement popup, out UIElement owner)
    {
        for (int i = 0; i < _popups.Count; i++)
        {
            if (_popups[i].Element == popup)
            {
                owner = _popups[i].Owner;
                return true;
            }
        }

        owner = popup;
        return false;
    }

    /// <summary>
    /// Finds the open popup whose subtree contains <paramref name="element"/>, so tab navigation can be
    /// scoped to that popup. Returns false when the element is not inside any open popup.
    /// </summary>
    internal bool TryGetEnclosingPopup(UIElement element, out UIElement popupRoot)
    {
        for (Element? current = element; current != null; current = current.Parent)
        {
            if (current is UIElement candidate && IsPopupElement(candidate))
            {
                popupRoot = candidate;
                return true;
            }
        }

        popupRoot = element;
        return false;
    }

    private bool IsPopupElement(UIElement element)
    {
        for (int i = 0; i < _popups.Count; i++)
        {
            if (ReferenceEquals(_popups[i].Element, element))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Shows the shared tooltip around <paramref name="content"/>. <paramref name="place"/> receives the
    /// tooltip's desired size, measured against <paramref name="availableSize"/> once the tooltip is rooted,
    /// and returns its bounds; the caller therefore never sees a pre-attach size.
    /// </summary>
    internal void ShowToolTip(UIElement owner, Element content, Size availableSize, Func<Size, Rect> place)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(place);

        // A tooltip answers the pointer resting on the window, which a closed or hidden window cannot have.
        if (_window.IsClosed || _window.IsHidden)
        {
            return;
        }

        // While an interactive popup (menu, drop-down) is open, only elements inside the most recent one show
        // tooltips: hover elsewhere is not the user's focus, and a tooltip surface appearing/disappearing
        // under the pointer there flips hover state against the popup surface, which reads as flicker.
        var topPopup = TopInteractivePopup();
        if (topPopup != null && !IsWithin(owner, topPopup))
        {
            return;
        }

        // A pointer arriving with a button held is mid-click or mid-drag, not resting on the element;
        // the tooltip waits for a fresh enter with the buttons up, as WPF does. The buttons are read from
        // the surface that delivered the move, which for a native popup is not this window.
        var inputHost = owner.ResolveInputHostWindow() ?? _window;
        if (inputHost.IsLeftOrRightButtonDown)
        {
            return;
        }

        _toolTip ??= new ToolTip();
        _toolTip.Content = content;
        _toolTipOwner = owner;

        var toolTip = _toolTip;
        _toolTipPopup ??= new Popup { Content = toolTip };
        _toolTipPopup.CustomPlacement = _ =>
        {
            toolTip.Measure(availableSize);
            return place(toolTip.DesiredSize);
        };

        _toolTipPopup.SystemBackdrop = toolTip.SystemBackdrop;

        // An open tooltip moves to the new owner; a closed one opens on it.
        _toolTipPopup.PlacementTarget = owner;
        if (_toolTipPopup.IsOpen)
        {
            _toolTipPopup.InvalidatePlacement();
        }
        else
        {
            _toolTipPopup.IsOpen = true;
        }

        // A tooltip never waits for a window: one that could not open now is dropped.
        if (!IsPopupElement(toolTip))
        {
            _toolTipPopup.IsOpen = false;
        }
    }

    private UIElement? TopInteractivePopup()
    {
        for (int i = _popups.Count - 1; i >= 0; i--)
        {
            if (_popups[i].Element.IsHitTestVisible)
            {
                return _popups[i].Element;
            }
        }

        return null;
    }

    internal void CloseToolTip(UIElement? owner = null)
    {
        if (_toolTip == null)
        {
            return;
        }

        if (owner != null && !ReferenceEquals(_toolTipOwner, owner))
        {
            return;
        }

        ClosePopup(_toolTip);
        _toolTipOwner = null;
    }

    private void EnsureFocusNotInClosedPopup(UIElement popup, UIElement owner)
    {
        var focused = _window.FocusManager.FocusedElement;
        if (focused == null)
        {
            // Even if no element is focused, the popup detach may have left a stale IsFocusWithin
            // on the owner because the parent chain was severed before ClearFocus could walk it.
            if (owner.IsFocusWithin)
            {
                owner.SetFocusWithin(false);
            }

            return;
        }

        if (focused != popup && !VisualTree.IsInSubtreeOf(focused, popup))
        {
            return;
        }

        // Prefer restoring focus to the owner, otherwise clear focus to avoid leaving focus on a detached popup.
        if (owner.Focusable && owner.IsEffectivelyEnabled && owner.IsVisible)
        {
            _window.FocusManager.SetFocus(owner);
        }
        else
        {
            _window.FocusManager.ClearFocus();

            // The popup element is already detached (Parent = null), so ClearFocus cannot walk
            // the parent chain to clear IsFocusWithin on the owner. Clear it explicitly.
            if (owner.IsFocusWithin)
            {
                owner.SetFocusWithin(false);
            }
        }
    }
}

public enum PopupCloseKind
{
    UserInitiated,
    Policy,
    Lifecycle,
}

/// <summary>
/// Describes a popup close policy request. Use the static factory methods to create instances.
/// </summary>
internal readonly struct PopupCloseRequest
{
    internal enum Trigger
    {
        PointerDown,
        FocusChanged,
        Explicit,
        Lifecycle,
        Scroll,
    }

    private PopupCloseRequest(Trigger trigger, PopupCloseKind closeKind, UIElement? pointerLeaf, UIElement? newFocusedElement, UIElement? source)
    {
        TriggerKind = trigger;
        CloseKind = closeKind;
        PointerLeaf = pointerLeaf;
        NewFocusedElement = newFocusedElement;
        Source = source;
    }

    internal PopupCloseKind CloseKind { get; }

    internal UIElement? PointerLeaf { get; }

    internal UIElement? NewFocusedElement { get; }

    internal UIElement? Source { get; }

    internal Trigger TriggerKind { get; }

    internal MouseButton Button { get; private init; }

    public static PopupCloseRequest PointerDown(UIElement? pointerLeaf, PopupCloseKind closeKind = PopupCloseKind.Policy, MouseButton button = MouseButton.Left)
        => new(Trigger.PointerDown, closeKind, pointerLeaf, newFocusedElement: null, source: null) { Button = button };

    public static PopupCloseRequest FocusChanged(UIElement? newFocusedElement, PopupCloseKind closeKind = PopupCloseKind.Policy)
        => new(Trigger.FocusChanged, closeKind, pointerLeaf: null, newFocusedElement, source: null);

    public static PopupCloseRequest Explicit(PopupCloseKind closeKind = PopupCloseKind.UserInitiated)
        => new(Trigger.Explicit, closeKind, pointerLeaf: null, newFocusedElement: null, source: null);

    public static PopupCloseRequest Lifecycle(PopupCloseKind closeKind = PopupCloseKind.Lifecycle)
        => new(Trigger.Lifecycle, closeKind, pointerLeaf: null, newFocusedElement: null, source: null);

    public static PopupCloseRequest Scroll(UIElement? source = null, PopupCloseKind closeKind = PopupCloseKind.Policy)
        => new(Trigger.Scroll, closeKind, pointerLeaf: null, newFocusedElement: null, source);
}
