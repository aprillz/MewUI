using System.Runtime.InteropServices;

using Aprillz.MewUI.Diagnostics;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Native;
using Aprillz.MewUI.Resources;

using NativeX11 = Aprillz.MewUI.Native.X11;

namespace Aprillz.MewUI.Platform.Linux.X11;

internal sealed class X11WindowBackend : IWindowBackend, IWindowSystemBackdropBackend
{
    private static readonly EnvDebugLogger ImeLogger = new("MEWUI_IME_DEBUG", "[X11][IME]");
    private static readonly EnvDebugLogger XI2Logger = new("MEWUI_XI2_DEBUG", "[X11][XI2]");

    private readonly X11PlatformHost _host;

    private bool _shown;
    // Withdrawn by Hide after the first show; the next PresentSurface maps it again.
    private bool _hidden;
    // False until the server reports an unmap: the first frame is drawn before the window is mapped.
    private bool _isUnmapped;
    // What the window manager last reported.
    private bool _isMinimized;
    private bool _disposed;
    private bool _cleanupDone;
    private bool _closedRaised;
    private nint _wmDeleteWindowAtom;
    private nint _wmProtocolsAtom;
    private nint _atomAtom;
    private nint _netWmWindowOpacityAtom;
    private nint _netWmStateAtom;
    private nint _netWmStateMaximizedHorzAtom;
    private nint _netWmStateMaximizedVertAtom;
    private nint _netWmStateHiddenAtom;
    private nint _netWmStateFullscreenAtom;
    private nint _cardinalAtom;
    private nint _motifWmHintsAtom;
    private nint _xdndAwareAtom;
    private nint _xdndEnterAtom;
    private nint _xdndPositionAtom;
    private nint _xdndStatusAtom;
    private nint _xdndLeaveAtom;
    private nint _xdndTypeListAtom;
    private nint _xdndActionCopyAtom;
    private nint _xdndActionMoveAtom;
    private nint _xdndActionLinkAtom;
    private nint _xdndDropAtom;
    private nint _xdndFinishedAtom;
    private nint _xdndSelectionAtom;

    private nint _xdndSelectionPropertyAtom;
    private nint _xdndSourceWindow;
    private readonly List<nint> _xdndOfferedTypes = new();
    private ulong _xdndVersion;
    private int _xdndLastRootX;
    private int _xdndLastRootY;
    private nint _xdndLastDropTime;
    private bool _xdndEnterDispatched;
    private DragDropEffects _xdndLastEffect;
    private X11DropDataObject? _xdndData;

    // Static so a key press allocates no closure for the layout-group lookup.
    private static readonly Func<nint, int, int, long> _keysymOfGroup =
        static (display, keycode, group) => NativeX11.XkbKeycodeToKeysym(display, (byte)keycode, group, 0).ToInt64();
    // Keycodes pressed and not yet released, so a press of one of them is a repeat.
    private readonly HashSet<uint> _pressedKeycodes = new();
    private nint _netWmNameAtom;
    private nint _netWmIconNameAtom;
    private nint _utf8StringAtom;
    private XSizeHintsFlags _startupPositionFlags;
    private (int x, int y) _startupPositionPx;
    private bool _allowDrop;
    // Stopwatch timestamp before which a repaint asked for by an invalidation waits.
    private long _nextRenderTimestamp;
    private bool _resizeRenderPending;
    // Ticks between those repaints, read again once the host says the window may stand on another output.
    private long _renderInterval;
    private int _renderIntervalVersion = -1;
    // Pending configure size is kept in pixels: DpiScale can change between event arrival and
    // ApplyPendingConfigure (compositor resizes windows on scale change), so DIP conversion is
    // only valid at apply time.
    private bool _hasPendingConfigure;
    private int _pendingConfigureWidthPx;
    private int _pendingConfigureHeightPx;
    private nint _netWmSyncRequestAtom;
    private nint _netWmSyncRequestCounterAtom;
    // EWMH frame-sync counter (_NET_WM_SYNC_REQUEST). 0 when the SYNC extension is unavailable.
    private nint _frameSyncCounter;
    private nint _colormap;
    private bool _hasPendingFrameSyncValue;
    private long _pendingFrameSyncValue;
    private X11GLVisualInfo? _glVisualInfo;

    private readonly ClickCountTracker _clickCountTracker = new();
    private readonly int[] _lastPressClickCounts = new int[5];
    private IconSource? _icon;
    private double _opacity = 1.0;
    private bool _allowsTransparency;
    private bool _enabled = true;
    private CursorType? _currentCursorType;
    private bool _transparentResizeCursorActive;
    // Title bar height (DIPs) the client area extends into; above zero the WM draws no decorations.
    private double _extendTitleBarHeight;
    // Where a press on the blank extended title bar landed (pixels), until it turns into a move or is released.
    private (int X, int Y)? _captionPress;
    // A touch on the blank extended title bar: its root point and the window origin when it began (pixels).
    private CaptionTouch? _captionTouch;
    // The last tap on the blank extended title bar, which a second tap close by in time and place makes a double tap.
    private (ulong Time, double RootX, double RootY)? _lastCaptionTap;

    private record struct CaptionTouch(int PointerId, double RootX, double RootY, int OriginX, int OriginY, bool Draggable, bool Moving, bool Toggled);
    private IX11InputMethod? _inputMethod;

    // XInput2 scroll handling. _xi2Opcode is the per-display extension opcode discovered
    // via XQueryExtension and used to filter GenericEvent cookies. Each scroll axis the
    // driver advertises is tracked separately so we can compute (newValue - lastValue)
    // valuator deltas correctly per device.
    private bool _xi2Enabled;
    private int _xi2Opcode;
    private readonly Dictionary<(int deviceId, int valuator), XI2ScrollAxis> _scrollAxes = new();
    // True when at least one master pointer has a scroll axis cached - only then is XI_Motion
    // guaranteed to deliver high-res scroll, so only then should legacy core wheel be suppressed.
    private bool _xi2MasterHasScrollAxis;
    // Touch IDs of the sequences in progress on this window. XInput2 has no cancel, so the backend cancels them.
    private List<int>? _activeTouches;

    private bool HasActiveTouches => TouchInputGate.IsSupported && _activeTouches != null && _activeTouches.Count > 0;

    private sealed class XI2ScrollAxis
    {
        public int ScrollType;          // XI2.XIScrollTypeVertical / Horizontal
        public double Increment;        // valuator units per notch (XIScrollClassInfo.increment)
        public double LastValue;        // previous raw valuator value
        public bool HasLastValue;
    }

    internal bool NeedsRender { get; private set; }

    /// <summary>
    /// Whether what is drawn can be seen. Taken from the reported state, not the requested one: a window manager may
    /// ignore a request to minimize.
    /// </summary>
    internal bool IsOnScreen
    {
        get
        {
            // The window manager may wait for a frame of a minimized window, and gives up pacing its resizes without one.
            return !_hidden && !_isUnmapped && (!_isMinimized || _hasPendingFrameSyncValue);
        }
    }

    /// <summary>Whether something asked for a frame that can be seen; the request of any other window waits.</summary>
    internal bool HasFrameDue => NeedsRender && IsOnScreen;

    public nint Handle { get; private set; }

    public nint Display { get; private set; }

    internal X11WindowBackend(X11PlatformHost host, Window window)
    {
        _host = host;
        Window = window;
        window.PlatformReportsLostFrames = true;
    }

    internal Window Window { get; }

