using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Platform.Browser;

internal sealed class BrowserPlatformHost : IPlatformHost
{
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private BrowserDispatcher? _dispatcher;
    private BrowserWindowBackend? _window;
    // Focus state the page reported last; the window backend is created after the first report.
    private bool _pageFocused;
    private SynchronizationContext? _previousContext;
    private bool _running;
    private bool _framePending = true;
    private int _lastPixelWidth;
    private int _lastPixelHeight;

    // Matches the cap desktop hosts use for their OS wait; a longer sleep is reported as "no timer".
    private const int MAX_WAKE_DELAY_MS = 1000;

    internal static BrowserPlatformHost? Active { get; private set; }

    public IMessageBoxService MessageBox { get; } = new UnsupportedMessageBoxService();
    public IFileDialogService FileDialog { get; } = new UnsupportedFileDialogService();
    public IClipboardService Clipboard => _clipboard;

    private readonly BrowserClipboardService _clipboard = new();

    internal void SetClipboardText(string text) => _clipboard.SetCachedText(text);
    public string DefaultFontFamily => "sans-serif";
    public IReadOnlyList<string> DefaultFontFallbacks => Array.Empty<string>();

    public IWindowBackend CreateWindowBackend(Window window)
    {
        if (_window != null)
        {
            throw new NotSupportedException("MewUI Browser First Boot supports one top-level Window.");
        }

        _window = new BrowserWindowBackend(this, window);

        // The page reports its focus once at boot, before this window exists; without replaying the
        // cached state here the window stays inactive until the next real focus change.
        _window.SetFocus(_pageFocused);
        return _window;
    }

    public IDispatcher CreateDispatcher(nint windowHandle) => new BrowserDispatcher();
    public uint GetSystemDpi() => 96;
    public ThemeVariant GetSystemThemeVariant()
        => BrowserPlatform.SystemIsDark ? ThemeVariant.Dark : ThemeVariant.Light;
    public uint GetDpiForWindow(nint windowHandle) => _window?.Dpi ?? 96;
    public bool EnablePerMonitorDpiAwareness() => true;
    public int GetSystemMetricsForDpi(int nIndex, uint dpi) => 0;

    // The page canvas is the whole screen the app can use, with its top-left as the origin; it is unknown
    // until the page has reported a frame size.
    public Rect GetWorkAreaForPoint(Point screenPositionPx)
        => _lastPixelWidth > 0 && _lastPixelHeight > 0 ? new Rect(0, 0, _lastPixelWidth, _lastPixelHeight) : default;

    public void Run(Application app, Window? mainWindow)
        => throw new NotSupportedException("MewUI Browser requires Application.RunAsync.");

    public Task RunAsync(Application app, Window? mainWindow, CancellationToken cancellationToken = default)
    {
        _running = true;
        Active = this;
        _pageFocused = BrowserPlatform.LastReportedFocus;
        _previousContext = SynchronizationContext.Current;
        _dispatcher = (BrowserDispatcher)CreateDispatcher(0);
        _dispatcher.SetWake(RequestFrame);
        app.Dispatcher = _dispatcher;
        SynchronizationContext.SetSynchronizationContext(_dispatcher);
        app.OnHostLoopStarting(mainWindow);

        if (cancellationToken.CanBeCanceled)
        {
            cancellationToken.Register(static state => ((BrowserPlatformHost)state!).Quit(Application.Current), this);
        }

        Console.WriteLine("MewUI Browser platform initialized.");
        return _completion.Task;
    }

