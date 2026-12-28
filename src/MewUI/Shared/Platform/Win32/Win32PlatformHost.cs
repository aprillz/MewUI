using System.Diagnostics;
using System.Runtime.InteropServices;

using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Native;
using Aprillz.MewUI.Native.Constants;
using Aprillz.MewUI.Native.Structs;

using Microsoft.Win32;

namespace Aprillz.MewUI.Platform.Win32;

/// <summary>
/// Win32 platform host: owns the window class, the message loop and the per-process services (clipboard,
/// dialogs, shell icons).
/// </summary>
public sealed partial class Win32PlatformHost : IPlatformHost
{
    /// <summary>The identifier the platform registers under.</summary>
    public const string PlatformIdentifier = "Win32";

    internal const string WindowClassName = "AprillzMewUIWindow";

    private readonly Dictionary<nint, Win32WindowBackend> _windows = new();
    private readonly List<Win32WindowBackend> _renderBackends = new(capacity: 8);
    private WndProc? _wndProcDelegate;
    private bool _running;
    private ushort _classAtom;
    private nint _classNamePtr;
    private nint _moduleHandle;
    private SynchronizationContext? _previousSynchronizationContext;
    private nint _dispatcherHwnd;
    // Hidden top-level window that hears session-end queries, which a message-only window never receives.
    private nint _sessionHwnd;
    private Win32Dispatcher? _dispatcher;
    private Application? _app;
    private int _renderRequested;
    private nint _renderEvent;
    private nint _frameBudgetTimer;
    private bool _frameBudgetTimerResolved;
    // Refresh rate in Hz, 0 before it is read and -1 when the driver reports no usable rate.
    private int _displayRefreshHz;
    private long _displayRefreshReadAt;

    // Re-read so a window moved to another monitor picks up that monitor's rate, without paying a
    // device context per frame.
    private const int REFRESH_RECHECK_SECONDS = 2;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    /// <summary>
    /// Gets the system UI font family, queried once so registration can report it without a host instance.
    /// </summary>
    internal static string SystemFontFamily { get; } = QuerySystemFontFamily();

    /// <summary>Gets the platform's default font family name.</summary>
    public string DefaultFontFamily => SystemFontFamily;

    /// <summary>Gets the platform's default font fallback chain, tried in order when a glyph is missing from the primary font.</summary>
    public IReadOnlyList<string> DefaultFontFallbacks { get; } = BuildDefaultFontFallbacks();

    private static string[] BuildDefaultFontFallbacks()
    {
        var locale = Rendering.FontFallback.ResolvedLocale;
        var cjk = Rendering.FontFallback.OrderCjkByLocale(locale,
            kr: "Malgun Gothic", jp: "Yu Gothic UI",
            sc: "Microsoft YaHei UI", tc: "Microsoft JhengHei UI");

        var chain = new List<string>(12) { "Segoe UI Emoji" };
        chain.AddRange(cjk);
        chain.AddRange([
            "Segoe UI", "Segoe UI Symbol", "Segoe UI Historic",
            "Cambria Math",
        ]);
        return [.. chain];
    }

