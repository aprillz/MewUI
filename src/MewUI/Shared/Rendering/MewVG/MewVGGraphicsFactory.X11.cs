using System.Runtime.InteropServices;

using Aprillz.MewUI.Native;
using Aprillz.MewUI.Platform;
using Aprillz.MewUI.Platform.Linux.X11;
using Aprillz.MewUI.Rendering.FreeType;
using Aprillz.MewUI.Rendering.Retained;
using Aprillz.MewUI.Rendering.OpenGL;
using Aprillz.MewUI.Resources;
using Aprillz.MewUI.Text;

using NativeX11 = Aprillz.MewUI.Native.X11;

namespace Aprillz.MewUI.Rendering.MewVG;

public sealed partial class MewVGX11GraphicsFactory : IPersistentFrameGraphicsFactory, IDisplayBoundGraphicsFactory, IWindowFrameDevice
{
    public const string BackendIdentifier = "MewVG.X11";

    bool IWindowFrameDevice.UseRenderThread =>
        AppContext.TryGetSwitch("Aprillz.MewUI.MewVG.X11.UseRenderThread", out bool enabled) && enabled;

    Func<IWindowFrameRenderer>? IWindowFrameDevice.CreateWindowRendererFactory(WindowRenderTarget target)
    {
        if (target.Surface is not IX11GLWindowSurface surface || surface.Window == 0 || surface.Display == 0)
        {
            return null;
        }

        // A native window can have only one live presentation surface.
        ReleaseWindowResources(surface.Window);
        return () => new WindowFrameRenderer(new MewVGX11GraphicsFactory(), surface);
    }

    /// <summary>The active GL backend (GLX or EGL), chosen once at registration via
    /// <c>MewVGX11Backend.Register</c> / <c>RegisterEgl</c>.</summary>
    private static IX11GLBackend GLBackend =>
        X11GLBackendRegistry.Current ?? throw new InvalidOperationException("MewVG X11 GL backend not registered.");

    /// <summary>Current GL context handle on the calling thread for the active backend.</summary>
    internal static nint GetCurrentGLContextStatic()
        => X11GLBackendRegistry.Current?.GetCurrentContext() ?? 0;

    private readonly IMewVGOffscreenSurfaceProvider _offscreenProvider =
        new MewVGGLOffscreenSurfaceProvider(GetCurrentGLContextStatic);

    // -------------------------------------------------------------------------
    // Shared worker GLX context (background offscreen render support).
    // Mirrors the Win32 hidden-window worker context - a single GLX context
    // share-listed with all window contexts, made current on worker threads
    // for offscreen FBO rendering. _workerActivationLock now serializes only
    // worker-vs-worker MakeCurrent (a single shared GLX context can only be
    // current on one thread at a time). UI render and worker scope no longer
    // share the lock - the previous broad UI mutex was removed, with the
    // scratch surface pool reuse race instead handled at DefaultFilterContext via
    // IImage.TrySetPostReleaseCallback.
    // -------------------------------------------------------------------------

    private readonly object _workerActivationLock = new();
    private readonly object _workerCtxInitLock = new();
    // Shared offscreen "share-list root" GL context (GLX or EGL). Window contexts share with it
    // so worker-rendered FBO textures are sample-able from window contexts.
    private IOpenGLWindowResources? _worker;
    // First-window display + visual - captured at first window creation and
    // reused for worker context init / activation. Single-display X11 process
    // is the assumed common case; multi-display would need per-display worker
    // contexts (not supported here).
    private nint _workerDisplay;
    private X11GLVisualInfo _workerVisualInfo;
    private bool _workerHasVisualInfo;
    private bool _workerInitFailed;
    // The worker renders on a surfaceless EGL display of its own, which no window opens or closes.
    private bool _workerIsSurfaceless;
    // Set when the platform host is about to close the X display, because a scope still rendering
    // on that display crashes inside the driver.
    private volatile bool _workerSuspended;

    /// <summary>GLXContext of the shared worker context. 0 if not yet created
    /// or init failed. Window contexts pass this as <c>shareList</c> at
    /// <c>glXCreateContext</c> so worker-created textures are visible from
    /// window contexts.</summary>
    internal nint SharedWorkerContext
    {
        get
        {
            EnsureWorkerContext();
            return _worker?.NativeContext ?? 0;
        }
    }

