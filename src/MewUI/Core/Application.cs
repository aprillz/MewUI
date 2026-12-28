using System.Runtime.InteropServices;

using Aprillz.MewUI.Platform;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Resources;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI;

/// <summary>
/// Represents the main application entry point and message loop.
/// </summary>
public sealed class Application
{
    private static Application? _current;
    private static readonly object _syncLock = new();

    private static Func<IGraphicsFactory>? _graphicsFactoryProvider;
    private static IGraphicsFactory? _defaultGraphicsFactory;
    private static Func<IPlatformHost>? _platformHostProvider;
    private static IPlatformHost? _defaultPlatformHost;

    // Surface-kind handshake: the platform host produces one native surface family and a backend
    // consumes a specific one. Both are recorded at registration so a mismatch fails immediately
    // with a clear error rather than at the first render's surface downcast.
    private static PlatformSurfaceKind? _platformSurfaceKind;
    private static PlatformSurfaceKind? _backendSurfaceKind;
    private static string? _platformSurfaceOrigin;
    private static string? _backendSurfaceOrigin;

    private Exception? _pendingFatalException;

    // Run-scoped state (window registry, main-window identity) and its ordered teardown. Non-null only
    // for the duration of a Run; created at run start, disposed at run end.
    private ApplicationRuntime? _runtime;
    private Action<string[]>? _startup;
    // The quit request from the system whose windows are closing; a repeated request joins it.
    private SystemQuitAttempt? _systemQuit;
    // Set by Shutdown; windows closing after it must not ask again, which would reset the exit code to 0.
    private volatile bool _shutdownRequested;

    /// <summary>
    /// Gets or sets when the run loop ends automatically as windows close; the default is
    /// <see cref="MewUI.ShutdownMode.OnLastWindowClose"/>.
    /// </summary>
    /// <remarks>
    /// Scoped to this run; configure it before the run through <see cref="AppOptions.ShutdownMode"/>,
    /// or assign it from the startup callback.
    /// </remarks>
    public ShutdownMode ShutdownMode { get; set; } = ShutdownMode.OnLastWindowClose;

    /// <summary>
    /// Gets or sets the window whose close ends the run under
    /// <see cref="MewUI.ShutdownMode.OnMainWindowClose"/>, or null when no window does.
    /// </summary>
    /// <remarks>
    /// Set by the window-based <see cref="Run(Window)"/> overloads; assign it to promote a window opened
    /// later, which is the only way a run started without a main window can use that mode.
    /// </remarks>
    public Window? MainWindow
    {
        get => _runtime?.MainWindow;
        set
        {
            if (_runtime != null)
            {
                _runtime.MainWindow = value;
            }
        }
    }
    private readonly ThemeManager _themeManager;
    private readonly Action _applySystemTheme;
    private Queue<Action>? _themeUpdates;
    private readonly RenderLoopSettings _renderLoopSettings = new();
    private IGraphicsFactory? _graphicsFactory;

    /// <summary>
    /// Occurs when an exception escapes the UI dispatcher work queue; setting
    /// <see cref="DispatcherUnhandledExceptionEventArgs.Handled"/> to true continues the run.
    /// </summary>
    public static event Action<DispatcherUnhandledExceptionEventArgs>? DispatcherUnhandledException;

    /// <summary>
    /// Gets the current application instance.
    /// </summary>
    public static Application Current => _current ?? throw new InvalidOperationException("Application not initialized. Call Application.Run() first.");

    /// <summary>
    /// Gets the identifier set with <see cref="ApplicationBuilderExtensions.WithApplicationId"/>, or null when none was set.
    /// </summary>
    public static string? ApplicationId { get; internal set; }

    /// <summary>
    /// Gets the currently active theme.
    /// </summary>
    public Theme Theme => _themeManager.CurrentTheme;

    private StyleSheet _styleSheet = CreateDefaultStyleSheet();