    public void SetResizable(bool resizable)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        ApplyResizeMode();
    }

    public void CreateSurface()
    {
        if (Handle != 0)
        {
            return;
        }

        CreateWindow();

        // Touch never hovers, so a touch-only window would otherwise keep the server's default cursor.
        Window.UpdateCursorForElement(Window.MouseOverElement);
    }

    public void PresentSurface()
    {
        if (_shown)
        {
            if (_hidden)
            {
                _hidden = false;
                _isMinimized = false;
                MapSurface(firstShow: false);
            }
            return;
        }

        SetClientSize(Window.Width, Window.Height);

        ApplyResolvedStartupPosition();

        _shown = true;
        MapSurface(firstShow: true);
    }

    private void MapSurface(bool firstShow)
    {
        if (Window.Kind is Controls.WindowKind.Overlay or Controls.WindowKind.Popup)
        {
            // Paint BEFORE mapping: a mapped-but-unpainted surface is composited as-is until the first
            // damage arrives (visible as a flash, especially under remoted compositors). GL renders to
            // an unmapped window fine, so produce the first frame up front.
            RenderNow();

            // Override-redirect surface: raise above everything (the WM does not stack it) and never take
            // focus/activation (it must not steal capture/focus from the owner). Already placed above by
            // ApplyResolvedStartupPosition, so the managed post-map placement path below does not apply.
            NativeX11.XMapWindow(Display, Handle);
            NativeX11.XRaiseWindow(Display, Handle);
            NativeX11.XFlush(Display);
            return;
        }

        // Normal top-level at Normal state: paint before mapping so the first composited frame is the
        // laid-out, Loaded-updated content, not a map-then-paint flash (same principle as popups above).
        // State-changed windows are resized by the WM after mapping, so a pre-map paint would be at the
        // wrong size; let the render loop repaint those.
        if (Window.WindowState == Controls.WindowState.Normal)
        {
            RenderNow();
        }

        if (!Window.ShowActivated)
        {
            // EWMH: a _NET_WM_USER_TIME of 0 asks the window manager not to focus the window when it maps.
            unsafe
            {
                nint userTime = 0;
                var userTimeAtom = NativeX11.XInternAtom(Display, "_NET_WM_USER_TIME", false);
                NativeX11.XChangeProperty(Display, Handle, userTimeAtom, _cardinalAtom, 32, 0 /* PropModeReplace */, (nint)(&userTime), 1);
            }
        }

        if (!firstShow)
        {
            // The window manager places a withdrawn window anew when it maps again, unless it is told the
            // position is the user's. It reads the position from the window itself, where it left it.
            _startupPositionFlags = XSizeHintsFlags.USPosition;
            var hints = BuildNormalHints();
            NativeX11.XSetWMNormalHints(Display, Handle, ref hints);
        }

        NativeX11.XMapWindow(Display, Handle);

        NativeX11.XFlush(Display);
        if (firstShow)
        {
            ApplyResolvedStartupPosition();
        }
        if (Window.WindowState != Controls.WindowState.Normal)
        {
            SetWindowState(Window.WindowState);
        }

        // Some IM modules don't start preedit until the IC is focused.
        // Relying solely on FocusIn can miss cases where focus is already on the window when mapped.
        if (Window.ShowActivated)
        {
            SetWindowActive(true);
            _inputMethod?.OnFocusIn();
        }
    }

    public void Hide()
    {
        if (TouchInputGate.IsSupported)
        {
            CancelActiveTouches();
        }

        if (Display != 0 && Handle != 0)
        {
            _hidden = true;
            // Withdrawing, unlike a plain unmap, also takes down an iconified window, which is already unmapped.
            NativeX11.XWithdrawWindow(Display, Handle, NativeX11.XDefaultScreen(Display));
            NativeX11.XFlush(Display);
        }
    }

    public void BeginDragMove()
        => BeginWmMoveResize(8); // _NET_WM_MOVERESIZE_MOVE

    public void BeginDragResize(Controls.ResizeEdge edge)
    {
        int direction = edge switch
        {
            Controls.ResizeEdge.TopLeft => 0,
            Controls.ResizeEdge.Top => 1,
            Controls.ResizeEdge.TopRight => 2,
            Controls.ResizeEdge.Right => 3,
            Controls.ResizeEdge.BottomRight => 4,
            Controls.ResizeEdge.Bottom => 5,
            Controls.ResizeEdge.BottomLeft => 6,
            Controls.ResizeEdge.Left => 7,
            _ => 8,
        };
        BeginWmMoveResize(direction);
    }

    private void BeginWmMoveResize(int direction)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        // Release any grab, then send _NET_WM_MOVERESIZE to the window manager
        NativeX11.XUngrabPointer(Display, 0);

        var moveResize = NativeX11.XInternAtom(Display, "_NET_WM_MOVERESIZE", false);
        if (moveResize == 0)
        {
            return;
        }

        // Query pointer for current position
        NativeX11.XQueryPointer(Display, NativeX11.XRootWindow(Display, 0),
            out _, out _, out int rootX, out int rootY, out _, out _, out _);

        var xev = new XEvent();
        unsafe
        {
            xev.xclient.type = 33; // ClientMessage
            xev.xclient.window = Handle;
            xev.xclient.message_type = moveResize;
            xev.xclient.format = 32;
            xev.xclient.data[0] = rootX;
            xev.xclient.data[1] = rootY;
            xev.xclient.data[2] = direction;
            xev.xclient.data[3] = 1; // Button1
            xev.xclient.data[4] = 1; // source = normal app
        }
        NativeX11.XSendEvent(Display, NativeX11.XRootWindow(Display, 0),
            false, (nint)0x180000, ref xev);
        NativeX11.XFlush(Display);
    }

    public void SetWindowState(Controls.WindowState state)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        switch (state)
        {
            case Controls.WindowState.Minimized:
                NativeX11.XIconifyWindow(Display, Handle, 0);
                break;

            case Controls.WindowState.Maximized:
                SendNetWmState(false, "_NET_WM_STATE_FULLSCREEN");
                SendNetWmState(true, "_NET_WM_STATE_MAXIMIZED_HORZ", "_NET_WM_STATE_MAXIMIZED_VERT");
                break;

            case Controls.WindowState.Normal:
                SendNetWmState(false, "_NET_WM_STATE_FULLSCREEN");
                SendNetWmState(false, "_NET_WM_STATE_MAXIMIZED_HORZ", "_NET_WM_STATE_MAXIMIZED_VERT");
                NativeX11.XMapWindow(Display, Handle);
                break;

            case Controls.WindowState.FullScreen:
                // The WM removes decorations and covers the panels while fullscreen, independent of _MOTIF hints.
                SendNetWmState(true, "_NET_WM_STATE_FULLSCREEN");
                break;
        }
    }

    // Enabled MWM functions, WITHOUT the ALL bit (0x01) which inverts the meaning (listed = disabled).
    // 0x3E = RESIZE | MOVE | MINIMIZE | MAXIMIZE | CLOSE.
    private uint _motifFunctions = 0x3E;

    public void SetCanMinimize(bool value)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        if (value)
        {
            _motifFunctions |= 0x08; // MWM_FUNC_MINIMIZE
        }
        else
        {
            _motifFunctions &= ~0x08u;
        }

        ApplyMotifHints();
    }

    public void SetCanMaximize(bool value)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        if (value)
        {
            _motifFunctions |= 0x10; // MWM_FUNC_MAXIMIZE
        }
        else
        {
            _motifFunctions &= ~0x10u;
        }

        ApplyMotifHints();
    }

    public void SetCanClose(bool value)
    {
        if (value)
        {
            _motifFunctions |= 0x20; // MWM_FUNC_CLOSE
        }
        else
        {
            _motifFunctions &= ~0x20u;
        }

        if (Display != 0 && Handle != 0)
        {
            ApplyMotifHints();
        }
    }

    private void ApplyMotifHints()
    {
        var atom = NativeX11.XInternAtom(Display, "_MOTIF_WM_HINTS", false);
        if (atom == 0)
        {
            return;
        }

        // _MOTIF_WM_HINTS: flags, functions, decorations, input_mode, status
        const long MWM_HINTS_FUNCTIONS = 1 << 0;   // functions field meaningful
        const long MWM_HINTS_DECORATIONS = 1 << 1; // decorations field meaningful

        long flags;
        long decorations;
        if (_allowsTransparency || Window.Borderless || _extendTitleBarHeight > 0)
        {
            // Borderless: assert only decorations-off (re-asserted here since this is PropModeReplace). Don't
            // constrain FUNCTIONS - it is pointless without native buttons and can kill WM move/resize.
            flags = MWM_HINTS_DECORATIONS;
            decorations = 0;
        }
        else
        {
            // Decorated window: constrain the native chrome functions (CanMinimize/CanMaximize gate the WM's
            // minimize/maximize buttons) and keep WM decorations.
            flags = MWM_HINTS_FUNCTIONS;
            decorations = 1;
        }

        unsafe
        {
            long* hints = stackalloc long[5] { flags, _motifFunctions, decorations, 0, 0 };
            NativeX11.XChangeProperty(Display, Handle, atom, atom,
                32, 0 /* PropModeReplace */, (nint)hints, 5);
        }
    }

    public void SetExtendClientAreaToTitleBar(double titleBarHeight)
    {
        _extendTitleBarHeight = titleBarHeight;
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        ApplyMotifHints();
        NativeX11.XFlush(Display);
    }

    public void SetBorderless(bool value)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        // Borderless is read from Window.Borderless inside ApplyMotifHints; reassert the decoration hint.
        ApplyMotifHints();
    }

    public void SetTopmost(bool value)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        SendNetWmState(value, "_NET_WM_STATE_ABOVE");
    }

    public void SetShowInTaskbar(bool value)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        SendNetWmState(!value, "_NET_WM_STATE_SKIP_TASKBAR");
    }

    private void SendNetWmState(bool add, params string[] atoms)
    {
        var netWmState = NativeX11.XInternAtom(Display, "_NET_WM_STATE", false);
        if (netWmState == 0)
        {
            return;
        }

        // A message carries two properties, and some WMs (xfwm4) ignore a maximize whose horizontal and vertical
        // halves arrive in separate messages.
        for (int index = 0; index < atoms.Length; index += 2)
        {
            var first = NativeX11.XInternAtom(Display, atoms[index], false);
            var second = index + 1 < atoms.Length ? NativeX11.XInternAtom(Display, atoms[index + 1], false) : 0;
            if (first == 0 && second == 0)
            {
                continue;
            }

            var xev = new XEvent();
            unsafe
            {
                xev.xclient.type = 33; // ClientMessage
                xev.xclient.window = Handle;
                xev.xclient.message_type = netWmState;
                xev.xclient.format = 32;
                xev.xclient.data[0] = add ? 1 : 0; // _NET_WM_STATE_ADD=1, _NET_WM_STATE_REMOVE=0
                xev.xclient.data[1] = first;
                xev.xclient.data[2] = second;
                xev.xclient.data[3] = 1; // source = normal application
            }
            NativeX11.XSendEvent(Display, NativeX11.XRootWindow(Display, 0),
                false, (nint)0x180000 /* SubstructureRedirect | SubstructureNotify */, ref xev);
        }
        NativeX11.XFlush(Display);
    }

    public void Close()
    {
        // Cleanup immediately to avoid X errors from late render/layout passes
        // that may query window attributes after the server has destroyed the window.
        var handle = Handle;
        if (Display == 0 || handle == 0)
        {
            return;
        }

        if (!Window.RequestClose())
        {
            return;
        }

        RaiseClosedOnce();
        Cleanup(handle, destroyWindow: true);
    }

    public void Invalidate(bool erase)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        // Coalesce invalidations; render will be performed by the platform host loop.
        NeedsRender = true;
        _host.RequestWake();
    }

    public unsafe void SetTitle(string title)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        title ??= string.Empty;
        if (_netWmNameAtom == 0)
        {
            _netWmNameAtom = NativeX11.XInternAtom(Display, "_NET_WM_NAME", false);
            _netWmIconNameAtom = NativeX11.XInternAtom(Display, "_NET_WM_ICON_NAME", false);
            _utf8StringAtom = NativeX11.XInternAtom(Display, "UTF8_STRING", false);
        }

        // Window managers read the UTF-8 names first; the legacy names are for those that do not.
        const int STACK_TITLE_BYTES = 256;
        int byteCount = System.Text.Encoding.UTF8.GetByteCount(title);
        byte[]? rented = null;
        Span<byte> utf8 = byteCount <= STACK_TITLE_BYTES
            ? stackalloc byte[STACK_TITLE_BYTES]
            : rented = System.Buffers.ArrayPool<byte>.Shared.Rent(byteCount);
        try
        {
            int length = System.Text.Encoding.UTF8.GetBytes(title, utf8);
            fixed (byte* data = utf8)
            {
                NativeX11.XChangeProperty(Display, Handle, _netWmNameAtom, _utf8StringAtom, 8, 0, (nint)data, length);
                NativeX11.XChangeProperty(Display, Handle, _netWmIconNameAtom, _utf8StringAtom, 8, 0, (nint)data, length);
            }
        }
        finally
        {
            if (rented != null)
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(rented);
            }
        }

        NativeX11.Xutf8SetWMProperties(Display, Handle, title, title, 0, 0, 0, 0, 0);
        NativeX11.XFlush(Display);
    }

    public void SetIcon(IconSource? icon)
    {
        _icon = icon;
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        ApplyIcon();
    }

    public void SetClientSize(double widthDip, double heightDip)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        // Record the request optimistically (the async ConfigureNotify confirms the applied size),
        // then refresh WM_NORMAL_HINTS before resizing: a non-resizable window pins
        // PMinSize == PMaxSize to the current size, and the stale pin would make the WM reject a
        // content-driven fit resize.
        Window.SetClientSizeDip(widthDip, heightDip);
        ApplyResizeMode();

        double dpiScale = Window.DpiScale <= 0 ? 1.0 : Window.DpiScale;
        uint widthPx = (uint)Math.Max(1, (int)Math.Round(widthDip * dpiScale));
        uint heightPx = (uint)Math.Max(1, (int)Math.Round(heightDip * dpiScale));

        NativeX11.XResizeWindow(Display, Handle, widthPx, heightPx);
        NativeX11.XFlush(Display);
    }

    public Point GetPosition()
    {
        if (Display == 0 || Handle == 0)
        {
            return default;
        }

        double dpiScale = Window.DpiScale <= 0 ? 1.0 : Window.DpiScale;
        int screen = NativeX11.XDefaultScreen(Display);
        nint root = NativeX11.XRootWindow(Display, screen);

        // Translate window origin (0,0) to root coordinates.
        NativeX11.XTranslateCoordinates(Display, Handle, root, 0, 0, out int rx, out int ry, out _);
        return new Point(rx / dpiScale, ry / dpiScale);
    }

    public void SetPosition(double leftDip, double topDip)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        double dpiScale = Window.DpiScale <= 0 ? 1.0 : Window.DpiScale;
        int x = (int)Math.Round(leftDip * dpiScale);
        int y = (int)Math.Round(topDip * dpiScale);

        NativeX11.XMoveWindow(Display, Handle, x, y);
        NativeX11.XFlush(Display);
    }

    public void SetPositionPx(int leftPx, int topPx)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        // X11 window coordinates are already device pixels, so this is the unscaled form of SetPosition.
        NativeX11.XMoveWindow(Display, Handle, leftPx, topPx);
        NativeX11.XFlush(Display);
    }

    public void CaptureMouse()
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        // A touch sequence already follows its window everywhere. A grab would instead turn every touch
        // that starts meanwhile into a made-up pointer delivered to the grab.
        if (HasActiveTouches)
        {
            return;
        }

        // owner_events=true keeps normal in-window delivery; the grab only redirects motion/release/press
        // that would otherwise leave the window, so drags keep flowing through HandleMotion/HandleButton.
        // ButtonPressMask makes outside presses arrive here too (SetCapture parity), which the popup
        // dismiss watch relies on to light-dismiss on an outside click.
        const long ButtonPressMask = 1L << 2;
        const long ButtonMotionMask = 1L << 13;
        const int GrabModeAsync = 1;
        uint grabMask = (uint)(ButtonPressMask | (long)(X11EventMask.ButtonReleaseMask | X11EventMask.PointerMotionMask) | ButtonMotionMask);
        _ = NativeX11.XGrabPointer(
            Display, Handle,
            ownerEvents: true,
            grabMask,
            GrabModeAsync, GrabModeAsync,
            confineTo: 0,
            cursor: 0,
            time: 0); // CurrentTime
        NativeX11.XFlush(Display);
    }

    public void ReleaseMouseCapture()
    {
        if (Display == 0)
        {
            return;
        }

        NativeX11.XUngrabPointer(Display, 0); // CurrentTime
        NativeX11.XFlush(Display);
    }

    public Point ClientToScreen(Point clientPointDip)
    {
        if (Display == 0 || Handle == 0)
        {
            throw new InvalidOperationException("Window is not initialized.");
        }

        int screen = NativeX11.XDefaultScreen(Display);
        nint root = NativeX11.XRootWindow(Display, screen);

        int x = (int)Math.Round(clientPointDip.X * Window.DpiScale);
        int y = (int)Math.Round(clientPointDip.Y * Window.DpiScale);

        NativeX11.XTranslateCoordinates(Display, Handle, root, x, y, out int rx, out int ry, out _);
        return new Point(rx, ry);
    }

    public Point ScreenToClient(Point screenPointPx)
    {
        if (Display == 0 || Handle == 0)
        {
            throw new InvalidOperationException("Window is not initialized.");
        }

        int screen = NativeX11.XDefaultScreen(Display);
        nint root = NativeX11.XRootWindow(Display, screen);

        int x = (int)Math.Round(screenPointPx.X);
        int y = (int)Math.Round(screenPointPx.Y);

        NativeX11.XTranslateCoordinates(Display, root, Handle, x, y, out int cx, out int cy, out _);
        return new Point(cx / Window.DpiScale, cy / Window.DpiScale);
    }

    private void CreateWindow()
    {
        if (Aprillz.MewUI.Automation.AutomationGate.IsSupported)
        {
            Automation.AtSpiServer.Start();
        }

        Display = _host.Display;
        if (Display == 0)
        {
            throw new InvalidOperationException("X11 display not initialized.");
        }

        _allowsTransparency = Window.AllowsTransparency;

        int screen = NativeX11.XDefaultScreen(Display);
        nint root = NativeX11.XRootWindow(Display, screen);

        uint dpi = _host.GetDpiForWindow(0);
        Window.SetDpi(dpi);
        double dpiScale = Window.DpiScale;
        var initialClientSize = GetInitialClientSize();

        uint width = (uint)Math.Max(1, (int)Math.Round(initialClientSize.Width * dpiScale));
        uint height = (uint)Math.Max(1, (int)Math.Round(initialClientSize.Height * dpiScale));

        int x = 0;
        int y = 0;
        if (Window.StartupLocation == WindowStartupLocation.CenterScreen &&
            NativeX11.XGetWindowAttributes(Display, root, out var rootAttrs) != 0)
        {
            x = Math.Max(0, (rootAttrs.width - (int)width) / 2);
            y = Math.Max(0, (rootAttrs.height - (int)height) / 2);
        }

        // The GL-compatible visual is chosen by the registered rendering backend (GLX today, EGL
        // later) so this platform/windowing layer carries no GL-API calls. See IX11GLVisualChooser
        // / X11GLVisualChooserRegistry. The window itself (colormap + XCreateWindow below) is pure
        // X11 and uses only the returned neutral visual data.
        var visualChooser = X11GLVisualChooserRegistry.Current
            ?? throw new InvalidOperationException(
                "No X11 GL visual chooser registered. Register a rendering backend (e.g. MewVGX11Backend.Register()) before creating windows.");

        if (!visualChooser.TryChooseVisual(Display, screen, _allowsTransparency, out X11GLVisualInfo chosen))
        {
            throw new InvalidOperationException("X11 GL visual chooser failed to select a suitable visual.");
        }

        _glVisualInfo = chosen;

        const int AllocNone = 0;
        const ulong CWBackPixel = 1UL << 1;
        const ulong CWBorderPixel = 1UL << 3;
        const ulong CWBitGravity = 1UL << 4;
        const ulong CWEventMask = 1UL << 11;
        const ulong CWColormap = 1UL << 13;
        const int NorthWestGravity = 1;

        long windowEventMask =
            X11EventMask.ExposureMask | X11EventMask.StructureNotifyMask |
            X11EventMask.KeyPressMask | X11EventMask.KeyReleaseMask |
            X11EventMask.ButtonPressMask | X11EventMask.ButtonReleaseMask |
            X11EventMask.EnterWindowMask | X11EventMask.LeaveWindowMask |
            X11EventMask.PointerMotionMask | X11EventMask.FocusChangeMask |
            X11EventMask.PropertyChangeMask;

        _colormap = NativeX11.XCreateColormap(Display, root, chosen.Visual, AllocNone);
        if (_colormap == 0)
        {
            throw new InvalidOperationException("XCreateColormap failed.");
        }

        var attrs = new XSetWindowAttributes
        {
            colormap = _colormap,
            event_mask = (nint)windowEventMask,
            // A window whose visual depth differs from its parent's needs an explicit border
            // pixel, otherwise XCreateWindow fails with BadMatch.
            border_pixel = 0,
            // Preserve existing content on resize. The default (ForgetGravity) makes the server
            // clear the WHOLE window to the background on every resize step, which flickers;
            // with NorthWest gravity only newly grown regions receive the background fill.
            bit_gravity = NorthWestGravity,
        };

        ulong valueMask = CWEventMask | CWColormap | CWBorderPixel | CWBackPixel | CWBitGravity;
        if (_allowsTransparency)
        {
            attrs.background_pixel = 0;
        }
        else
        {
            // Seed the background with the color the window clears to on paint, so resize-grown
            // regions and the pre-first-frame window show background instead of black (XWayland
            // zero-fills fresh buffers). Safe now that opaque windows get a 24-bit visual; the
            // earlier "white flash" came from packing an alpha-less pixel into an ARGB visual.
            attrs.background_pixel = PackVisualPixel(Window.EffectiveOpaqueBackground, chosen.RedMask, chosen.GreenMask, chosen.BlueMask);
        }

        // Overlay/popup surfaces: override-redirect = WM-unmanaged (no decoration/focus/taskbar),
        // app-raised - the same idiom toolkit menus use. Overlay click-through during a drag is covered
        // by the pointer grab + the router skipping those windows; popups still receive input normally.
        const ulong CWOverrideRedirect = 1UL << 9;
        if (Window.Kind is Controls.WindowKind.Overlay or Controls.WindowKind.Popup)
        {
            attrs.override_redirect = 1;
            valueMask |= CWOverrideRedirect;
        }

        Handle = NativeX11.XCreateWindow(
            Display,
            root,
            x, y,
            width, height,
            0,
            chosen.Depth,
            1, // InputOutput
            chosen.Visual,
            valueMask,
            ref attrs);

        if (Handle == 0)
        {
            NativeX11.XFreeColormap(Display, _colormap);
            _colormap = 0;
            throw new InvalidOperationException("XCreateWindow failed.");
        }

        DiagLog.Write($"X11 window created: display=0x{Display.ToInt64():X} window=0x{Handle.ToInt64():X} {width}x{height}");

        _host.RegisterWindow(Handle, this);
        Window.AttachBackend(this);
        Window.SetClientSizeDip(initialClientSize.Width, initialClientSize.Height);

        SetTitle(Window.Title);
        ApplyIcon();
        ApplyClassHint();

        // WM_DELETE_WINDOW
        _wmProtocolsAtom = NativeX11.XInternAtom(Display, "WM_PROTOCOLS", false);
        _wmDeleteWindowAtom = NativeX11.XInternAtom(Display, "WM_DELETE_WINDOW", false);
        _atomAtom = NativeX11.XInternAtom(Display, "ATOM", false);
        _netWmWindowOpacityAtom = NativeX11.XInternAtom(Display, "_NET_WM_WINDOW_OPACITY", true);
        _netWmStateAtom = NativeX11.XInternAtom(Display, "_NET_WM_STATE", false);
        _netWmStateMaximizedHorzAtom = NativeX11.XInternAtom(Display, "_NET_WM_STATE_MAXIMIZED_HORZ", false);
        _netWmStateMaximizedVertAtom = NativeX11.XInternAtom(Display, "_NET_WM_STATE_MAXIMIZED_VERT", false);
        _netWmStateHiddenAtom = NativeX11.XInternAtom(Display, "_NET_WM_STATE_HIDDEN", false);
        _netWmStateFullscreenAtom = NativeX11.XInternAtom(Display, "_NET_WM_STATE_FULLSCREEN", false);
        _cardinalAtom = NativeX11.XInternAtom(Display, "CARDINAL", false);
        _motifWmHintsAtom = NativeX11.XInternAtom(Display, "_MOTIF_WM_HINTS", false);
        _xdndAwareAtom = NativeX11.XInternAtom(Display, "XdndAware", false);
        _xdndEnterAtom = NativeX11.XInternAtom(Display, "XdndEnter", false);
        _xdndPositionAtom = NativeX11.XInternAtom(Display, "XdndPosition", false);
        _xdndStatusAtom = NativeX11.XInternAtom(Display, "XdndStatus", false);
        _xdndLeaveAtom = NativeX11.XInternAtom(Display, "XdndLeave", false);
        _xdndTypeListAtom = NativeX11.XInternAtom(Display, "XdndTypeList", false);
        _xdndActionCopyAtom = NativeX11.XInternAtom(Display, "XdndActionCopy", false);
        _xdndActionMoveAtom = NativeX11.XInternAtom(Display, "XdndActionMove", false);
        _xdndActionLinkAtom = NativeX11.XInternAtom(Display, "XdndActionLink", false);
        _xdndDropAtom = NativeX11.XInternAtom(Display, "XdndDrop", false);
        _xdndFinishedAtom = NativeX11.XInternAtom(Display, "XdndFinished", false);
        _xdndSelectionAtom = NativeX11.XInternAtom(Display, "XdndSelection", false);
        _xdndSelectionPropertyAtom = NativeX11.XInternAtom(Display, "MEWUI_XDND_SELECTION", false);
        _netWmSyncRequestAtom = NativeX11.XInternAtom(Display, "_NET_WM_SYNC_REQUEST", false);
        _netWmSyncRequestCounterAtom = NativeX11.XInternAtom(Display, "_NET_WM_SYNC_REQUEST_COUNTER", false);
        InitializeFrameSync();
        if (_wmProtocolsAtom != 0 && _wmDeleteWindowAtom != 0)
        {
            if (_frameSyncCounter != 0)
            {
                Span<nint> protocols = [_wmDeleteWindowAtom, _netWmSyncRequestAtom];
                NativeX11.XSetWMProtocols(Display, Handle, ref protocols[0], protocols.Length);
            }
            else
            {
                NativeX11.XSetWMProtocols(Display, Handle, ref _wmDeleteWindowAtom, 1);
            }
        }

        ApplyXdndAware();

        // Apply transparency-related window hints after atoms are initialized.
        if (_allowsTransparency)
        {
            SetAllowsTransparency(_allowsTransparency);
        }

        ApplyOpacity();
        ApplyResizeMode();
        ApplyMotifHints();
        ApplyWindowTypeHints();

        _inputMethod = X11InputMethodFactory.Create(Display, Handle);
        if (_inputMethod is XimInputMethod xim && xim.TryGetFilterEvents(out var imeFilterEvents))
        {
            windowEventMask |= imeFilterEvents.ToInt64();
            NativeX11.XSelectInput(Display, Handle, (nint)windowEventMask);
            ImeLogger.Write($"XSelectInput updated with IME filter events: 0x{windowEventMask:X}");
        }
        if (_inputMethod != null)
        {
            _inputMethod.CommitText += OnImeCommitText;
            _inputMethod.PreeditChanged += OnImePreeditChanged;
        }

        TryInitializeXI2();

        NeedsRender = true;
    }

    // Packs an RGB color into a pixel value for the given TrueColor/DirectColor visual masks.
    private static ulong PackVisualPixel(Color color, ulong redMask, ulong greenMask, ulong blueMask)
    {
        return ScaleChannelToMask(color.R, redMask)
            | ScaleChannelToMask(color.G, greenMask)
            | ScaleChannelToMask(color.B, blueMask);
    }

    private static ulong ScaleChannelToMask(byte channel, ulong mask)
    {
        if (mask == 0) return 0;
        int shift = 0;
        while ((mask & 1UL) == 0) { mask >>= 1; shift++; }
        // mask is now the per-channel maximum (e.g. 0xFF for an 8-bit channel).
        return ((ulong)channel * mask / 255UL) << shift;
    }

    /// <summary>
    /// Initializes XInput2 for high-resolution scroll. Falls back silently when the
    /// extension is unavailable - legacy button 4–7 wheel events continue to work.
    /// </summary>
    private void TryInitializeXI2()
    {
        try
        {
            if (!NativeX11.XQueryExtension(Display, "XInputExtension", out int opcode, out _, out _))
                return;

            // Touch events reach only clients that announce 2.2; with touch off the request stays where it was.
            int major = 2, minor = TouchInputGate.IsSupported ? 2 : 1;
            if (XI2.XIQueryVersion(Display, ref major, ref minor) != 0)
                return;

            // Subscribe to XI_Motion only. Including XI_ButtonPress in the mask causes some
            // X servers to stop delivering core button events without reliably delivering XI
            // button events - we lose both. Core buttons 4-7 stay on the legacy path and are
            // suppressed in HandleButton when XI2 scroll axes are active to avoid doubling.
            const int evtypeBits = 8;
            int maskBytes = (XI2.XI_Motion / evtypeBits) + 1;

            unsafe
            {
                Span<byte> maskBuffer = stackalloc byte[maskBytes];
                maskBuffer.Clear();
                maskBuffer[XI2.XI_Motion / evtypeBits] |= 1 << (XI2.XI_Motion % evtypeBits);

                fixed (byte* maskPtr = maskBuffer)
                {
                    var maskInfo = new XIEventMask
                    {
                        deviceid = XI2.XIAllDevices,
                        mask_len = maskBytes,
                        mask = (nint)maskPtr,
                    };
                    if (XI2.XISelectEvents(Display, Handle, [maskInfo], 1) != 0)
                        return;
                }
            }

            bool touch = TouchInputGate.IsSupported && (major > 2 || minor >= 2) && TrySelectXI2Touch();

            CacheXI2ScrollAxes();
            _xi2Opcode = opcode;
            _xi2Enabled = true;
            XI2Logger.Write($"XInput2 enabled: opcode={opcode} version={major}.{minor} scrollAxes={_scrollAxes.Count} touch={touch}");
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    /// <summary>
    /// Selects touch sequences on master devices so a touch arrives as touch rather than as the pointer
    /// the server would make up from it.
    /// </summary>
    private unsafe bool TrySelectXI2Touch()
    {
        // A separate request from the motion mask: a server that refuses touch must not cost the scroll
        // selection. Begin, update and end are only accepted together, and on XIAllDevices every touch
        // would arrive twice (slave and master).
        const int evtypeBits = 8;
        const int maskBytes = (XI2.XI_TouchEnd / evtypeBits) + 1;
        byte* maskBuffer = stackalloc byte[maskBytes];
        new Span<byte>(maskBuffer, maskBytes).Clear();
        maskBuffer[XI2.XI_TouchBegin / evtypeBits] |= (byte)(1 << (XI2.XI_TouchBegin % evtypeBits));
        maskBuffer[XI2.XI_TouchUpdate / evtypeBits] |= (byte)(1 << (XI2.XI_TouchUpdate % evtypeBits));
        maskBuffer[XI2.XI_TouchEnd / evtypeBits] |= (byte)(1 << (XI2.XI_TouchEnd % evtypeBits));

        var maskInfo = new XIEventMask
        {
            deviceid = XI2.XIAllMasterDevices,
            mask_len = maskBytes,
            mask = (nint)maskBuffer,
        };
        return XI2.XISelectEvents(Display, Handle, [maskInfo], 1) == 0;
    }

    /// <summary>
    /// Walks <c>XIQueryDevice(XIAllDevices)</c> and records every scroll axis advertised
    /// by attached devices. The cache is keyed by (deviceId, valuatorNumber) so
    /// <see cref="HandleXI2Motion"/> can look axes up directly from a valuator index.
    /// </summary>
    private void CacheXI2ScrollAxes()
    {
        _scrollAxes.Clear();
        _xi2MasterHasScrollAxis = false;

        nint devicesPtr = XI2.XIQueryDevice(Display, XI2.XIAllDevices, out int deviceCount);
        if (devicesPtr == 0 || deviceCount <= 0)
            return;

        try
        {
            unsafe
            {
                int deviceInfoSize = Marshal.SizeOf<XIDeviceInfo>();
                for (int i = 0; i < deviceCount; i++)
                {
                    var device = Marshal.PtrToStructure<XIDeviceInfo>(devicesPtr + i * deviceInfoSize);
                    if (device.num_classes <= 0 || device.classes == 0)
                        continue;

                    // classes is XIAnyClassInfo** - an array of pointers to per-class headers.
                    nint* classPtrs = (nint*)device.classes;
                    for (int c = 0; c < device.num_classes; c++)
                    {
                        nint classPtr = classPtrs[c];
                        if (classPtr == 0) continue;
                        if (Marshal.ReadInt32(classPtr) != XI2.XIScrollClass) continue;

                        var scrollInfo = Marshal.PtrToStructure<XIScrollClassInfo>(classPtr);
                        if (scrollInfo.increment == 0) continue;

                        _scrollAxes[(device.deviceid, scrollInfo.number)] = new XI2ScrollAxis
                        {
                            ScrollType = scrollInfo.scroll_type,
                            Increment = scrollInfo.increment,
                        };
                        if (device.use == XI2.XIMasterPointer)
                            _xi2MasterHasScrollAxis = true;
                    }
                }
            }
        }
        finally
        {
            XI2.XIFreeDeviceInfo(devicesPtr);
        }
    }

    // Caller (PlatformHost) has already fetched the cookie via XGetEventData and owns the
    // matching XFreeEventData - do not re-fetch or free here.
    private void HandleXI2GenericEvent(ref XEvent ev)
    {
        if (ev.xcookie.data == 0) return;
        if (ev.xcookie.evtype == XI2.XI_Motion)
            HandleXI2Motion(ev.xcookie.data);
        else if (TouchInputGate.IsSupported)
            HandleXI2Touch(ev.xcookie.evtype, ev.xcookie.data);
    }

    /// <summary>Routes one touch sample to the gesture layer.</summary>
    private void HandleXI2Touch(int evtype, nint dataPtr)
    {
        var dev = Marshal.PtrToStructure<XIDeviceEvent>(dataPtr);
        int pointerId = dev.detail;
        var pos = new Point(dev.event_x / Window.DpiScale, dev.event_y / Window.DpiScale);
        var screenPos = ClientToScreen(pos);
        long timestamp = _host.EventClock.ToTimestamp(dev.time);
        var modifiers = GetModifiers((uint)dev.mods.effective);

        if (HandleCaptionTouch(evtype, pointerId, dev))
        {
            return;
        }

        switch (evtype)
        {
            case XI2.XI_TouchBegin:
                _activeTouches ??= new List<int>();
                if (!_activeTouches.Contains(pointerId))
                {
                    _activeTouches.Add(pointerId);
                }

                if (!Window.IsActive)
                {
                    SetWindowActive(true);
                }

                WindowInputRouter.PointerDown(Window, pointerId, PointerType.Touch, pos, screenPos, timestamp, modifiers);
                break;

            case XI2.XI_TouchUpdate:
                // An update for a sequence cancelled here (hide, modal disable) must not revive it.
                if (_activeTouches != null && _activeTouches.Contains(pointerId))
                {
                    WindowInputRouter.PointerMove(Window, pointerId, PointerType.Touch, pos, screenPos, timestamp, modifiers);
                }

                break;

            case XI2.XI_TouchEnd:
                if (_activeTouches != null && _activeTouches.Remove(pointerId))
                {
                    WindowInputRouter.PointerUp(Window, pointerId, PointerType.Touch, pos, screenPos, timestamp, modifiers);
                }

                break;
        }
    }

    /// <summary>
    /// Moves the window with a touch that began on the blank extended title bar, or toggles maximize on a double tap
    /// there; returns whether it took the event.
    /// </summary>
    private bool HandleCaptionTouch(int evtype, int pointerId, in XIDeviceEvent dev)
    {
        const ulong DOUBLE_TAP_MS = 500;
        double slop = 8 * Window.DpiScale;
        if (evtype == XI2.XI_TouchBegin)
        {
            var pos = new Point(dev.event_x / Window.DpiScale, dev.event_y / Window.DpiScale);
            if (_captionTouch != null || HasActiveTouches || _extendTitleBarHeight <= 0
                || Window.WindowState == Controls.WindowState.Minimized || !Window.IsExtendedTitleBarCaption(pos))
            {
                return false;
            }

            if (!Window.IsActive)
            {
                SetWindowActive(true);
            }

            bool doubleTap = _lastCaptionTap is (ulong tapTime, double tapX, double tapY)
                && (ulong)dev.time - tapTime <= DOUBLE_TAP_MS
                && Math.Abs(dev.root_x - tapX) <= slop && Math.Abs(dev.root_y - tapY) <= slop;
            _lastCaptionTap = null;
            if (doubleTap)
            {
                ToggleMaximizeFromCaption();
            }

            // The WM move loop follows the pointer, which a touch the client owns does not drive, so the window
            // follows the touch itself; without decorations its frame and client origin are the same point.
            _captionTouch = new CaptionTouch(pointerId, dev.root_x, dev.root_y,
                (int)Math.Round(dev.root_x - dev.event_x), (int)Math.Round(dev.root_y - dev.event_y),
                Draggable: !doubleTap && Window.WindowState == Controls.WindowState.Normal, Moving: false, Toggled: doubleTap);
            return true;
        }

        if (_captionTouch == null || _captionTouch.Value.PointerId != pointerId)
        {
            return false;
        }

        var touch = _captionTouch.Value;
        if (evtype == XI2.XI_TouchEnd)
        {
            _captionTouch = null;
            bool tap = !touch.Moving && Math.Abs(dev.root_x - touch.RootX) <= slop && Math.Abs(dev.root_y - touch.RootY) <= slop;
            // A tap that ended a double tap does not start the next one.
            if (tap && !touch.Toggled)
            {
                _lastCaptionTap = ((ulong)dev.time, dev.root_x, dev.root_y);
            }

            return true;
        }

        if (!touch.Draggable)
        {
            return true;
        }

        double deltaX = dev.root_x - touch.RootX;
        double deltaY = dev.root_y - touch.RootY;
        double threshold = 4 * Window.DpiScale;
        if (!touch.Moving && Math.Abs(deltaX) <= threshold && Math.Abs(deltaY) <= threshold)
        {
            return true;
        }

        _captionTouch = touch with { Moving = true };
        SetPositionPx(touch.OriginX + (int)Math.Round(deltaX), touch.OriginY + (int)Math.Round(deltaY));
        return true;
    }

    /// <summary>Maximizes a normal window and restores an enlarged one, as a double click on a native caption does.</summary>
    private void ToggleMaximizeFromCaption()
    {
        if (Window.WindowState == Controls.WindowState.Normal)
        {
            if (Window.CanMaximize && Window.WindowSize.IsResizable)
            {
                Window.WindowState = Controls.WindowState.Maximized;
            }
        }
        else
        {
            Window.WindowState = Controls.WindowState.Normal;
        }
    }

    private void CancelActiveTouches()
    {
        _captionTouch = null;
        if (_activeTouches == null || _activeTouches.Count == 0)
        {
            return;
        }

        var pointerIds = _activeTouches.ToArray();
        _activeTouches.Clear();
        foreach (int pointerId in pointerIds)
        {
            WindowInputRouter.PointerCancel(Window, pointerId);
        }
    }

    // XISelectEvents(XI_Motion) suppresses core MotionNotify on this window, so this handler
    // must drive mouse-over/move in addition to extracting scroll valuator deltas.
    private unsafe void HandleXI2Motion(nint dataPtr)
    {
        if (dataPtr == 0) return;

        var dev = Marshal.PtrToStructure<XIDeviceEvent>(dataPtr);

        // XIAllDevices delivers each physical motion twice - once via the slave
        // (deviceid==sourceid) and once via the master mirror. Skip slaves.
        if (dev.deviceid == dev.sourceid)
            return;

        // The pointer the server made up from a touch this window already receives as touch.
        if (HasActiveTouches && (dev.flags & XI2.XIPointerEmulated) != 0)
            return;

        var pos = new Point(dev.event_x / Window.DpiScale, dev.event_y / Window.DpiScale);
        // XI2 keeps pointer buttons separate from keyboard modifiers. Reading Button1Mask from
        // mods.effective made every XI_Motion look button-up, so controls that require a held
        // button (ScrollBar, Slider, selection drags) discarded their captured moves while D&D,
        // which consumes the move before MouseEventArgs is built, continued to work.
        bool leftDown = XI2.IsButtonDown(dev.buttons, 1);
        bool middleDown = XI2.IsButtonDown(dev.buttons, 2);
        bool rightDown = XI2.IsButtonDown(dev.buttons, 3);

        WindowInputRouter.MouseMove(Window, pos, ClientToScreen(pos), leftDown: leftDown, rightDown: rightDown, middleDown: middleDown, modifiers: GetModifiers((uint)dev.mods.effective));

        if (dev.valuators.mask_len <= 0 || dev.valuators.mask == 0 || dev.valuators.values == 0)
            return;

        double notchesY = 0;
        double notchesX = 0;
        byte* maskPtr = (byte*)dev.valuators.mask;
        double* valuesPtr = (double*)dev.valuators.values;
        int valueIndex = 0;

        int totalBits = dev.valuators.mask_len * 8;
        for (int v = 0; v < totalBits; v++)
        {
            bool set = (maskPtr[v / 8] & (1 << (v % 8))) != 0;
            if (!set) continue;

            double newValue = valuesPtr[valueIndex++];

            if (_scrollAxes.TryGetValue((dev.deviceid, v), out var axis))
            {
                if (!axis.HasLastValue)
                {
                    axis.LastValue = newValue;
                    axis.HasLastValue = true;
                    continue;
                }

                double deltaUnits = newValue - axis.LastValue;
                axis.LastValue = newValue;

                double notches = -deltaUnits / axis.Increment;

                if (axis.ScrollType == XI2.XIScrollTypeVertical)
                    notchesY += notches;
                else if (axis.ScrollType == XI2.XIScrollTypeHorizontal)
                    notchesX += notches;
            }
        }

        if (notchesY == 0 && notchesX == 0)
            return;

        WindowInputRouter.MouseWheel(
            Window, pos, ClientToScreen(pos),
            new Vector(notchesX, notchesY),
            leftDown, rightDown, middleDown, GetModifiers((uint)dev.mods.effective));
    }

    private void ApplyResolvedStartupPosition()
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        if (Window.StartupPositionPx is { } positionPx)
        {
            double scale = Window.DpiScale > 0 ? Window.DpiScale : 1.0;
            ApplyStartupPositionHints(new Point(positionPx.X / scale, positionPx.Y / scale), true);
            SetPositionPx(positionPx.X, positionPx.Y);
            return;
        }

        Point? targetPosition = Window.EffectiveStartupLocation switch
        {
            WindowStartupLocation.Manual => Window.ResolvedStartupPosition,
            WindowStartupLocation.CenterOwner => ResolveCenterOwnerStartupPosition(),
            WindowStartupLocation.CenterScreen => ResolveCenterScreenStartupPosition(),
            _ => null,
        };

        if (targetPosition is not { } position)
        {
            return;
        }

        bool userSpecified = Window.StartupLocation == WindowStartupLocation.Manual;
        ApplyStartupPositionHints(position, userSpecified);
        SetPosition(position.X, position.Y);
    }

    private Point? ResolveCenterScreenStartupPosition()
    {
        int screen = NativeX11.XDefaultScreen(Display);
        nint root = NativeX11.XRootWindow(Display, screen);
        if (NativeX11.XGetWindowAttributes(Display, root, out var rootAttrs) == 0)
        {
            return null;
        }

        double dpiScale = Window.DpiScale <= 0 ? 1.0 : Window.DpiScale;
        double left = Math.Max(0, (rootAttrs.width - Math.Round(Window.Width * dpiScale)) / 2.0) / dpiScale;
        double top = Math.Max(0, (rootAttrs.height - Math.Round(Window.Height * dpiScale)) / 2.0) / dpiScale;
        return new Point(left, top);
    }

    private Point? ResolveCenterOwnerStartupPosition()
    {
        if (Window.Owner is not { } owner || owner.Handle == 0)
        {
            return Window.ResolvedStartupPosition;
        }

        var ownerPosition = owner.Position;
        var ownerSize = owner.ClientSize;
        return new Point(
            ownerPosition.X + ((ownerSize.Width - Window.Width) * 0.5),
            ownerPosition.Y + ((ownerSize.Height - Window.Height) * 0.5));
    }

    private void ApplyStartupPositionHints(Point positionDip, bool userSpecified)
    {
        double dpiScale = Window.DpiScale <= 0 ? 1.0 : Window.DpiScale;
        _startupPositionPx = ((int)Math.Round(positionDip.X * dpiScale), (int)Math.Round(positionDip.Y * dpiScale));
        _startupPositionFlags = userSpecified ? XSizeHintsFlags.USPosition : XSizeHintsFlags.PPosition;
        var hints = BuildNormalHints();
        NativeX11.XSetWMNormalHints(Display, Handle, ref hints);
    }

    private Size GetInitialClientSize()
    {
        var windowSize = Window.WindowSize;
        var currentClientSize = Window.ClientSize;

        double width = double.IsNaN(windowSize.Width) ? Math.Max(1, currentClientSize.Width) : windowSize.Width;
        double height = double.IsNaN(windowSize.Height) ? Math.Max(1, currentClientSize.Height) : windowSize.Height;

        return new Size(Math.Max(1, width), Math.Max(1, height));
    }

    private unsafe void ApplyIcon()
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        var iconAtom = NativeX11.XInternAtom(Display, "_NET_WM_ICON", false);
        if (iconAtom == 0)
        {
            return;
        }

        if (_icon == null)
        {
            NativeX11.XDeleteProperty(Display, Handle, iconAtom);
            NativeX11.XFlush(Display);
            return;
        }

        var cardinalAtom = _cardinalAtom;
        if (cardinalAtom == 0)
        {
            return;
        }

        var dpiScale = Window.DpiScale <= 0 ? 1.0 : Window.DpiScale;
        int smallPx = Math.Max(16, (int)Math.Round(16 * dpiScale));
        int bigPx = Math.Max(32, (int)Math.Round(32 * dpiScale));

        // Xlib expects format-32 client data as one C long per element (8 bytes on LP64), so each
        // 32-bit CARDINAL rides in its own nint slot; nelements stays the logical 32-bit value count.
        var payload = new List<nint>(capacity: 16);
        AppendNetWmIconPayload(payload, _icon, smallPx);
        if (bigPx != smallPx)
        {
            AppendNetWmIconPayload(payload, _icon, bigPx);
        }

        if (payload.Count == 0)
        {
            NativeX11.XDeleteProperty(Display, Handle, iconAtom);
            NativeX11.XFlush(Display);
            return;
        }

        var data = payload.ToArray();
        fixed (nint* dataPtr = data)
        {
            NativeX11.XChangeProperty(
                display: Display,
                window: Handle,
                property: iconAtom,
                type: cardinalAtom,
                format: 32,
                mode: 0, // PropModeReplace
                data: (nint)dataPtr,
                nelements: data.Length);
        }

        NativeX11.XFlush(Display);
    }

    private void ApplyOpacity()
    {
        if (Display == 0 || Handle == 0 || _netWmWindowOpacityAtom == 0 || _cardinalAtom == 0)
        {
            return;
        }

        // X11 opacity is a 32-bit CARDINAL (0..0xFFFFFFFF). Requires a compositor to take effect.
        if (_opacity >= 0.999)
        {
            NativeX11.XDeleteProperty(Display, Handle, _netWmWindowOpacityAtom);
            NativeX11.XFlush(Display);
            return;
        }

        uint value32 = (uint)Math.Round(_opacity * uint.MaxValue);
        unsafe
        {
            nuint value = value32;
            NativeX11.XChangeProperty(
                display: Display,
                window: Handle,
                property: _netWmWindowOpacityAtom,
                type: _cardinalAtom,
                format: 32,
                mode: 0, // PropModeReplace
                data: (nint)(&value),
                nelements: 1);
        }

        NativeX11.XFlush(Display);
    }

    private void ApplyClassHint()
    {
        nint instanceName = Marshal.StringToCoTaskMemUTF8(LinuxApplicationIdentity.InstanceName);
        nint className = Marshal.StringToCoTaskMemUTF8(LinuxApplicationIdentity.Id);
        try
        {
            var hint = new XClassHint { res_name = instanceName, res_class = className };
            NativeX11.XSetClassHint(Display, Handle, ref hint);
        }
        finally
        {
            Marshal.FreeCoTaskMem(instanceName);
            Marshal.FreeCoTaskMem(className);
        }
    }

    private static void AppendNetWmIconPayload(List<nint> dst, IconSource icon, int desiredSizePx)
    {
        if (!icon.TryGetPixels(desiredSizePx, out var bmp))
        {
            return;
        }

        int w = Math.Max(1, bmp.WidthPx);
        int h = Math.Max(1, bmp.HeightPx);
        dst.Add(w);
        dst.Add(h);

        var pixels = bmp.Data;
        int idx = 0;
        int pixelCount = checked(w * h);
        for (int i = 0; i < pixelCount; i++)
        {
            byte b = pixels[idx++];
            byte g = pixels[idx++];
            byte r = pixels[idx++];
            byte a = pixels[idx++];
            dst.Add(unchecked((nint)(((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b)));
        }
    }

    private void ApplyResizeMode()
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        var hints = BuildNormalHints();
        NativeX11.XSetWMNormalHints(Display, Handle, ref hints);

        // Clamp the current window size if it violates the new constraints.
        if ((hints.flags & (XSizeHintsFlags.PMinSize | XSizeHintsFlags.PMaxSize)) != 0)
        {
            double dpiScale = Window.DpiScale > 0 ? Window.DpiScale : 1.0;
            int curW = (int)Math.Round(Window.Width * dpiScale);
            int curH = (int)Math.Round(Window.Height * dpiScale);
            int clampedW = curW;
            int clampedH = curH;

            if ((hints.flags & XSizeHintsFlags.PMinSize) != 0)
            {
                clampedW = Math.Max(clampedW, hints.min_width);
                clampedH = Math.Max(clampedH, hints.min_height);
            }
            if ((hints.flags & XSizeHintsFlags.PMaxSize) != 0)
            {
                clampedW = Math.Min(clampedW, hints.max_width);
                clampedH = Math.Min(clampedH, hints.max_height);
            }

            if (clampedW != curW || clampedH != curH)
            {
                NativeX11.XResizeWindow(Display, Handle, (uint)Math.Max(1, clampedW), (uint)Math.Max(1, clampedH));
            }
        }

        NativeX11.XFlush(Display);
    }

    /// <summary>
    /// The size limits of the current size mode plus the startup position asked for, if any. The window manager
    /// replaces WM_NORMAL_HINTS as a whole, so every writer builds it here and none drops the other's part.
    /// </summary>
    private XSizeHints BuildNormalHints()
    {
        var hints = new XSizeHints
        {
            flags = _startupPositionFlags,
            x = _startupPositionPx.x,
            y = _startupPositionPx.y,
        };

        if (!Window.WindowSize.IsResizable)
        {
            hints.flags |= XSizeHintsFlags.PMinSize | XSizeHintsFlags.PMaxSize;
            hints.min_width = (int)Math.Max(1, Math.Round(Window.Width * Window.DpiScale));
            hints.min_height = (int)Math.Max(1, Math.Round(Window.Height * Window.DpiScale));
            hints.max_width = hints.min_width;
            hints.max_height = hints.min_height;
        }
        else
        {
            double dpiScale = Window.DpiScale > 0 ? Window.DpiScale : 1.0;
            var ws = Window.WindowSize;
            double minW = ws.MinWidth;
            double minH = ws.MinHeight;
            double maxW = ws.MaxWidth;
            double maxH = ws.MaxHeight;

            if (minW > 0 || minH > 0)
            {
                hints.flags |= XSizeHintsFlags.PMinSize;
                hints.min_width = minW > 0 ? (int)Math.Ceiling(minW * dpiScale) : 1;
                hints.min_height = minH > 0 ? (int)Math.Ceiling(minH * dpiScale) : 1;
            }

            if (!double.IsPositiveInfinity(maxW) || !double.IsPositiveInfinity(maxH))
            {
                hints.flags |= XSizeHintsFlags.PMaxSize;
                hints.max_width = !double.IsPositiveInfinity(maxW) ? (int)Math.Ceiling(maxW * dpiScale) : 32767;
                hints.max_height = !double.IsPositiveInfinity(maxH) ? (int)Math.Ceiling(maxH * dpiScale) : 32767;
            }
        }

        return hints;
    }

    internal void PumpEventsOnce()
    {
        if (Display == 0)
        {
            return;
        }

        while (NativeX11.XPending(Display) != 0)
        {
            NativeX11.XNextEvent(Display, out var ev);
            ProcessEvent(ref ev);
        }
    }

    internal void ProcessEvent(ref XEvent ev)
    {
        if (Window.HasNativeMessageHandler)
        {
            unsafe
            {
                fixed (XEvent* p = &ev)
                {
                    var hookArgs = new X11NativeMessageEventArgs(ev.type, (nint)p);
                    if (Window.RaiseNativeMessage(hookArgs))
                    {
                        return;
                    }
                }
            }
        }

        const int Expose = 12;
        const int DestroyNotify = 17;
        const int UnmapNotify = 18;
        const int MapNotify = 19;
        const int ConfigureNotify = 22;
        const int ClientMessage = 33;
        const int KeyPress = 2;
        const int KeyRelease = 3;
        const int ButtonPress = 4;
        const int ButtonRelease = 5;
        const int MotionNotify = 6;
        const int EnterNotify = 7;
        const int LeaveNotify = 8;
        const int FocusIn = 9;
        const int FocusOut = 10;
        const int PropertyNotify = 28;

        if (!_enabled && (ev.type == KeyPress || ev.type == KeyRelease || ev.type == ButtonPress || ev.type == ButtonRelease
            || ev.type == MotionNotify || ev.type == EnterNotify || ev.type == LeaveNotify))
        {
            return;
        }

        if (_xi2Enabled && ev.type == X11EventType.GenericEvent && ev.xcookie.extension == _xi2Opcode)
        {
            // Modal disable: a disabled owner must ignore pointer input. XI2 motion bypasses the
            // core-event guard above, so drop it here too.
            if (_enabled)
            {
                HandleXI2GenericEvent(ref ev);
            }
            return;
        }

        switch (ev.type)
        {
            case Expose:
                // An exposed area lost what it showed, whatever the scene changed since.
                Window.NotePresentedFrameLost();

                // X11 can deliver multiple expose events; render once for the last in the batch.
                if (ev.xexpose.count == 0)
                {
                    NeedsRender = true;
                }

                break;

            case ConfigureNotify:
                var cfg = ev.xconfigure;
                int comparePxWidth;
                int comparePxHeight;
                if (_hasPendingConfigure)
                {
                    comparePxWidth = _pendingConfigureWidthPx;
                    comparePxHeight = _pendingConfigureHeightPx;
                }
                else
                {
                    var clientSize = Window.ClientSize;
                    comparePxWidth = (int)Math.Round(clientSize.Width * Window.DpiScale);
                    comparePxHeight = (int)Math.Round(clientSize.Height * Window.DpiScale);
                }

                if (cfg.width == comparePxWidth && cfg.height == comparePxHeight)
                {
                    break;
                }

                _pendingConfigureWidthPx = cfg.width;
                _pendingConfigureHeightPx = cfg.height;
                _hasPendingConfigure = true;
                NeedsRender = true;
                _resizeRenderPending = true;
                break;

            case ClientMessage:
                unsafe
                {
                    var client = ev.xclient;
                    if (_xdndEnterAtom != 0 && client.message_type == _xdndEnterAtom)
                    {
                        HandleXdndEnter(client);
                        break;
                    }

                    if (_xdndPositionAtom != 0 && client.message_type == _xdndPositionAtom)
                    {
                        HandleXdndPosition(client);
                        break;
                    }

                    if (_xdndDropAtom != 0 && client.message_type == _xdndDropAtom)
                    {
                        HandleXdndDrop(client);
                        break;
                    }

                    if (_xdndLeaveAtom != 0 && client.message_type == _xdndLeaveAtom)
                    {
                        HandleXdndLeave();
                        break;
                    }

                    if (_frameSyncCounter != 0 &&
                        _wmProtocolsAtom != 0 &&
                        client.message_type == _wmProtocolsAtom &&
                        client.format == 32 &&
                        (nint)client.data[0] == _netWmSyncRequestAtom)
                    {
                        // data[1] is the timestamp; data[2]/data[3] carry the value the WM waits
                        // for. Only the latest value matters: raising the counter to it also
                        // acknowledges earlier requests coalesced in the same event batch.
                        _pendingFrameSyncValue = ((long)client.data[3] << 32) | (uint)client.data[2];
                        _hasPendingFrameSyncValue = true;
                        // The counter is raised after the next frame; without a size change nothing
                        // else would schedule one, and the WM would wait on this window indefinitely.
                        NeedsRender = true;
                        break;
                    }

                    if (_wmProtocolsAtom != 0 &&
                        _wmDeleteWindowAtom != 0 &&
                        client.message_type == _wmProtocolsAtom &&
                        client.format == 32 &&
                        (nint)client.data[0] == _wmDeleteWindowAtom)
                    {
                        // Ask the window to close; it will destroy the X11 window.
                        // Cleanup happens on DestroyNotify.
                        Window.Close();
                    }
                }
                break;

            case UnmapNotify:
                _isUnmapped = true;
                break;

            case MapNotify:
                _isUnmapped = false;
                break;

            case DestroyNotify:
                // Ensure we unregister and release resources even if the window is destroyed externally.
                RaiseClosedOnce();
                Cleanup(ev.xdestroywindow.window, destroyWindow: false);
                break;

            case KeyPress:
            case KeyRelease:
                bool isKeyDown = ev.type == KeyPress;

                // With detectable auto-repeat a held key presses again without a release; input methods commit with keycode 0.
                bool isRepeat = false;
                if (ev.xkey.keycode != 0)
                {
                    if (isKeyDown)
                    {
                        isRepeat = !_pressedKeycodes.Add(ev.xkey.keycode);
                    }
                    else
                    {
                        _pressedKeycodes.Remove(ev.xkey.keycode);
                    }
                }

                var imeResult = _inputMethod?.ProcessKeyEvent(ref ev, isKeyDown)
                    ?? new X11ImeProcessResult(Handled: false, ForwardKeyToApp: true, CommittedText: null, IsKeyTranslation: true);

                if (isKeyDown)
                {
                    ImeLogger.Write($"[X11Key] im={_inputMethod?.GetType().Name ?? "null"} handled={imeResult.Handled} fwd={imeResult.ForwardKeyToApp} text='{imeResult.CommittedText ?? "(null)"}'");
                }

                KeyEventArgs? keyArgs = null;
                if (imeResult.ForwardKeyToApp)
                {
                    keyArgs = HandleKey(ev.xkey, isDown: isKeyDown, imeHandled: imeResult.Handled, isRepeat: isRepeat);
                }

                // Committed text follows KeyDown routing so a handled KeyDown can drop the key's own text;
                // text the input method composed is not the key's and is delivered regardless.
                if (isKeyDown && imeResult.CommittedText != null)
                {
                    bool suppressed = keyArgs?.Handled == true && imeResult.IsKeyTranslation;
                    if (suppressed)
                    {
                        ImeLogger.Write($"[X11Deliver] '{imeResult.CommittedText}' dropped by handled KeyDown");
                    }
                    else
                    {
                        DeliverCommittedText(imeResult.CommittedText);
                    }
                }
                UpdateImeCursorRect();
                break;

            case ButtonPress:
            case ButtonRelease:
                // Core events carry no emulation mark, so while a touch is down any core pointer event may
                // be the server's copy of it.
                if (HasActiveTouches)
                {
                    break;
                }

                HandleButton(ev.xbutton, isDown: ev.type == ButtonPress);
                if (ev.type == ButtonRelease)
                {
                    UpdateImeCursorRect();
                }

                break;

            case MotionNotify:
                if (HasActiveTouches)
                {
                    break;
                }

                HandleMotion(ev.xmotion);
                break;

            case LeaveNotify:
                // Pointer grabs synthesize crossing events when the grab starts and ends even if
                // the pointer never crossed this window's boundary. Ignore those transitions so
                // an inner TextBox capture does not flash its popup hover state. NotifyNormal (0)
                // and NotifyWhileGrabbed (3) represent actual crossings; NotifyInferior (2) only
                // moves into a native child that is still part of this window.
                if (ev.xcrossing.mode is 0 or 3 && ev.xcrossing.detail != 2)
                {
                    Window.ClearMouseOverState();
                }
                break;

            case FocusIn:
                if (IsRealFocusChange(ev.xfocus))
                {
                    SetWindowActive(true);
                    _inputMethod?.OnFocusIn();
                    UpdateImeCursorRect();
                }
                break;

            case FocusOut:
                if (IsRealFocusChange(ev.xfocus))
                {
                    SetWindowActive(false);
                    _inputMethod?.OnFocusOut();

                    // Keys released while another window has focus send their release there.
                    _pressedKeycodes.Clear();
                }
                break;

            case PropertyNotify:
                HandlePropertyNotify(ev.xproperty);
                break;
        }
    }

    private void HandlePropertyNotify(in XPropertyEvent e)
    {
        // The window manager clears _NET_WM_STATE when the window is withdrawn; the hidden window keeps its state.
        if (_netWmStateAtom == 0 || e.atom != _netWmStateAtom || _hidden)
        {
            return;
        }

        var atoms = ReadAtomProperty(Handle, _netWmStateAtom);

        bool isMaximized = _netWmStateMaximizedHorzAtom != 0 &&
            _netWmStateMaximizedVertAtom != 0 &&
            atoms.Contains(_netWmStateMaximizedHorzAtom) &&
            atoms.Contains(_netWmStateMaximizedVertAtom);
        _isMinimized = _netWmStateHiddenAtom != 0 && atoms.Contains(_netWmStateHiddenAtom);
        bool isFullScreen = _netWmStateFullscreenAtom != 0 && atoms.Contains(_netWmStateFullscreenAtom);

        var newState = _isMinimized ? Controls.WindowState.Minimized
            : isFullScreen ? Controls.WindowState.FullScreen
            : isMaximized ? Controls.WindowState.Maximized
            : Controls.WindowState.Normal;

        if (newState != Window.WindowState)
        {
            Window.SetWindowStateFromBackend(newState);
        }
    }

    internal void RenderIfNeeded()
    {
        if (!NeedsRender)
        {
            return;
        }

        // If the window is not renderable (already closed/destroyed), clear the flag
        // to avoid keeping the platform host loop hot.
        if (Handle == 0 || Display == 0)
        {
            NeedsRender = false;
            _resizeRenderPending = false;
            _hasPendingConfigure = false;
            return;
        }

        // Simple throttle to reduce CPU/GPU pressure on software-rendered VMs.
        // Resize invalidations are already coalesced by the platform loop, so let the
        // next pass render immediately without rendering every ConfigureNotify event.
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        bool forceResizeRender = _resizeRenderPending;
        if (!forceResizeRender && now < _nextRenderTimestamp)
        {
            return;
        }

        // Advance the deadline instead of restarting from now: the loop wakes up to a millisecond past each
        // deadline, and adding that to every frame holds a 60 Hz screen below 60. A deadline further behind
        // than one interval is abandoned rather than chased, which would burst frames after a stall.
        long interval = GetRenderInterval();
        _nextRenderTimestamp = now - _nextRenderTimestamp > interval ? now + interval : _nextRenderTimestamp + interval;

        NeedsRender = false;
        _resizeRenderPending = false;
        Render();
    }

    private long GetRenderInterval()
    {
        if (_renderIntervalVersion != _host.RefreshVersion)
        {
            _renderIntervalVersion = _host.RefreshVersion;
            _renderInterval = X11RefreshQuery.InvalidationInterval(
                _host.ReadWindowRefreshHz(Handle), System.Diagnostics.Stopwatch.Frequency);
        }

        return _renderInterval;
    }

    internal int GetRenderDelayMs()
    {
        if (!NeedsRender)
        {
            return int.MaxValue;
        }

        if (_resizeRenderPending)
        {
            return 0;
        }

        long remaining = _nextRenderTimestamp - System.Diagnostics.Stopwatch.GetTimestamp();
        if (remaining <= 0)
        {
            return 0;
        }

        // Rounded up, so the wait does not return before the deadline and spin until it.
        long milliseconds = ((remaining * 1000) + System.Diagnostics.Stopwatch.Frequency - 1) / System.Diagnostics.Stopwatch.Frequency;
        return (int)Math.Clamp(milliseconds, 1, X11RefreshQuery.LONGEST_INTERVAL_MS);
    }

    internal void RenderNow()
    {
        if (Handle == 0 || Display == 0)
        {
            return;
        }

        NeedsRender = false;
        _resizeRenderPending = false;
        Render();
    }

    private void UpdateImeCursorRect()
    {
        if (_inputMethod == null)
        {
            return;
        }

        if (Window.FocusManager.FocusedElement is not ITextCompositionClient client)
        {
            return;
        }

        try
        {
            int caretPos = (client is ITextCompositionEditor editor) ? editor.CaretPosition : client.CompositionStartIndex;
            var rect = client.GetCharRectInWindow(caretPos);

            if (rect.Width <= 0 && rect.Height <= 0)
            {
                return;
            }

            _inputMethod.UpdateCursorRect(rect);
        }
        catch
        {
            // Best-effort IME candidate positioning: a transient text-layout failure must not
            // abort key processing; the platform input method keeps its previous caret rectangle.
        }
    }

    /// <summary>
    /// Routes the key and returns its event args, or null when no visual root could take it.
    /// </summary>
    private KeyEventArgs? HandleKey(XKeyEvent e, bool isDown, bool imeHandled, bool isRepeat)
    {
        if (Window.EffectiveVisualRoot == null)
        {
            return null;
        }

        var ks = NativeX11.XLookupKeysym(ref e, 0).ToInt64();

        // A keypad key types a digit or moves by Num Lock, so it is named by the keysym the lock state gives it.
        long namingKeysym = X11KeyMap.IsKeypadKeysym(ks) ? X11KeyTranslation.TranslatedKeysym(e) : ks;
        var key = X11KeyMap.Resolve(namingKeysym, (int)e.keycode, Display, _keysymOfGroup);
        var (keySymbol, baseKeySymbol) = X11KeyTranslation.KeySymbols(e);
        var args = new KeyEventArgs(key, platformKey: (int)ks, modifiers: GetModifiers(e.state), isRepeat: isRepeat)
        {
            KeySymbol = keySymbol,
            BaseKeySymbol = baseKeySymbol,
        };

        if (isDown)
        {
            const long XK_F4 = 0xFFC1;
            if (ks == XK_F4 && args.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                Window.Close();
                return args;
            }

            Window.RaisePreviewKeyDown(args);
            if (!args.Handled)
            {
                WindowInputRouter.KeyDown(Window, args);
            }

            Window.ProcessAccessKeyDown(args);

            if (!args.Handled && args.Key == Key.Tab)
            {
                if (args.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    Window.FocusManager.MoveFocusPrevious();
                }
                else
                {
                    Window.FocusManager.MoveFocusNext();
                }

                args.Handled = true;
                return args;
            }

            // With an input method the text comes back through imeResult.CommittedText after this
            // returns; without one the key event itself is the only source.
            if (_inputMethod == null &&
                !args.Handled &&
                !args.Modifiers.HasFlag(ModifierKeys.Control) &&
                !args.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                string? committed = X11KeyTranslation.TypedText(e);
                if (committed != null)
                {
                    DeliverCommittedText(committed);
                }
            }
        }
        else
        {
            Window.RaisePreviewKeyUp(args);
            if (!args.Handled)
            {
                WindowInputRouter.KeyUp(Window, args);
            }

            Window.ProcessAccessKeyUp(args);
            Window.RequerySuggested();
        }

        return args;
    }

    private void DeliverCommittedText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        // Filter control characters (except newlines).
        if (text.Length == 1 && char.IsControl(text[0]) && text[0] != '\r' && text[0] != '\n')
        {
            ImeLogger.Write($"[X11Deliver] filtered control char 0x{(int)text[0]:X}");
            return;
        }

        ImeLogger.Write($"[X11Deliver] '{text}' -> {Window.FocusManager.FocusedElement?.GetType().Name ?? "null"}");
        WindowInputRouter.TextInput(Window, new TextInputEventArgs(text));
    }

    private void OnImeCommitText(string text)
    {
        // For async commits (signals arriving outside ProcessKeyEvent).
        DeliverCommittedText(text);
    }

    private void OnImePreeditChanged(X11PreeditState state)
    {
        if (Window.FocusManager.FocusedElement is not ITextCompositionClient client)
        {
            ImeLogger.Write($"[X11Preedit] text='{state.Text}' isEnd={state.IsEnd} -> NO ITextCompositionClient");
            return;
        }

        if (state.IsEnd)
        {
            ImeLogger.Write($"[X11Preedit] END composing={client.IsComposing}");
            if (client.IsComposing)
            {
                client.HandleTextCompositionEnd(new TextCompositionEventArgs());
            }
        }
        else if (string.IsNullOrEmpty(state.Text))
        {
            ImeLogger.Write($"[X11Preedit] EMPTY composing={client.IsComposing}");
            if (client.IsComposing)
            {
                client.HandleTextCompositionEnd(new TextCompositionEventArgs());
            }
        }
        else
        {
            if (!client.IsComposing)
            {
                ImeLogger.Write($"[X11Preedit] START+UPDATE '{state.Text}' -> {client.GetType().Name}");
                // Start initializes the composition range but does NOT insert text.
                // Follow up with Update so the preedit text actually appears.
                // This is critical for Korean input where CommitText + UpdatePreeditText
                // arrive in the same drain cycle: after the commit ends composition,
                // the next preedit arrives with IsComposing=false and needs both Start and Update.
                var args = new TextCompositionEventArgs(state.Text, state.Attributes);
                client.HandleTextCompositionStart(args);
                if (!args.Handled)
                {
                    client.HandleTextCompositionUpdate(new TextCompositionEventArgs(state.Text, state.Attributes));
                }
            }
            else
            {
                ImeLogger.Write($"[X11Preedit] UPDATE '{state.Text}' -> {client.GetType().Name}");
                client.HandleTextCompositionUpdate(new TextCompositionEventArgs(state.Text, state.Attributes));
            }
        }

        UpdateImeCursorRect();
    }

    private void HandleButton(XButtonEvent e, bool isDown)
    {
        int xPx = e.x;
        int yPx = e.y;
        var pos = new Point(xPx / Window.DpiScale, yPx / Window.DpiScale);

        // Transparent and extended-title-bar windows have no WM decoration, so mirror Win32's non-client edge
        // hit test and initiate the EWMH resize directly from the grip area.
        if (isDown && e.button == X11MouseButton.Left && TryGetUndecoratedResizeEdge(pos, out var resizeEdge))
        {
            Window.DragResize(resizeEdge);
            return;
        }

        // Dismiss watch: while a popup surface holds the pointer grab, presses land here regardless of
        // pointer location. A press outside the client area light-dismisses and is consumed (standard
        // menu UX: the closing click does not also act on whatever is underneath).
        if (isDown
            && Window.Kind == Controls.WindowKind.Popup
            && e.button is X11MouseButton.Left or X11MouseButton.Right or X11MouseButton.Middle
                or X11MouseButton.Back or X11MouseButton.Forward
            && (pos.X < 0 || pos.Y < 0 || pos.X >= Window.ClientSize.Width || pos.Y >= Window.ClientSize.Height))
        {
            Window.OnPopupSurfaceOutsidePress();
            return;
        }

        if (e.button is X11MouseButton.WheelUp or X11MouseButton.WheelDown
                     or X11MouseButton.WheelLeft or X11MouseButton.WheelRight)
        {
            if (!isDown)
            {
                return;
            }

            // When XI_Motion is delivering high-res scroll for a master pointer with scroll
            // axes, the X server still emits emulated core button 4-7 alongside it. Drop the
            // legacy path to avoid doubled wheel deltas. Gated on master (not any device) so
            // setups where only slaves expose scroll classes still get wheel via legacy.
            if (_xi2Enabled && _xi2MasterHasScrollAxis)
            {
                return;
            }

            var wheelElement = WindowInputRouter.HitTest(Window, pos);
            WindowInputRouter.UpdateMouseOver(Window, wheelElement);

            // X11 synthetic wheel buttons: each press = exactly one notch.
            // Sign convention matches MouseWheelEventArgs.Delta (+Y up, +X left).
            Vector delta = e.button switch
            {
                X11MouseButton.WheelUp => new Vector(0, +1.0),
                X11MouseButton.WheelDown => new Vector(0, -1.0),
                X11MouseButton.WheelLeft => new Vector(+1.0, 0),
                X11MouseButton.WheelRight => new Vector(-1.0, 0),
                _ => default,
            };

            bool leftDown = (e.state & X11ModifierMask.Button1) != 0;
            bool middleDown = (e.state & X11ModifierMask.Button2) != 0;
            bool rightDown = (e.state & X11ModifierMask.Button3) != 0;

            WindowInputRouter.MouseWheel(Window, pos, ClientToScreen(pos), delta, leftDown, rightDown, middleDown, GetModifiers((uint)e.state));

            return;
        }

        MouseButton? mappedButton = e.button switch
        {
            X11MouseButton.Left => MouseButton.Left,
            X11MouseButton.Middle => MouseButton.Middle,
            X11MouseButton.Right => MouseButton.Right,
            X11MouseButton.Back => MouseButton.XButton1,
            X11MouseButton.Forward => MouseButton.XButton2,
            _ => null,
        };

        if (mappedButton == null)
        {
            return;
        }

        var btn = mappedButton.Value;

        bool left = (e.state & X11ModifierMask.Button1) != 0;
        bool middle = (e.state & X11ModifierMask.Button2) != 0;
        bool right = (e.state & X11ModifierMask.Button3) != 0;

        // Include the current transition.
        switch (btn)
        {
            case MouseButton.Left:
                left = isDown;
                break;

            case MouseButton.Middle:
                middle = isDown;
                break;

            case MouseButton.Right:
                right = isDown;
                break;
        }

        int clickCount = 1;
        int buttonIndex = (int)btn;
        if ((uint)buttonIndex < (uint)_lastPressClickCounts.Length)
        {
            if (isDown)
            {
                const uint defaultMaxDelayMs = 500;
                int maxDist = (int)Math.Round(4 * Window.DpiScale);
                clickCount = _clickCountTracker.Update(btn, xPx, yPx, unchecked((uint)e.time), defaultMaxDelayMs, maxDist, maxDist);
                _lastPressClickCounts[buttonIndex] = clickCount;
            }
            else
            {
                clickCount = _lastPressClickCounts[buttonIndex];
                if (clickCount <= 0)
                {
                    clickCount = 1;
                }
            }
        }

        var screenPos = ClientToScreen(pos);
        if (isDown && !Window.IsActive)
        {
            SetWindowActive(true);
        }

        // Blank extended title bar acts as the caption the WM no longer draws, as on Win32.
        if (isDown && btn == MouseButton.Left && _extendTitleBarHeight > 0
            && Window.WindowState != Controls.WindowState.Minimized
            && Window.IsExtendedTitleBarCaption(pos))
        {
            // The WM move starts only once the pointer leaves the press point: starting it on the press hands the
            // pointer to the WM, which then swallows the second press of a double-click.
            _captionPress = null;
            if (clickCount == 2)
            {
                ToggleMaximizeFromCaption();
            }
            else if (Window.WindowState != Controls.WindowState.FullScreen)
            {
                _captionPress = (xPx, yPx);
            }

            return;
        }

        if (!isDown && btn == MouseButton.Left && _captionPress != null)
        {
            _captionPress = null;
            return;
        }

        WindowInputRouter.MouseButton(
            Window,
            pos,
            screenPos,
            btn,
            isDown,
            leftDown: left,
            rightDown: right,
            middleDown: middle,
            clickCount: clickCount,
            modifiers: GetModifiers((uint)e.state));
    }

    private bool TryGetUndecoratedResizeEdge(Point position, out Controls.ResizeEdge edge)
    {
        edge = default;
        if ((!_allowsTransparency && _extendTitleBarHeight <= 0) || !Window.WindowSize.IsResizable ||
            Window.WindowState != Controls.WindowState.Normal)
        {
            return false;
        }

        // A transparent window grips across its shadow; an opaque one has only a thin edge like Win32's frame.
        double grip = _allowsTransparency ? 12 : 6;
        bool left = position.X >= 0 && position.X < grip;
        bool right = position.X < Window.ClientSize.Width && position.X >= Window.ClientSize.Width - grip;
        bool top = position.Y >= 0 && position.Y < grip;
        bool bottom = position.Y < Window.ClientSize.Height && position.Y >= Window.ClientSize.Height - grip;

        edge = (top, bottom, left, right) switch
        {
            (true, _, true, _) => Controls.ResizeEdge.TopLeft,
            (true, _, _, true) => Controls.ResizeEdge.TopRight,
            (_, true, true, _) => Controls.ResizeEdge.BottomLeft,
            (_, true, _, true) => Controls.ResizeEdge.BottomRight,
            (_, _, true, _) => Controls.ResizeEdge.Left,
            (_, _, _, true) => Controls.ResizeEdge.Right,
            (true, _, _, _) => Controls.ResizeEdge.Top,
            (_, true, _, _) => Controls.ResizeEdge.Bottom,
            _ => default,
        };
        return left || right || top || bottom;
    }

    private void HandleMotion(XMotionEvent e)
    {
        if (_captionPress is (int pressX, int pressY))
        {
            if ((e.state & X11ModifierMask.Button1) == 0)
            {
                _captionPress = null;
            }
            else
            {
                int threshold = (int)Math.Round(4 * Window.DpiScale);
                if (Math.Abs(e.x - pressX) > threshold || Math.Abs(e.y - pressY) > threshold)
                {
                    _captionPress = null;
                    BeginDragMove();
                }

                return;
            }
        }

        var pos = new Point(e.x / Window.DpiScale, e.y / Window.DpiScale);
        var screenPos = ClientToScreen(pos);

        bool left = (e.state & X11ModifierMask.Button1) != 0;
        bool middle = (e.state & X11ModifierMask.Button2) != 0;
        bool right = (e.state & X11ModifierMask.Button3) != 0;

        WindowInputRouter.MouseMove(Window, pos, screenPos, leftDown: left, rightDown: right, middleDown: middle, modifiers: GetModifiers((uint)e.state));

        if (!left && TryGetUndecoratedResizeEdge(pos, out var resizeEdge))
        {
            SetCursor(resizeEdge switch
            {
                Controls.ResizeEdge.Left or Controls.ResizeEdge.Right => CursorType.SizeWE,
                Controls.ResizeEdge.Top or Controls.ResizeEdge.Bottom => CursorType.SizeNS,
                Controls.ResizeEdge.TopLeft or Controls.ResizeEdge.BottomRight => CursorType.SizeNWSE,
                _ => CursorType.SizeNESW,
            });
            _transparentResizeCursorActive = true;
        }
        else if (_transparentResizeCursorActive)
        {
            _transparentResizeCursorActive = false;
            Window.UpdateCursorForElement(Window.MouseOverElement);
        }
    }

    private unsafe void HandleXdndEnter(XClientMessageEvent client)
    {
        _xdndSourceWindow = (nint)client.data[0];
        _xdndVersion = ((ulong)client.data[1] >> 24) & 0xFF;
        _xdndOfferedTypes.Clear();
        _xdndEnterDispatched = false;
        _xdndLastEffect = DragDropEffects.None;

        bool usesTypeList = (client.data[1] & 1) != 0;
        if (usesTypeList)
        {
            foreach (var atom in ReadAtomProperty(_xdndSourceWindow, _xdndTypeListAtom))
            {
                _xdndOfferedTypes.Add(atom);
            }
        }
        else
        {
            for (int i = 2; i <= 4; i++)
            {
                if (client.data[i] != 0)
                {
                    _xdndOfferedTypes.Add((nint)client.data[i]);
                }
            }
        }

        var offered = new List<(string Name, nint Atom)>(_xdndOfferedTypes.Count);
        foreach (var atom in _xdndOfferedTypes)
        {
            if (AtomName(atom) is string name)
            {
                offered.Add((name, atom));
            }
        }

        _xdndData?.Close();
        _xdndData = new X11DropDataObject(offered, ConvertXdndSelection);
    }

    private unsafe void HandleXdndPosition(XClientMessageEvent client)
    {
        _xdndSourceWindow = (nint)client.data[0];
        long packed = client.data[2];
        _xdndLastRootX = (short)((packed >> 16) & 0xFFFF);
        _xdndLastRootY = (short)(packed & 0xFFFF);
        _xdndLastDropTime = (nint)client.data[3];

        var args = BuildXdndArgs();
        if (_xdndEnterDispatched)
        {
            WindowDragDropRouter.OnExternalDragOver(Window, args);
        }
        else
        {
            WindowDragDropRouter.OnExternalDragEnter(Window, args);
            _xdndEnterDispatched = true;
        }

        _xdndLastEffect = args.Accepted ? args.Effect : DragDropEffects.None;
        SendXdndStatus(_xdndLastEffect);
    }

    private void HandleXdndLeave()
    {
        if (_xdndEnterDispatched)
        {
            var args = BuildXdndArgs();
            WindowDragDropRouter.OnExternalDragLeave(Window, args);
        }
        ResetXdndState();
    }

    private unsafe void HandleXdndDrop(XClientMessageEvent client)
    {
        _xdndSourceWindow = (nint)client.data[0];
        if (client.data[2] != 0)
        {
            _xdndLastDropTime = (nint)client.data[2];
        }

        bool success = false;
        try
        {
            if (_xdndData != null)
            {
                // Handlers read the values they need now; each read converts the selection while the source waits.
                var args = BuildXdndArgs();
                var effect = WindowDragDropRouter.OnExternalDrop(Window, args);
                success = effect != DragDropEffects.None || args.Handled;
                _xdndLastEffect = effect;
            }
        }
        finally
        {
            SendXdndFinished(success);
            ResetXdndState();
        }
    }

    private DragEventArgs BuildXdndArgs()
    {
        var position = TranslateRootToClient(_xdndLastRootX, _xdndLastRootY);
        return new DragEventArgs(
            (IDataObject?)_xdndData ?? new DataObject(),
            new Point(position.x / Window.DpiScale, position.y / Window.DpiScale),
            new Point(_xdndLastRootX, _xdndLastRootY),
            DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
    }

    /// <summary>
    /// Converts the drag selection to <paramref name="target"/> and waits for the source's answer, leaving other events
    /// queued; returns the bytes as sent, or null when the source refuses or times out.
    /// </summary>
    private unsafe byte[]? ConvertXdndSelection(nint target)
    {
        const int SELECTION_NOTIFY = 31;
        const int TIMEOUT_MS = 2000;

        if (Handle == 0 || _xdndSelectionAtom == 0 || _xdndSelectionPropertyAtom == 0)
        {
            return null;
        }

        _ = NativeX11.XConvertSelection(Display, _xdndSelectionAtom, target, _xdndSelectionPropertyAtom, Handle, _xdndLastDropTime);
        NativeX11.XFlush(Display);

        long deadline = Environment.TickCount64 + TIMEOUT_MS;
        XEvent ev;
        while (!NativeX11.XCheckTypedWindowEvent(Display, Handle, SELECTION_NOTIFY, out ev)
            || ev.xselection.selection != _xdndSelectionAtom
            || ev.xselection.target != target)
        {
            if (Environment.TickCount64 > deadline)
            {
                return null;
            }

            Thread.Sleep(1);
        }

        if (ev.xselection.property == 0)
        {
            return null;
        }

        int status = NativeX11.XGetWindowProperty(
            Display,
            Handle,
            ev.xselection.property,
            0,
            int.MaxValue / 4,
            true,
            0,
            out nint actualType,
            out int actualFormat,
            out nuint count,
            out _,
            out nint data);

        try
        {
            if (status == 0 && actualType == AtomOf("INCR"))
            {
                return ReceiveXdndParts(ev.xselection.property);
            }

            if (status != 0 || data == 0)
            {
                return null;
            }

            // Xlib hands 16- and 32-bit items back as C shorts and longs; the bytes as sent are their low bits.
            switch (actualFormat)
            {
                case 8:
                    return new ReadOnlySpan<byte>((void*)data, checked((int)count)).ToArray();

                case 16:
                {
                    var items = new ReadOnlySpan<short>((void*)data, checked((int)count));
                    return System.Runtime.InteropServices.MemoryMarshal.AsBytes(items).ToArray();
                }

                case 32:
                {
                    var bytes = new byte[checked((int)count * 4)];
                    for (int index = 0; index < (int)count; index++)
                    {
                        int item = IntPtr.Size == 8 ? (int)((long*)data)[index] : ((int*)data)[index];
                        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(index * 4), item);
                    }
                    return bytes;
                }

                default:
                    return null;
            }
        }
        finally
        {
            if (data != 0)
            {
                NativeX11.XFree(data);
            }
        }
    }

    /// <summary>
    /// Collects a selection the source sends in parts, each announced by a change of <paramref name="property"/>;
    /// returns null when the source stalls. Formats wider than a byte are not sent this way.
    /// </summary>
    private byte[]? ReceiveXdndParts(nint property)
    {
        const int PROPERTY_NOTIFY = 28;
        const int TIMEOUT_MS = 2000;

        var received = new MemoryStream();
        var deferred = new List<XEvent>();
        try
        {
            NativeX11.XFlush(Display);
            long deadline = Environment.TickCount64 + TIMEOUT_MS;
            while (Environment.TickCount64 <= deadline)
            {
                if (!NativeX11.XCheckTypedWindowEvent(Display, Handle, PROPERTY_NOTIFY, out var ev))
                {
                    Thread.Sleep(1);
                    continue;
                }

                if (ev.xproperty.atom != property)
                {
                    deferred.Add(ev);
                    continue;
                }

                if (ev.xproperty.state != 0 || X11SelectionManager.TakeBytes(Display, Handle, property, out _) is not byte[] part)
                {
                    continue;
                }

                if (part.Length == 0)
                {
                    return received.ToArray();
                }

                received.Write(part);
                NativeX11.XFlush(Display);
                deadline = Environment.TickCount64 + TIMEOUT_MS;
            }

            return null;
        }
        finally
        {
            foreach (var pending in deferred)
            {
                var ev = pending;
                ProcessEvent(ref ev);
            }
        }
    }

    private nint AtomOf(string name) => NativeX11.XInternAtom(Display, name, false);

    private string? AtomName(nint atom)
    {
        nint name = NativeX11.XGetAtomName(Display, atom);
        if (name == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUTF8(name);
        }
        finally
        {
            NativeX11.XFree(name);
        }
    }

    private unsafe void SendXdndStatus(DragDropEffects effect)
    {
        if (_xdndSourceWindow == 0 || _xdndStatusAtom == 0)
        {
            return;
        }

        // Pick a single action atom - Xdnd carries one action at a time.
        nint actionAtom = 0;
        if ((effect & DragDropEffects.Move) != 0) actionAtom = _xdndActionMoveAtom;
        else if ((effect & DragDropEffects.Copy) != 0) actionAtom = _xdndActionCopyAtom;
        else if ((effect & DragDropEffects.Link) != 0) actionAtom = _xdndActionLinkAtom;

        bool accept = actionAtom != 0;

        XEvent ev = default;
        ev.xclient.type = 33;
        ev.xclient.display = Display;
        ev.xclient.window = _xdndSourceWindow;
        ev.xclient.message_type = _xdndStatusAtom;
        ev.xclient.format = 32;
        ev.xclient.data[0] = Handle;
        ev.xclient.data[1] = accept ? 1 : 0;
        ev.xclient.data[2] = 0;
        ev.xclient.data[3] = 0;
        ev.xclient.data[4] = actionAtom;
        _ = NativeX11.XSendEvent(Display, _xdndSourceWindow, false, 0, ref ev);
        NativeX11.XFlush(Display);
    }

    private unsafe void SendXdndFinished(bool success)
    {
        if (_xdndSourceWindow == 0 || _xdndFinishedAtom == 0)
        {
            return;
        }

        XEvent ev = default;
        ev.xclient.type = 33;
        ev.xclient.display = Display;
        ev.xclient.window = _xdndSourceWindow;
        ev.xclient.message_type = _xdndFinishedAtom;
        ev.xclient.format = 32;
        ev.xclient.data[0] = Handle;
        ev.xclient.data[1] = success ? 1 : 0;
        ev.xclient.data[2] = success ? _xdndActionCopyAtom : 0;
        _ = NativeX11.XSendEvent(Display, _xdndSourceWindow, false, 0, ref ev);
        NativeX11.XFlush(Display);
    }

    private void ResetXdndState()
    {
        _xdndSourceWindow = 0;
        _xdndOfferedTypes.Clear();
        _xdndVersion = 0;
        _xdndLastRootX = 0;
        _xdndLastRootY = 0;
        _xdndLastDropTime = 0;
        _xdndEnterDispatched = false;
        _xdndLastEffect = DragDropEffects.None;
        _xdndData?.Close();
        _xdndData = null;
    }

    /// <inheritdoc/>
    public void SetAllowDrop(bool allow)
    {
        if (_allowDrop == allow) return;
        _allowDrop = allow;
        if (Handle != 0)
        {
            ApplyXdndAware();
        }
    }

    private void ApplyXdndAware()
    {
        if (Handle == 0 || _xdndAwareAtom == 0) return;
        if (_allowDrop)
        {
            if (_atomAtom == 0) return;
            unsafe
            {
                nint xdndVersion = (nint)5;
                NativeX11.XChangeProperty(Display, Handle, _xdndAwareAtom, _atomAtom, 32, 0, (nint)(&xdndVersion), 1);
            }
        }
        else
        {
            NativeX11.XDeleteProperty(Display, Handle, _xdndAwareAtom);
        }
    }

    private List<nint> ReadAtomProperty(nint window, nint property)
    {
        const nint AnyPropertyType = 0;
        int status = NativeX11.XGetWindowProperty(
            Display,
            window,
            property,
            0,
            1024,
            false,
            AnyPropertyType,
            out _,
            out int actualFormat,
            out nuint nitems,
            out _,
            out nint prop);

        if (status != 0 || prop == 0 || actualFormat != 32 || nitems == 0)
        {
            if (prop != 0)
            {
                NativeX11.XFree(prop);
            }

            return [];
        }

        try
        {
            var result = new List<nint>(checked((int)nitems));
            unsafe
            {
                if (IntPtr.Size == 8)
                {
                    var atoms = new ReadOnlySpan<long>((void*)prop, checked((int)nitems));
                    foreach (var atom in atoms)
                    {
                        if (atom != 0)
                        {
                            result.Add((nint)atom);
                        }
                    }
                }
                else
                {
                    var atoms = new ReadOnlySpan<int>((void*)prop, checked((int)nitems));
                    foreach (var atom in atoms)
                    {
                        if (atom != 0)
                        {
                            result.Add((nint)atom);
                        }
                    }
                }
            }

            return result;
        }
        finally
        {
            NativeX11.XFree(prop);
        }
    }

    private (int x, int y) TranslateRootToClient(int rootX, int rootY)
    {
        int screen = NativeX11.XDefaultScreen(Display);
        nint root = NativeX11.XRootWindow(Display, screen);
        _ = NativeX11.XTranslateCoordinates(Display, root, Handle, rootX, rootY, out int clientX, out int clientY, out _);
        return (clientX, clientY);
    }

    internal void NotifyDpiChanged(uint oldDpi, uint newDpi)
    {
        if (Display == 0 || Handle == 0 || oldDpi == newDpi)
        {
            return;
        }

        Window.SetDpi(newDpi);

        if (NativeX11.XGetWindowAttributes(Display, Handle, out var attrs) != 0)
        {
            Window.SetClientSizeDip(attrs.width / Window.DpiScale, attrs.height / Window.DpiScale);
        }

        // Force layout recalculation with the correct DPI
        Window.PerformLayout();
        NeedsRender = true;
    }

    private static ModifierKeys GetModifiers(uint x11State)
    {
        // X11 state masks (X.h)
        const uint ShiftMask = 1u << 0;
        const uint ControlMask = 1u << 2;
        const uint Mod1Mask = 1u << 3; // usually Alt
        // const uint Mod4Mask = 1u << 6; // usually Super/Win (ignored for now)

        ModifierKeys modifiers = ModifierKeys.None;
        if ((x11State & ShiftMask) != 0)
        {
            modifiers |= ModifierKeys.Shift;
        }

        if ((x11State & ControlMask) != 0)
        {
            modifiers |= ModifierKeys.Control;
        }

        if ((x11State & Mod1Mask) != 0)
        {
            modifiers |= ModifierKeys.Alt;
        }

        return modifiers;
    }

    private void Render()
    {
        if (Handle == 0 || Display == 0)
        {
            return;
        }

        bool clientSizeChanged = ApplyPendingConfigure();
        Window.PerformLayout();
        if (clientSizeChanged)
        {
            // Raise after layout so handlers observe up-to-date element bounds (same order as Win32).
            var clientSize = Window.ClientSize;
            Window.RaiseClientSizeChanged(clientSize.Width, clientSize.Height);
        }

        if (_glVisualInfo is not { } visualInfo)
        {
            return;
        }

        var client = Window.ClientSize;
        int pixelWidth = (int)Math.Max(1, Math.Ceiling(client.Width * Window.DpiScale));
        int pixelHeight = (int)Math.Max(1, Math.Ceiling(client.Height * Window.DpiScale));
        // Resize frames present immediately: the WM paces the resize (sync counter or pointer
        // grab), so waiting for vblank here only adds latency between resize steps.
        bool preferImmediatePresent = clientSizeChanged || _hasPendingFrameSyncValue;
        var surface = _renderSurface;
        if (surface == null || surface.Display != Display || surface.Window != Handle ||
            surface.VisualInfo.VisualId != visualInfo.VisualId || surface.VisualInfo.Visual != visualInfo.Visual ||
            surface.PixelWidth != pixelWidth || surface.PixelHeight != pixelHeight ||
            surface.DpiScale != Window.DpiScale || surface.PreferImmediatePresent != preferImmediatePresent)
        {
            surface = _renderSurface = new X11GLWindowSurface(Display, Handle, visualInfo,
                Window.DpiScale, pixelWidth, pixelHeight, preferImmediatePresent);
        }

        Window.RenderFrame(surface);
        CompleteFrameSync();
    }

    /// <summary>Applies the latest coalesced ConfigureNotify size, returning true when the client size changed.</summary>
    private bool ApplyPendingConfigure()
    {
        if (!_hasPendingConfigure)
        {
            return false;
        }

        _hasPendingConfigure = false;
        double dpiScale = Window.DpiScale <= 0 ? 1.0 : Window.DpiScale;
        double widthDip = _pendingConfigureWidthPx / dpiScale;
        double heightDip = _pendingConfigureHeightPx / dpiScale;

        var oldClientSize = Window.ClientSize;
        if (Math.Abs(oldClientSize.Width - widthDip) < 0.01 &&
            Math.Abs(oldClientSize.Height - heightDip) < 0.01)
        {
            return false;
        }

        Window.SetClientSizeDip(widthDip, heightDip);
        return true;
    }

    /// <summary>Creates the XSync counter advertised via _NET_WM_SYNC_REQUEST_COUNTER; no-op when the SYNC extension is unavailable.</summary>
    private void InitializeFrameSync()
    {
        if (_netWmSyncRequestAtom == 0 || _netWmSyncRequestCounterAtom == 0 || _cardinalAtom == 0)
        {
            return;
        }

        try
        {
            if (XSyncExt.XSyncQueryExtension(Display, out _, out _) == 0 ||
                XSyncExt.XSyncInitialize(Display, out _, out _) == 0)
            {
                return;
            }

            _frameSyncCounter = XSyncExt.XSyncCreateCounter(Display, XSyncValue.FromInt64(0));
        }
        catch (DllNotFoundException)
        {
            return;
        }
        catch (EntryPointNotFoundException)
        {
            return;
        }

        if (_frameSyncCounter == 0)
        {
            return;
        }

        unsafe
        {
            nint counter = _frameSyncCounter;
            NativeX11.XChangeProperty(Display, Handle, _netWmSyncRequestCounterAtom, _cardinalAtom,
                32, 0 /* PropModeReplace */, (nint)(&counter), 1);
        }
    }

    /// <summary>Signals the WM that the frame for the latest _NET_WM_SYNC_REQUEST has been presented.</summary>
    private void CompleteFrameSync()
    {
        if (!_hasPendingFrameSyncValue)
        {
            return;
        }

        _hasPendingFrameSyncValue = false;
        if (_frameSyncCounter == 0 || Display == 0)
        {
            return;
        }

        XSyncExt.XSyncSetCounter(Display, _frameSyncCounter, XSyncValue.FromInt64(_pendingFrameSyncValue));
        NativeX11.XFlush(Display);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        Window.ClearMouseOverState();
        Window.ClearMouseCaptureState();

        RaiseClosedOnce();
        Cleanup(Handle, destroyWindow: true);

        // Display lifetime is managed by the platform host (shared across windows).
    }

    private void Cleanup(nint handle, bool destroyWindow)
    {
        if (_cleanupDone)
        {
            return;
        }

        _cleanupDone = true;
        if (TouchInputGate.IsSupported)
        {
            _activeTouches?.Clear();
        }

        if (handle == 0 || Display == 0)
        {
            return;
        }

        if (_frameSyncCounter != 0)
        {
            // Release a WM still waiting on the last sync request before destroying the counter.
            CompleteFrameSync();
            XSyncExt.XSyncDestroyCounter(Display, _frameSyncCounter);
            _frameSyncCounter = 0;
        }

        try
        {
            // Cursors are owned by the platform host's per-display cache, not by the window - nothing to free here.
            if (_inputMethod != null)
            {
                _inputMethod.CommitText -= OnImeCommitText;
                _inputMethod.PreeditChanged -= OnImePreeditChanged;
                _inputMethod.Dispose();
                _inputMethod = null;
            }
        }
        catch (Exception ex)
        {
            Application.RouteLifecycleException(ex);
        }

        // Release graphics resources BEFORE XDestroyWindow. The GL teardown calls
        // glXMakeCurrent + GL.DeleteTextures to free the context's tracked textures and
        // text cache; both internally validate the bound drawable. If the X window is
        // already destroyed, glXMakeCurrent on the dead drawable triggers BadDrawable
        // (X_GetGeometry, opcode 14) on WSLg's GLX implementation, even though the
        // process otherwise exits cleanly. Destroying GL state first keeps the drawable
        // valid for the unbind call.
        try
        {
            Window.ReleaseWindowGraphicsResources(handle);
        }
        catch (Exception ex) { Application.RouteLifecycleException(ex); }

        if (destroyWindow)
        {
            try { NativeX11.XDestroyWindow(Display, handle); }
            catch (Exception ex) { Application.RouteLifecycleException(ex); }
        }

        if (_colormap != 0)
        {
            try { NativeX11.XFreeColormap(Display, _colormap); }
            catch (Exception ex) { Application.RouteLifecycleException(ex); }
            _colormap = 0;
        }

        try { _host.UnregisterWindow(handle); }
        catch (Exception ex) { Application.RouteLifecycleException(ex); }
        try { Window.DisposeVisualTree(); }
        catch (Exception ex) { Application.RouteLifecycleException(ex); }

        if (Handle == handle)
        {
            Handle = 0;
        }
    }

    private void RaiseClosedOnce()
    {
        if (_closedRaised)
        {
            return;
        }

        _closedRaised = true;
        try { Window.RaiseClosed(); }
        catch (Exception ex) { Application.RouteLifecycleException(ex); }
    }

    public void CenterOnOwner()
    {
        if (Display == 0 || Handle == 0 || Window.Owner is not { } ownerWindow || ownerWindow.Handle == 0)
        {
            return;
        }

        var ownerPos = ownerWindow.Position;
        var ownerSize = ownerWindow.ClientSize;
        double x = ownerPos.X + (ownerSize.Width - Window.Width) / 2;
        double y = ownerPos.Y + (ownerSize.Height - Window.Height) / 2;
        SetPosition(x, y);
    }

    public void EnsureTheme(bool isDark)
    {
    }

    /// <summary>Whether a focus event reports this window gaining or losing the keyboard, not a grab.</summary>
    private static bool IsRealFocusChange(in XFocusChangeEvent e)
    {
        // A keyboard grab (the window manager's switcher, a menu) brackets itself with focus events the
        // window did not actually change focus for; a focus change during one arrives as
        // NotifyWhileGrabbed. NotifyPointer reports where the pointer is, and NotifyInferior a child
        // that is still part of this window.
        const int NotifyNormal = 0;
        const int NotifyInferior = 2;
        const int NotifyWhileGrabbed = 3;
        const int NotifyPointer = 5;

        return e.mode is NotifyNormal or NotifyWhileGrabbed
            && e.detail is not (NotifyInferior or NotifyPointer);
    }

    private void SetWindowActive(bool active)
    {
        if (Window.IsActive == active)
        {
            return;
        }

        Window.SetIsActive(active);
        if (active)
        {
            Window.RaiseActivated();
        }
        else
        {
            Window.RaiseDeactivated();
        }
    }

    public void Activate()
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        try
        {
            NativeX11.XRaiseWindow(Display, Handle);
            if (NativeX11.XGetWindowAttributes(Display, Handle, out var attrs) != 0 && attrs.map_state == 2 /*IsViewable*/)
            {
                NativeX11.XSetInputFocus(Display, Handle, revert_to: 1, time: 0); // RevertToPointerRoot=1
            }
            NativeX11.XFlush(Display);
        }
        catch
        {
            // Best-effort.
        }
    }

    public void SetOwner(nint ownerHandle)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        if (ownerHandle == 0)
        {
            return;
        }

        try
        {
            NativeX11.XSetTransientForHint(Display, Handle, ownerHandle);

            // EWMH modal hint - ONLY for true modal dialogs (ShowDialog). A plain owned window (Show(owner))
            // must not be modal, otherwise the WM/compositor (e.g. XWayland) dims the owner and treats it as a
            // dialog. Setting transient-for alone is enough to keep an owned window above its owner. Best-effort.
            if (Window.IsDialogWindow)
            {
                var netWmState = NativeX11.XInternAtom(Display, "_NET_WM_STATE", false);
                var netWmStateModal = NativeX11.XInternAtom(Display, "_NET_WM_STATE_MODAL", false);
                if (netWmState != 0 && netWmStateModal != 0)
                {
                    unsafe
                    {
                        nint data = netWmStateModal;
                        NativeX11.XChangeProperty(Display, Handle, netWmState, type: 4 /*ATOM*/, format: 32, mode: 0 /*Replace*/, (nint)(&data), nelements: 1);
                    }
                }
            }
        }
        catch
        {
            // Best-effort.
        }
    }

    // Marks the window as a floating tool/utility window: _NET_WM_WINDOW_TYPE_UTILITY (thin WM decoration) +
    // skip-taskbar. Set as properties before the window is mapped (a _NET_WM_STATE ClientMessage only applies
    // once the WM manages the window). Owner/transient is set separately via SetOwner. Best-effort - WMs vary
    // in utility-type support, degrading to a normal (skip-taskbar) window. Mutually exclusive with transparency.
    private void ApplyWindowTypeHints()
    {
        if (Display == 0 || Handle == 0 || _allowsTransparency)
        {
            return;
        }

        try
        {
            var windowType = NativeX11.XInternAtom(Display, "_NET_WM_WINDOW_TYPE", false);
            var windowTypeValue = Window.IsDialogWindow
                ? NativeX11.XInternAtom(Display, "_NET_WM_WINDOW_TYPE_DIALOG", false)
                : Window.Kind == Controls.WindowKind.Tool
                    ? NativeX11.XInternAtom(Display, "_NET_WM_WINDOW_TYPE_UTILITY", false)
                    : 0;
            if (windowType != 0 && windowTypeValue != 0)
            {
                unsafe
                {
                    nint data = windowTypeValue;
                    NativeX11.XChangeProperty(Display, Handle, windowType, type: 4 /*ATOM*/, format: 32, mode: 0 /*Replace*/, (nint)(&data), nelements: 1);
                }
            }

            if (Window.Kind == Controls.WindowKind.Tool)
            {
                var netWmState = NativeX11.XInternAtom(Display, "_NET_WM_STATE", false);
                var skipTaskbar = NativeX11.XInternAtom(Display, "_NET_WM_STATE_SKIP_TASKBAR", false);
                if (netWmState != 0 && skipTaskbar != 0)
                {
                    unsafe
                    {
                        nint data = skipTaskbar;
                        NativeX11.XChangeProperty(Display, Handle, netWmState, type: 4 /*ATOM*/, format: 32, mode: 0 /*Replace*/, (nint)(&data), nelements: 1);
                    }
                }
            }
        }
        catch
        {
            // Best-effort - WMs vary in utility-type support.
        }
    }

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        if (!enabled)
        {
            if (TouchInputGate.IsSupported)
            {
                CancelActiveTouches();
            }

            Window.ClearMouseOverState();
        }
    }

    public void SetOpacity(double opacity)
    {
        _opacity = Math.Clamp(opacity, 0.0, 1.0);
        ApplyOpacity();
    }

    // Extending removes every WM decoration, border included, so the window then draws its own edge.
    public WindowChromeCapabilities ChromeCapabilities => _extendTitleBarHeight > 0
        ? WindowChromeCapabilities.ExtendClientArea
        : WindowChromeCapabilities.ExtendClientArea | WindowChromeCapabilities.NativeWindowBorder;

    public void SetSystemBackdrop(Controls.SystemMaterial material, SystemBackdropArea? area)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        Window.SetActualSystemBackdrop(X11WindowBackdrop.Apply(Display, Handle, material, area, Window.DpiScale));
    }

    public void SetAllowsTransparency(bool allowsTransparency)
    {
        _allowsTransparency = allowsTransparency;
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        try
        {
            ApplyMotifHints();
            NativeX11.XFlush(Display);
        }
        catch
        {
            // Best-effort.
        }
    }

    public void SetCursor(CursorType cursorType)
    {
        if (Display == 0 || Handle == 0)
        {
            return;
        }

        // Called on every hovered-element change. Skip redundant XDefineCursor churn when unchanged.
        if (_currentCursorType == cursorType)
        {
            return;
        }

        _currentCursorType = cursorType;

        try
        {
            // The cursor is created/owned/freed by the host's per-display cache; the window only applies it.
            nint cursor = _host.GetCursor(cursorType);
            if (cursor != 0)
            {
                NativeX11.XDefineCursor(Display, Handle, cursor);
                NativeX11.XFlush(Display);
            }
        }
        catch
        {
            // Best-effort.
        }
    }

    public void SetImeMode(ImeMode mode)
    {
        if (_inputMethod == null)
        {
            return;
        }

        if (mode == ImeMode.Disabled)
        {
            _inputMethod.OnFocusOut();
        }
        else
        {
            _inputMethod.OnFocusIn();
        }
    }

    public void CancelImeComposition()
    {
        // Commit rather than reset - Reset() tells IBus to discard preedit,
        // which triggers HidePreeditText → EndTextCompositionInternal → text loss.
        // Instead, commit the current composition so text is preserved with undo.
        if (Window.FocusManager.FocusedElement is ITextCompositionClient { IsComposing: true } client)
        {
            if (client is ITextCompositionEditor editor)
            {
                editor.CommitActiveComposition();
            }
            else
            {
                client.HandleTextCompositionEnd(new TextCompositionEventArgs());
            }
        }

        // Reset the IME after committing so it starts clean on next focus.
        _inputMethod?.Reset();
    }

    private X11GLWindowSurface? _renderSurface;

    private sealed class X11GLWindowSurface : IX11GLWindowSurface
    {
        public nint Handle => Window;

        public int PixelWidth { get; }

        public int PixelHeight { get; }

        public double DpiScale { get; }

        // X11 needs both the Display* and the integer screen number to uniquely identify an
        // output. Display* goes into NativeHandle (and IdLow for structural equality);
        // VisualInfo.Screen rides in IdHigh as the secondary index. Core type stays platform-
        // neutral; the X11-specific packing lives here.
        public PlatformDisplayIdentity DisplayIdentity =>
            Display == 0 ? default : new PlatformDisplayIdentity((ulong)Display, VisualInfo.Screen, Display);

        public nint Display { get; }

        public nint Window { get; }

        public X11GLVisualInfo VisualInfo { get; }

        public bool PreferImmediatePresent { get; }

        public X11GLWindowSurface(nint display, nint window, X11GLVisualInfo visualInfo, double dpiScale, int pixelWidth, int pixelHeight, bool preferImmediatePresent)
        {
            Display = display;
            Window = window;
            VisualInfo = visualInfo;
            DpiScale = dpiScale <= 0 ? 1.0 : dpiScale;
            PixelWidth = pixelWidth;
            PixelHeight = pixelHeight;
            PreferImmediatePresent = preferImmediatePresent;
        }
    }
}