    private static string QuerySystemFontFamily()
    {
        try
        {
            // NONCLIENTMETRICS size varies by Windows version.
            // On Vista+ the struct is 504 bytes (with iPaddedBorderWidth).
            const int NONCLIENTMETRICS_SIZE = 504;
            const int LOGFONT_FACENAME_OFFSET = 436; // offset 408 (lfMessageFont) + 28 (lfFaceName in LOGFONT)

            nint buffer = Marshal.AllocHGlobal(NONCLIENTMETRICS_SIZE);
            try
            {
                Marshal.WriteInt32(buffer, NONCLIENTMETRICS_SIZE); // cbSize
                if (User32.SystemParametersInfo(User32.SPI_GETNONCLIENTMETRICS, (uint)NONCLIENTMETRICS_SIZE, buffer, 0))
                {
                    unsafe
                    {
                        char* faceName = (char*)((byte*)buffer + LOGFONT_FACENAME_OFFSET);
                        var name = new string(faceName);
                        if (!string.IsNullOrWhiteSpace(name))
                            return name;
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
        }

        return "Segoe UI";
    }

    /// <summary>Gets the platform message box service.</summary>
    public IMessageBoxService MessageBox { get; } = new Win32MessageBoxService();

    /// <summary>Gets the platform file dialog service.</summary>
    public IFileDialogService FileDialog { get; } = new Win32FileDialogService();

    /// <summary>Gets the shell icon provider.</summary>
    public IShellIconProvider ShellIconProvider { get; } = new WindowsShellIconProvider();

    /// <summary>Gets the mounted volume enumerator.</summary>
    public IMountedVolumeProvider MountedVolumeProvider { get; } = new WindowsMountedVolumeProvider();

    /// <summary>Gets the provider of the file dialog's sidebar places.</summary>
    public IPlacesProvider PlacesProvider { get; } = new WindowsPlacesProvider();

    /// <summary>Gets the platform clipboard service.</summary>
    public IClipboardService Clipboard { get; } = new Win32ClipboardService();

    /// <summary>Creates a window backend for <paramref name="window"/>.</summary>
    public IWindowBackend CreateWindowBackend(Window window) => new Win32WindowBackend(this, window);

    bool IPlatformHost.IsTrayIconSupported => true;

    ITrayIconBackend? IPlatformHost.CreateTrayIconBackend(Controls.TrayIcon trayIcon) => new Win32TrayIconBackend(trayIcon);

    void IPlatformHost.ApplyApplicationId(string applicationId)
        => Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(applicationId));

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetCurrentProcessExplicitAppUserModelID(string appId);

    /// <summary>Creates a UI dispatcher associated with <paramref name="windowHandle"/>.</summary>
    public IDispatcher CreateDispatcher(nint windowHandle) => new Win32Dispatcher(windowHandle);

    /// <summary>Gets the system DPI used when no window handle is available.</summary>
    public uint GetSystemDpi() => Win32DpiApiResolver.GetSystemDpi();

    /// <summary>Gets the current system theme variant.</summary>
    public ThemeVariant GetSystemThemeVariant() => GetSystemThemeVariantFromRegistry();

    /// <summary>Gets the DPI of the window <paramref name="hwnd"/>.</summary>
    public uint GetDpiForWindow(nint hwnd) => Win32DpiApiResolver.GetDpiForWindow(hwnd);

    /// <summary>Enables per-monitor DPI awareness; returns whether the process is now per-monitor aware.</summary>
    public bool EnablePerMonitorDpiAwareness() => Win32DpiApiResolver.EnablePerMonitorDpiAwareness();

    /// <summary>Returns the system metric <paramref name="nIndex"/> scaled for <paramref name="dpi"/>.</summary>
    public int GetSystemMetricsForDpi(int nIndex, uint dpi) => Win32DpiApiResolver.GetSystemMetricsForDpi(nIndex, dpi);

    private static ThemeVariant GetSystemThemeVariantFromRegistry()
    {
        try
        {
            // Windows app theme (Light/Dark) is commonly exposed via registry.
            // 1 = light, 0 = dark
            // HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme (DWORD)
#pragma warning disable CA1416 // Validate platform compatibility
            object? v = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",
                null);
#pragma warning restore CA1416 // Validate platform compatibility

            if (v is int i)
            {
                return i == 0 ? ThemeVariant.Dark : ThemeVariant.Light;
            }

            if (v is uint u)
            {
                return u == 0 ? ThemeVariant.Dark : ThemeVariant.Light;
            }
        }
        catch
        {
            // Best-effort. If registry access fails, fallback to Light.
        }

        return ThemeVariant.Light;
    }

    internal void RegisterWindow(nint hwnd, Win32WindowBackend backend) => _windows[hwnd] = backend;

    internal void UnregisterWindow(nint hwnd)
    {
        // The shutdown decision is owned by Application.UnregisterWindow (ShutdownMode-aware); the
        // host only drops its routing entry here.
        _windows.Remove(hwnd);
    }

    /// <summary>Runs the message loop until the application quits; <paramref name="mainWindow"/> is shown first, or no window when <see langword="null"/>.</summary>
    public void Run(Application app, Window? mainWindow)
    {
        try
        {
            DpiHelper.EnablePerMonitorDpiAwareness();
            RegisterWindowClass();

            _running = true;

            _previousSynchronizationContext = SynchronizationContext.Current;
            EnsureDispatcher(app);
            _app = app;
            CreateSessionWindow();

            EnsureRenderEvent();

            // Initialize and apply System theme at startup (best-effort).
            app.NotifySystemThemeChanged();

            // Show after dispatcher is ready so timers/postbacks work immediately (WPF-style dispatcher lifetime).
            app.OnHostLoopStarting(mainWindow);

            PumpLoop(null);
        }
        finally
        {
            Shutdown(app);
        }
    }

    /// <summary>
    /// Runs the message/render loop until the app quits and, when <paramref name="keepRunning"/> is supplied,
    /// until it returns false. Shared by <see cref="Run"/> and <see cref="RunNestedLoop"/>.
    /// </summary>
    private void PumpLoop(Func<bool>? keepRunning)
    {
        var app = _app!;
        var scheduler = app.RenderLoopSettings;
        long ticksPerSecond = Stopwatch.Frequency;
        long lastFrameTicks = Stopwatch.GetTimestamp();

        while (_running && (keepRunning == null || keepRunning()))
        {
            if (scheduler.RunsContinuously(AnyWindowOnScreen()))
            {
                bool anyWindowOnScreen;
                try
                {
                    ProcessMessages();
                    if (!_running) break;

                    // Dispatch may have ended continuous rendering. Hand pending invalidations
                    // back to the request-driven path before choosing who paces the next frame.
                    anyWindowOnScreen = AnyWindowOnScreen();
                    if (!scheduler.RunsContinuously(anyWindowOnScreen))
                    {
                        SchedulePendingFrames(scheduler);
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    if (!HandleLoopException(app, ex)) break;
                    continue;
                }

                int fps = GetFrameCap(scheduler, anyWindowOnScreen);
                bool canWait = false;
                try
                {
                    scheduler.LoopPacesFrames = fps > 0;
                    canWait = RenderContinuousWindows(scheduler);
                }
                catch (Exception ex)
                {
                    if (!HandleLoopException(app, ex)) break;
                }
                finally
                {
                    scheduler.LoopPacesFrames = false;
                }

                if (fps > 0)
                {
                    long frameTicks = ticksPerSecond / fps;
                    long deadline = lastFrameTicks + frameTicks;
                    if (scheduler.TargetFps <= 0 && DisplayClock.TryRead(fps, out long lastRefresh, out long period))
                    {
                        frameTicks = period;
                        deadline = DisplayClock.Align(lastFrameTicks + period, lastRefresh, period);
                    }

                    WaitForFrameBudget(deadline, ticksPerSecond);

                    // Advance the deadline instead of restarting from now, so a frame that overran is not
                    // paid for twice. A deadline further behind than one frame is abandoned rather than
                    // chased, which would burst frames after a stall.
                    lastFrameTicks = deadline;
                    long lag = Stopwatch.GetTimestamp() - lastFrameTicks;
                    if (lag > frameTicks)
                    {
                        lastFrameTicks = Stopwatch.GetTimestamp();
                    }
                }
                else
                {
                    // Input, worker completion and render requests all wake this wait.
                    uint timeout = canWait && _running && _dispatcher?.HasDeferredWork != true ? uint.MaxValue : 0;
                    WaitForMessagesOrRender(timeout, renderOnSignal: false);
                }
            }
            else
            {
                try
                {
                    WaitForMessagesOrRender(_dispatcher?.HasDeferredWork == true ? 0 : 0xFFFFFFFF, renderOnSignal: true);
                    if (_running)
                    {
                        ProcessMessages();
                    }
                    if (_running && _dispatcher?.HasDeferredWork == true)
                    {
                        _dispatcher.ResumeDeferredWork();
                    }
                    if (_running)
                    {
                        SchedulePendingFrames(scheduler);
                    }
                }
                catch (Exception ex)
                {
                    if (!HandleLoopException(app, ex)) break;
                }
            }
        }
    }

    /// <summary>
    /// Runs a nested message loop that pumps events and rendering until <paramref name="keepRunning"/> returns
    /// <see langword="false"/> or the application quits; does nothing when the main loop is not running.
    /// </summary>
    public void RunNestedLoop(Func<bool> keepRunning)
    {
        ArgumentNullException.ThrowIfNull(keepRunning);
        if (_running)
        {
            PumpLoop(keepRunning);
        }
    }

    /// <summary>
    /// Returns true if the exception was handled and the loop can continue.
    /// Returns false if fatal - caller should break.
    /// </summary>
    private bool HandleLoopException(Application app, Exception ex)
    {
        if (app.TryHandleDispatcherException(ex))
            return true;

        app.NotifyFatalDispatcherException(ex);
        _running = false;
        User32.PostQuitMessage(0);
        return false;
    }

    /// <summary>Requests that the message loop terminates; marshalled to the UI thread when called from another thread.</summary>
    public void Quit(Application app)
    {
        var dispatcher = _dispatcher;
        if (dispatcher != null && !dispatcher.IsOnUIThread)
        {
            // PostQuitMessage targets the calling thread's own queue, and the loop can be parked in an
            // infinite wait, so the request is marshalled instead of being posted from here.
            dispatcher.BeginInvoke(() => Quit(app));
            return;
        }

        _running = false;
        User32.PostQuitMessage(0);
    }

    /// <summary>Gets the cursor position in screen pixels.</summary>
    public Point GetCursorScreenPosition()
    {
        return User32.GetCursorPos(out var pt) ? new Point(pt.x, pt.y) : default;
    }

    /// <summary>Gets the DPI of the monitor containing <paramref name="screenPositionPx"/>, or the system DPI when none does.</summary>
    public uint GetDpiForPoint(Point screenPositionPx)
    {
        const uint MonitorDefaultToNearest = 2;
        var point = new POINT((int)Math.Round(screenPositionPx.X), (int)Math.Round(screenPositionPx.Y));
        var monitor = User32.MonitorFromPoint(point, MonitorDefaultToNearest);
        if (monitor != 0)
        {
            uint dpi = Win32DpiApiResolver.GetDpiForMonitor(monitor);
            if (dpi > 0)
            {
                return dpi;
            }
        }
        return GetSystemDpi();
    }

    /// <summary>Gets the work area, in screen pixels, of the monitor containing <paramref name="screenPositionPx"/>; empty when none does.</summary>
    public Rect GetWorkAreaForPoint(Point screenPositionPx)
    {
        const uint MonitorDefaultToNearest = 2;
        var point = new POINT((int)Math.Round(screenPositionPx.X), (int)Math.Round(screenPositionPx.Y));
        var monitor = User32.MonitorFromPoint(point, MonitorDefaultToNearest);
        if (monitor != 0)
        {
            var info = MONITORINFO.Create();
            if (User32.GetMonitorInfo(monitor, ref info))
            {
                var work = info.rcWork;
                return new Rect(work.left, work.top, work.Width, work.Height);
            }
        }
        return default;
    }

    // WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE provide a click-through, non-activating overlay.
    /// <summary>Gets whether a click-through, non-activating, transparent overlay window can be composited; always <see langword="true"/> here.</summary>
    public bool SupportsTransparentOverlay => true;

    /// <summary>
    /// Processes pending messages without entering a full message loop; obsolete, await asynchronous work, use
    /// the dispatcher, or run an explicit nested loop via <see cref="RunNestedLoop"/> instead.
    /// </summary>
    public void DoEvents()
    {
        MSG msg;
        while (User32.PeekMessage(out msg, 0, 0, 0, 1)) // PM_REMOVE = 1
        {
            try
            {
                User32.TranslateMessage(ref msg);
                User32.DispatchMessage(ref msg);
            }
            catch (Exception ex)
            {
                if (!Application.IsRunning || !Application.Current.TryHandleDispatcherException(ex))
                {
                    if (Application.IsRunning)
                        Application.Current.NotifyFatalDispatcherException(ex);
                    _running = false;
                    User32.PostQuitMessage(0);
                    break;
                }
            }
        }
    }

    private void RegisterWindowClass()
    {
        _wndProcDelegate = WndProc;
        var wndProcPtr = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate);

        _moduleHandle = Kernel32.GetModuleHandle(null);
        _classNamePtr = Marshal.StringToHGlobalUni(WindowClassName);

        var wndClass = WNDCLASSEX.Create();
        // CS_OWNDC is important for stable OpenGL (WGL) contexts; it is harmless for other backends.
        wndClass.style = ClassStyles.CS_HREDRAW | ClassStyles.CS_VREDRAW | ClassStyles.CS_DBLCLKS | ClassStyles.CS_OWNDC;
        wndClass.lpfnWndProc = wndProcPtr;
        wndClass.cbClsExtra = 0;
        wndClass.cbWndExtra = 0;
        wndClass.hInstance = _moduleHandle;
        wndClass.hIcon = User32.LoadIcon(_moduleHandle, 0);
        wndClass.hCursor = User32.LoadCursor(0, SystemCursors.IDC_ARROW);
        wndClass.hbrBackground = 0;
        wndClass.lpszMenuName = 0;
        wndClass.lpszClassName = _classNamePtr;
        wndClass.hIconSm = 0;

        _classAtom = User32.RegisterClassEx(ref wndClass);
        if (_classAtom == 0)
        {
            Marshal.FreeHGlobal(_classNamePtr);
            _classNamePtr = 0;
            throw new InvalidOperationException($"Failed to register window class. Error: {Marshal.GetLastWin32Error()}");
        }
    }

    private nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WindowMessages.WM_SETTINGCHANGE ||
            msg == WindowMessages.WM_THEMECHANGED ||
            msg == WindowMessages.WM_SYSCOLORCHANGE)
        {
            _app?.NotifySystemThemeChanged();
        }