    /// <summary>
    /// Gets or sets the application-level style sheet, whose named styles are the fallback for all
    /// controls when no closer <see cref="MewUI.StyleSheet"/> is found in the context chain.
    /// </summary>
    /// <remarks>
    /// Replace the instance with a fully configured sheet to change application styles after live
    /// lookup begins.
    /// </remarks>
    public StyleSheet StyleSheet
    {
        get => _styleSheet;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_styleSheet, value))
            {
                return;
            }

            _styleSheet = value;
            var windows = _runtime?.SnapshotAllWindows() ?? Array.Empty<Window>();
            for (int i = 0; i < windows.Length; i++)
            {
                windows[i].RefreshStyles(scope: null, animate: true);
            }
        }
    }

    private static StyleSheet CreateDefaultStyleSheet()
        => new() { UsesFrameworkNamedStyles = true };

    /// <summary>
    /// Gets the render loop settings controlling frame scheduling.
    /// </summary>
    public RenderLoopSettings RenderLoopSettings => _renderLoopSettings;

    /// <summary>
    /// Occurs when the theme changes, with the old and new theme.
    /// </summary>
    public event Action<Theme, Theme>? ThemeChanged;

    /// <summary>
    /// Occurs when the operating system asks the application to quit, for example at logout, on platforms
    /// that report such requests. Set <see cref="ShutdownRequestedEventArgs.Cancel"/> to keep running;
    /// otherwise each window is asked to close, its <see cref="Window.Closing"/> able to keep it open, and
    /// the run ends once every window has closed.
    /// </summary>
    public event Action<ShutdownRequestedEventArgs>? ShutdownRequested;

    /// <summary>
    /// Occurs when the theme mode changes.
    /// </summary>
    public event Action? ThemeModeChanged;

    /// <summary>
    /// Gets the current theme mode.
    /// </summary>
    public ThemeVariant ThemeMode => _themeManager.Mode;

    /// <summary>
    /// Sets the theme mode and applies the resulting theme to all windows; same as
    /// <see cref="SetThemeMode"/>.
    /// </summary>
    public void SetTheme(ThemeVariant mode)
        => RunThemeUpdate(() => ApplyThemeChange(_themeManager.SetTheme(mode)));

    /// <summary>
    /// Applies the given theme to all windows as is, dropping any accent or metrics set before; the mode becomes Light or
    /// Dark to match its background, and a later <see cref="SetTheme(ThemeVariant)"/>, <see cref="SetAccent(Accent, Color?)"/>
    /// or <see cref="SetMetrics"/> returns to the built-in themes.
    /// </summary>
    public void SetTheme(Theme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        RunThemeUpdate(() => ApplyThemeChange(_themeManager.SetCustomTheme(theme)));
    }

    /// <summary>
    /// Sets the theme mode and applies the resulting theme to all windows.
    /// </summary>
    public void SetThemeMode(ThemeVariant mode) => SetTheme(mode);

    /// <summary>
    /// Sets a built-in accent, with an optional accent text color, and applies the resulting theme to all
    /// windows.
    /// </summary>
    public void SetAccent(Accent accent, Color? accentText = null)
        => RunThemeUpdate(() => ApplyThemeChange(_themeManager.SetAccent(accent, accentText)));

    /// <summary>
    /// Sets a custom accent color, with an optional accent text color, and applies the resulting theme to
    /// all windows.
    /// </summary>
    public void SetAccent(Color accent, Color? accentText = null)
        => RunThemeUpdate(() => ApplyThemeChange(_themeManager.SetAccent(accent, accentText)));

    /// <summary>
    /// Sets the metrics the built-in themes use, kept across later mode and accent changes, and applies the resulting
    /// theme to all windows.
    /// </summary>
    public void SetMetrics(ThemeMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        RunThemeUpdate(() => ApplyThemeChange(_themeManager.SetMetrics(metrics)));
    }

    /// <summary>
    /// Gets whether an application instance is running.
    /// </summary>
    public static bool IsRunning => _current != null;

    /// <summary>
    /// Gets the active platform host responsible for windowing and input.
    /// </summary>
    internal IPlatformHost PlatformHost { get; }

    /// <summary>
    /// Gets the appearance the operating system currently asks for, <see cref="ThemeVariant.Light"/> or
    /// <see cref="ThemeVariant.Dark"/>, whatever <see cref="ThemeMode"/> is.
    /// </summary>
    public ThemeVariant SystemThemeVariant => PlatformHost.GetSystemThemeVariant();

    /// <summary>
    /// Gets the services the running platform offers: clipboard, message boxes, file dialogs and the
    /// shell's file icons.
    /// </summary>
    /// <remarks>
    /// The host behind them stays internal.
    /// </remarks>
    public PlatformServices PlatformServices => _platformServices ??= new PlatformServices(PlatformHost);

    private PlatformServices? _platformServices;

    internal static event Action<IDispatcher?>? DispatcherChanged;

    /// <summary>
    /// Gets the UI dispatcher of the running application, or null before a run installs one.
    /// </summary>
    public IDispatcher? Dispatcher
    {
        get; internal set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            DispatcherChanged?.Invoke(value);
        }
    }

    /// <summary>
    /// Gets currently tracked windows for this application instance.
    /// </summary>
    public IReadOnlyList<Window> AllWindows => _runtime?.Windows ?? (IReadOnlyList<Window>)Array.Empty<Window>();

    private CommandScope? _commands;
    private CommandRouter? _commandRouter;
    private InputMap? _inputMap;

    /// <summary>
    /// Gets the application-level command scope, the last stage of command routing.
    /// </summary>
    public CommandScope Commands => _commands ??= new CommandScope();

    /// <summary>
    /// Gets the router for surfaces that run commands without a window, such as a tray icon's menu. It resolves the
    /// target's scope chain and then <see cref="Commands"/>; handlers receive a null <see cref="CommandContext.Window"/>.
    /// </summary>
    public CommandRouter CommandRouter => _commandRouter ??= new CommandRouter(window: null);

    /// <summary>
    /// Gets the application-level input map, pre-populated with the standard edit gestures.
    /// </summary>
    public InputMap InputMap => _inputMap ??= CreateDefaultInputMap();

    internal static CommandScope? CurrentCommandScopeOrNull => _current?._commands;

    internal static InputMap? CurrentInputMapOrNull => _current != null ? _current.InputMap : null;

    internal Window[] SnapshotWindows() => _runtime?.SnapshotWindows() ?? Array.Empty<Window>();

    internal Window[] SnapshotAllWindows() => _runtime?.SnapshotAllWindows() ?? Array.Empty<Window>();

    private static InputMap CreateDefaultInputMap()
    {
        // Redo has no single cross-platform gesture; Primary+Y covers Windows/Linux convention and
        // Primary+Shift+Z covers the macOS convention, both routed to the same command.
        var map = new InputMap();
        map.Map(StandardCommands.Cut, new KeyGesture(Key.X, ModifierKeys.Primary));
        map.Map(StandardCommands.Copy, new KeyGesture(Key.C, ModifierKeys.Primary));
        map.Map(StandardCommands.Paste, new KeyGesture(Key.V, ModifierKeys.Primary));
        map.Map(StandardCommands.SelectAll, new KeyGesture(Key.A, ModifierKeys.Primary));
        map.Map(StandardCommands.Undo, new KeyGesture(Key.Z, ModifierKeys.Primary));
        map.Map(StandardCommands.Redo,
            new KeyGesture(Key.Y, ModifierKeys.Primary),
            new KeyGesture(Key.Z, ModifierKeys.Primary | ModifierKeys.Shift));
        return map;
    }

    /// <summary>
    /// Gets the name of the selected graphics backend, derived from <see cref="DefaultGraphicsFactory"/>
    /// for diagnostics.
    /// </summary>
    public static string SelectedGraphicsBackend
    {
        get
        {
            try
            {
                return DefaultGraphicsFactory.Backend;
            }
            catch
            {
                return "Unknown";
            }
        }
    }

    /// <summary>
    /// Gets the process-wide default graphics factory, which rendering code that may run before
    /// <see cref="Run(Window)"/> uses as a fallback.
    /// </summary>
    /// <remarks>
    /// Backend packages register the factory through <see cref="RegisterGraphicsFactory"/>; reading it
    /// before any backend registered throws <see cref="InvalidOperationException"/>.
    /// </remarks>
    public static IGraphicsFactory DefaultGraphicsFactory
    {
        // Application owns the single process-wide factory: the provider is invoked once and cached (no
        // per-class singleton). It is process-scoped, so it is not cleared or disposed across runs.
        get => _defaultGraphicsFactory ??= (_graphicsFactoryProvider ?? throw new InvalidOperationException(
            "No graphics backend registered. Add a backend package (Aprillz.MewUI.Backend.Direct2D / Gdi / MewVG.*)."))();
        internal set
        {
            ArgumentNullException.ThrowIfNull(value);
            EnsureNotRunning("graphics backend");
            _defaultGraphicsFactory = value;
        }
    }

    // Tooling assemblies decorate the platform host through this seam, registered from their own
    // composition entry point before the first host access. Registration can precede the platform
    // Register() call in Main; the wrap is applied when the host is finally resolved.
    internal static Func<IPlatformHost, IPlatformHost>? PlatformHostInterceptor { get; set; }

    /// <summary>The surface family the registered graphics backend consumes, or null before a backend registered.</summary>
    internal static PlatformSurfaceKind? RegisteredBackendSurfaceKind => _backendSurfaceKind;

    /// <summary>
    /// Whether the platform host draws every frame offscreen with no display connection, so a backend
    /// that needs one for offscreen rendering brings its own device; set by a headless host for its session.
    /// </summary>
    internal static bool RendersWithoutDisplay { get; set; }

    internal static IPlatformHost DefaultPlatformHost
    {
        get
        {
            if (_defaultPlatformHost == null)
            {
                var host = ResolvePlatformHost();
#if DEBUG
                host = MaybeTracePlatformHost(host);
#endif
                var interceptor = PlatformHostInterceptor;
                if (interceptor != null)
                {
                    host = interceptor(host);
                }
                _defaultPlatformHost = host;
                ApplyPlatformFontDefaults(_defaultPlatformHost);
            }

            return _defaultPlatformHost;
        }
    }

    /// <summary>
    /// Gets the graphics factory bound to this running application instance (captured on first access).
    /// </summary>
    public IGraphicsFactory GraphicsFactory => _graphicsFactory ??= DefaultGraphicsFactory;

    /// <summary>
    /// Releases purgeable render-cache entries while keeping the active graphics factory and
    /// windows alive. Active/in-flight leases are retired and released only after their owners
    /// reach a backend-safe boundary.
    /// </summary>
    internal void TrimRenderCaches(RenderCacheTrimReason reason = RenderCacheTrimReason.Manual)
    {
        var dispatcher = Dispatcher;
        if (dispatcher != null && !dispatcher.IsOnUIThread)
        {
            dispatcher.Invoke(() => TrimRenderCaches(reason));
            return;
        }

        var factory = _graphicsFactory ?? Volatile.Read(ref _defaultGraphicsFactory);
        if (factory == null)
        {
            return;
        }

        factory.ResourceCache?.Trim(reason);
        if (factory is IBackendRenderCacheMaintenance backend)
        {
            backend.TrimBackendCaches(reason);
        }
        TextServices.TrimIfCreated(factory);
        DecodedPixelCache.Shared.Trim();
    }

    private void MaintainRenderCaches(RenderCacheMaintenanceMode mode)
    {
        var factory = _graphicsFactory ?? Volatile.Read(ref _defaultGraphicsFactory);
        if (factory == null)
        {
            return;
        }

        factory.ResourceCache?.Maintain(mode);
        if (factory is IBackendRenderCacheMaintenance backend)
        {
            backend.MaintainBackendCaches(mode);
        }

        if (mode is RenderCacheMaintenanceMode.MemoryPressure or RenderCacheMaintenanceMode.Shutdown)
        {
            TextServices.TrimIfCreated(factory);
            DecodedPixelCache.Shared.Trim();
        }
        else if (mode == RenderCacheMaintenanceMode.Idle)
        {
            DecodedPixelCache.Shared.Maintain();
        }
    }

    /// <summary>
    /// Runs the application with the specified main window; a second concurrent run in the process is
    /// rejected, and a run after a previous run returned (normally or by exception) is supported.
    /// </summary>
    public static void Run(Window mainWindow)
    {
        ArgumentNullException.ThrowIfNull(mainWindow);
        RunInternal(mainWindow, startup: null, shutdownMode: null);
    }

    /// <summary>
    /// Runs the application asynchronously, for hosts whose own event loop must keep running while the
    /// application runs.
    /// </summary>
    public static Task RunAsync(Window mainWindow, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mainWindow);
        return RunInternalAsync(mainWindow, startup: null, shutdownMode: null, cancellationToken);
    }

    /// <summary>
    /// Runs the application with the specified main window and invokes <paramref name="startup"/>
    /// on the UI thread after the dispatcher is installed and before the window is shown.
    /// </summary>
    public static void Run(Window mainWindow, Action startup)
    {
        ArgumentNullException.ThrowIfNull(mainWindow);
        ArgumentNullException.ThrowIfNull(startup);
        RunInternal(mainWindow, _ => startup(), shutdownMode: null);
    }

    /// <summary>
    /// Runs the application with the specified main window and invokes <paramref name="startup"/> with the
    /// command-line arguments on the UI thread after the dispatcher is installed and before the window is shown.
    /// </summary>
    public static void Run(Window mainWindow, Action<string[]> startup)
    {
        ArgumentNullException.ThrowIfNull(mainWindow);
        ArgumentNullException.ThrowIfNull(startup);
        RunInternal(mainWindow, startup, shutdownMode: null);
    }

    /// <summary>
    /// Runs the application without a main window and invokes <paramref name="startup"/> on the UI
    /// thread after the dispatcher is installed and before the platform message loop begins.
    /// </summary>
    public static void Run(Action startup)
    {
        ArgumentNullException.ThrowIfNull(startup);
        RunInternal(mainWindow: null, _ => startup(), shutdownMode: null);
    }

    /// <summary>
    /// Runs the application without a main window and invokes <paramref name="startup"/> with the
    /// command-line arguments on the UI thread after the dispatcher is installed and before the platform
    /// message loop begins.
    /// </summary>
    public static void Run(Action<string[]> startup)
    {
        ArgumentNullException.ThrowIfNull(startup);
        RunInternal(mainWindow: null, startup, shutdownMode: null);
    }

    internal static void RunInternal(Window? mainWindow, Action<string[]>? startup, ShutdownMode? shutdownMode)
    {
        if (_current != null)
        {
            throw new InvalidOperationException("Application is already running.");
        }

        lock (_syncLock)
        {
            if (_current != null)
            {
                throw new InvalidOperationException("Application is already running.");
            }

            Application? app = null;
            PosixSignalRegistration? terminateSignal = null;
            try
            {
                // Each run starts from a clean exit code so a previous run's Shutdown value cannot be
                // reported by this one.
                Environment.ExitCode = 0;
                var host = DefaultPlatformHost;
                app = new Application(host);
                _current = app;
                app._runtime = new ApplicationRuntime(app.MaintainRenderCaches);
                app._startup = startup;
                if (shutdownMode != null)
                {
                    app.ShutdownMode = shutdownMode.Value;
                }
                _ = app.Theme;
                if (mainWindow != null)
                {
                    app._runtime.MainWindow = mainWindow;
                    app.RegisterWindow(mainWindow);
                }
                terminateSignal = RegisterTerminateSignal();
                app.RunCore(mainWindow);
            }
            finally
            {
                terminateSignal?.Dispose();
                try
                {
                    if (app != null)
                    {
                        app._startup = null;
                        // Ordered teardown of run-scoped state (drag reset then registry clear).
                        app._runtime?.Dispose();
                        app._runtime = null;
                        if (app.Dispatcher != null)
                        {
                            app.Dispatcher = null;
                        }
                        else
                        {
                            // A host may fail before installing a dispatcher. Pre-run timers still
                            // need a deterministic runtime-end notification to release their static
                            // DispatcherChanged subscription.
                            DispatcherChanged?.Invoke(null);
                        }
                    }
                    else
                    {
                        // Default host/font initialization can fail before the Application object
                        // exists. This still terminates the attempted runtime for pre-run waiters.
                        DispatcherChanged?.Invoke(null);
                    }
                }
                finally
                {
                    _current = null;

                    // Platform hosts are run-scoped. Clear the process reference before disposing so a
                    // throwing Dispose cannot strand a stale host and prevent the next Application.Run.
                    var host = Interlocked.Exchange(ref _defaultPlatformHost, null);
                    host?.Dispose();
                }
            }
        }
    }

    internal static async Task RunInternalAsync(
        Window? mainWindow,
        Action<string[]>? startup,
        ShutdownMode? shutdownMode,
        CancellationToken cancellationToken = default)
    {
        Application app;
        lock (_syncLock)
        {
            if (_current != null)
            {
                throw new InvalidOperationException("Application is already running.");
            }

            Environment.ExitCode = 0;
            var host = DefaultPlatformHost;
            app = new Application(host);
            _current = app;
            app._runtime = new ApplicationRuntime(app.MaintainRenderCaches);
            app._startup = startup;
            if (shutdownMode != null)
            {
                app.ShutdownMode = shutdownMode.Value;
            }
            _ = app.Theme;
            if (mainWindow != null)
            {
                app._runtime.MainWindow = mainWindow;
                app.RegisterWindow(mainWindow);
            }
        }

        try
        {
            await app.RunCoreAsync(mainWindow, cancellationToken);
        }
        finally
        {
            try
            {
                app._startup = null;
                app._runtime?.Dispose();
                app._runtime = null;
                if (app.Dispatcher != null)
                {
                    app.Dispatcher = null;
                }
                else
                {
                    DispatcherChanged?.Invoke(null);
                }
            }
            finally
            {
                _current = null;
                var host = Interlocked.Exchange(ref _defaultPlatformHost, null);
                host?.Dispose();
            }
        }
    }

    /// <summary>
    /// Turns SIGTERM, which a service manager or kill sends to end the process, into
    /// <see cref="Shutdown()"/>, so Run returns instead of the runtime ending the process.
    /// </summary>
    private static PosixSignalRegistration? RegisterTerminateSignal()
    {
        if (OperatingSystem.IsWindows() || OperatingSystem.IsBrowser() || OperatingSystem.IsWasi())
        {
            return null;
        }

        try
        {
            return PosixSignalRegistration.Create(PosixSignal.SIGTERM, static context =>
            {
                context.Cancel = true;
                Shutdown();
            });
        }
        catch (PlatformNotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Creates a builder with default <see cref="AppOptions"/>.
    /// </summary>
    public static ApplicationBuilder Create() => new ApplicationBuilder(new AppOptions());

    private Application(IPlatformHost platformHost)
    {
        PlatformHost = platformHost;
        _themeManager = new ThemeManager(platformHost, ThemeManager.Default);
        // A host can poll repeatedly. Resolve the current setting when the queued update runs.
        _applySystemTheme = () => ApplyThemeChange(_themeManager.ApplySystemThemeChanged());
    }

    /// <summary>
    /// Compares the platform's light or dark setting with the one in effect and follows a change. A platform host
    /// calls it whenever the setting may have changed, in any theme mode.
    /// </summary>
    internal void NotifySystemThemeChanged()
        => RunThemeUpdate(_applySystemTheme);

    internal void InvalidateStyleCachesForHotReload()
    {
        _styleSheet.InvalidateLazyCache();

        var windows = _runtime?.SnapshotAllWindows() ?? Array.Empty<Window>();
        for (int i = 0; i < windows.Length; i++)
        {
            windows[i].InvalidateStyleSheetLazyCaches();
        }
    }

    internal void RefreshStylesAfterHotReload()
    {
        var windows = _runtime?.SnapshotAllWindows() ?? Array.Empty<Window>();
        for (int i = 0; i < windows.Length; i++)
        {
            windows[i].RefreshStyles(scope: null, animate: false);
        }
    }

    /// <summary>
    /// Re-resolves styles and theme-dependent values in every window against the current theme. Call it
    /// on the UI thread after a value that theme resolvers read from outside the theme has changed.
    /// </summary>
    public void InvalidateStyles()
    {
        var dispatcher = Dispatcher;
        if (dispatcher != null && !dispatcher.IsOnUIThread)
        {
            throw new InvalidOperationException("InvalidateStyles must be called on the UI thread.");
        }

        RunThemeUpdate(InvalidateStylesCore);
    }

    private void InvalidateStylesCore()
    {
        var theme = Theme;
        IsInvalidatingStyles = true;
        try
        {
            BroadcastThemeChange(theme, theme);
        }
        finally
        {
            IsInvalidatingStyles = false;
        }
    }

    // True while InvalidateStyles broadcasts an unchanged theme, so elements still re-resolve and repaint.
    internal bool IsInvalidatingStyles { get; private set; }

    private void RunThemeUpdate(Action update)
    {
        // Keep the current request at the head so a callback cannot change Theme midway through delivery.
        var updates = _themeUpdates ??= new();
        updates.Enqueue(update);
        if (updates.Count > 1)
        {
            return;
        }

        try
        {
            const int MAX_REENTRIES = 32;
            int reentries = 0;
            while (updates.TryPeek(out var next))
            {
                int countBefore = updates.Count;
                var previousMode = ThemeMode;
                next();
                if (previousMode != ThemeMode)
                {
                    ThemeModeChanged?.Invoke();
                }

                // Count feedback, so many elements requesting the same value cannot crowd out a later change.
                if (updates.Count > countBefore && ++reentries >= MAX_REENTRIES)
                {
                    System.Diagnostics.Debug.WriteLine("MewUI: theme callbacks keep requesting changes.");
                    break;
                }
                updates.Dequeue();
            }
        }
        finally
        {
            updates.Clear();
        }
    }

    private void ApplyThemeChange(ThemeManager.ThemeChange change)
    {
        if (change.Changed)
        {
            BroadcastThemeChange(change.OldTheme, change.NewTheme);
        }
    }

    private void BroadcastThemeChange(Theme oldTheme, Theme newTheme)
    {
        var windows = _runtime?.SnapshotAllWindows() ?? Array.Empty<Window>();
        foreach (var window in windows)
        {
            window.BroadcastThemeChanged(oldTheme, newTheme);
        }

        ThemeChanged?.Invoke(oldTheme, newTheme);
    }

    internal void RegisterWindow(Window window) => _runtime?.Register(window);

    internal void RegisterTrayIcon(Controls.TrayIcon trayIcon) => _runtime?.RegisterTrayIcon(trayIcon);

    internal void UnregisterTrayIcon(Controls.TrayIcon trayIcon) => _runtime?.UnregisterTrayIcon(trayIcon);

    // The shutdown decision is owned by ApplicationRuntime (policy-driven, one place) rather than each
    // platform host; hosts only maintain their own hwnd registry for routing.
    internal void UnregisterWindow(Window window)
    {
        var runtime = _runtime;
        if (runtime == null)
        {
            return;
        }

        bool endsRun = runtime.Unregister(window, ShutdownMode);
        if (_systemQuit != null && runtime.Windows.Count == 0)
        {
            // Granted here, before the shutdown below ends the loop the awaiting close would resume on.
            CompleteSystemQuit(granted: true);
            endsRun = true;
        }

        if (endsRun && !_shutdownRequested)
        {
            Shutdown();
        }
    }

    // Pure decision so the policy is unit-testable in isolation.
    internal static bool ShouldShutdownAfterClose(ShutdownMode mode, bool wasMainWindow, int remainingWindows)
        => mode switch
        {
            ShutdownMode.OnExplicitShutdown => false,
            ShutdownMode.OnMainWindowClose => wasMainWindow,
            _ => remainingWindows == 0,
        };

    internal void OnHostLoopStarting(Window? mainWindow)
    {
        _runtime?.StartRenderCacheMaintenance(Dispatcher);
        var startup = Interlocked.Exchange(ref _startup, null);
        startup?.Invoke(GetCommandLineArguments());
        mainWindow?.Show();
    }

    // The framework supplies the arguments rather than the caller, so startup logic assembled outside the
    // entry point still receives them. Matches what a Main(string[] args) sees: no executable path.
    private static string[] GetCommandLineArguments()
    {
        var arguments = Environment.GetCommandLineArgs();
        return arguments.Length > 1 ? arguments[1..] : [];
    }

    private void RunCore(Window? mainWindow)
    {
        PlatformHost.Run(this, mainWindow);

        var fatal = Interlocked.Exchange(ref _pendingFatalException, null);
        if (fatal != null)
        {
            throw new InvalidOperationException("Unhandled exception in UI loop.", fatal);
        }
    }

    private async Task RunCoreAsync(Window? mainWindow, CancellationToken cancellationToken)
    {
        await PlatformHost.RunAsync(this, mainWindow, cancellationToken);

        var fatal = Interlocked.Exchange(ref _pendingFatalException, null);
        if (fatal != null)
        {
            throw new InvalidOperationException("Unhandled exception in UI loop.", fatal);
        }
    }

    /// <summary>
    /// Ends the run loop with exit code 0; does nothing when no run is in progress.
    /// </summary>
    // Separate from the exit-code overload rather than an optional parameter, so the method group still
    // converts to Action for command and event handlers.
    public static void Shutdown() => Shutdown(0);

    /// <summary>
    /// Ends the run loop and sets the process exit code; does nothing when no run is in progress.
    /// </summary>
    /// <param name="exitCode">Value assigned to <see cref="Environment.ExitCode"/>.</param>
    public static void Shutdown(int exitCode)
    {
        // Assigned before the exit request so the code survives a fatal exception rethrown from Run, and
        // outside the running check so a request that raced the end of the loop still reports its code.
        Environment.ExitCode = exitCode;

        // Read once: a run ending on another thread would otherwise null the field between the two uses.
        var app = _current;
        if (app != null)
        {
            app._shutdownRequested = true;
            app.PlatformHost.Quit(app);
        }
    }

    /// <summary>
    /// Raises <see cref="ShutdownRequested"/> and reports whether a handler cancelled it, for a host that
    /// cannot wait for windows to close.
    /// </summary>
    internal bool IsShutdownRequestCancelled()
    {
        var args = new ShutdownRequestedEventArgs();
        ShutdownRequested?.Invoke(args);
        return args.Cancel;
    }

    /// <summary>
    /// Handles a quit request from the operating system: raises <see cref="ShutdownRequested"/>, then closes
    /// the windows newest first through their normal close and shuts down once none is left. A cancel from
    /// the event or from any window's <see cref="Window.Closing"/> ends the attempt and the run goes on.
    /// <paramref name="decided"/> learns the outcome, true just before the run ends.
    /// </summary>
    internal void RequestShutdownFromSystem(Action<bool>? decided = null)
    {
        var dispatcher = Dispatcher;
        if (dispatcher != null && !dispatcher.IsOnUIThread)
        {
            dispatcher.BeginInvoke(() => RequestShutdownFromSystem(decided));
            return;
        }

        if (_systemQuit != null)
        {
            _systemQuit.Decided += decided;
            return;
        }

        if (IsShutdownRequestCancelled())
        {
            decided?.Invoke(false);
            return;
        }

        var attempt = new SystemQuitAttempt { Decided = decided };
        _systemQuit = attempt;
        CloseWindowsThenShutdown(attempt);
    }

    /// <summary>
    /// Whether the quit request from the system waits on a window whose <see cref="Window.Closing"/> took a
    /// deferral, which only the user can resolve.
    /// </summary>
    internal bool IsSystemQuitWaitingOnDecision => _systemQuit?.ClosingWindow?.IsCloseDecisionPending == true;

    private async void CloseWindowsThenShutdown(SystemQuitAttempt attempt)
    {
        try
        {
            Window? previous = null;
            while (ReferenceEquals(_systemQuit, attempt))
            {
                var windows = SnapshotWindows();
                if (windows.Length == 0)
                {
                    CompleteSystemQuit(granted: true);
                    if (ReferenceEquals(_current, this) && !_shutdownRequested)
                    {
                        Shutdown();
                    }

                    return;
                }

                // Newest first, so a dialog closes before the window that owns it.
                var newest = windows[windows.Length - 1];
                if (ReferenceEquals(newest, previous))
                {
                    // It reported closed but is still registered; asking it again would never end.
                    CompleteSystemQuit(granted: false);
                    return;
                }

                previous = newest;
                attempt.ClosingWindow = newest;
                if (!await newest.CloseAsync() && ReferenceEquals(_systemQuit, attempt))
                {
                    CompleteSystemQuit(granted: false);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_systemQuit, attempt))
            {
                CompleteSystemQuit(granted: false);
            }

            RouteLifecycleException(ex);
        }
    }

    private void CompleteSystemQuit(bool granted)
    {
        var attempt = _systemQuit;
        _systemQuit = null;
        attempt?.Decided?.Invoke(granted);
    }

    private sealed class SystemQuitAttempt
    {
        internal Action<bool>? Decided;
        internal Window? ClosingWindow;
    }

    /// <summary>
    /// Dispatches pending messages in the message queue; obsolete, await asynchronous work or use the
    /// dispatcher instead, and <see cref="Window.ShowDialog(Window)"/> for synchronous modal UI.
    /// </summary>
    [Obsolete("DoEvents will be removed. Await asynchronous work or use the dispatcher; for synchronous modal UI use Window.ShowDialog.")]
    public static void DoEvents()
    {
        if (_current == null)
        {
            return;
        }

        _current.PlatformHost.DoEvents();
    }

    private static IPlatformHost ResolvePlatformHost()
        => (_platformHostProvider
            ?? throw new InvalidOperationException(
                "No platform host registered. Add a platform package (Aprillz.MewUI.Platform.Win32 / X11 / MacOS)."))();

    private static void EnsureNotRunning(string what)
    {
        if (_current != null)
        {
            throw new InvalidOperationException($"Cannot change the {what} while the application is running.");
        }
    }

    /// <summary>
    /// Registers the graphics backend. Backend packages call this once at startup; only one is allowed per process.
    /// <paramref name="requiredSurface"/> is the native surface family the backend needs, checked against
    /// the registered platform host.
    /// </summary>
    internal static void RegisterGraphicsFactory(Func<IGraphicsFactory> factory, PlatformSurfaceKind requiredSurface, string origin)
    {
        ArgumentNullException.ThrowIfNull(factory);
        EnsureNotRunning("graphics backend");

        var existing = Interlocked.CompareExchange(ref _graphicsFactoryProvider, factory, null);
        if (existing != null && existing != factory)
        {
            throw new InvalidOperationException("A graphics backend is already registered. Register only one per process.");
        }

        _backendSurfaceKind = requiredSurface;
        _backendSurfaceOrigin = origin;
        VerifySurfaceKindMatch();
    }

    /// <summary>
    /// Registers the platform host. Platform packages call this once at startup; only one is allowed per process.
    /// <paramref name="surface"/> is the native surface family the host produces, checked against the
    /// registered graphics backend. <paramref name="systemFontFamily"/> is the platform's system UI font,
    /// taken here rather than from the host instance so themes resolve fonts before the host is created.
    /// </summary>
    internal static void RegisterPlatformHost(Func<IPlatformHost> factory, PlatformSurfaceKind surface, string origin,
        string systemFontFamily)
    {
        ArgumentNullException.ThrowIfNull(factory);
        EnsureNotRunning("platform host");

        var existing = Interlocked.CompareExchange(ref _platformHostProvider, factory, null);
        if (existing != null && existing != factory)
        {
            throw new InvalidOperationException("A platform host is already registered. Register only one per process.");
        }

        ThemeMetrics.PlatformFontFamily = systemFontFamily;
        _platformSurfaceKind = surface;
        _platformSurfaceOrigin = origin;
        VerifySurfaceKindMatch();
    }

    // Fails a mismatched platform/backend pair as soon as both are registered (order-independent),
    // rather than deferring to the first render where the backend downcasts the platform surface.
    private static void VerifySurfaceKindMatch()
        => ValidateSurfaceKinds(_platformSurfaceKind, _backendSurfaceKind, _platformSurfaceOrigin, _backendSurfaceOrigin);

    // Pure check (no static state) so the compatibility rule can be tested in isolation.
    internal static void ValidateSurfaceKinds(
        PlatformSurfaceKind? platformSurface, PlatformSurfaceKind? backendSurface,
        string? platformOrigin, string? backendOrigin)
    {
        if (platformSurface is not PlatformSurfaceKind platform ||
            backendSurface is not PlatformSurfaceKind backend ||
            platform == backend)
        {
            return;
        }

        throw new InvalidOperationException(
            $"Incompatible platform and graphics backend: the {backendOrigin} backend needs a " +
            $"{backend} window surface but the {platformOrigin} platform host produces a {platform} surface. " +
            "Register a matching platform/backend pair (e.g. Win32 + Direct2D, X11 + MewVG.X11).");
    }

    internal bool TryHandleDispatcherException(Exception ex)
    {
        try
        {
            var args = new DispatcherUnhandledExceptionEventArgs(ex);
            DispatcherUnhandledException?.Invoke(args);
            return args.Handled;
        }
        catch
        {
            // If the handler itself throws, treat as unhandled.
            return false;
        }
    }

    internal void NotifyFatalDispatcherException(Exception ex)
        => Interlocked.CompareExchange(ref _pendingFatalException, ex, null);

    internal static void RouteLifecycleException(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);

        var app = _current;
        if (app == null)
        {
            DiagLog.Write($"[lifecycle] {ex.GetType().Name}: {ex.Message}");
            return;
        }

        if (app.TryHandleDispatcherException(ex))
        {
            return;
        }

        app.NotifyFatalDispatcherException(ex);
        try
        {
            app.PlatformHost.Quit(app);
        }
        catch (Exception quitException)
        {
            // The original lifecycle exception remains the fatal error. Shutdown is best-effort
            // here because this path is commonly entered from an OS callback boundary.
            DiagLog.Write($"[lifecycle] Quit failed: {quitException.GetType().Name}: {quitException.Message}");
        }
    }

    private static void ApplyPlatformFontDefaults(IPlatformHost host)
    {
        // Normally already set by RegisterPlatformHost; repeated here for hosts swapped by an interceptor.
        ThemeMetrics.PlatformFontFamily = host.DefaultFontFamily;

        Rendering.FontFallback.ApplyPlatformDefaults(host.DefaultFontFallbacks);
    }

#if DEBUG
    private static IPlatformHost MaybeTracePlatformHost(IPlatformHost host)
    {
        if (!DiagLog.Enabled)
        {
            return host;
        }

        return host is TracingPlatformHost ? host : new TracingPlatformHost(host);
    }
#endif
}