    /// <summary>Captures the display / visual of the FIRST window created so the
    /// worker context can be initialized lazily against the same GLX visual. Called
    /// from <see cref="CreateWindowResources"/> before the window's own context is
    /// made.</summary>
    private void CaptureFirstWindowGLInfo(nint display, X11GLVisualInfo visualInfo)
    {
        if (_workerHasVisualInfo) return;
        lock (_workerCtxInitLock)
        {
            if (_workerHasVisualInfo) return;
            _workerDisplay = display;
            _workerVisualInfo = visualInfo;
            _workerHasVisualInfo = true;
        }
    }

    private void EnsureWorkerContext()
    {
        if (_worker != null || _workerInitFailed) return;
        lock (_workerCtxInitLock)
        {
            if (_worker != null || _workerInitFailed) return;
            if (!_workerHasVisualInfo && !TryPrepareWindowlessWorker())
            {
                return;
            }

            try
            {
                // Backend creates the share-root context (GLX share-list root, or surfaceless EGL).
                _worker = GLBackend.CreateWorkerResources(_workerDisplay, _workerVisualInfo);
            }
            catch
            {
                _workerInitFailed = true;
                throw;
            }
        }
    }

    /// <summary>
    /// Readies a worker context that no window precedes; false when the worker has to wait for the first
    /// window, whose display connection it then shares.
    /// </summary>
    private bool TryPrepareWindowlessWorker()
    {
        if (Design.IsPreviewMode)
        {
            // Editor preview sessions never create a window, so the worker gets a self-owned display.
            return TryCaptureWindowlessGLInfo();
        }

        if (Application.RendersWithoutDisplay)
        {
            // Nothing can open a display here: the worker renders on a surfaceless EGL device, and the
            // registry switches with it so current-context lookups see EGL contexts instead of GLX ones.
            X11GLBackendRegistry.Current = new EglSurfacelessBackend(GLBackend);
            _workerIsSurfaceless = true;
            _workerHasVisualInfo = true;
            return true;
        }

        // The running host's connection, so that the windows created later can share with this context.
        nint display = Application.IsRunning ? Application.Current.PlatformHost.NativeDisplay : 0;
        if (display == 0
            || !GLBackend.VisualChooser.TryChooseVisual(display, NativeX11.XDefaultScreen(display), allowsTransparency: false, out var visual))
        {
            return false;
        }

        _workerDisplay = display;
        _workerVisualInfo = visual;
        _workerHasVisualInfo = true;
        return true;
    }

