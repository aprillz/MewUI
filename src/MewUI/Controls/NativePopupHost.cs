using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI;

/// <summary>
/// Hosts popups in their own non-activating OS windows (<see cref="PopupWindow"/>). The popup subtree
/// stays rooted in the owner window (portal model, see <see cref="PopupHostSupport"/>); this host only
/// relocates its pixels and input to a top-level surface positioned in screen coordinates, so a popup can
/// extend beyond the owner window's client area. Owner-surface render/hit-test are no-ops here.
/// </summary>
internal sealed class NativePopupHost : IPopupHost
{
    // Upper bound for the popup window's fit-to-content sizing; real work-area clamping is a placement refinement.
    private const double MAX_POPUP_EXTENT = 8192;

    private bool _layingOut;
    private bool _layoutAgain;
    private readonly Window _ownerWindow;
    private readonly List<PopupEntry> _popups;

    internal NativePopupHost(Window ownerWindow, List<PopupEntry> popups)
    {
        _ownerWindow = ownerWindow;
        _popups = popups;
    }

    public void Attach(PopupEntry entry, bool sizeToContent)
    {
        // Chrome is already attached (and the popup style-resolved) by PopupManager before placement
        // was measured; this host only builds the OS surface around it.
        var chrome = (PopupChrome)entry.Chrome!;

        if (sizeToContent)
        {
            entry.PlacementBounds = PopupHostSupport.ResizeToContentWidth(entry.Element, entry.PlacementBounds, MAX_POPUP_EXTENT);
            entry.Bounds = entry.PlacementBounds;
        }

        var initialChromeBounds = SnapRectToDevice(entry.Bounds.Inflate(PopupChrome.ShadowPadding));
        var popupWindow = new PopupWindow(chrome, new Size(initialChromeBounds.Width, initialChromeBounds.Height));
        // The portal subtree is arranged at the chrome's owner-client position, so element bounds
        // inside the popup stay in the owner's coordinate space (identical to in-surface hosting);
        // the popup window translates by this origin at its render/input edges.
        var initialOrigin = new Point(initialChromeBounds.X, initialChromeBounds.Y);
        popupWindow.HostedPortalOrigin = initialOrigin;
        // Hover popups (ToolTip) are not hit-testable and must not take the mouse from the owner.
        popupWindow.IsInputTransparentSurface = !entry.Element.IsHitTestVisible;
        chrome.HostSurface = popupWindow;
        entry.NativeWindow = popupWindow;
        popupWindow.RefreshPlacement = () => Layout(entry);

        // Platform dismiss watch: an outside press (or the watch being stolen by an unrelated window)
        // light-dismisses the whole transient chain via the owner's close policy. A transfer to a
        // sibling popup surface (submenu) is not a dismiss. Hit-test-invisible popups (ToolTip) are
        // not interactive dismiss surfaces and must NOT capture: capture would redirect mouse moves
        // away from the owner, breaking the hover tracking that keeps the tooltip alive.
        if (entry.Element.IsHitTestVisible)
        {
            popupWindow.WatchTransferAllowed = IsPopupSurfaceHandle;
            popupWindow.DismissRequested = () =>
                _ownerWindow.RequestClosePopups(PopupCloseRequest.PointerDown(null));
        }

        PushSystemBackdrop(entry, popupWindow, initialChromeBounds, scale: 1);
        popupWindow.ShowSurface(_ownerWindow, ResolveScreenPosition(initialOrigin, entry.PinnedClientOrigin));
    }

    /// <summary>Gives the popup window the content's material, on the content's box and not on the shadow around it.</summary>
    private static void PushSystemBackdrop(PopupEntry entry, PopupWindow popupWindow, Rect chromeBounds, double scale)
    {
        if (entry.Chrome is not PopupChrome chrome)
        {
            return;
        }

        var padding = PopupChrome.ShadowPadding;
        var box = new Rect(
            padding.Left * scale,
            padding.Top * scale,
            Math.Max(0, chromeBounds.Width - padding.Left - padding.Right) * scale,
            Math.Max(0, chromeBounds.Height - padding.Top - padding.Bottom) * scale);
        popupWindow.SetSystemBackdropArea(new SystemBackdropArea(box, chrome.ContentCornerRadius.TopLeft * scale));
        popupWindow.SystemBackdrop = chrome.Material;
    }

    private (int X, int Y)? ResolveScreenPosition(Point origin, Point? pinnedClientOrigin)
    {
        if (_ownerWindow.Handle == 0)
        {
            return null;
        }

        // Unconverted: dividing by the target monitor's scale and multiplying back by the popup's own
        // put it on the wrong monitor whenever the two differed.
        var screenPx = _ownerWindow.PopupClientToScreen(origin, pinnedClientOrigin);
        return ((int)Math.Round(screenPx.X), (int)Math.Round(screenPx.Y));
    }

    // The popup content snaps to device pixels in the owner's coordinate space, so the surface it lives on
    // must too: a fractional origin (at e.g. 125% DPI) translates the whole surface onto a fractional device
    // pixel and blurs it, and a fractional size rounds the client area a pixel off the content and leaves a
    // seam at the bottom/right. Snap all four edges so origin and size stay whole device pixels together.
    private Rect SnapRectToDevice(Rect rect)
    {
        double dpiScale = _ownerWindow.DpiScale;
        double x = LayoutRounding.RoundToPixel(rect.X, dpiScale);
        double y = LayoutRounding.RoundToPixel(rect.Y, dpiScale);
        double right = LayoutRounding.RoundToPixel(rect.X + rect.Width, dpiScale);
        double bottom = LayoutRounding.RoundToPixel(rect.Y + rect.Height, dpiScale);
        return new Rect(x, y, right - x, bottom - y);
    }