        if (hWnd == _dispatcherHwnd)
        {
            switch (msg)
            {
                case Win32Dispatcher.WM_INVOKE:
                    _dispatcher?.ClearInvokeRequest();
                    _dispatcher?.ProcessWorkItems();
                    return 0;

                case WindowMessages.WM_TIMER:
                    if (_dispatcher?.ProcessTimer((nuint)wParam) == true)
                    {
                        return 0;
                    }
                    return 0;
            }
        }

        if (hWnd == _sessionHwnd && _sessionHwnd != 0)
        {
            switch (msg)
            {
                case WindowMessages.WM_QUERYENDSESSION:
                    return QueryEndSession(lParam);

                case WindowMessages.WM_ENDSESSION:
                    EndSession(wParam != 0);
                    return 0;
            }
        }

        if (_windows.TryGetValue(hWnd, out var backend))
        {
            try
            {
                return backend.ProcessMessage(msg, wParam, lParam);
            }
            catch (Exception ex)
            {
                if (!Application.Current.TryHandleDispatcherException(ex))
                {
                    Application.Current.NotifyFatalDispatcherException(ex);
                    _running = false;
                    User32.PostQuitMessage(0);
                }
                return 0;
            }
        }

        return User32.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    internal void RequestRender()
    {
        if (_renderEvent == 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref _renderRequested, 1) == 0)
        {
            Kernel32.SetEvent(_renderEvent);
        }
    }

    private bool AnyWindowOnScreen()
    {
        foreach (var backend in _windows.Values)
        {
            if (backend.IsOnScreen)
            {
                return true;
            }
        }

        return false;
    }

    private void SchedulePendingFrames(RenderLoopSettings settings)
    {
        long earliest = long.MaxValue;
        foreach (var backend in _windows.Values)
        {
            if (backend.HasFrameDue)
            {
                earliest = Math.Min(earliest, backend.NextRequestedFrameTicks);
            }
        }

        if (earliest == long.MaxValue)
        {
            return;
        }

        RequestRender();
        // Leave the request signaled while waiting. A message can make another window ready sooner.
        if (earliest > 0 && !settings.IsContinuous)
        {
            WaitForFrameBudget(earliest, Stopwatch.Frequency, returnOnMessage: true);
        }
    }

    private void RenderInvalidatedWindows()
    {
        if (_windows.Count == 0)
        {
            return;
        }

        _renderBackends.Clear();
        foreach (var backend in _windows.Values)
        {
            if (backend.HasFrameDue)
            {
                _renderBackends.Add(backend);
            }
        }

        if (_renderBackends.Count == 0)
        {
            return;
        }

        for (int i = 0; i < _renderBackends.Count; i++)
        {
            var backend = _renderBackends[i];
            if (backend.UseHostFramePacing)
            {
                long now = Stopwatch.GetTimestamp();
                long deadline = backend.NextRequestedFrameTicks;
                int fps = GetFrameCap(_app!.RenderLoopSettings, anyWindowOnScreen: true);
                long interval = fps > 0 ? Stopwatch.Frequency / fps : 0;
                if (deadline > now && deadline - now <= interval)
                {
                    continue;
                }

                // Keep a steady cadence across timer jitter, but never catch up after an idle period.
                backend.NextRequestedFrameTicks = (deadline <= now && now - deadline < interval / 2 ? deadline : now) + interval;
            }
            else
            {
                backend.NextRequestedFrameTicks = 0;
            }

            backend.RenderIfNeeded();
        }
    }

    private void RenderAllWindows()
    {
        if (_windows.Count == 0)
        {
            return;
        }

        _renderBackends.Clear();
        foreach (var backend in _windows.Values)
        {
            _renderBackends.Add(backend);
        }

        for (int i = 0; i < _renderBackends.Count; i++)
        {
            _renderBackends[i].RenderNow();
        }
    }

    /// <summary>
    /// Advances the shared animation pulse and renders every window that it or an invalidation asks to draw.
    /// A window's native move or size loop calls this from its timer, since the loop keeps this host's pump from running.
    /// </summary>
    /// <returns>Whether every window can wait for a message or an invalidation.</returns>
    internal bool RenderContinuousWindows(RenderLoopSettings settings)
    {
        using var pulse = AnimationManager.Instance.BeginPulse(settings);

        // VSync off removes the frame cap. It does not require recapturing an unchanged
        // worker scene. Explicit continuous rendering and animation still own their pulses.
        bool uncappedOnly = !settings.VSyncEnabled && settings.TargetFps <= 0 &&
            !settings.Continuous && !settings.AnimationActive && !pulse.HasApplicationRenderDemand;
        _renderBackends.Clear();
        foreach (var backend in _windows.Values)
        {
            if (!backend.IsOnScreen)
            {
                continue;
            }

            if (uncappedOnly && !backend.NeedsRender && backend.Window.CanWaitForWindowInvalidation)
            {
                continue;
            }

            if (pulse.ShouldRender(backend.Window, backend.NeedsRender))
            {
                _renderBackends.Add(backend);
            }
        }

        if (uncappedOnly && _windows.Count != 0 && _renderBackends.Count == 0)
        {
            return true;
        }

        for (int i = 0; i < _renderBackends.Count; i++)
        {
            _renderBackends[i].RenderNow();
        }

        return false;
    }

    /// <summary>
    /// Waits out the remainder of a frame budget. A high-resolution waitable timer keeps the wait accurate
    /// to well under a millisecond; where the system has none the wait falls back to the millisecond
    /// timeout, whose ~15.6 ms granularity is the historical behaviour.
    /// </summary>
    private void WaitForFrameBudget(long deadlineTicks, long ticksPerSecond, bool returnOnMessage = false)
    {
        nint timer = EnsureFrameBudgetTimer();

        // A pending render request must not cut the budget short: invalidation signals the render event on
        // every animation tick, so waiting on it here would drop the cap entirely. Input still wakes the
        // wait, and the loop re-enters until the deadline passes.
        while (_running)
        {
            long remaining = deadlineTicks - Stopwatch.GetTimestamp();
            if (remaining <= 0)
            {
                return;
            }

            if (_dispatcher?.HasDeferredWork == true &&
                remaining > (long)(DispatcherQueue.BackgroundSlice.TotalSeconds * ticksPerSecond))
            {
                ProcessMessages();
                _dispatcher?.ResumeDeferredWork();
                continue;
            }

            uint result;
            uint messageResult;
            if (timer == 0)
            {
                long waitMs = remaining * 1000 / ticksPerSecond;
                result = WaitWithoutRenderEvent(waitMs > 0 ? (uint)waitMs : 1, 0);
                messageResult = WaitConstants.WAIT_OBJECT_0;
            }
            else
            {
                // Negative due time is relative, in 100 ns units.
                long dueTime = -(remaining * 10_000_000 / ticksPerSecond);
                if (dueTime >= 0 || !Kernel32.SetWaitableTimer(timer, in dueTime, 0, 0, 0, false))
                {
                    return;
                }

                result = WaitWithoutRenderEvent(0xFFFFFFFF, timer);
                Kernel32.CancelWaitableTimer(timer);
                messageResult = WaitConstants.WAIT_OBJECT_0 + 1;
            }

            if (result == messageResult)
            {
                // MWMO_INPUTAVAILABLE returns for a message that was already seen, so leaving the queue
                // untouched would wake this wait again at once and spend the rest of the budget spinning.
                // The dispatcher posts one wake message per animated frame, which is exactly that case.
                ProcessMessages();
                if (returnOnMessage)
                {
                    return;
                }
            }
        }
    }

    private static uint WaitWithoutRenderEvent(uint timeoutMs, nint extraHandle)
    {
        unsafe
        {
            if (extraHandle == 0)
            {
                return User32.MsgWaitForMultipleObjectsEx(0, null, timeoutMs, WaitConstants.QS_ALLINPUT, WaitConstants.MWMO_INPUTAVAILABLE);
            }

            nint* handles = stackalloc nint[1];
            handles[0] = extraHandle;
            return User32.MsgWaitForMultipleObjectsEx(1, handles, timeoutMs, WaitConstants.QS_ALLINPUT, WaitConstants.MWMO_INPUTAVAILABLE);
        }
    }

    private int GetFrameCap(RenderLoopSettings settings, bool anyWindowOnScreen)
        => settings.EffectiveFrameCap(
            (settings.VSyncEnabled || !anyWindowOnScreen) && settings.TargetFps <= 0 ? GetDisplayRefreshHz() : 0,
            anyWindowOnScreen);

    /// <summary>
    /// Returns the refresh rate the loop should hold itself to: the fastest among the monitors currently
    /// hosting a window, so a window on a 144 Hz screen is not capped to a 60 Hz primary. Falls back to
    /// the primary monitor, and to 0 when no rate is reported.
    /// </summary>
    private unsafe int GetDisplayRefreshHz()
    {
        long now = Stopwatch.GetTimestamp();
        if (_displayRefreshHz != 0 && now - _displayRefreshReadAt < Stopwatch.Frequency * REFRESH_RECHECK_SECONDS)
        {
            return Math.Max(0, _displayRefreshHz);
        }

        _displayRefreshReadAt = now;
        int best = 0;
        foreach (var backend in _windows.Values)
        {
            if (backend.Handle == 0)
            {
                continue;
            }

            var monitor = User32.MonitorFromWindow(backend.Handle, MONITOR_DEFAULTTONEAREST);
            var info = MONITORINFOEX.Create();
            if (monitor == 0 || !User32.GetMonitorInfoEx(monitor, ref info))
            {
                continue;
            }

            // CreateDCW reads a null-terminated name without a length parameter.
            if (new ReadOnlySpan<char>(info.szDevice, MONITORINFOEX.DEVICE_NAME_CAPACITY).Contains('\0'))
            {
                best = Math.Max(best, ReadRefreshHz(info.szDevice));
            }
        }

        if (best == 0)
        {
            best = ReadRefreshHz(null);
        }

        _displayRefreshHz = best > 0 ? best : -1;
        return Math.Max(0, _displayRefreshHz);
    }

    /// <summary>Reads one display device's refresh rate, or the primary monitor's when the name is null.</summary>
    private static unsafe int ReadRefreshHz(char* deviceName)
    {
        nint hdc = deviceName == null ? User32.GetDC(0) : Gdi32.CreateDC(deviceName, deviceName, null, 0);
        if (hdc == 0)
        {
            return 0;
        }

        try
        {
            // 0 and 1 both mean "hardware default" rather than a rate.
            int refresh = Gdi32.GetDeviceCaps(hdc, Gdi32.VREFRESH);
            return refresh > 1 ? refresh : 0;
        }
        finally
        {
            if (deviceName == null)
            {
                User32.ReleaseDC(0, hdc);
            }
            else
            {
                Gdi32.DeleteDC(hdc);
            }
        }
    }

    private nint EnsureFrameBudgetTimer()
    {
        if (_frameBudgetTimerResolved)
        {
            return _frameBudgetTimer;
        }

        _frameBudgetTimerResolved = true;
        _frameBudgetTimer = Kernel32.CreateWaitableTimerEx(
            0,
            null,
            Kernel32.CREATE_WAITABLE_TIMER_MANUAL_RESET | Kernel32.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
            Kernel32.TIMER_ALL_ACCESS);

        if (_frameBudgetTimer == 0)
        {
            DiagLog.Write("[win32] high-resolution frame timer unavailable; frame pacing uses millisecond waits");
        }

        return _frameBudgetTimer;
    }

    private void WaitForMessagesOrRender(uint timeoutMs, bool renderOnSignal)
        => WaitForMessagesOrRender(timeoutMs, renderOnSignal, extraHandle: 0);

    private void WaitForMessagesOrRender(uint timeoutMs, bool renderOnSignal, nint extraHandle)
    {
        if (_renderEvent == 0 && extraHandle == 0)
        {
            if (timeoutMs == 0)
            {
                return;
            }

            Thread.Sleep(timeoutMs == 0xFFFFFFFF ? 1 : (int)timeoutMs);
            return;
        }

        unsafe
        {
            nint* handles = stackalloc nint[2];
            uint count = 0;
            uint renderIndex = uint.MaxValue;
            if (_renderEvent != 0)
            {
                renderIndex = count;
                handles[count++] = _renderEvent;
            }
            if (extraHandle != 0)
            {
                handles[count++] = extraHandle;
            }

            uint result = User32.MsgWaitForMultipleObjectsEx(
                count,
                handles,
                timeoutMs,
                WaitConstants.QS_ALLINPUT,
                WaitConstants.MWMO_INPUTAVAILABLE);

            if (result == WaitConstants.WAIT_OBJECT_0 + renderIndex)
            {
                Interlocked.Exchange(ref _renderRequested, 0);
                if (renderOnSignal)
                {
                    RenderInvalidatedWindows();
                }
            }
        }
    }

    private void ProcessMessages()
    {
        MSG msg;
        while (User32.PeekMessage(out msg, 0, 0, 0, 1)) // PM_REMOVE
        {
            if (msg.message == WindowMessages.WM_QUIT)
            {
                _running = false;
                break;
            }

            User32.TranslateMessage(ref msg);
            User32.DispatchMessage(ref msg);
        }
    }

    private void EnsureRenderEvent()
    {
        if (_renderEvent != 0)
        {
            return;
        }

        _renderEvent = Kernel32.CreateEvent(0, bManualReset: false, bInitialState: false, 0);
        if (_renderEvent == 0)
        {
            throw new InvalidOperationException($"Failed to create render event. Error: {Marshal.GetLastWin32Error()}");
        }
    }

    private void EnsureDispatcher(Application app)
    {
        if (_dispatcher != null && _dispatcherHwnd != 0)
        {
            app.Dispatcher = _dispatcher;
            SynchronizationContext.SetSynchronizationContext(_dispatcher);
            return;
        }

        const nint HWND_MESSAGE = -3;
        _dispatcherHwnd = User32.CreateWindowEx(
            0,
            WindowClassName,
            "AprillzMewUI_Dispatcher",
            dwStyle: 0,
            x: 0,
            y: 0,
            nWidth: 0,
            nHeight: 0,
            hWndParent: HWND_MESSAGE,
            hMenu: 0,
            hInstance: _moduleHandle,
            lpParam: 0);

        if (_dispatcherHwnd == 0)
        {
            throw new InvalidOperationException($"Failed to create dispatcher window. Error: {Marshal.GetLastWin32Error()}");
        }

        _dispatcher = new Win32Dispatcher(_dispatcherHwnd);
        app.Dispatcher = _dispatcher;
        SynchronizationContext.SetSynchronizationContext(_dispatcher);
    }

    private void CreateSessionWindow()
    {
        if (_sessionHwnd != 0)
        {
            return;
        }

        // Never shown; a tool window style keeps it out of the taskbar and Alt+Tab even so.
        _sessionHwnd = User32.CreateWindowEx(
            WindowStylesEx.WS_EX_TOOLWINDOW,
            WindowClassName,
            "AprillzMewUI_Session",
            dwStyle: WindowStyles.WS_POPUP,
            x: 0,
            y: 0,
            nWidth: 0,
            nHeight: 0,
            hWndParent: 0,
            hMenu: 0,
            hInstance: _moduleHandle,
            lpParam: 0);
    }

    /// <summary>
    /// Answers whether the session may end: the application hears the request and its windows are asked to
    /// close. The answer is due before returning, so a window whose Closing waits on the user blocks the end
    /// of the session; Windows then lists the app as preventing it, and the app quits once the user decides.
    /// </summary>
    private nint QueryEndSession(nint lParam)
    {
        const long ENDSESSION_CRITICAL = 0x40000000;
        var app = _app;
        if (app == null || !_running)
        {
            return 1;
        }

        if ((lParam & ENDSESSION_CRITICAL) != 0)
        {
            // The session ends whatever the answer, so nothing is asked.
            Application.Shutdown();
            return 1;
        }

        bool? granted = null;
        app.RequestShutdownFromSystem(result => granted = result);
        if (granted == null)
        {
            // Windows close through posted messages, so they are pumped here until the request is decided.
            RunNestedLoop(() => granted == null && !app.IsSystemQuitWaitingOnDecision);
        }

        return granted == true ? 1 : 0;
    }

    private void EndSession(bool ending)
    {
        // The process can end at any moment after this returns; the run is told to end in case it still goes on.
        if (ending && _running)
        {
            Application.Shutdown();
        }
    }

    private void Shutdown(Application app)
    {
        SynchronizationContext.SetSynchronizationContext(_previousSynchronizationContext);
        app.Dispatcher = null;
        _app = null;

        // A posted WM_CLOSE would never be delivered now; DestroyWindow runs WM_DESTROY and takes owned windows.
        foreach (var hwnd in ArrayCopy.Keys(_windows))
        {
            if (User32.IsWindow(hwnd))
            {
                User32.DestroyWindow(hwnd);
            }
        }
        _windows.Clear();

        if (_sessionHwnd != 0 && User32.IsWindow(_sessionHwnd))
        {
            User32.DestroyWindow(_sessionHwnd);
        }
        _sessionHwnd = 0;

        _dispatcher = null;
        if (_dispatcherHwnd != 0 && User32.IsWindow(_dispatcherHwnd))
        {
            User32.DestroyWindow(_dispatcherHwnd);
        }
        _dispatcherHwnd = 0;

        if (_renderEvent != 0)
        {
            Kernel32.CloseHandle(_renderEvent);
            _renderEvent = 0;
        }

        if (_frameBudgetTimer != 0)
        {
            Kernel32.CloseHandle(_frameBudgetTimer);
            _frameBudgetTimer = 0;
        }
        _frameBudgetTimerResolved = false;

        if (_classAtom != 0)
        {
            User32.UnregisterClass(WindowClassName, _moduleHandle);
            _classAtom = 0;
        }

        if (_classNamePtr != 0)
        {
            Marshal.FreeHGlobal(_classNamePtr);
            _classNamePtr = 0;
        }
    }

    /// <summary>Does nothing; the host releases its native resources when the message loop ends.</summary>
    public void Dispose() { }
}