    public void Quit(Application app)
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        // Code awaiting the run resumes through the dispatcher, and only frames pump it, which stop here.
        _dispatcher?.EndRun(_previousContext);
        _completion.TrySetResult();
    }

    public void DoEvents() => _dispatcher?.ProcessWorkItems();

    /// <summary>Asks for one more frame; the JS loop reads this through <see cref="RenderFrame"/>.</summary>
    internal void RequestFrame() => _framePending = true;

    /// <summary>
    /// Whether the next animation frame has anything to do. Idling without this would repaint the
    /// canvas at the display's refresh rate even when nothing changed.
    /// </summary>
    private bool ShouldRenderFrame()
        => _framePending
            || _window?.NeedsRender == true
            || _dispatcher?.HasPendingWork == true
            || (Application.IsRunning && Application.Current.RenderLoopSettings.IsContinuous);

    /// <summary>
    /// Milliseconds until the loop must run again for a scheduled timer, or -1 when nothing is
    /// pending. Desktop hosts pass the same value to their OS wait; the page uses it to set a
    /// timeout so a sleeping loop still fires DispatcherTimer on time.
    /// </summary>
    internal int NextWakeDelayMs()
    {
        if (_dispatcher == null)
        {
            return -1;
        }

        // A coast has no dispatcher timer behind it, so a frame that drew nothing would let the loop
        // sleep with nothing scheduled to bring it back and leave the content stopped mid-flight.
        if (_window?.IsScrollCoasting == true)
        {
            return 0;
        }

        int timeout = _dispatcher.GetPollTimeoutMs(MAX_WAKE_DELAY_MS);
        return timeout >= MAX_WAKE_DELAY_MS ? -1 : timeout;
    }

    /// <summary>
    /// Runs one animation frame. Returns false when nothing needed drawing, so the host page can
    /// stop scheduling frames until something asks for one. <paramref name="frameAgeMs"/> is how long
    /// before this call the frame's timestamp lies; animation advances to that time.
    /// </summary>
    internal bool RenderFrame(double cssWidth, double cssHeight, double devicePixelRatio, int pixelWidth, int pixelHeight, double frameAgeMs)
    {
        if (!_running || _window == null)
        {
            return false;
        }

        try
        {
            bool diagnose = BrowserFrameDiagnostics.Enabled;
            long phase = diagnose ? BrowserFrameDiagnostics.Now() : 0;
            if (diagnose)
            {
                BrowserFrameDiagnostics.BeginFrame();
            }

            // The frame's timestamp is the one it will be presented at. Anything animating off a clock
            // read inside the frame instead moves by however long the frame took to get here.
            long frameTimestamp = BrowserWindowBackend.TimestampOf(frameAgeMs);
            _dispatcher?.ClearWakeRequest();
            _dispatcher?.ProcessWorkItems();
            if (diagnose)
            {
                BrowserFrameDiagnostics.NoteDispatcher(BrowserFrameDiagnostics.Since(phase));
            }

            // A coasting scroll moves in the pulse and keeps the loop awake for as long as it lasts: a
            // step small enough to be banked draws nothing by itself.
            if (_window.IsScrollCoasting)
            {
                _framePending = true;
            }

            // Sizing the drawing buffer discards its contents, so a frame that resized it must
            // paint: returning without drawing would leave the cleared buffer on screen.
            if (pixelWidth != _lastPixelWidth || pixelHeight != _lastPixelHeight)
            {
                _lastPixelWidth = pixelWidth;
                _lastPixelHeight = pixelHeight;
                _framePending = true;
            }

            if (!ShouldRenderFrame())
            {
                if (diagnose)
                {
                    BrowserFrameDiagnostics.EndFrame();
                }

                return false;
            }

            // Advances every animation clock for this frame; without a pulse the clocks never
            // move and animated properties stay at their first value.
            var app = Application.Current;
            phase = diagnose ? BrowserFrameDiagnostics.Now() : 0;
            using var pulse = AnimationManager.Instance.BeginPulse(app.RenderLoopSettings, frameTimestamp);
            bool wanted = _framePending || pulse.ShouldRender(_window.Window, _window.NeedsRender);
            _framePending = false;
            if (diagnose)
            {
                BrowserFrameDiagnostics.NotePulse(BrowserFrameDiagnostics.Since(phase));
            }

            if (!wanted)
            {
                if (diagnose)
                {
                    BrowserFrameDiagnostics.EndFrame();
                }

                return false;
            }

            _window.RenderFrame(cssWidth, cssHeight, devicePixelRatio, pixelWidth, pixelHeight);
            if (diagnose)
            {
                BrowserFrameDiagnostics.EndFrame();
            }

            return true;
        }
        catch (Exception ex)
        {
            Application.RouteLifecycleException(ex);
            return true;
        }
    }

    internal bool PointerMove(double x, double y, double screenX, double screenY, int buttons, ModifierKeys modifiers, PointerType pointerType)
        => RoutePointer(() => _window?.PointerMove(x, y, screenX, screenY, buttons, modifiers, pointerType) == true);

    internal bool PointerButton(double x, double y, double screenX, double screenY, int button, int buttons,
        bool isDown, double timeStampMs, ModifierKeys modifiers, PointerType pointerType)
        => RoutePointer(() => _window?.PointerButton(
            x, y, screenX, screenY, button, buttons, isDown, timeStampMs, modifiers, pointerType) == true);

    internal void PointerWheel(double x, double y, double screenX, double screenY,
        double deltaX, double deltaY, int buttons, ModifierKeys modifiers)
        => RoutePointer(() =>
        {
            _window?.PointerWheel(x, y, screenX, screenY, deltaX, deltaY, buttons, modifiers);
            return false;
        });

    internal bool WantsTextInput() => _window?.WantsTextInput() == true;

    internal void PointerDown(int pointerId, PointerType pointerType, double x, double y, double screenX, double screenY,
        double eventAgeMs, ModifierKeys modifiers)
        => RoutePointer(() =>
        {
            _window?.PointerDown(pointerId, pointerType, x, y, screenX, screenY, eventAgeMs, modifiers);
            return false;
        });

    internal void PointerMove(int pointerId, PointerType pointerType, double x, double y, double screenX, double screenY,
        double eventAgeMs, ModifierKeys modifiers)
        => RoutePointer(() =>
        {
            _window?.PointerMove(pointerId, pointerType, x, y, screenX, screenY, eventAgeMs, modifiers);
            return false;
        });

    internal void PointerUp(int pointerId, PointerType pointerType, double x, double y, double screenX, double screenY,
        double eventAgeMs, ModifierKeys modifiers)
        => RoutePointer(() =>
        {
            _window?.PointerUp(pointerId, pointerType, x, y, screenX, screenY, eventAgeMs, modifiers);
            return false;
        });

    internal void PointerCancel(int pointerId) => RoutePointer(() => { _window?.PointerCancel(pointerId); return false; });

    internal void SyncTextCaret()
    {
        if (_window?.TryGetCaretRect(out double x, out double y, out double height) == true)
        {
            BrowserPlatform.CaretReporter?.Invoke(x, y, height);
        }
    }

    internal void PointerLeave() => RoutePointer(() => { _window?.PointerLeave(); return false; });
    internal void PointerCancel() => RoutePointer(() => { _window?.PointerCancel(); return false; });

    internal bool KeyDown(string code, int platformKey, ModifierKeys modifiers, bool isRepeat, string? key)
        => RoutePointer(() => _window?.KeyDown(code, platformKey, modifiers, isRepeat, key) == true);

    internal bool KeyUp(string code, int platformKey, ModifierKeys modifiers, string? key)
        => RoutePointer(() => _window?.KeyUp(code, platformKey, modifiers, key) == true);

    internal void CompositionStart() => RoutePointer(() => { _window?.CompositionStart(); return false; });

    internal void CompositionUpdate(string text) => RoutePointer(() => { _window?.CompositionUpdate(text); return false; });

    internal void CompositionEnd(string text) => RoutePointer(() => { _window?.CompositionEnd(text); return false; });

    internal bool TextInput(string text)
        => RoutePointer(() => _window?.TextInput(text) == true);

    internal string GetTextInputState() => _window?.GetTextInputState() ?? string.Empty;

    internal void ReplaceText(int replacePrevious, int replaceNext, string text)
        => RoutePointer(() => { _window?.ReplaceText(replacePrevious, replaceNext, text); return false; });

    internal void FocusChanged(bool focused)
    {
        _pageFocused = focused;
        RoutePointer(() => { _window?.SetFocus(focused); return false; });
    }

    private static bool RoutePointer(Func<bool> route)
    {
        try
        {
            return route();
        }
        catch (Exception ex)
        {
            Application.RouteLifecycleException(ex);
            return false;
        }
    }

    public void Dispose()
    {
        _running = false;
        if (ReferenceEquals(Active, this))
        {
            Active = null;
        }

        _window?.Dispose();
        _window = null;
        _dispatcher = null;
        SynchronizationContext.SetSynchronizationContext(_previousContext);
        _previousContext = null;
    }

    private sealed class BrowserDispatcher : ManagedUiDispatcher
    {
        // Set when the run ends; from then on continuations go to the context the run started from.
        private bool _runEnded;
        private SynchronizationContext? _contextAfterRun;

        protected override int MaxPumpIterations => 8;

        // No loop comes back for work left when the run ends.
        protected override TimeSpan? BackgroundSlice => _runEnded ? null : base.BackgroundSlice;

        protected override int NoTimerPollTimeout(int maxMs) => maxMs;
        protected override void DispatchDueTimer(Action action) => action();

        /// <summary>
        /// Hands the work still queued, and every continuation posted later, to <paramref name="contextAfterRun"/>,
        /// or to the thread pool, which the page's event loop runs, when there is none.
        /// </summary>
        internal void EndRun(SynchronizationContext? contextAfterRun)
        {
            _runEnded = true;
            _contextAfterRun = contextAfterRun;
            RunOutside(ProcessWorkItems);
        }

        public override void Post(SendOrPostCallback callback, object? state)
        {
            if (_runEnded)
            {
                RunOutside(() => callback(state));
                return;
            }

            base.Post(callback, state);
        }

        private void RunOutside(Action action)
        {
            if (_contextAfterRun != null)
            {
                _contextAfterRun.Post(static state => ((Action)state!)(), action);
            }
            else
            {
                ThreadPool.UnsafeQueueUserWorkItem(static state => state(), action, preferLocal: false);
            }
        }
    }

    private sealed class UnsupportedMessageBoxService : IMessageBoxService
    {
        public bool IsNativeDialogAvailable() => false;
        public bool? Show(nint owner, string text, string caption, NativeMessageBoxButtons buttons, NativeMessageBoxIcon icon)
            => throw new NotSupportedException("Message boxes are not implemented in Browser First Boot.");
    }

    private sealed class UnsupportedFileDialogService : IFileDialogService
    {
        public bool IsNativeDialogAvailable() => false;
        public string[]? OpenFile(OpenFileDialogOptions options)
            => throw new NotSupportedException("File dialogs are not implemented in Browser First Boot.");
        public string? SaveFile(SaveFileDialogOptions options)
            => throw new NotSupportedException("File dialogs are not implemented in Browser First Boot.");
        public string? SelectFolder(FolderDialogOptions options)
            => throw new NotSupportedException("File dialogs are not implemented in Browser First Boot.");
    }

    /// <summary>
    /// Reads are answered from what the page last copied or pasted. A browser hands the clipboard over
    /// only inside a paste gesture, so the host feeds that text in through
    /// <see cref="BrowserPlatform.SetClipboardText"/> before the paste reaches a control.
    /// </summary>
    private sealed class BrowserClipboardService : IClipboardService
    {
        private string _text = string.Empty;

        internal void SetCachedText(string text) => _text = text ?? string.Empty;

        public bool TrySetText(string text)
        {
            _text = text ?? string.Empty;
            BrowserPlatform.ClipboardWriter?.Invoke(_text);
            return true;
        }

        public bool TryGetText(out string text)
        {
            text = _text;
            return text.Length > 0;
        }

        public bool HasText() => _text.Length > 0;
    }
}