    private bool IsPopupSurfaceHandle(nint handle)
    {
        if (handle == 0)
        {
            return false;
        }

        for (int i = 0; i < _popups.Count; i++)
        {
            if (_popups[i].NativeWindow is PopupWindow surface && surface.Handle == handle)
            {
                return true;
            }
        }

        return false;
    }

    public void Layout(PopupEntry entry)
    {
        var popupWindow = entry.NativeWindow;
        if (popupWindow == null || popupWindow.Handle == 0 || _ownerWindow.Handle == 0)
        {
            return;
        }

        if (_layingOut)
        {
            _layoutAgain = true;
            return;
        }
        _layingOut = true;
        try
        {
            // Moving across a DPI boundary can synchronously report a new surface DPI. Re-read
            // the ratio after that move instead of dropping the reentrant placement request.
            for (int pass = 0; pass < 3; pass++)
            {
                _layoutAgain = false;
                var chromeBounds = SnapRectToDevice(entry.Bounds.Inflate(PopupChrome.ShadowPadding));
                var origin = new Point(chromeBounds.X, chromeBounds.Y);
                popupWindow.HostedPortalOrigin = origin;
                double scale = _ownerWindow.ScreenUnitsPerDip / popupWindow.ScreenUnitsPerDip;
                popupWindow.HostedPortalScale = scale;
                double width = Math.Max(1, chromeBounds.Width * scale);
                double height = Math.Max(1, chromeBounds.Height * scale);
                var currentSize = popupWindow.WindowSize;
                var appliedSize = popupWindow.ClientSize;
                // A DPI transition can replace the applied size while leaving the requested size unchanged.
                if (currentSize.Width != width || currentSize.Height != height ||
                    Math.Abs(appliedSize.Width - width) * popupWindow.DpiScale > 0.51 ||
                    Math.Abs(appliedSize.Height - height) * popupWindow.DpiScale > 0.51)
                {
                    popupWindow.WindowSize = WindowSize.Fixed(width, height);
                }

                var screenPx = _ownerWindow.PopupClientToScreen(origin, entry.PinnedClientOrigin);
                popupWindow.MoveToScreenPixels((int)Math.Round(screenPx.X), (int)Math.Round(screenPx.Y));
                PushSystemBackdrop(entry, popupWindow, chromeBounds, scale);
                if (!_layoutAgain) break;
            }
        }
        finally { _layingOut = false; }
    }

    public void UpdateBounds(PopupEntry entry, Rect bounds)
    {
        entry.PlacementBounds = bounds;
        entry.Bounds = bounds;
        Layout(entry);
    }

    public void OnOwnerChanged(PopupEntry entry)
    {
        if (entry.Chrome is PopupChrome chrome)
        {
            chrome.ContextParentOverride = entry.ContextOwner ?? entry.Owner;
        }
    }

    public void Detach(PopupEntry entry)
    {
        if (entry.Chrome is PopupChrome chrome)
        {
            chrome.HostSurface = null;
        }

        if (entry.NativeWindow is PopupWindow popupWindow)
        {
            popupWindow.DismissSurface();
            entry.NativeWindow = null;
        }

        PopupHostSupport.DetachChrome(entry);
    }

    // Native popups draw and hit-test in their own windows, so the owner surface does nothing for them.
    public void Render(IGraphicsContext context) { }

    public UIElement? HitTest(Point point) => null;

    public bool HasLayoutDirty()
    {
        for (int i = 0; i < _popups.Count; i++)
        {
            var entry = _popups[i];
            if (!ReferenceEquals(entry.Host, this))
            {
                continue;
            }

            var element = entry.Element;
            if (element.IsMeasureDirty || element.IsArrangeDirty)
            {
                return true;
            }
        }

        return false;
    }

    public void LayoutDirty()
    {
        for (int i = 0; i < _popups.Count; i++)
        {
            var entry = _popups[i];
            if (!ReferenceEquals(entry.Host, this) || !entry.Element.IsVisible)
            {
                continue;
            }

            if (!entry.Element.IsMeasureDirty && !entry.Element.IsArrangeDirty)
            {
                continue;
            }

            Layout(entry);
        }
    }

    public void NotifyThemeChanged(Theme oldTheme, Theme newTheme)
    {
        for (int i = 0; i < _popups.Count; i++)
        {
            var entry = _popups[i];
            if (!ReferenceEquals(entry.Host, this))
            {
                continue;
            }

            PopupHostSupport.ApplyThemeChange((UIElement?)entry.Chrome ?? entry.Element, oldTheme, newTheme);
        }
    }

    public void NotifyDpiChanged(uint oldDpi, uint newDpi)
    {
        for (int i = 0; i < _popups.Count; i++)
        {
            var entry = _popups[i];
            if (!ReferenceEquals(entry.Host, this))
            {
                continue;
            }

            PopupHostSupport.ApplyDpiChange((UIElement?)entry.Chrome ?? entry.Element, oldDpi, newDpi);
            Layout(entry);
        }
    }

    private double ResolveScreenScale(Point screenPx)
    {
        if (!Application.IsRunning)
        {
            return 1.0;
        }

        uint dpi = Application.Current.PlatformHost.GetDpiForPoint(screenPx);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }
}
