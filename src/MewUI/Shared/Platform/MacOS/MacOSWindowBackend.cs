using Aprillz.MewUI.Diagnostics;
using Aprillz.MewUI.Input;

namespace Aprillz.MewUI.Platform.MacOS;

internal sealed class MacOSWindowBackend : IWindowBackend, IWindowSystemBackdropBackend
{
    // NOTE: Cocoa defines NSNotFound as NSIntegerMax (not NSUIntegerMax).
    private const ulong NSNotFound = (ulong)long.MaxValue;

    internal static readonly EnvDebugLogger ImeLogger = new("MEWUI_IME_DEBUG", "[MacOS][IME]");
    internal static readonly EnvDebugLogger ImeNativeLogger = new("MEWUI_IME_DEBUG_NATIVE", "[MacOS][IME]");

    private static string Truncate(string? text, int maxLen = 120)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text.Length <= maxLen ? text : text.Substring(0, maxLen) + "…";
    }

    internal static string TruncateForImeLog(string? text, int maxLen = 120) => Truncate(text, maxLen);

    private readonly MacOSPlatformHost _host;
    private readonly Window _window;

    // True while RenderNow displays the layer itself, as opposed to AppKit asking for a display.
    private bool _displayingOwnRender;
    private nint _nsWindow;
    private nint _nsView;
    private MacOSWindowBackdrop? _backdrop;
    private nint _metalLayer;
    private bool _shown;
    // Ordered out by Hide after the first show; the next PresentSurface orders it in again.
    private bool _hidden;
    // Set once the window took the state it was to open in; until then not being zoomed says nothing about its state.
    private bool _startStateApplied;
    // Owner attach requested before the first Show; applied once the window is ordered in (see SetOwner).
    private nint _pendingOwnerHandle;
    private int _needsRender;
    private double _lastDpiScale = 1.0;
    private double _opacity = 1.0;
    private bool _allowsTransparency;
    private bool _allowDrop;
    private bool _leftDown;
    private bool _rightDown;
    private bool _middleDown;

    private enum ImeState
    {
        Disabled = 0,
        Ground = 1,
        Preedit = 2,
        Committed = 3,
    }

    // While a composition is open (marked text) a keyDown goes to the input method first, and the app sees the key
    // only when the input method hands it back through doCommandBySelector:. Otherwise the app's KeyDown comes first
    // and only a key it leaves unhandled reaches the input method.
    private ImeState _imeState = ImeState.Ground;

    // Set by doCommandBySelector: while a keyDown is interpreted, so a key handed back during a composition is raised.
    private bool _forwardKeyToAppThisKeyDown;
    // The key codes whose KeyDown was raised, with the Key it carried, so KeyUp reports the same key.
    private readonly Dictionary<int, Key> _raisedKeyDowns = new();
    private bool _enabled = true;
    private bool _closedRaised;
    private bool _isClosed;
    private bool _keyWhenClosed;
    private Window? _ownerWhenClosed;
    private readonly int[] _lastPressClickCounts = new int[5];
    private int _reshapeRendering;
    private long _defaultWindowLevel;

    // AppKit window levels (NSWindowLevel) for the kinds of window MewUI places.
    private const long FLOATING_WINDOW_LEVEL = 3;
    private const long MODAL_PANEL_WINDOW_LEVEL = 8;
    private const long POPUP_MENU_WINDOW_LEVEL = 101;

    // The owner's NSWindow; it decides this window's level and order, since AppKit has no owned-window relation.
    private nint _ownerNsWindow;
    private bool _topmost;
    private ulong _defaultStyleMask;
    private bool _isManuallyMaximized;
    // Set when a borderless window was temporarily promoted to titled to allow native fullscreen.
    internal bool _borderlessBeforeFullScreen;
    private bool? _lastMetalDisplaySyncEnabled;
    private bool? _lastMetalPresentsWithTransaction;

    private bool _imeHasMarkedText;
    private string _imeMarkedText = string.Empty;
    private ImeMode _imeMode = ImeMode.Auto;
    private DragEventArgs? _lastDragEventArgs;
    private MacOSDropDataObject? _dragData;

    internal string ImeMarkedText => _imeMarkedText;

    internal Window Window => _window;

    internal long InputRoutingOrder { get; set; }

    internal bool AcceptsImeTextInput =>
        _imeHasMarkedText || (_imeMode != ImeMode.Disabled && _window.FocusManager.FocusedElement is ITextInputClient);

    private bool _isHandlingKeyDown;

    private void UpdateMetalLayerDisplaySyncIfNeeded()
    {
        if (_metalLayer == 0 || !Application.IsRunning)
        {
            return;
        }

        bool enabled = Application.Current.RenderLoopSettings.VSyncEnabled;
        if (_lastMetalDisplaySyncEnabled.HasValue && _lastMetalDisplaySyncEnabled.Value == enabled)
        {
            return;
        }

        MacOSWindowInterop.SetMetalLayerDisplaySyncEnabled(_metalLayer, enabled);
        _lastMetalDisplaySyncEnabled = enabled;
    }

    private void UpdateMetalLayerPresentsWithTransactionIfNeeded()
    {
        if (_metalLayer == 0 || _nsView == 0)
        {
            return;
        }

        // presentsWithTransaction = true is required during live-resize so that the Metal
        // frame is presented inside AppKit's resize CA transaction, preventing the
        // "scaled cached frame" artifact. Outside of live-resize it must be false:
        // Apple's documentation states that presentsWithTransaction overrides
        // displaySyncEnabled - leaving it always-on defeats VSync pacing and causes the
        // render loop to run at 2x the display refresh rate instead of 1x.
        bool needed = MacOSWindowInterop.IsViewInLiveResize(_nsView);
        if (_lastMetalPresentsWithTransaction.HasValue && _lastMetalPresentsWithTransaction.Value == needed)
        {
            return;
        }

        MacOSWindowInterop.SetMetalLayerPresentsWithTransaction(_metalLayer, needed);
        _lastMetalPresentsWithTransaction = needed;
    }

    public MacOSWindowBackend(MacOSPlatformHost host, Window window)
    {
        _host = host;
        _window = window;
        window.PlatformReportsLostFrames = true;
    }

    public nint Handle => _nsView;

    internal bool ImeHasMarkedText => _imeHasMarkedText;

    public void SetResizable(bool resizable)
    {
        if (_nsWindow == 0)
        {
            return;
        }

        ApplyNativeChromeCapabilities();

        MacOSWindowInterop.ApplyContentSizeConstraints(_nsWindow, _window);

        // Clamp the current window size if it violates the new constraints.
        var ws = _window.WindowSize;
        double curW = _window.Width;
        double curH = _window.Height;
        double clampedW = Math.Clamp(curW, ws.MinWidth, ws.MaxWidth);
        double clampedH = Math.Clamp(curH, ws.MinHeight, ws.MaxHeight);
        if (clampedW != curW || clampedH != curH)
        {
            MacOSWindowInterop.SetClientSize(_nsWindow, clampedW, clampedH);
        }
    }

    public void CreateSurface()
    {
        EnsureCreated();
        if (_nsWindow == 0)
        {
            throw new InvalidOperationException("NSWindow creation failed.");
        }

        ApplyResolvedStartupPlacement();

        // Resolve DPI before the framework lays out (step 2) so measure/arrange use the correct scale.
        UpdateDpiIfNeeded();
    }

    public void PresentSurface()
    {
        if (_shown)
        {
            UpdateDpiIfNeeded();
            UpdateClientSizeIfNeeded(forceLayout: true);
            if (_hidden)
            {
                _hidden = false;
                Interlocked.Exchange(ref _needsRender, 1);
                _host.RequestRender();
                OrderFront();
                ApplyWindowLevel(MacOSInterop.IsApplicationActive());
            }
            return;
        }

        _shown = true;

        if (_window.IsAlertWindow)
        {
            MacOSWindowInterop.SetAlertPanelAnimation(_nsWindow);
        }

        OrderFront();

        ApplyPendingOwner();
        ApplyWindowLevel(MacOSInterop.IsApplicationActive());

        if (_window.IsDialogWindow)
        {
            MacOSWindowInterop.HideDialogChromeButtons(_nsWindow);
        }

        if (_window.IsAlertWindow)
        {
            MacOSWindowInterop.HideCloseButton(_nsWindow);
        }

        if (_allowsTransparency)
        {
            ApplyTransparentStyleMask();
        }
        else if (_extendTitleBarHeight > 0)
        {
            const ulong ExtendedStyleMask = 1ul | 2ul | 4ul | 8ul | (1ul << 15);
            MacOSWindowInterop.SetWindowStyleMask(_nsWindow, ExtendedStyleMask);
            MacOSWindowInterop.SetTitlebarForTransparency(_nsWindow, true);
            // setStyleMask: can alter the frame - restore the intended client size.
            ApplyRequestedClientSize();
        }

        ApplyNativeChromeCapabilities();

        ApplyResolvedStartupPlacement();
        UpdateClientSizeIfNeeded(forceLayout: true);
        ApplyResolvedStartupPlacement();
        _host.RegisterWindow(_nsWindow, this);

        _startStateApplied = true;
        if (_window.WindowState != Controls.WindowState.Normal)
        {
            SetWindowState(_window.WindowState);
        }
        else
        {
            SyncZoomState();
        }
        Interlocked.Exchange(ref _needsRender, 1);
        _host.RequestRender();
    }

    private void OrderFront()
    {
        switch (_window.Kind)
        {
            // Input-transparent overlay (drag preview): click-through (ignoresMouseEvents) + float above all +
            // order front WITHOUT making it key/main, so it never steals capture/focus from the drag source.
            case Controls.WindowKind.Overlay:
                MacOSWindowInterop.SetWindowEnabled(_nsWindow, false); // ignoresMouseEvents = true
                MacOSWindowInterop.SetWindowLevel(_nsWindow, 25);      // NSStatusWindowLevel: above normal/floating
                MacOSWindowInterop.OrderFrontWindow(_nsWindow);
                break;

            // Non-activating popup: order front without key/main so the owner keeps its active look;
            // the borderless popup window still receives mouse input.
            case Controls.WindowKind.Popup:
                MacOSWindowInterop.OrderFrontWindow(_nsWindow);
                break;

            default:
                if (_window.ShowActivated)
                {
                    MacOSWindowInterop.ShowWindow(_nsWindow);
                }
                else
                {
                    MacOSWindowInterop.OrderFrontWindow(_nsWindow);
                }
                break;
        }
    }

    public void Hide()
    {
        if (_nsWindow != 0)
        {
            _hidden = true;
            ObjC.MsgSend_void_nint_nint(_nsWindow, ObjC.Sel("orderOut:"), 0);
        }
    }

    public void Close()
    {
        if (_nsWindow == 0)
        {
            return;
        }

        // performClose: does nothing without an enabled close button (CanClose false, borderless), so ask here.
        if (_window.RequestClose())
        {
            MacOSWindowInterop.CloseWindowImmediate(_nsWindow);
        }
    }

    public void SetTopmost(bool value)
    {
        if (_nsWindow == 0)
        {
            return;
        }
        _topmost = value;
        _host.ApplyWindowLevels();
    }

    public void SetCanMinimize(bool value)
    {
        ApplyNativeChromeCapabilities();
    }

    public void SetCanMaximize(bool value)
    {
        ApplyNativeChromeCapabilities();
    }

    public void SetCanClose(bool value)
    {
        ApplyNativeChromeCapabilities();
    }

    internal void ApplyNativeChromeCapabilities()
    {
        if (_nsWindow == 0 || IsNativeFullScreen())
        {
            return;
        }

        const ulong NSWindowStyleMaskMiniaturizable = 4;
        const ulong NSWindowStyleMaskResizable = 8;

        ulong mask = MacOSWindowInterop.GetWindowStyleMask(_nsWindow);
        if (mask != 0)
        {
            // Keep Closable in the style mask so Window.Close() remains programmatically usable;
            // CanClose governs the native affordance, not the managed close API.
            ulong updated = _window.CanMinimize
                ? mask | NSWindowStyleMaskMiniaturizable
                : mask & ~NSWindowStyleMaskMiniaturizable;
            // Every style mask change starts from a preset that includes Resizable.
            updated = _window.WindowSize.IsResizable
                ? updated | NSWindowStyleMaskResizable
                : updated & ~NSWindowStyleMaskResizable;
            if (updated != mask)
            {
                MacOSWindowInterop.SetWindowStyleMask(_nsWindow, updated);
            }
        }

        SetStandardWindowButtonEnabled(0, _window.CanClose);
        SetStandardWindowButtonEnabled(1, _window.CanMinimize);
        SetStandardWindowButtonEnabled(2, _window.CanMaximize);
    }

    private void SetStandardWindowButtonEnabled(ulong button, bool enabled)
    {
        var nativeButton = ObjC.MsgSend_nint_ulong(_nsWindow, ObjC.Sel("standardWindowButton:"), button);
        if (nativeButton != 0)
        {
            ObjC.MsgSend_void_nint_bool(nativeButton, ObjC.Sel("setEnabled:"), enabled);
        }
    }

    public void SetShowInTaskbar(bool value)
    {
        if (_nsWindow == 0)
        {
            return;
        }

        // macOS has no per-window taskbar entry. The Window menu is its closest per-window
        // equivalent; do not use Stationary here because that changes Spaces behavior instead.
        ObjC.MsgSend_void_nint_bool(_nsWindow, ObjC.Sel("setExcludedFromWindowsMenu:"), !value);
    }

    public void BeginDragMove()
    {
        if (_nsWindow == 0)
        {
            return;
        }

        // [NSApp currentEvent] → [window performWindowDragWithEvent:]
        var nsApp = ObjC.MsgSend_nint(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
        if (nsApp == 0)
        {
            return;
        }

        var currentEvent = ObjC.MsgSend_nint(nsApp, ObjC.Sel("currentEvent"));
        if (currentEvent == 0)
        {
            return;
        }

        ObjC.MsgSend_void_nint_nint(_nsWindow, ObjC.Sel("performWindowDragWithEvent:"), currentEvent);
    }

    private NSRect _restoreFrame;

    public void SetWindowState(Controls.WindowState state)
    {
        if (_nsWindow == 0)
        {
            return;
        }

        bool isFullScreen = IsNativeFullScreen();

        if (state == Controls.WindowState.FullScreen)
        {
            if (!isFullScreen)
            {
                // Native fullscreen requires a titled window; promote a borderless one for the duration.
                if (MacOSWindowInterop.GetWindowStyleMask(_nsWindow) == 0)
                {
                    _borderlessBeforeFullScreen = true;
                    MacOSWindowInterop.SetWindowStyleMask(_nsWindow, _defaultStyleMask);
                }
                ObjC.MsgSend_void_nint_nint(_nsWindow, ObjC.Sel("toggleFullScreen:"), 0);
            }
            return;
        }

        if (isFullScreen)
        {
            // Exit native fullscreen; windowDidExitFullScreen reports the resulting Normal state asynchronously.
            ObjC.MsgSend_void_nint_nint(_nsWindow, ObjC.Sel("toggleFullScreen:"), 0);
            return;
        }

        switch (state)
        {
            case Controls.WindowState.Minimized:
                // MewUIWindow.miniaturize: override handles styleMask temporarily
                ObjC.MsgSend_void_nint_nint(_nsWindow, ObjC.Sel("miniaturize:"), 0);
                break;

            case Controls.WindowState.Maximized:
                if (_allowsTransparency || _extendTitleBarHeight > 0)
                {
                    // Manual maximize using screen visibleFrame
                    if (!_isManuallyMaximized)
                    {
                        _restoreFrame = ObjC.MsgSend_rect(_nsWindow, ObjC.Sel("frame"));
                    }
                    _isManuallyMaximized = true;
                    var screen = ObjC.MsgSend_nint(_nsWindow, ObjC.Sel("screen"));
                    if (screen != 0)
                    {
                        var visibleFrame = ObjC.MsgSend_rect(screen, ObjC.Sel("visibleFrame"));
                        ObjC.MsgSend_void_nint_rect_bool(_nsWindow, ObjC.Sel("setFrame:display:"), visibleFrame, true);
                    }
                }
                else if (!IsZoomed())
                {
                    ObjC.MsgSend_void_nint_nint(_nsWindow, ObjC.Sel("zoom:"), 0);
                }
                break;

            case Controls.WindowState.Normal:
                if (ObjC.MsgSend_bool(_nsWindow, ObjC.Sel("isMiniaturized")))
                {
                    ObjC.MsgSend_void_nint_nint(_nsWindow, ObjC.Sel("deminiaturize:"), 0);
                    ObjC.MsgSend_void_nint_nint(_nsWindow, ObjC.Sel("makeKeyAndOrderFront:"), 0);
                    _window.Invalidate();
                }
                else if (_allowsTransparency || _extendTitleBarHeight > 0)
                {
                    // Restore from manual maximize
                    _isManuallyMaximized = false;
                    if (_restoreFrame.size.width > 0 && _restoreFrame.size.height > 0)
                    {
                        ObjC.MsgSend_void_nint_rect_bool(_nsWindow, ObjC.Sel("setFrame:display:"), _restoreFrame, true);
                    }
                }
                else if (IsZoomed())
                {
                    ObjC.MsgSend_void_nint_nint(_nsWindow, ObjC.Sel("zoom:"), 0);
                }
                break;
        }
    }

    private bool IsZoomed() => ObjC.MsgSend_bool(_nsWindow, ObjC.Sel("isZoomed"));

    private bool IsNativeFullScreen()
    {
        const ulong NSWindowStyleMaskFullScreen = 1ul << 14;
        return (MacOSWindowInterop.GetWindowStyleMask(_nsWindow) & NSWindowStyleMaskFullScreen) != 0;
    }

    public void SetBorderless(bool value)
    {
        // styleMask must not change mid-fullscreen.
        if (_nsWindow == 0 || IsNativeFullScreen())
        {
            return;
        }

        if (_allowsTransparency)
        {
            ApplyTransparentStyleMask();
        }
        else
        {
            MacOSWindowInterop.SetWindowStyleMask(_nsWindow, value ? 0 : _defaultStyleMask);
        }

        ApplyNativeChromeCapabilities();
    }

    private void ApplyTransparentStyleMask()
    {
        if (_window.UsesBorderlessSurfaceChrome || _window.Borderless)
        {
            // A title bar, even a hidden one, rounds the corners over the window's own content and has the pointer set again on every move.
            MacOSWindowInterop.SetWindowStyleMask(_nsWindow, 0);
        }
        else
        {
            MacOSWindowInterop.SetWindowStyleMask(_nsWindow, MacOSWindowInterop.TransparentStyleMask);
            MacOSWindowInterop.SetTitlebarForTransparency(_nsWindow, true);
            MacOSWindowInterop.HideDialogChromeButtons(_nsWindow);
            MacOSWindowInterop.HideCloseButton(_nsWindow);
        }
    }

    public void Invalidate(bool erase)
    {
        if (_nsWindow == 0)
        {
            return;
        }

        // Coalesce the render flag, but always wake the loop: a stale pending flag from a previous frame must still produce a wake, otherwise a drain-time invalidation can be swallowed.
        Interlocked.Exchange(ref _needsRender, 1);

        _host.RequestRender();
    }

    public void SetTitle(string title)
    {
        if (_nsWindow != 0)
        {
            MacOSWindowInterop.SetTitle(_nsWindow, title ?? string.Empty);
        }
    }

    public void SetIcon(IconSource? icon)
    { }

    public void SetClientSize(double widthDip, double heightDip)
    {
        if (_nsWindow != 0)
        {
            MacOSWindowInterop.SetClientSize(_nsWindow, widthDip, heightDip);

            // setContentSize: is synchronous but AppKit may clamp (titled-window minimums);
            // record the applied content size, not the request.
            var applied = MacOSWindowInterop.GetContentSize(_nsWindow);
            double appliedWidth = applied.Width > 0 ? applied.Width : widthDip;
            double appliedHeight = applied.Height > 0 ? applied.Height : heightDip;
            if (_metalLayer != 0)
            {
                // The size recorded below is what the next frame compares the view against, so it would see no change to resize the drawable for.
                MacOSWindowInterop.UpdateMetalLayerDrawableSize(_metalLayer, appliedWidth, appliedHeight, _lastDpiScale);
            }

            _window.SetClientSizeDip(appliedWidth, appliedHeight);
        }
    }

    public Point GetPosition()
    {
        if (_nsWindow == 0)
        {
            return default;
        }

        var frame = MacOSWindowInterop.GetWindowFrame(_nsWindow);
        var screenFrame = GetPositioningScreenFrame();
        if (screenFrame.size.height <= 0)
        {
            return new Point(frame.origin.x, frame.origin.y);
        }

        double top = (screenFrame.origin.y + screenFrame.size.height) - (frame.origin.y + frame.size.height);
        return new Point(frame.origin.x, top);
    }

    public void SetPosition(double leftDip, double topDip)
    {
        if (_nsWindow == 0)
        {
            return;
        }

        var frame = MacOSWindowInterop.GetWindowFrame(_nsWindow);
        var screenFrame = GetPositioningScreenFrame();
        if (screenFrame.size.height <= 0)
        {
            MacOSWindowInterop.SetWindowPosition(_nsWindow, leftDip, topDip);
            return;
        }

        double cocoaTop = screenFrame.origin.y + screenFrame.size.height;
        double cocoaY = cocoaTop - topDip - frame.size.height;
        MacOSWindowInterop.SetWindowPosition(_nsWindow, leftDip, cocoaY);
    }

    public void SetPositionPx(int leftPx, int topPx)
    {
        if (_nsWindow == 0)
        {
            return;
        }

        // Cocoa places windows in points from the bottom-left - the conversion ClientToScreen inverts.
        var cocoaTopLeft = TopLeftPxToCocoaScreenPoint(new Point(leftPx, topPx));
        var frame = MacOSWindowInterop.GetWindowFrame(_nsWindow);
        MacOSWindowInterop.SetWindowPosition(_nsWindow, cocoaTopLeft.x, cocoaTopLeft.y - frame.size.height);
    }

    public void CaptureMouse()
    { }

    public void ReleaseMouseCapture()
    { }

    // Cocoa screen coordinates are Y-up (origin at the screen's bottom-left). The framework's screen-pixel
    // contract is top-left, Y-down (see IPlatformHost.GetCursorScreenPosition), matching Window.MoveTo. These
    // helpers convert between the two so all macOS screen pixels honor the top-down contract.
    private Point CocoaScreenPointToTopLeftPx(NSPoint cocoaPoint)
        => MacOSInterop.CocoaToScreenPixels(cocoaPoint);

    private NSPoint TopLeftPxToCocoaScreenPoint(Point topLeftPx)
        => MacOSInterop.ScreenPixelsToCocoa(topLeftPx);

    public Point ClientToScreen(Point clientPointDip)
    {
        if (_nsWindow == 0)
        {
            return clientPointDip;
        }

        var client = _window.ClientSize;
        var windowPoint = new NSPoint(clientPointDip.X, client.Height - clientPointDip.Y);
        var screenPoint = MacOSWindowInterop.WindowConvertPointToScreen(_nsWindow, windowPoint);
        return CocoaScreenPointToTopLeftPx(screenPoint);
    }

    public Point ScreenToClient(Point screenPointPx)
    {
        if (_nsWindow == 0)
        {
            return screenPointPx;
        }

        var client = _window.ClientSize;
        var windowPoint = MacOSWindowInterop.WindowConvertPointFromScreen(
            _nsWindow,
            TopLeftPxToCocoaScreenPoint(screenPointPx));
        return new Point(windowPoint.x, client.Height - windowPoint.y);
    }

    public void CenterOnOwner()
    {
        if (_nsWindow == 0 || _window.Owner is not { } ownerWindow || ownerWindow.Handle == 0)
        {
            return;
        }

        var ownerFrame = MacOSWindowInterop.GetWindowFrame(MacOSWindowInterop.GetWindowFromView(ownerWindow.Handle));
        var frame = MacOSWindowInterop.GetWindowFrame(_nsWindow);
        double x = ownerFrame.origin.x + ((ownerFrame.size.width - frame.size.width) * 0.5);
        // macOS Y-up: 0.75 = upper bias (equivalent to 0.25 in Y-down systems)
        double y = ownerFrame.origin.y + ((ownerFrame.size.height - frame.size.height) * 0.75);
        MacOSWindowInterop.SetWindowPosition(_nsWindow, x, y);
    }

    public void EnsureTheme(bool isDark)
    {
        if (_nsWindow == 0)
        {
            return;
        }

        // Only override the window chrome when the app is not following the OS theme.
        if (!Application.IsRunning)
        {
            return;
        }

        ThemeVariant mode;
        try
        {
            mode = Application.Current.ThemeMode;
        }
        catch
        {
            return;
        }

        if (mode == ThemeVariant.System)
        {
            MacOSWindowInterop.ClearWindowAppearance(_nsWindow);
        }
        else
        {
            MacOSWindowInterop.SetWindowAppearance(_nsWindow, isDark);
        }
    }

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;

        if (!enabled)
        {
            _window.ClearMouseOverState();
        }
    }

    internal bool IsEnabled => _enabled;

    internal void NotifyInputWhenDisabled()
    {
        _window.NotifyInputWhenDisabled();
    }

    public void Activate()
    {
        if (_nsWindow == 0)
        {
            return;
        }

        MacOSWindowInterop.ActivateWindow(_nsWindow);
    }

    public void SetOwner(nint ownerHandle)
    {
        if (_nsWindow == 0)
        {
            return;
        }

        if (!_shown)
        {
            // addChildWindow orders a hidden child window onto the screen; defer the attach until
            // Show so the window only appears once it has been placed.
            _pendingOwnerHandle = ownerHandle;
            return;
        }

        ApplyOwner(ownerHandle);
    }

    private void ApplyPendingOwner()
    {
        if (_pendingOwnerHandle != 0)
        {
            ApplyOwner(_pendingOwnerHandle);
            _pendingOwnerHandle = 0;
        }
    }

    private void ApplyOwner(nint ownerHandle)
    {
        var ownerWindow = MacOSWindowInterop.GetWindowFromView(ownerHandle);
        if (ownerWindow == 0)
        {
            ownerWindow = ownerHandle;
        }

        _ownerNsWindow = ownerWindow;
        ApplyWindowLevel(MacOSInterop.IsApplicationActive());
    }

    internal nint NsWindow => _nsWindow;

    /// <summary>Whether <see cref="Hide"/> ordered the window out; such a window is off screen but not closed.</summary>
    internal bool IsHidden => _hidden;

    /// <summary>Whether the window closed and its Closed handlers returned, so that it can be released; being off screen is not a close.</summary>
    internal bool IsClosed => _isClosed;

    /// <summary>Whether the window was key when it closed.</summary>
    internal bool WasKeyWhenClosed => _keyWhenClosed;

    /// <summary>The window's owner at the time it closed.</summary>
    internal Window? OwnerWhenClosed => _ownerWhenClosed;

    /// <summary>
    /// The level AppKit gives this kind of window. Window levels order windows across every application, so
    /// only an active application's windows may sit above the normal level, except a window the app keeps on top.
    /// </summary>
    internal long ResolveWindowLevel(bool applicationActive)
    {
        if (_window.Kind == Controls.WindowKind.Overlay)
        {
            return MacOSWindowInterop.GetWindowLevel(_nsWindow);
        }

        long level;
        if (_window.Kind == Controls.WindowKind.Popup)
        {
            // A popup closes when its owner deactivates, so it never floats over another application.
            level = POPUP_MENU_WINDOW_LEVEL;
        }
        else if (_window.IsDialogWindow)
        {
            level = applicationActive ? MODAL_PANEL_WINDOW_LEVEL : _defaultWindowLevel;
        }
        else if (_ownerNsWindow != 0 || _window.Kind == Controls.WindowKind.Tool)
        {
            // An auxiliary panel: it floats over the application's windows and hides while the application is inactive.
            level = FLOATING_WINDOW_LEVEL;
        }
        else
        {
            level = _defaultWindowLevel;
        }

        if (_topmost)
        {
            level = Math.Max(level, FLOATING_WINDOW_LEVEL);
        }

        // Never below an owner the application keeps higher, or the window would disappear behind it.
        if (_ownerNsWindow != 0 && _host.TryGetBackend(_ownerNsWindow, out var owner))
        {
            level = Math.Max(level, owner.ResolveWindowLevel(applicationActive));
        }

        return level;
    }

    /// <summary>Applies <see cref="ResolveWindowLevel"/>, and keeps a dialog in its owner's level ordered above it.</summary>
    internal void ApplyWindowLevel(bool applicationActive)
    {
        if (_nsWindow == 0 || !_shown || _window.Kind == Controls.WindowKind.Overlay)
        {
            return;
        }

        MacOSWindowInterop.SetWindowLevel(_nsWindow, ResolveWindowLevel(applicationActive));
        bool auxiliary = (_ownerNsWindow != 0 && !_window.IsDialogWindow && _window.Kind != Controls.WindowKind.Popup)
            || _window.Kind == Controls.WindowKind.Tool;
        MacOSWindowInterop.SetHidesOnDeactivate(_nsWindow, auxiliary && !_topmost);

        if (_ownerNsWindow != 0 && _window.IsDialogWindow && MacOSWindowInterop.IsWindowVisible(_nsWindow))
        {
            MacOSWindowInterop.OrderAbove(_nsWindow, _ownerNsWindow);
        }
    }

    public void SetOpacity(double opacity)
    {
        _opacity = Math.Clamp(opacity, 0.0, 1.0);
        if (_nsWindow != 0)
        {
            MacOSWindowInterop.SetWindowOpacity(_nsWindow, _opacity);
        }
    }

    public void SetSystemBackdrop(Controls.SystemMaterial material, SystemBackdropArea? area)
    {
        if (_nsWindow == 0 || _nsView == 0)
        {
            return;
        }

        if (_backdrop == null && material == Controls.SystemMaterial.None)
        {
            _window.SetActualSystemBackdrop(material);
            return;
        }

        _backdrop ??= new MacOSWindowBackdrop(_nsWindow, _nsView);
        _window.SetActualSystemBackdrop(_backdrop.Apply(material, area));
    }

    public void SetAllowsTransparency(bool allowsTransparency)
    {
        _allowsTransparency = allowsTransparency;
        if (_nsWindow != 0)
        {
            MacOSWindowInterop.SetWindowTransparency(_nsWindow, _nsView, _allowsTransparency);
            if (_allowsTransparency)
            {
                ApplyTransparentStyleMask();
            }
            else if (_window.UsesBorderlessSurfaceChrome)
            {
                // Chrome-less surfaces stay borderless: a titled mask would re-grow window chrome and let the window become key.
                MacOSWindowInterop.SetWindowStyleMask(_nsWindow, 0);
            }
            else
            {
                MacOSWindowInterop.SetWindowStyleMask(_nsWindow, _defaultStyleMask);
                MacOSWindowInterop.SetTitlebarForTransparency(_nsWindow, false);
            }

            // The shadow is computed once from what the window shows, so a transparent window would keep the shadow of its first frame; popups draw their own.
            ObjC.MsgSend_void_nint_bool(_nsWindow, ObjC.Sel("setHasShadow:"), !_allowsTransparency && _window.Kind != Controls.WindowKind.Popup);
            ApplyNativeChromeCapabilities();
            if (_metalLayer != 0)
            {
                MacOSWindowInterop.SetLayerOpaque(_metalLayer, !_allowsTransparency);
            }
        }
    }

    /// <inheritdoc/>
    public void SetAllowDrop(bool allow)
    {
        if (_allowDrop == allow) return;
        _allowDrop = allow;
        // If the NSView has been created, apply the change immediately; otherwise EnsureCreated picks it up.
        if (_nsView != 0)
        {
            if (allow) MacOSWindowInterop.RegisterForDragDrop(_nsView);
            else MacOSWindowInterop.UnregisterFromDragDrop(_nsView);
        }
    }

    internal double _extendTitleBarHeight;

    public void SetExtendClientAreaToTitleBar(double titleBarHeight)
    {
        double previousTitleBarHeight = _extendTitleBarHeight;
        _extendTitleBarHeight = titleBarHeight;
        if (_nsWindow == 0)
        {
            return;
        }

        // Window re-applies the extended frame after every state transition so Win32 can
        // recalculate its non-client area. AppKit does not need that refresh. Reapplying the
        // same style here calls ApplyRequestedClientSize below, which would immediately replace
        // a freshly maximized frame with the window's configured startup size.
        if (previousTitleBarHeight == titleBarHeight)
        {
            ApplyNativeChromeCapabilities();
            Invalidate(erase: false);
            return;
        }

        // Do not change styleMask during fullscreen transitions - macOS will throw.
        var currentMask = MacOSWindowInterop.GetWindowStyleMask(_nsWindow);
        const ulong NSWindowStyleMaskFullScreen = 1ul << 14;
        if ((currentMask & NSWindowStyleMaskFullScreen) != 0)
        {
            return;
        }

        if (titleBarHeight > 0)
        {
            const ulong ExtendedStyleMask = 1ul | 2ul | 4ul | 8ul | (1ul << 15);
            MacOSWindowInterop.SetWindowStyleMask(_nsWindow, ExtendedStyleMask);
            MacOSWindowInterop.SetTitlebarForTransparency(_nsWindow, true);
            ApplyRequestedClientSize();
        }
        else
        {
            MacOSWindowInterop.SetWindowStyleMask(_nsWindow, _defaultStyleMask);
            MacOSWindowInterop.SetTitlebarForTransparency(_nsWindow, false);
        }

        ApplyNativeChromeCapabilities();

        Invalidate(erase: false);
    }

    public void SetWindowBorderColor(Color? color)
    {
        // macOS doesn't have a direct API for window border color.
        // The window frame color is determined by the system appearance.
    }

    public WindowChromeCapabilities ChromeCapabilities
    {
        get
        {
            var capabilities = WindowChromeCapabilities.ExtendClientArea;
            if (!_allowsTransparency)
            {
                capabilities |= WindowChromeCapabilities.NativeWindowBorder;
                if (_extendTitleBarHeight > 0)
                {
                    capabilities |= WindowChromeCapabilities.NativeChromeButtons;
                }
            }

            return capabilities;
        }
    }

    public Thickness NativeChromeButtonInset
    {
        get
        {
            if (_extendTitleBarHeight <= 0 || _nsWindow == 0)
            {
                return default;
            }

            // In fullscreen, traffic light buttons are auto-hidden - no inset needed.
            var mask = MacOSWindowInterop.GetWindowStyleMask(_nsWindow);
            const ulong NSWindowStyleMaskFullScreen = 1ul << 14;
            if ((mask & NSWindowStyleMaskFullScreen) != 0)
            {
                return default;
            }

            // Read the frame of the zoom button (index 2, rightmost traffic light).
            var zoomBtn = ObjC.MsgSend_nint_ulong(_nsWindow, ObjC.Sel("standardWindowButton:"), 2);
            if (zoomBtn == 0)
            {
                return new Thickness(70, 0, 0, 0); // fallback
            }

            var frame = ObjC.MsgSend_rect(zoomBtn, ObjC.Sel("frame"));
            double rightEdge = frame.origin.x + frame.size.width + 8;
            return new Thickness(rightEdge, 0, 0, 0);
        }
    }

    public void SetCursor(CursorType cursorType)
    {
        MacOSWindowInterop.SetCursor(cursorType);
    }

    public void SetImeMode(ImeMode mode)
    {
        _imeMode = mode;
        if (mode == ImeMode.Disabled)
        {
            CancelImeComposition();
        }

        SyncAppKitTextInputActivation();
    }

    public void CancelImeComposition()
    {
        if (_imeHasMarkedText)
        {
            ImeUnmarkText();
        }

        // AppKit keeps its own marked-text state in the view's NSTextInputContext. Discard it so a
        // focus move does not deliver the stale composition into the next focused editor.
        var inputContext = ObjC.MsgSend_nint(_nsView, ObjC.Sel("inputContext"));
        if (inputContext != 0)
        {
            ObjC.MsgSend_void(inputContext, ObjC.Sel("discardMarkedText"));
        }
    }

    public void Dispose()
    {
        _window.ClearMouseOverState();
        _window.ClearMouseCaptureState();
        if (_nsWindow != 0)
        {
            // Complete the close sequence before the native window/layer are freed (mirrors Win32
            // WM_DESTROY and X11 Cleanup). RaiseClosed is idempotent - windowWillClose normally ran
            // it already - and releasing the per-window render context and disposing the visual tree
            // here stops both from leaking until process teardown.
            _window.RaiseClosed();
            // The factory keys a window's render resources by its surface handle, the metal layer.
            _window.ReleaseWindowGraphicsResources(_metalLayer != 0 ? _metalLayer : _nsWindow);
            _window.DisposeVisualTree();

            _host.UnregisterWindow(_nsWindow);
            MacOSWindowInterop.UnregisterWindowCloseTarget(_nsWindow);
            MacOSWindowInterop.UnregisterTextInputTarget(_nsView);
            if (_metalLayer != 0)
            {
                MacOSWindowInterop.UnregisterMetalLayerTarget(_metalLayer);
            }
            MacOSWindowInterop.ReleaseWindow(_nsWindow);
            _backdrop = null;
            _nsWindow = 0;
            _nsView = 0;
            _metalLayer = 0;
        }
    }

    private DragEventArgs CreateDragEventArgs(IDataObject data, NSPoint windowPoint)
    {
        var client = _window.ClientSize;
        var localPoint = new Point(windowPoint.x, client.Height - windowPoint.y);
        var screenPoint = MacOSWindowInterop.WindowConvertPointToScreen(_nsWindow, windowPoint);

        return new DragEventArgs(
            data,
            localPoint,
            CocoaScreenPointToTopLeftPx(screenPoint));
    }

    internal ulong HandleNativeDragEnter(nint pasteboard, NSPoint windowPoint)
    {
        EndNativeDrag();
        _dragData = new MacOSDropDataObject(pasteboard);
        var args = CreateDragEventArgs(_dragData, windowPoint);
        _lastDragEventArgs = args;
        WindowDragDropRouter.OnExternalDragEnter(_window, args);
        return args.Accepted ? (ulong)args.Effect : 0;
    }

    internal ulong HandleNativeDragOver(nint pasteboard, NSPoint windowPoint)
    {
        _dragData ??= new MacOSDropDataObject(pasteboard);
        var args = CreateDragEventArgs(_dragData, windowPoint);
        _lastDragEventArgs = args;
        WindowDragDropRouter.OnExternalDragOver(_window, args);
        return args.Accepted ? (ulong)args.Effect : 0;
    }

    internal void HandleNativeDragLeave()
    {
        if (_lastDragEventArgs is DragEventArgs args)
        {
            WindowDragDropRouter.OnExternalDragLeave(_window, args);
        }

        EndNativeDrag();
    }

    internal bool HandleNativeDrop(nint pasteboard, NSPoint windowPoint)
    {
        _dragData ??= new MacOSDropDataObject(pasteboard);
        var args = CreateDragEventArgs(_dragData, windowPoint);
        _lastDragEventArgs = args;
        var effect = WindowDragDropRouter.OnExternalDrop(_window, args);
        EndNativeDrag();
        return effect != DragDropEffects.None || args.Handled;
    }

    private void EndNativeDrag()
    {
        _dragData?.Close();
        _dragData = null;
        _lastDragEventArgs = null;
    }

    private void EnsureCreated()
    {
        if (Aprillz.MewUI.Automation.AutomationGate.IsSupported)
        {
            Automation.AxProvider.EnsureInstalled();
        }

        if (_nsWindow != 0)
        {
            return;
        }

        MacOSInterop.EnsureApplicationInitialized();
        _allowsTransparency = _window.AllowsTransparency;
        var initialClientSize = GetInitialClientSize();
        _nsWindow = MacOSWindowInterop.CreateWindow(
            title: _window.Title ?? "MewUI",
            widthDip: initialClientSize.Width,
            heightDip: initialClientSize.Height,
            allowsTransparency: _allowsTransparency,
            isDialog: _window.IsDialogWindow,
            kind: _window.Kind);

        if (_nsWindow != 0)
        {
            // CAMetalLayer is the only supported surface - render from the layer's draw cycle to
            // avoid AppKit's "stretch last frame" behavior during live-resize. (The NSOpenGLView
            // legacy fallback was removed once the macOS backend stabilized on Metal.)
            var (view, layer) = MacOSWindowInterop.AttachMetalLayerView(_nsWindow, _window.Width, _window.Height);
            if (view != 0 && (Math.Abs(initialClientSize.Width - _window.Width) > 0.01 || Math.Abs(initialClientSize.Height - _window.Height) > 0.01))
            {
                MacOSWindowInterop.SetViewFrame(view, initialClientSize.Width, initialClientSize.Height);
            }
            _nsView = view;
            _metalLayer = layer;
            MacOSWindowInterop.RegisterTextInputTarget(_nsView, this);
            if (_allowDrop) MacOSWindowInterop.RegisterForDragDrop(_nsView);
            MacOSWindowInterop.RegisterMetalLayerTarget(_metalLayer, this);
            if (_metalLayer != 0)
            {
                MacOSWindowInterop.SetLayerOpaque(_metalLayer, !_allowsTransparency);
            }
            UpdateMetalLayerDisplaySyncIfNeeded();

            // Establish initial DPI once we have a view/screen.
            UpdateDpiIfNeeded(force: true);
            ApplyRequestedClientSize();
            UpdateClientSizeIfNeeded(forceLayout: true);
            ApplyResolvedStartupPlacement();

            _defaultWindowLevel = MacOSWindowInterop.GetWindowLevel(_nsWindow);
            _defaultStyleMask = MacOSWindowInterop.GetWindowStyleMask(_nsWindow);
            MacOSWindowInterop.SetWindowOpacity(_nsWindow, _opacity);
            MacOSWindowInterop.SetWindowTransparency(_nsWindow, _nsView, _allowsTransparency);
            MacOSWindowInterop.SetWindowStyleMask(_nsWindow, _allowsTransparency ? MacOSWindowInterop.TransparentStyleMask : _defaultStyleMask);
            MacOSWindowInterop.SetTitlebarForTransparency(_nsWindow, _allowsTransparency);
            MacOSWindowInterop.RegisterWindowCloseTarget(_nsWindow, this);

            // macOS creates its native objects here (rather than in the platform host constructor).
            // Push every pre-show Window property now that the handle exists, matching Win32/X11.
            _window.AttachBackend(this);

            // Opt standard top-level windows into native fullscreen so WindowState.FullScreen / the green button work.
            if (_window.Kind is not (Controls.WindowKind.Overlay or Controls.WindowKind.Tool) && !_allowsTransparency)
            {
                const ulong NSWindowCollectionBehaviorFullScreenPrimary = 1ul << 7;
                ulong behavior = ObjC.MsgSend_ulong(_nsWindow, ObjC.Sel("collectionBehavior"));
                ObjC.MsgSend_void_nint_ulong(_nsWindow, ObjC.Sel("setCollectionBehavior:"),
                    behavior | NSWindowCollectionBehaviorFullScreenPrimary);
            }

            // Apply extended client area if set before window creation.
            if (_extendTitleBarHeight > 0)
            {
                ulong extMask = 1ul | 2ul | 4ul | (1ul << 15);
                if (_window.WindowSize.IsResizable) extMask |= 8ul;
                MacOSWindowInterop.SetWindowStyleMask(_nsWindow, extMask);
                MacOSWindowInterop.SetTitlebarForTransparency(_nsWindow, true);
            }
            else if (_window.Borderless && !_allowsTransparency)
            {
                MacOSWindowInterop.SetWindowStyleMask(_nsWindow, 0); // NSWindowStyleMaskBorderless
            }

            ApplyNativeChromeCapabilities();
        }
    }

    private void ApplyRequestedClientSize()
    {
        if (_nsWindow == 0)
        {
            return;
        }

        var requestedSize = GetInitialClientSize();
        SetClientSize(requestedSize.Width, requestedSize.Height);
    }

    private Size GetInitialClientSize()
    {
        var ws = _window.WindowSize;
        var current = _window.ClientSize;

        double width = !double.IsNaN(ws.Width) ? ws.Width : Math.Max(1, current.Width);
        double height = !double.IsNaN(ws.Height) ? ws.Height : Math.Max(1, current.Height);

        return new Size(Math.Max(1, width), Math.Max(1, height));
    }

    private void ApplyResolvedStartupPlacement()
    {
        if (_nsWindow == 0)
        {
            return;
        }

        if (_window.StartupPositionPx is { } positionPx)
        {
            SetPositionPx(positionPx.X, positionPx.Y);
            return;
        }

        switch (_window.EffectiveStartupLocation)
        {
            case WindowStartupLocation.CenterScreen:
                MacOSWindowInterop.CenterWindow(_nsWindow);
                return;

            case WindowStartupLocation.Manual:
                if (_window.ResolvedStartupPosition is { } manualPosition)
                {
                    SetPosition(manualPosition.X, manualPosition.Y);
                }
                return;

            case WindowStartupLocation.CenterOwner:
                if (_window.Owner is { } ownerWindow && ownerWindow.Handle != 0)
                {
                    var ownerFrame = MacOSWindowInterop.GetWindowFrame(MacOSWindowInterop.GetWindowFromView(ownerWindow.Handle));
                    var frame = MacOSWindowInterop.GetWindowFrame(_nsWindow);
                    double x = ownerFrame.origin.x + ((ownerFrame.size.width - frame.size.width) * 0.5);
                    double y = ownerFrame.origin.y + ((ownerFrame.size.height - frame.size.height) * 0.75);
                    MacOSWindowInterop.SetWindowPosition(_nsWindow, x, y);
                }
                return;
        }
    }

    internal void RaiseClosedOnce()
    {
        if (_closedRaised)
        {
            return;
        }

        _closedRaised = true;
        // windowWillClose runs while the window is still key; AppKit picks no successor under this loop.
        _keyWhenClosed = _nsWindow != 0 && ObjC.MsgSend_bool(_nsWindow, ObjC.Sel("isKeyWindow"));
        _ownerWhenClosed = _window.Owner;
        try
        {
            _window.RaiseClosed();
        }
        catch (Exception ex)
        {
            // Never let exceptions escape the native callback, but preserve dispatcher error semantics.
            Application.RouteLifecycleException(ex);
        }
        finally
        {
            // Not before the handlers: a dialog one of them shows runs the loop, which would release the window mid-close.
            _isClosed = true;
        }
    }

    private NSRect GetPositioningScreenFrame() => MacOSInterop.GetReferenceScreenFrame();

    private void UpdateDpiIfNeeded(bool force = false)
    {
        if (_nsView == 0)
        {
            return;
        }

        double scale = MacOSInterop.GetBackingScaleFactorForView(_nsView);
        if (scale <= 0)
        {
            scale = 1.0;
        }

        if (!force && Math.Abs(scale - _lastDpiScale) < 0.001)
        {
            return;
        }

        _lastDpiScale = scale;
        uint newDpi = (uint)Math.Max(1, (int)Math.Round(96.0 * scale));
        uint oldDpi = _window.Dpi;
        if (oldDpi == newDpi)
        {
            return;
        }

        _window.SetDpi(newDpi);

        // Ensure text/layout are recomputed at the new scale before the next frame.
        UpdateClientSizeIfNeeded(forceLayout: true);
    }

    private bool UpdateClientSizeIfNeeded(bool forceLayout = false, bool requestRender = true)
    {
        if (_nsView == 0)
        {
            return false;
        }

        var bounds = MacOSInterop.GetViewBounds(_nsView);
        double widthDip = Math.Max(1, bounds.size.width);
        double heightDip = Math.Max(1, bounds.size.height);

        var old = _window.ClientSize;
        if (!forceLayout &&
            Math.Abs(old.Width - widthDip) < 0.01 &&
            Math.Abs(old.Height - heightDip) < 0.01)
        {
            return false;
        }

        if (_metalLayer != 0)
        {
            MacOSWindowInterop.UpdateMetalLayerDrawableSize(_metalLayer, widthDip, heightDip, _lastDpiScale);
        }

        _window.SetClientSizeDip(widthDip, heightDip);
        _window.RaiseClientSizeChanged(widthDip, heightDip);

        _window.PerformLayout();
        if (requestRender)
        {
            _window.Invalidate();
        }

        // Detect zoom state changes (e.g. green traffic light button) and sync with MewUI WindowState.
        SyncZoomState();

        return true;
    }

    private void SyncZoomState()
    {
        if (_nsWindow == 0 || !_startStateApplied)
        {
            return;
        }

        // Skip during fullscreen transitions.
        var mask = MacOSWindowInterop.GetWindowStyleMask(_nsWindow);
        const ulong NSWindowStyleMaskFullScreen = 1ul << 14;
        if ((mask & NSWindowStyleMaskFullScreen) != 0)
        {
            return;
        }

        // isZoomed is YES for a window whose maximum size is its size and for one without a title bar, so it only counts where the user can zoom.
        const ulong TITLED_AND_RESIZABLE = 1ul | 8ul;
        if (!_window.WindowSize.IsResizable || !_window.CanMaximize || (mask & TITLED_AND_RESIZABLE) != TITLED_AND_RESIZABLE)
        {
            return;
        }

        bool zoomed = IsZoomed();
        var currentState = _window.WindowState;

        // Transparent and extended-titlebar windows are maximized with setFrame rather than zoom:.
        // isZoomed therefore remains false and must not immediately undo the managed Maximized state.
        if (_isManuallyMaximized)
        {
            return;
        }

        if (zoomed && currentState != Controls.WindowState.Maximized)
        {
            _window.SetWindowStateFromBackend(Controls.WindowState.Maximized);
        }
        else if (!zoomed && currentState == Controls.WindowState.Maximized
                 && !ObjC.MsgSend_bool(_nsWindow, ObjC.Sel("isMiniaturized")))
        {
            _window.SetWindowStateFromBackend(Controls.WindowState.Normal);
        }
    }

    internal void ProcessNSEvent(nint ev)
    {
        if (ev == 0 || _nsWindow == 0)
        {
            return;
        }

        // Ignore internal wake events posted by the dispatcher (application-defined, no window).
        int type = MacOSInterop.GetEventType(ev);
        if (type == 15 && MacOSInterop.GetEventWindow(ev) == 0)
        {
            return;
        }

        if (_window.HasNativeMessageHandler)
        {
            var hookArgs = new MacOSNativeMessageEventArgs(ev, type);
            if (_window.RaiseNativeMessage(hookArgs))
            {
                return;
            }
        }

        if (!_enabled)
        {
            _window.NotifyInputWhenDisabled();
            return;
        }

        // Ensure we have up-to-date client size for coordinate transforms.
        _ = UpdateClientSizeIfNeeded();

        var loc = MacOSInterop.GetEventLocationInWindow(ev);
        if (MacOSInterop.GetEventWindow(ev) == 0)
        {
            // AppKit hands an event with no window its location in screen coordinates, which read as a window
            // position would land on whatever control happens to sit at those numbers.
            loc = MacOSWindowInterop.WindowConvertPointFromScreen(_nsWindow, loc);
        }

        var client = _window.ClientSize;
        var pos = new Point(loc.x, client.Height - loc.y);

        var screenPos = ClientToScreen(pos);
        _window.UpdateLastMousePosition(pos, screenPos);

        if (IsReroutableMouseEvent(type))
        {
            var inputTarget = _host.ResolveMouseInputTarget(this, screenPos);
            if (!ReferenceEquals(inputTarget, this))
            {
                _window.ClearMouseOverState();
                inputTarget.ProcessReroutedMouseEvent(ev, type, screenPos);
                return;
            }
        }

        ProcessMouseOrKeyEvent(ev, type, pos, screenPos, client, eventWindowMatchesTarget: true);
    }

    private void ProcessReroutedMouseEvent(nint ev, int type, Point screenPos)
    {
        if (!_enabled)
        {
            _window.NotifyInputWhenDisabled();
            return;
        }

        _ = UpdateClientSizeIfNeeded();
        var client = _window.ClientSize;
        var pos = ScreenToClient(screenPos);
        _window.UpdateLastMousePosition(pos, screenPos);
        ProcessMouseOrKeyEvent(ev, type, pos, screenPos, client, eventWindowMatchesTarget: false);
    }

    private void ProcessMouseOrKeyEvent(
        nint ev,
        int type,
        Point pos,
        Point screenPos,
        Size client,
        bool eventWindowMatchesTarget)
    {
        switch (type)
        {
            // Mouse moved / dragged
            case 5:  // NSEventTypeMouseMoved
            case 6:  // NSEventTypeLeftMouseDragged
            case 7:  // NSEventTypeRightMouseDragged
            case 8:  // NSEventTypeMouseEntered
            case 27: // NSEventTypeOtherMouseDragged
                if (ShouldIgnoreMouseEvent(
                    ev, pos, client,
                    allowOutsideWhileCaptured: true,
                    eventWindowMatchesTarget))
                {
                    return;
                }
                HandleMouseMove(pos, screenPos);
                break;

            // Mouse down/up
            case 1:  // NSEventTypeLeftMouseDown
                HandleMouseButton(ev, pos, screenPos, MouseButton.Left, isDown: true);
                break;

            case 2:  // NSEventTypeLeftMouseUp
                HandleMouseButton(ev, pos, screenPos, MouseButton.Left, isDown: false);
                break;

            case 3:  // NSEventTypeRightMouseDown
                HandleMouseButton(ev, pos, screenPos, MouseButton.Right, isDown: true);
                break;

            case 4:  // NSEventTypeRightMouseUp
                HandleMouseButton(ev, pos, screenPos, MouseButton.Right, isDown: false);
                break;

            case 25: // NSEventTypeOtherMouseDown
                HandleMouseButton(ev, pos, screenPos, MapOtherMouseButton(ev), isDown: true);
                break;

            case 26: // NSEventTypeOtherMouseUp
                HandleMouseButton(ev, pos, screenPos, MapOtherMouseButton(ev), isDown: false);
                break;

            case 9: // NSEventTypeMouseExited
                WindowInputRouter.UpdateMouseOver(_window, null);
                break;

            case 22: // NSEventTypeScrollWheel
                if (ShouldIgnoreMouseEvent(
                    ev, pos, client,
                    allowOutsideWhileCaptured: true,
                    eventWindowMatchesTarget))
                {
                    return;
                }
                HandleMouseWheel(ev, pos, screenPos);
                break;

            case 10: // NSEventTypeKeyDown
                HandleKeyDown(ev);
                break;

            case 11: // NSEventTypeKeyUp
                HandleKeyUp(ev);
                break;
        }
    }

    private static bool IsReroutableMouseEvent(int type)
        => type is 1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 22 or 25 or 26 or 27;

    internal bool IsInteractivePopupAt(MacOSWindowBackend eventTarget, Point screenPositionPx)
    {
        if (_window.Kind != Controls.WindowKind.Popup
            || _window.IsInputTransparentSurface
            || !_enabled
            || _nsWindow == 0
            || !MacOSInterop.IsWindowVisible(_nsWindow))
        {
            return false;
        }

        // A popup may geometrically overlap another MewUI top-level that is actually above it.
        // Limit coordinate-based correction to the owner/popup family of the NSEvent target;
        // AppKit remains authoritative between unrelated top-level windows.
        var popupOwner = _window.Owner;
        if (!ReferenceEquals(eventTarget, this)
            && !ReferenceEquals(popupOwner, eventTarget.Window)
            && !(eventTarget.Window.Kind == Controls.WindowKind.Popup
                && ReferenceEquals(popupOwner, eventTarget.Window.Owner)))
        {
            return false;
        }

        var pos = ScreenToClient(screenPositionPx);
        var client = _window.ClientSize;
        return pos.X >= 0 && pos.Y >= 0 && pos.X < client.Width && pos.Y < client.Height;
    }

    private bool ShouldIgnoreMouseEvent(
        nint ev,
        Point pos,
        Size client,
        bool allowOutsideWhileCaptured,
        bool eventWindowMatchesTarget)
    {
        var evWindow = MacOSInterop.GetEventWindow(ev);
        bool isCaptured = _window.HasMouseCapture || _leftDown || _rightDown || _middleDown;

        if (eventWindowMatchesTarget && evWindow != 0 && evWindow != _nsWindow && !isCaptured)
        {
            return true;
        }

        if (!allowOutsideWhileCaptured || !isCaptured)
        {
            bool inside = pos.X >= 0 && pos.Y >= 0 && pos.X < client.Width && pos.Y < client.Height;
            if (!inside)
            {
                WindowInputRouter.UpdateMouseOver(_window, null);
                return true;
            }
        }

        return false;
    }

    private void HandleMouseMove(Point pos, Point screenPos)
    {
        WindowInputRouter.MouseMove(_window, pos, screenPos, _leftDown, _rightDown, _middleDown);
    }

    private void HandleMouseButton(nint ev, Point pos, Point screenPos, MouseButton button, bool isDown)
    {
        int clickCount;
        int buttonIndex = (int)button;
        if (isDown)
        {
            clickCount = MacOSInterop.GetEventClickCount(ev);
            if ((uint)buttonIndex < (uint)_lastPressClickCounts.Length)
            {
                _lastPressClickCounts[buttonIndex] = clickCount <= 0 ? 1 : clickCount;
            }
        }
        else
        {
            clickCount = (uint)buttonIndex < (uint)_lastPressClickCounts.Length ? _lastPressClickCounts[buttonIndex] : 1;
            if (clickCount <= 0)
            {
                clickCount = 1;
            }
        }

        switch (button)
        {
            case MouseButton.Left:
                _leftDown = isDown;
                break;

            case MouseButton.Right:
                _rightDown = isDown;
                break;

            case MouseButton.Middle:
                _middleDown = isDown;
                break;
        }

        WindowInputRouter.MouseButton(
            _window,
            pos,
            screenPos,
            button,
            isDown,
            _leftDown,
            _rightDown,
            _middleDown,
            clickCount,
            GetModifierKeys(ev));

        if (isDown)
        {
            SyncAppKitTextInputActivation();
        }
    }

    // Trackpad point-delta → notch normalization.
    // Matches Avalonia AvnView.mm (precise speed=50) for macOS-native feel.
    // Backend-private - never references Theme or any input-layer constant.
    private const double TrackpadPointsPerNotch = 50.0;

    private void HandleMouseWheel(nint ev, Point pos, Point screenPos)
    {
        // Prefer high-precision deltas when available, but fall back to legacy deltaX/deltaY for devices
        // where scrollingDelta returns 0.
        double dy = MacOSInterop.GetEventScrollingDeltaY(ev);
        double dx = MacOSInterop.GetEventScrollingDeltaX(ev);
        if (dy == 0)
        {
            dy = MacOSInterop.GetEventDeltaY(ev);
        }
        if (dx == 0)
        {
            dx = MacOSInterop.GetEventDeltaX(ev);
        }

        bool precise = MacOSInterop.GetEventHasPreciseScrollingDeltas(ev);

        // Convert to MouseWheelEventArgs.Delta convention (notches, +Y = up, +X = left).
        // NSEvent's scrollingDelta already uses the "+Y = scroll up, +X = scroll left" sign
        // convention so no sign flip is needed - only unit normalization.
        double notchesY;
        double notchesX;
        if (precise)
        {
            // Trackpad / Magic Mouse: scrollingDelta is in points (DIPs).
            notchesY = dy / TrackpadPointsPerNotch;
            notchesX = dx / TrackpadPointsPerNotch;
        }
        else
        {
            // Classic mouse wheel: scrollingDelta is already in line/notch units (≈1.0 per notch).
            notchesY = dy;
            notchesX = dx;
        }

        if (notchesY == 0 && notchesX == 0)
        {
            return;
        }

        WindowInputRouter.MouseWheel(
            _window, pos, screenPos,
            new Vector(notchesX, notchesY),
            _leftDown, _rightDown, _middleDown, GetModifierKeys(ev));
    }

    private void HandleKeyDown(nint ev)
    {
        int platformKey = MacOSInterop.GetEventKeyCode(ev);
        var modifiers = GetModifierKeys(ev);
        var key = MapKey(ev, platformKey);
        _forwardKeyToAppThisKeyDown = false;

        _isHandlingKeyDown = true;
        try
        {
            // Route through NSTextInputClient only while a real text input target is focused. The NSView itself is
            // always capable of NSTextInputClient, but waking AppKit text services globally makes macOS show IME UI
            // (for example the "(A)" input indicator) even over non-text controls.
            bool routeThroughTextInputClient = AcceptsImeTextInput && _nsWindow != 0 && _nsView != 0;
            if (_imeHasMarkedText && routeThroughTextInputClient)
            {
                HandleKeyDownDuringComposition(ev, key, platformKey, modifiers);
            }
            else
            {
                HandleKeyDownOutsideComposition(ev, key, platformKey, modifiers, routeThroughTextInputClient);
            }
        }
        finally
        {
            SyncAppKitTextInputActivation();
            _isHandlingKeyDown = false;
        }
    }

    /// <summary>
    /// A key while a composition is open goes to the input method first. It composes, commits, and hands the key back
    /// (doCommandBySelector:) when the key is not its own, as a Korean input method does with an arrow or Enter after
    /// committing; only then does the app see the key, so a shortcut acts on committed text.
    /// </summary>
    private void HandleKeyDownDuringComposition(nint ev, Key key, int keyCode, ModifierKeys modifiers)
    {
        InterpretKeyEvent(ev);
        if (_imeState == ImeState.Committed)
        {
            _imeState = ImeState.Ground;
        }

        // A shortcut chord is the app's even from an input method that takes it without handing it back.
        bool isShortcutChord = (modifiers.HasFlag(ModifierKeys.Control) || modifiers.HasFlag(ModifierKeys.Meta)) && key != Key.None;
        if (!_forwardKeyToAppThisKeyDown && !isShortcutChord)
        {
            ImeLogger.Write($"KeyDown kept by the input method keyCode=0x{keyCode:x} imeState={_imeState}");
            return;
        }

        RouteKeyDown(CreateKeyEventArgs(ev, key, keyCode, modifiers, maskForInputMethod: false), keyCode, modifiers);
    }

    /// <summary>
    /// A key outside a composition reaches the app first; only a key the app leaves unhandled goes on to the input
    /// method, which types it or starts a composition with it. While a composing input method is selected, the keys
    /// that type text are reported as <see cref="Key.None"/>, as Windows reports the keys its input method takes, so they
    /// match no gesture.
    /// </summary>
    private void HandleKeyDownOutsideComposition(nint ev, Key key, int keyCode, ModifierKeys modifiers, bool routeThroughTextInputClient)
    {
        if (!routeThroughTextInputClient && _nsWindow != 0)
        {
            MacOSWindowInterop.SetFirstResponder(_nsWindow, 0);
        }

        var args = CreateKeyEventArgs(ev, key, keyCode, modifiers, maskForInputMethod: routeThroughTextInputClient);
        if (RouteKeyDown(args, keyCode, modifiers))
        {
            // A handled KeyDown owns the keystroke: the input method never sees it, so it types nothing.
            return;
        }

        if (routeThroughTextInputClient)
        {
            InterpretKeyEvent(ev);
        }
        else
        {
            DispatchTextInputFromEventCharacters(ev, modifiers);
        }
    }

    /// <summary>
    /// Raises KeyDown as every platform does: preview, bubbling, access keys, then Tab navigation for an unhandled Tab.
    /// True when the key is used up.
    /// </summary>
    private bool RouteKeyDown(KeyEventArgs args, int keyCode, ModifierKeys modifiers)
    {
        _raisedKeyDowns[keyCode] = args.Key;
        _window.RaisePreviewKeyDown(args);
        ImeLogger.Write($"KeyDown keyCode=0x{keyCode:x} key={args.Key} mods={modifiers} handled(preview)={args.Handled} focused={_window.FocusManager.FocusedElement?.GetType().Name ?? "null"} imeState={_imeState} forwardToApp={_forwardKeyToAppThisKeyDown}");
        if (args.Handled)
        {
            return true;
        }

        WindowInputRouter.KeyDown(_window, args);
        _window.ProcessAccessKeyDown(args);

        // When IME composition is active, many IMEs use Tab to navigate candidates, so we must not steal it.
        if (!args.Handled && args.Key == Key.Tab && !_imeHasMarkedText)
        {
            if (modifiers.HasFlag(ModifierKeys.Shift))
            {
                _window.FocusManager.MoveFocusPrevious();
            }
            else
            {
                _window.FocusManager.MoveFocusNext();
            }

            return true;
        }

        return args.Handled;
    }

    private void InterpretKeyEvent(nint ev)
    {
        MacOSWindowInterop.SetFirstResponder(_nsWindow, _nsView);
        MacOSWindowInterop.InterpretKeyEvent(_nsView, ev);
        ImeLogger.Write($"InterpretKeyEvent view=0x{_nsView:x} window=0x{_nsWindow:x} imeHasMarked={_imeHasMarkedText} imeState={_imeState}");
    }

    private void SyncAppKitTextInputActivation()
    {
        if (_nsWindow == 0 || _nsView == 0)
        {
            return;
        }

        MacOSWindowInterop.SetFirstResponder(_nsWindow, AcceptsImeTextInput ? _nsView : 0);
    }

    private void DispatchTextInputFromEventCharacters(nint ev, ModifierKeys modifiers)
    {
        if (modifiers.HasFlag(ModifierKeys.Control) || modifiers.HasFlag(ModifierKeys.Meta))
        {
            return;
        }

        var text = MacOSInterop.GetEventCharacters(ev);
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        bool hasText = false;
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsControl(text[i]))
            {
                hasText = true;
                break;
            }
        }

        if (!hasText)
        {
            return;
        }

        var textArgs = new TextInputEventArgs(text);
        WindowInputRouter.TextInput(_window, textArgs);
        ImeLogger.Write($"Event characters emitted TextInput handled={textArgs.Handled} text='{Truncate(text)}'");
    }

    private void HandleKeyUp(nint ev)
    {
        int platformKey = MacOSInterop.GetEventKeyCode(ev);

        // A key the input method kept had no KeyDown, so it has no KeyUp either.
        if (!_raisedKeyDowns.Remove(platformKey, out var key))
        {
            ImeLogger.Write($"KeyUp suppressed keyCode=0x{platformKey:x} imeState={_imeState}");
            return;
        }

        var modifiers = GetModifierKeys(ev);
        var args = CreateKeyEventArgs(ev, key, platformKey, modifiers, maskForInputMethod: false);
        _window.RaisePreviewKeyUp(args);
        if (args.Handled)
        {
            return;
        }

        WindowInputRouter.KeyUp(_window, args);
        _window.ProcessAccessKeyUp(args);
    }

    internal void ImeSetMarkedText(string? text)
        => ImeSetMarkedText(text, new NSRange(NSNotFound, 0));

    internal void ImeSetMarkedText(string? text, NSRange replacementRange)
    {
        text ??= string.Empty;
        ImeLogger.Write($"setMarkedText len={text.Length} text='{Truncate(text)}' repl=({replacementRange.location},{replacementRange.length}) imeHasMarked(before)={_imeHasMarkedText} focused={_window.FocusManager.FocusedElement?.GetType().Name ?? "null"}");

        // Some IMEs clear preedit by calling setMarkedText("") instead of unmarkText.
        // Treat empty marked text as "composition ended".
        if (text.Length == 0)
        {
            ImeUnmarkText();
            return;
        }

        if (!_imeHasMarkedText)
        {
            // If the platform provides a replacement range, align our selection/caret so the IME composition
            // replaces the correct portion of the document.
            // (AppKit's NSRange is UTF-16 based, which matches .NET string indexing.)
            if (replacementRange.location != NSNotFound && _window.FocusManager.FocusedElement is ITextCompositionEditor markEditor)
            {
                int start = (int)replacementRange.location;
                int end = start + (int)replacementRange.length;
                markEditor.SetSelectionRangeForPlatform(start, end);
            }

            _imeHasMarkedText = true;
            _imeMarkedText = string.Empty;
            _imeState = ImeState.Preedit;

            var startArgs = new TextCompositionEventArgs();
            _window.RaisePreviewTextCompositionStart(startArgs);
            if (!startArgs.Handled)
            {
                if (_window.FocusManager.FocusedElement is ITextCompositionClient client)
                {
                    client.HandleTextCompositionStart(startArgs);
                }
            }
        }

        _imeMarkedText = text;
        _imeState = ImeState.Preedit;
        var updateArgs = new TextCompositionEventArgs(text);
        _window.RaisePreviewTextCompositionUpdate(updateArgs);
        if (!updateArgs.Handled)
        {
            if (_window.FocusManager.FocusedElement is ITextCompositionClient client)
            {
                client.HandleTextCompositionUpdate(updateArgs);
            }
        }

        if (_window.FocusManager.FocusedElement is ITextCompositionEditor editor)
        {
            ImeLogger.Write($"  editor composingStart={editor.CompositionStartIndex} composingLen={editor.CompositionLength} caret={editor.CaretPosition} textLen={editor.TextLength}");
            try
            {
                int textLen = editor.TextLength;
                int compStart = Math.Max(0, editor.CompositionStartIndex);
                int compLen = Math.Max(0, editor.CompositionLength);

                string compText = (compLen > 0 && compStart + compLen <= textLen)
                    ? editor.GetTextSubstring(compStart, compLen)
                    : string.Empty;

                int tailLen = Math.Min(32, textLen);
                string tail = tailLen > 0 ? editor.GetTextSubstring(textLen - tailLen, tailLen) : string.Empty;

                var (selStart, selEnd) = editor.SelectionRange;
                ImeLogger.Write($"    editor selection=({selStart},{selEnd}) compText='{Truncate(compText)}' tail='{Truncate(tail)}'");
            }
            catch
            {
            }
        }
    }

    internal void ImeUnmarkText()
    {
        ImeLogger.Write($"unmarkText imeHasMarked(before)={_imeHasMarkedText} markedLen={_imeMarkedText.Length} focused={_window.FocusManager.FocusedElement?.GetType().Name ?? "null"}");
        if (!_imeHasMarkedText)
        {
            return;
        }

        // unmarkText means "accept the current preedit as committed text".
        // Use CommitTextCompositionInternal (which records undo) instead of
        // EndTextCompositionInternal (which removes the text and loses it).
        if (_window.FocusManager.FocusedElement is ITextCompositionEditor { IsComposing: true } unmarkEditor)
        {
            var endArgs = new TextCompositionEventArgs(_imeMarkedText);
            _window.RaisePreviewTextCompositionEnd(endArgs);
            if (!endArgs.Handled)
            {
                unmarkEditor.CommitActiveComposition();
            }
        }
        else
        {
            var endArgs = new TextCompositionEventArgs(_imeMarkedText);
            _window.RaisePreviewTextCompositionEnd(endArgs);
            if (!endArgs.Handled)
            {
                if (_window.FocusManager.FocusedElement is ITextCompositionClient client)
                {
                    client.HandleTextCompositionEnd(endArgs);
                }
            }
        }

        _imeHasMarkedText = false;
        _imeMarkedText = string.Empty;
        _imeState = ImeState.Ground;
    }

    internal void ImeInsertText(string? text)
        => ImeInsertText(text, new NSRange(NSNotFound, 0));

    internal void ImeInsertText(string? text, NSRange replacementRange)
    {
        text ??= string.Empty;
        ImeLogger.Write($"insertText len={text.Length} text='{Truncate(text)}' repl=({replacementRange.location},{replacementRange.length}) imeHasMarked={_imeHasMarkedText} focused={_window.FocusManager.FocusedElement?.GetType().Name ?? "null"}");
        if (text.Length == 0)
        {
            return;
        }

        // IME commit: AppKit typically calls insertText while we still have marked text (setMarkedText path).
        if (_imeHasMarkedText && _window.FocusManager.FocusedElement is ITextCompositionEditor insertEditor)
        {
            if (!string.Equals(text, _imeMarkedText, StringComparison.Ordinal))
            {
                ImeSetMarkedText(text);
            }

            var endArgs = new TextCompositionEventArgs(text);
            _window.RaisePreviewTextCompositionEnd(endArgs);
            if (!endArgs.Handled)
            {
                insertEditor.CommitActiveComposition();
            }

            _imeHasMarkedText = false;
            _imeMarkedText = string.Empty;
            _imeState = ImeState.Committed;
            ImeLogger.Write("  insertText handled as IME commit (no TextInput emitted).");
            return;
        }

        // A composition client that is not an editor (a terminal) shows the composition itself and takes the committed
        // text as text input, as on the other platforms; the composition still has to end, or it stays open.
        if (_imeHasMarkedText)
        {
            var endArgs = new TextCompositionEventArgs(text);
            _window.RaisePreviewTextCompositionEnd(endArgs);
            if (!endArgs.Handled && _window.FocusManager.FocusedElement is ITextCompositionClient endClient)
            {
                endClient.HandleTextCompositionEnd(endArgs);
            }

            _imeHasMarkedText = false;
            _imeMarkedText = string.Empty;
            _imeState = ImeState.Committed;
        }

        // The key's KeyDown has already run and was left unhandled (a handled key never reaches the input method),
        // so the text follows it as on the other platforms.
        EmitInsertedText(text, replacementRange);
    }

    private void EmitInsertedText(string text, NSRange replacementRange)
    {
        // If the platform provides a replacement range, align our selection/caret so the inserted text
        // replaces the intended portion of the document.
        if (replacementRange.location != NSNotFound && _window.FocusManager.FocusedElement is ITextCompositionEditor replaceEditor)
        {
            int start = (int)replacementRange.location;
            int end = start + (int)replacementRange.length;
            replaceEditor.SetSelectionRangeForPlatform(start, end);
        }

        // Filter out non-text control characters.
        bool hasPrintable = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (!char.IsControl(c) || c == '\n' || c == '\r' || c == '\t')
            {
                hasPrintable = true;
                break;
            }
        }

        if (!hasPrintable)
        {
            return;
        }

        var textArgs = new TextInputEventArgs(text);
        WindowInputRouter.TextInput(_window, textArgs);
        ImeLogger.Write($"  insertText emitted TextInput handled={textArgs.Handled}");
    }

    internal void ImeDoCommandBySelector(nint selector)
    {
        // During a composition this is the input method handing the key back, also after it committed: a Korean input
        // method commits on an arrow or Enter and then hands the key back. Outside one the KeyDown already ran.
        _forwardKeyToAppThisKeyDown = _isHandlingKeyDown;

        // If we are in preedit (setMarkedText path), commit the current composition so the editor
        // undo stack stays consistent, then reset IME state for key-up reporting.
        if (_imeHasMarkedText && _imeState == ImeState.Preedit)
        {
            if (_window.FocusManager.FocusedElement is ITextCompositionEditor { IsComposing: true } keyEditor)
            {
                keyEditor.CommitActiveComposition();
            }
            _imeHasMarkedText = false;
            _imeMarkedText = string.Empty;
            _imeState = ImeState.Ground;
        }
    }

    private static MouseButton MapOtherMouseButton(nint ev)
    {
        int n = MacOSInterop.GetEventButtonNumber(ev);
        return n switch
        {
            0 => MouseButton.Left,
            1 => MouseButton.Right,
            2 => MouseButton.Middle,
            3 => MouseButton.XButton1,
            4 => MouseButton.XButton2,
            _ => MouseButton.Middle
        };
    }

    private static ModifierKeys GetModifierKeys(nint ev)
    {
        // NSEventModifierFlags:
        // Shift (1<<17), Control (1<<18), Option/Alt (1<<19), Command (1<<20).
        ulong flags = MacOSInterop.GetEventModifierFlags(ev);
        var m = ModifierKeys.None;
        if ((flags & (1ul << 17)) != 0)
        {
            m |= ModifierKeys.Shift;
        }

        if ((flags & (1ul << 18)) != 0)
        {
            m |= ModifierKeys.Control;
        }

        if ((flags & (1ul << 19)) != 0)
        {
            m |= ModifierKeys.Alt;
        }

        if ((flags & (1ul << 20)) != 0)
        {
            m |= ModifierKeys.Meta;
        }

        return m;
    }

    private static Key MapKey(nint ev, int keyCode)
        => MacOSKeyMap.Resolve(keyCode, MacOSInterop.GetEventCharactersIgnoringModifiers(ev));

    /// <summary>
    /// Key event arguments carrying the event's layout texts. With <paramref name="maskForInputMethod"/>, a key that types
    /// text while a composing input method is selected is reported as <see cref="Key.None"/>: the input method takes it.
    /// </summary>
    private static KeyEventArgs CreateKeyEventArgs(nint ev, Key key, int keyCode, ModifierKeys modifiers, bool maskForInputMethod)
    {
        var (keySymbol, baseKeySymbol) = MacOSKeyboardLayout.Symbols(keyCode, MacOSInterop.GetEventModifierFlags(ev),
            MacOSInterop.GetEventCharacters(ev), MacOSInterop.GetEventCharactersIgnoringModifiers(ev));

        // Option is not masked: a Korean input method types Option+A as a plain a and starts no composition.
        bool typesText = keySymbol != null && !char.IsControl(keySymbol[0]);
        bool chord = (modifiers & (ModifierKeys.Control | ModifierKeys.Meta | ModifierKeys.Alt)) != 0;
        bool masked = maskForInputMethod && typesText && !chord && MacOSKeyboardLayout.IsComposingInputMethodSelected();
        return new KeyEventArgs(masked ? Key.None : key, keyCode, modifiers, isRepeat: false)
        {
            KeySymbol = keySymbol,
            BaseKeySymbol = baseKeySymbol,
        };
    }

    internal bool NeedsRender
    {
        get => Volatile.Read(ref _needsRender) != 0;
    }

    /// <summary>Whether what is drawn can be seen; a hidden or minimized window shows nothing.</summary>
    internal bool IsOnScreen => !_hidden && MacOSInterop.IsWindowVisible(_nsWindow);

    /// <summary>Whether something asked for a frame that can be seen; the request of any other window waits.</summary>
    internal bool HasFrameDue => NeedsRender && IsOnScreen;

    /// <summary>Has the loop draw the frame that waited while the window was off screen.</summary>
    internal void HandleOcclusionStateChanged()
    {
        // AppKit puts a window back without an event for the loop, for one when the application is unhidden.
        if (HasFrameDue)
        {
            _host.RequestRender();
        }
    }

    internal void RenderIfNeeded()
    {
        if (!NeedsRender)
        {
            return;
        }

        RenderNow();
    }

    internal void RenderNow()
    {
        if (_nsView == 0)
        {
            return;
        }

        // The render loop calls this directly, so the request is consumed here rather than only in
        // RenderIfNeeded. Left set, one invalidation would make every later pulse render this window.
        Interlocked.Exchange(ref _needsRender, 0);

        UpdateDpiIfNeeded();
        // If we're rendering right now, avoid scheduling another render from size-change invalidations.
        UpdateClientSizeIfNeeded(requestRender: false);
        UpdateMetalLayerDisplaySyncIfNeeded();
        UpdateMetalLayerPresentsWithTransactionIfNeeded();

        if (_metalLayer != 0)
        {
            // For CAMetalLayer-backed views, render from AppKit's display cycle (displayLayer:).
            // During live-resize, forcing a synchronous display can race with the resize transaction and reintroduce
            // "scaled cached frame" artifacts. Mark the view as needing display and let AppKit drive displayLayer:.
            if (MacOSWindowInterop.IsViewInLiveResize(_nsView))
            {
                // IMPORTANT: Mark the CAMetalLayer (not the NSView) so AppKit will call displayLayer:
                // on our layer delegate. Marking the view alone may not trigger displayLayer:.
                MacOSWindowInterop.SetLayerNeedsDisplay(_metalLayer);
            }
            else
            {
                // IMPORTANT: Force a synchronous layer display so input-driven invalidations are visible
                // immediately (mouse over/scroll/animations). Displaying the NSView does not reliably
                // invoke the CAMetalLayer delegate.
                _displayingOwnRender = true;
                try
                {
                    MacOSWindowInterop.DisplayLayerIfNeeded(_metalLayer);
                }
                finally
                {
                    _displayingOwnRender = false;
                }
            }
        }
    }

    private MacOSMetalSurface? _renderSurface;

    private MacOSMetalSurface CreateMetalSurface()
    {
        var clientSize = _window.ClientSize;
        int pixelWidth = (int)Math.Max(1, Math.Ceiling(clientSize.Width * _window.DpiScale));
        int pixelHeight = (int)Math.Max(1, Math.Ceiling(clientSize.Height * _window.DpiScale));
        var screen = MacOSWindowInterop.GetWindowScreen(_nsWindow);
        var surface = _renderSurface;
        if (surface == null || surface.View != _nsView || surface.MetalLayer != _metalLayer ||
            surface.Screen != screen || surface.PixelWidth != pixelWidth || surface.PixelHeight != pixelHeight ||
            surface.DpiScale != _window.DpiScale)
        {
            surface = _renderSurface = new MacOSMetalSurface(_nsView, _metalLayer, screen,
                pixelWidth, pixelHeight, _window.DpiScale);
        }

        return surface;
    }

    internal void RenderFromMetalLayerDisplay(nint layer)
    {
        if (_nsView == 0 || _metalLayer == 0 || layer != _metalLayer)
        {
            return;
        }

        UpdateMetalLayerDisplaySyncIfNeeded();
        UpdateMetalLayerPresentsWithTransactionIfNeeded();

        // AppKit asks for a display of its own accord when what the layer showed may be gone.
        if (!_displayingOwnRender)
        {
            _window.NotePresentedFrameLost();
        }

        // Avoid re-entrant displayLayer-triggered renders.
        if (Interlocked.Exchange(ref _reshapeRendering, 1) != 0)
        {
            return;
        }

        try
        {
            UpdateDpiIfNeeded();
            // Force layout to align with live-resize updates, but do not schedule another render. Outside
            // a live resize an unchanged size needs no layout, which would otherwise run every frame.
            UpdateClientSizeIfNeeded(forceLayout: MacOSWindowInterop.IsViewInLiveResize(_nsView), requestRender: false);
            _window.RenderFrame(CreateMetalSurface());
        }
        finally
        {
            Volatile.Write(ref _reshapeRendering, 0);
        }
    }

    private sealed class MacOSMetalSurface : IMacOSMetalWindowSurface
    {
        public nint Handle => MetalLayer;

        public int PixelWidth { get; }

        public int PixelHeight { get; }

        public double DpiScale { get; }

        // NSScreen* identifies the display on macOS. Both NativeHandle and IdLow carry the
        // pointer value so structural equality holds across copies; Core type stays platform-
        // neutral and the platform translation lives here.
        public PlatformDisplayIdentity DisplayIdentity =>
            Screen == 0 ? default : new PlatformDisplayIdentity((ulong)Screen, 0, Screen);

        public nint View { get; }

        public nint MetalLayer { get; }

        public nint Screen { get; }

        public MacOSMetalSurface(nint view, nint metalLayer, nint screen, int pixelWidth, int pixelHeight, double dpiScale)
        {
            View = view;
            MetalLayer = metalLayer;
            Screen = screen;
            PixelWidth = pixelWidth;
            PixelHeight = pixelHeight;
            DpiScale = dpiScale <= 0 ? 1.0 : dpiScale;
        }
    }
}