    /// <summary>
    /// Captures worker GL info without any application window: opens a self-owned display and
    /// picks the backend's visual. The display intentionally lives for the process lifetime
    /// alongside the worker context.
    /// </summary>
    private bool TryCaptureWindowlessGLInfo()
    {
        try
        {
            nint display = NativeX11.XOpenDisplay(0);
            if (display == 0)
            {
                return false;
            }

            int screen = NativeX11.XDefaultScreen(display);
            if (!GLBackend.VisualChooser.TryChooseVisual(display, screen, allowsTransparency: false, out var visual))
            {
                NativeX11.XCloseDisplay(display);
                return false;
            }

            _workerDisplay = display;
            _workerVisualInfo = visual;
            _workerHasVisualInfo = true;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void DisposeWorkerContext()
    {
        lock (_workerCtxInitLock)
        {
            _worker?.Dispose();
            _worker = null;
        }
    }


    public IDisposable AcquireConcurrentRenderUnit() => MewVGNoOpRenderScope.Instance;

    public string Backend => BackendIdentifier;

    private partial IFont CreateFontCore(string family, double size, FontWeight weight, bool italic, bool underline, bool strikethrough)
    {
        (family, string? path, string[] listed) = ResolveFamilyCandidate(family, weight, italic);
        int px = (int)Math.Max(1, Math.Round(size)); // Assume 96 dpi.
        return path != null
            ? new FreeTypeFont(family, size, weight, italic, underline, strikethrough, path, px) { ListedFamilies = listed }
            : new BasicFont(family, size, weight, italic, underline, strikethrough);
    }

    /// <summary>
    /// Picks the first installed family from a comma-separated list to draw with, and the installed families
    /// after it to supply what it lacks. When none is installed, the first family gets the font that stands in
    /// for it, as a single family does.
    /// </summary>
    private static (string Family, string? Path, string[] Listed) ResolveFamilyCandidate(string family, FontWeight weight, bool italic)
    {
        if (!FontFamilyList.IsList(family))
        {
            return (family, LinuxFontResolver.ResolveFontPath(family, weight, italic), []);
        }

        string[] candidates = FontFamilyList.Split(family);
        string? primaryFamily = null;
        string? primaryPath = null;
        var listed = new List<string>(candidates.Length);
        for (int i = 0; i < candidates.Length; i++)
        {
            string? installedPath = LinuxFontResolver.ResolveInstalledFontPath(candidates[i], weight, italic);
            if (installedPath == null)
            {
                continue;
            }

            if (primaryFamily == null)
            {
                primaryFamily = candidates[i];
                primaryPath = installedPath;
            }
            else
            {
                listed.Add(candidates[i]);
            }
        }

        if (primaryFamily != null)
        {
            return (primaryFamily, primaryPath, listed.ToArray());
        }

        string first = candidates.Length > 0 ? candidates[0] : family;
        return (first, LinuxFontResolver.ResolveFontPath(first, weight, italic), []);
    }

    private partial IFont CreateFontCore(string family, double size, uint dpi, FontWeight weight, bool italic, bool underline, bool strikethrough)
    {
        (family, string? path, string[] listed) = ResolveFamilyCandidate(family, weight, italic);
        int px = (int)Math.Max(1, Math.Round(size * dpi / 96.0, MidpointRounding.AwayFromZero));
        return path != null
            ? new FreeTypeFont(family, size, weight, italic, underline, strikethrough, path, px) { ListedFamilies = listed }
            : new BasicFont(family, size, weight, italic, underline, strikethrough);
    }

    private partial IDisposable CreateWindowResources(IWindowSurface surface)
    {
        if (surface is not IX11GLWindowSurface glx)
        {
            throw new ArgumentException("MewVG (X11) requires an X11 GLX window surface.", nameof(surface));
        }

        // Capture display / visual for lazy worker-context creation and ensure
        // the worker context exists BEFORE this window's context, so we can pass
        // the worker context as shareList. Window contexts created before any
        // worker scope can still proceed (no share); only background rendering
        // benefits from sharing.
        _workerSuspended = false;
        CaptureFirstWindowGLInfo(glx.Display, glx.VisualInfo);
        EnsureWorkerContext();

        return MewVGX11WindowResources.Create(glx.Display, glx.Window, glx.VisualInfo, _worker?.NativeContext ?? 0, _frameHandoff);
    }

    private partial IGraphicsContext CreateContextCore(WindowRenderTarget target, IDisposable resources)
    {
        if (target.Surface is not IX11GLWindowSurface glx)
        {
            throw new ArgumentException("MewVG (X11) requires an X11 GLX window surface.", nameof(target));
        }

        var res = (MewVGX11WindowResources)resources;
        var ctx = res.GetOrCreateContext(_offscreenProvider, RaiseGpuInteropInvalidated);
        ctx.SetTarget(glx.Display, glx.Window, glx.PreferImmediatePresent);
        return ctx;
    }

    private partial ITextBackendMeasurementContext CreateMeasurementContextCore(uint dpi)
        => new OpenGLMeasurementContext(dpi);

    partial void TryCreatePixelSurface(int pixelWidth, int pixelHeight, double dpiScale, bool hasAlpha, ref bool handled, ref IRenderSurface? renderTarget)
    {
        if (handled)
        {
            return;
        }

        renderTarget = new OpenGLPixelRenderSurface(
            pixelWidth,
            pixelHeight,
            dpiScale,
            _offscreenProvider.QueueTargetDisposal,
            GetCurrentGLContextStatic,
            hasAlpha);
        handled = true;
    }

    partial void TryGetImageDisposeHandler(ref Action<MewVGImage>? handler)
        => handler ??= _offscreenProvider.QueueImageDisposal;

    partial void TryCreateImageFilterExecutor(ref Filters.IImageFilterExecutor? executor)
        => executor ??= new OpenGLImageFilterExecutor();

    partial void TryCreateContextForTarget(IRenderTarget target, ref bool handled, ref IGraphicsContext? context)
    {
        if (handled)
        {
            return;
        }

        if (target is not OpenGLPixelRenderSurface pixelSurface)
        {
            return;
        }

        var offscreenResources = _offscreenProvider.AcquireSurface();
        context = MewVGX11GraphicsContext.CreateForOffscreen(
            offscreenResources,
            _offscreenProvider,
            pixelSurface);
        handled = true;
    }

    void IDisplayBoundGraphicsFactory.OnDisplayClosing()
    {
        // A surfaceless worker does not render on the display that closes.
        if (_workerIsSurfaceless)
        {
            return;
        }

        _workerSuspended = true;
        DrainWorkerScopes();
    }

    /// <summary>Blocks until no background render scope is active.</summary>
    private void DrainWorkerScopes()
    {
        // A scope holds the activation lock for its whole render, so taking the lock once is
        // enough to wait one out; _workerSuspended keeps the next one from starting.
        lock (_workerActivationLock)
        {
        }
    }

    partial void DisposePlatformResources()
    {
        _offscreenProvider.Dispose();
        DisposeWorkerContext();
    }

    private partial IDisposable AcquireBackgroundRenderScopeCore()
        => TryEnterWorkerContext() ? new X11WorkerContextScope(this) : MewVGNoOpRenderScope.Instance;

    private bool TryEnterWorkerContext()
    {
        // Safety: if a context is already current on this thread (UI thread
        // re-entering during render, or re-entrant Task.Run), don't disturb it.
        if (GetCurrentGLContextStatic() != 0)
        {
            return false;
        }

        // A single shared context can only be current on one thread at a time, so this
        // serializes worker against worker, and against the drain that precedes display
        // teardown. UI frames run unblocked: the worker binds its own drawable, never a
        // window's.
        Monitor.Enter(_workerActivationLock);
        bool activated = false;
        try
        {
            if (!_workerSuspended)
            {
                EnsureWorkerContext();
            }

            if (_worker != null && !_workerSuspended)
            {
                // Worker context renders only into FBOs. GLX binds its own private 1x1
                // drawable; EGL uses a surfaceless current (EGL_KHR_surfaceless_context).
                if (!MakeWorkerCurrent())
                {
                    throw new InvalidOperationException("MakeCurrent (worker) failed.");
                }

                // Windowless sessions reach this scope before any window resources ran the GL
                // function bootstrap; it is interlocked-guarded, so this is a no-op afterwards.
                MewVGGLBootstrapX11.EnsureInitialized();
                activated = true;
            }
        }
        catch
        {
            Monitor.Exit(_workerActivationLock);
            throw;
        }

        if (!activated)
        {
            // No worker context: no window has been created yet (so we have no GLX visual), or
            // the last one just went away. Caller proceeds without a worker scope - they'll
            // fail to CreateContext on this thread, which their try / catch handles by
            // skipping the rebuild.
            Monitor.Exit(_workerActivationLock);
            return false;
        }
        return true;
    }

    bool IPersistentFrameGraphicsFactory.IsPersistentFrameRenderingVerified => true;

    PersistentFrameRenderScope IPersistentFrameGraphicsFactory.AcquirePersistentFrameRenderScope()
    {
        // No context is current between frames, so the shared worker context draws the frame surface.
        // The window context that copies it to the screen comes next on this same thread, so the two
        // are ordered by a fence on the GPU instead of by this thread waiting for the GPU to finish.
        return TryEnterWorkerContext() ? new PersistentFrameRenderScope(this) : default;
    }

    private bool MakeWorkerCurrent()
    {
        _worker!.MakeCurrent(_workerDisplay);
        // IOpenGLWindowResources.MakeCurrent has no return; confirm via the active context handle.
        return GLBackend.GetCurrentContext() == _worker.NativeContext;
    }

    internal void ReleaseWorkerCurrentInternal() => _worker?.ReleaseCurrent();

    void IPersistentFrameGraphicsFactory.ReleasePersistentFrameRenderScope(nint previousTarget, nint previousContext)
        => LeaveWorkerContext(handoff: true);

    private void LeaveWorkerContext(bool handoff)
    {
        try
        {
            if (!handoff || !_frameHandoff.TrySignal())
            {
                LibGL.glFinish();
            }

            ReleaseWorkerCurrentInternal();
        }
        finally
        {
            Monitor.Exit(_workerActivationLock);
        }
    }

    private sealed class X11WorkerContextScope(MewVGX11GraphicsFactory factory) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            factory.LeaveWorkerContext(handoff: false);
        }
    }

    private readonly GLContextHandoff _frameHandoff = new();

    private readonly PboFenceUploaderPool _pboPool = new(GetCurrentGLContextStatic);

    partial void TryCreateAsyncUploadImage(IPixelBufferSource source, ref IImage? image)
    {
        if (!PboFenceUploader.IsSupported) return;
        try
        {
            // See Win32 partial for the pooling rationale - same applies on X11/GLX.
            var uploader = _pboPool.Rent(source);
            // ownsSource: image is sole owner; dispose returns the uploader to the pool (else leak).
            image = new MewVGExternalRasterImage(new PooledPboTexture(uploader, _pboPool), ownsSource: true);
        }
        catch
        {
            // Async is opt-in for performance - silent fall-through to the sync path.
        }
    }
}
