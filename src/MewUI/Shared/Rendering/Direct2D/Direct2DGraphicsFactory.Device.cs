using System.Runtime.CompilerServices;

using Aprillz.MewUI.Native;
using Aprillz.MewUI.Native.Com;
using Aprillz.MewUI.Native.Direct2D;

namespace Aprillz.MewUI.Rendering.Direct2D;

public sealed unsafe partial class Direct2DGraphicsFactory : ID3D11RenderTargetDeviceProvider
{
    private const int D2DERR_RECREATE_TARGET = unchecked((int)0x8899000C);
    internal const int D2DERR_WRONG_RESOURCE_DOMAIN = unchecked((int)0x88990015);
    private const int DXGI_ERROR_DEVICE_REMOVED = unchecked((int)0x887A0005);
    private const int DXGI_ERROR_DEVICE_HUNG = unchecked((int)0x887A0006);
    private const int DXGI_ERROR_DEVICE_RESET = unchecked((int)0x887A0007);
    private const int DXGI_ERROR_DRIVER_INTERNAL_ERROR = unchecked((int)0x887A0020);
    internal const int DXGI_ERROR_NOT_CURRENTLY_AVAILABLE = unchecked((int)0x887A0022);
    private const int E_FAIL = unchecked((int)0x80004005);
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    // Controls whether the factory creates its default internal D3D11 -> DXGI -> D2D
    // device chain when GPU rendering is first needed.
    private const bool ENABLE_DEFAULT_DEVICECHAIN = true;

    private enum GpuDeviceState
    {
        Uninitialized,
        Ready,
        Unavailable,
        Lost,
        Disposed,
    }

    // GPU pipeline (D3D11 -> DXGI -> ID2D1Device) shared across every device context this
    // factory hands out. Lazy-initialized on first GPU bitmap creation; remains 0 if init
    // fails (e.g. headless WARP-less environment) and the factory falls back to DIB-backed
    // offscreen rendering.
    private nint _d3dDevice;
    private nint _dxgiDevice;
    private nint _d2dDevice;
    private volatile GpuDeviceState _gpuDeviceState;
    private readonly List<WeakReference<Direct2DGpuPixelRenderSurface>> _trackedGpuPixelSurfaces = [];

    // The factory's own reference to every thread context made on the current device, released with that device.
    private readonly List<nint> _threadDeviceContexts = [];

    // Moves on the moment a device stops being usable, not when its replacement is made, so nothing made on
    // the lost one matches in between. Written under _gpuDeviceInitLock.
    private int _gpuDeviceGeneration;

    /// <summary>Gets the generation of the device in use, which changes as soon as that device is lost.</summary>
    internal int GpuDeviceGeneration => Volatile.Read(ref _gpuDeviceGeneration);

    private static int _renderTargetGenerations;

    /// <summary>
    /// Returns a number no render target had before. Resources cached for a target are keyed by its address and
    /// this number, since a new target can be allocated where a released one was.
    /// </summary>
    internal static int NextRenderTargetGeneration() => Interlocked.Increment(ref _renderTargetGenerations);

    /// <summary>One thread's device context on one device, with how deep its draws are nested.</summary>
    internal sealed class ThreadDeviceContext(nint handle, nint d3dDevice, int deviceGeneration, ThreadDeviceContext? outer)
    {
        internal nint Handle { get; } = handle;

        /// <summary>The <c>ID3D11Device*</c> under this context, which lives for as long as the context does.</summary>
        internal nint D3D11Device { get; } = d3dDevice;

        internal int DeviceGeneration { get; } = deviceGeneration;

        internal int RenderTargetGeneration { get; } = NextRenderTargetGeneration();

        internal int DrawDepth { get; set; }

        /// <summary>The context this one replaced while a pass was still open on it.</summary>
        internal ThreadDeviceContext? Outer { get; set; } = outer;
    }

    /// <summary>Per (factory instance, calling thread) device context and nesting state -
    /// keyed by factory (not a plain <c>[ThreadStatic]</c> field) so two factories on the
    /// same thread never share a context.</summary>
    private sealed class ThreadDeviceState
    {
        public ThreadDeviceContext? Current;
        public int BackgroundScopeDepth;
    }

    [ThreadStatic] private static ConditionalWeakTable<Direct2DGraphicsFactory, ThreadDeviceState>? _threadStateByFactory;

    private ThreadDeviceState GetThreadState()
    {
        var table = _threadStateByFactory ??= new ConditionalWeakTable<Direct2DGraphicsFactory, ThreadDeviceState>();
        return table.GetValue(this, static _ => new ThreadDeviceState());
    }

    /// <summary>Lazily creates (or reuses) the calling thread's own <c>ID2D1DeviceContext*</c>,
    /// from this factory's shared <c>ID2D1Device</c>. Every GPU-resident offscreen surface and
    /// filter operation draws on the calling thread's context - there is no separate "shared"
    /// context to contend over. Returns 0 if the GPU pipeline is unavailable; callers fall
    /// back to DIB-backed rendering.</summary>
    internal nint GetOrCreateCurrentThreadDeviceContext()
    {
        var state = GetThreadState();
        if (state.Current is ThreadDeviceContext current && current.DeviceGeneration == GpuDeviceGeneration)
        {
            return current.Handle;
        }

        EnsureGpuDeviceChain();

        lock (_gpuDeviceInitLock)
        {
            // The device can be lost again before the lock is taken; the next caller recovers it.
            if (_gpuDeviceState != GpuDeviceState.Ready || _d2dDevice == 0)
            {
                return 0;
            }

            int hr = D2D1VTable.CreateDeviceContext(_d2dDevice, options: 0, out nint dc);
            if (hr < 0 || dc == 0)
            {
                return 0;
            }

            _threadDeviceContexts.Add(dc);

            // A pass still open on the replaced context has to find it again to close.
            var replaced = state.Current;
            var outer = replaced == null || replaced.DrawDepth > 0 ? replaced : replaced.Outer;
            state.Current = new ThreadDeviceContext(dc, _d3dDevice, _gpuDeviceGeneration, outer);
            return dc;
        }
    }

    /// <summary>
    /// Returns the calling thread's device context with a reference added for the caller to release, or null when
    /// there is none. The reference keeps the context alive after another thread replaces the device.
    /// </summary>
    internal ThreadDeviceContext? RetainCurrentThreadDeviceContext()
    {
        const int ATTEMPTS = 2;
        for (int attempt = 0; attempt < ATTEMPTS; attempt++)
        {
            if (GetOrCreateCurrentThreadDeviceContext() == 0)
            {
                return null;
            }

            lock (_gpuDeviceInitLock)
            {
                var current = GetThreadState().Current;
                if (current != null && current.DeviceGeneration == _gpuDeviceGeneration)
                {
                    ComHelpers.AddRef(current.Handle);
                    return current;
                }
            }
        }

        return null;
    }

    /// <summary>True when <paramref name="dc"/> is the calling thread's own device context -
    /// the invariant a GPU pixel surface's draw/readback must satisfy, since a surface's
    /// context is only ever current on the thread that created it.</summary>
    internal bool IsCurrentThreadDeviceContext(nint dc) => dc != 0 && dc == GetThreadState().Current?.Handle;

    /// <summary>Nested-BeginDraw gate for the calling thread's device context - D2D rejects a
    /// second <c>BeginDraw</c> on the same context without an intervening <c>EndDraw</c>, but
    /// offscreen/filter passes naturally nest (an outer pass draws into its own GPU surface,
    /// then an inner filter pass retargets the same context via <c>SetTarget</c> without a
    /// fresh <c>BeginDraw</c>). Returns true only for the outermost <c>Enter</c>/matching
    /// <c>Exit</c>; only the outermost call should bracket the real <c>BeginDraw</c>/<c>EndDraw</c>.
    /// <paramref name="dc"/> must be the calling thread's own context - its current one, or one
    /// of a lost device that a pass is still open on - so no <c>Interlocked</c> is needed.</summary>
    internal bool EnterCurrentThreadDcDraw(nint dc)
        => ++FindThreadContext(GetThreadState(), dc).DrawDepth == 1;

    internal bool ExitCurrentThreadDcDraw(nint dc)
    {
        var state = GetThreadState();
        var context = FindThreadContext(state, dc);
        if (--context.DrawDepth > 0)
        {
            return false;
        }

        for (var newer = state.Current; newer != null; newer = newer.Outer)
        {
            if (ReferenceEquals(newer.Outer, context))
            {
                newer.Outer = context.Outer;
                break;
            }
        }

        return true;
    }

    private static ThreadDeviceContext FindThreadContext(ThreadDeviceState state, nint dc)
    {
        for (var context = state.Current; context != null; context = context.Outer)
        {
            if (context.Handle == dc)
            {
                return context;
            }
        }

        throw new InvalidOperationException(
            "Direct2D device context draw must happen on the thread that created it.");
    }

    /// <summary>See <see cref="IGraphicsFactory.AcquireBackgroundRenderScope"/>. For Direct2D
    /// this eagerly creates the calling thread's device context (avoiding a stall on the first
    /// offscreen surface inside the scope); it no longer picks between two different contexts -
    /// every thread's context is created the same way whether or not a scope is active.</summary>
    public IDisposable AcquireBackgroundRenderScope()
        => EnterBackgroundRenderScope() ? new BackgroundRenderScope(this) : Direct2DNoOpRenderScope.Instance;

    private bool EnterBackgroundRenderScope()
    {
        var state = GetThreadState();
        if (state.BackgroundScopeDepth == 0 && GetOrCreateCurrentThreadDeviceContext() == 0)
        {
            return false;
        }

        state.BackgroundScopeDepth++;
        return true;
    }

    private void LeaveBackgroundRenderScope()
    {
        var state = GetThreadState();
        if (state.BackgroundScopeDepth > 0)
        {
            state.BackgroundScopeDepth--;
        }
    }

    private sealed class BackgroundRenderScope : IDisposable
    {
        private readonly Direct2DGraphicsFactory _factory;
        private bool _disposed;

        public BackgroundRenderScope(Direct2DGraphicsFactory factory) => _factory = factory;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _factory.LeaveBackgroundRenderScope();
            // Device context stays cached for reuse by the next scope on this thread.
        }
    }

    private sealed class Direct2DNoOpRenderScope : IDisposable
    {
        public static readonly Direct2DNoOpRenderScope Instance = new();
        public void Dispose() { }
    }

    /// <summary>
    /// Native <c>ID3D11Device*</c> backing this factory's GPU pipeline. Returns 0 when the
    /// GPU pipeline isn't available (factory falls back to DIB rendering). External D3D11
    /// resource producers (video decoders, camera capture, custom interop) read this to
    /// create resources on the same device - enabling zero-copy hand-off - or to compare
    /// against their own device for shared-handle import decisions.
    /// </summary>
    public nint NativeD3D11Device
    {
        get
        {
            EnsureGpuDeviceChain();
            return _d3dDevice;
        }
    }

    /// <summary>
    /// Returns an AddRef'ed <c>ID3D11Device*</c> compatible with the current cached target
    /// for <paramref name="renderTargetHandle"/>. The caller must release the returned
    /// pointer. If the target has not been created yet, this falls back to the factory device.
    /// </summary>
    public nint RetainD3D11DeviceForRenderTarget(nint renderTargetHandle)
    {
        EnsureGpuDeviceChain();

        nint device = 0;
        lock (_gpuDeviceInitLock)
        {
            device = _d3dDevice;

            if (device != 0)
            {
                ComHelpers.AddRef(device);
            }
        }

        return device;
    }

    /// <summary>
    /// Native <c>ID2D1Device*</c> backing this factory's GPU pipeline. Returns 0 when the
    /// GPU pipeline isn't available. External code that needs to call D2D APIs (e.g.
    /// <c>CreateBitmapFromDxgiSurface</c>) should create its own
    /// <c>ID2D1DeviceContext</c> from this device - bitmaps created on the external
    /// context are still usable by the factory's internal DC because D2D bitmaps are
    /// device-bound, not context-bound.
    /// </summary>
    public nint NativeD2DDevice
    {
        get
        {
            EnsureGpuDeviceChain();
            return _d2dDevice;
        }
    }

    // Guards EnsureGpuDeviceChain against concurrent first-use from multiple threads
    // (UI thread first paint vs background offscreen rebuild). Without this, two threads can
    // both observe the GPU chain as uninitialized and each call D3D11CreateDevice,
    // leaking the loser's device.
    private readonly object _gpuDeviceInitLock = new();

    private static bool IsDefaultD3D11DeviceChainEnabled()
        => ENABLE_DEFAULT_DEVICECHAIN;

    private void EnsureGpuDeviceChain()
    {
        if (_gpuDeviceState is GpuDeviceState.Ready or GpuDeviceState.Unavailable or GpuDeviceState.Disposed) return;

        lock (_gpuDeviceInitLock)
        {
            if (_gpuDeviceState is GpuDeviceState.Ready or GpuDeviceState.Unavailable or GpuDeviceState.Disposed) return;

            if (_gpuDeviceState == GpuDeviceState.Lost)
            {
                _ = TryRecoverGpuDeviceChainCore();
                return;
            }

            _ = TryEnsureGpuDeviceChainCore();
        }
    }

    private bool TryEnsureGpuDeviceChainCore()
    {
        EnsureInitialized();
        if (!_hasFactory1)
        {
            _gpuDeviceState = GpuDeviceState.Unavailable;
            return false;
        }

        if (!IsDefaultD3D11DeviceChainEnabled())
        {
            _gpuDeviceState = GpuDeviceState.Unavailable;
            return false;
        }

        if (_hadHardwareDevice)
        {
            // Before the attempt, so adapters that change while it runs are noticed.
            WatchAdaptersLocked();
        }

        bool created = TryCreateInternalD3D11Device(out bool isSoftware);
        _gpuDeviceState = created ? GpuDeviceState.Ready : GpuDeviceState.Unavailable;
        if (created && !isSoftware)
        {
            _hadHardwareDevice = true;
            ForgetStandInDeviceLocked();
        }
        else if (_hadHardwareDevice)
        {
            // A machine that never gave a hardware device is not asked for one again.
            UseStandInDeviceLocked();
        }

        return created;
    }

    private bool TryCreateInternalD3D11Device(out bool isSoftware)
    {
        ResetGpuDeviceChain();

        isSoftware = false;
        int hr = CreateD3D11Device(D3D_DRIVER_TYPE.HARDWARE, out _d3dDevice, out var d3dCtx);
        if (hr < 0 || _d3dDevice == 0)
        {
            isSoftware = true;
            hr = CreateD3D11Device(D3D_DRIVER_TYPE.WARP, out _d3dDevice, out d3dCtx);
            if (hr < 0 || _d3dDevice == 0)
            {
                return false;
            }
        }

        if (d3dCtx != 0)
        {
            TryEnableD3D11MultithreadProtection(d3dCtx);
        }
        if (d3dCtx != 0) ComHelpers.Release(d3dCtx);

        if (TryCreateD2DDeviceChainFromD3D11Device(_d3dDevice))
        {
            return true;
        }

        ResetGpuDeviceChain();
        return false;
    }

    private static int CreateD3D11Device(D3D_DRIVER_TYPE driverType, out nint device, out nint immediateContext)
        => D2D1.D3D11CreateDevice(
            pAdapter: 0,
            driverType: (uint)driverType,
            software: 0,
            flags: (uint)(D3D11_CREATE_DEVICE_FLAG.BGRA_SUPPORT | D3D11_CREATE_DEVICE_FLAG.VIDEO_SUPPORT),
            pFeatureLevels: 0,
            featureLevels: 0,
            sdkVersion: 7,
            ppDevice: out device,
            pFeatureLevel: out _,
            ppImmediateContext: out immediateContext);

    private bool TryCreateD2DDeviceChainFromD3D11Device(nint d3d11Device)
    {
        if (TryCreateD2DDeviceChainFromD3D11Device(_d2dFactory, d3d11Device, out var dxgiDevice, out var d2dDevice))
        {
            _dxgiDevice = dxgiDevice;
            _d2dDevice = d2dDevice;
            return true;
        }

        return false;
    }

    private static bool TryCreateD2DDeviceChainFromD3D11Device(nint d2dFactory, nint d3d11Device, out nint dxgiDevice, out nint d2dDevice)
    {
        dxgiDevice = 0;
        d2dDevice = 0;
        if (d3d11Device == 0)
        {
            return false;
        }

        if (ComHelpers.QueryInterface(d3d11Device, D2D1.IID_IDXGIDevice, out dxgiDevice) < 0 || dxgiDevice == 0)
        {
            return false;
        }

        int hr = D2D1VTable.CreateDevice((ID2D1Factory*)d2dFactory, dxgiDevice, out d2dDevice);
        if (hr < 0 || d2dDevice == 0)
        {
            ComHelpers.Release(dxgiDevice);
            dxgiDevice = 0;
            return false;
        }

        return true;
    }

    /// <summary>Drops everything made on the device when the failure <paramref name="hr"/> comes from losing it, and returns whether it does.</summary>
    internal bool NotifyGpuDeviceLost(int hr) => NotifyGpuDeviceLost(hr, GpuDeviceGeneration);

    /// <summary>
    /// Drops everything made on the device of <paramref name="deviceGeneration"/> when the failure
    /// <paramref name="hr"/> of a call on it comes from losing it, and returns whether it does. A device already
    /// replaced is left at that, so a pass that outlived it does not take the new device down.
    /// </summary>
    internal bool NotifyGpuDeviceLost(int hr, int deviceGeneration)
    {
        if (hr >= 0)
        {
            return false;
        }

        lock (_gpuDeviceInitLock)
        {
            if (_gpuDeviceState == GpuDeviceState.Disposed)
            {
                return false;
            }

            if (deviceGeneration == _gpuDeviceGeneration && !IsCausedByDeviceLossLocked(hr))
            {
                return false;
            }
        }

        return DiscardGpuDevice(deviceGeneration, $"hr=0x{hr:X8}");
    }

    /// <summary>
    /// Drops the device of <paramref name="deviceGeneration"/> with everything made on it, so the next use makes
    /// another, and does nothing when it is already gone. Returns false only for a disposed factory.
    /// </summary>
    private bool DiscardGpuDevice(int deviceGeneration, string cause)
    {
        // Locks are always taken in this order: the window targets, then the device chain.
        lock (_rtLock)
        {
            lock (_gpuDeviceInitLock)
            {
                if (_gpuDeviceState == GpuDeviceState.Disposed)
                {
                    return false;
                }

                if (deviceGeneration != _gpuDeviceGeneration)
                {
                    return true;
                }

                _gpuDeviceState = GpuDeviceState.Lost;
                unchecked { Volatile.Write(ref _gpuDeviceGeneration, _gpuDeviceGeneration + 1); }
                InvalidateTrackedGpuPixelSurfaces();
            }

            InvalidateAllFactoryRenderTargetsForDeviceLost();
        }

        DiagLog.Write($"[D2D] device lost gen={deviceGeneration} {cause}");

        // Outside the locks: the handlers draw, and take locks of their own.
        OnGpuInteropInvalidated(new GpuInteropInvalidatedEventArgs(
            GpuInteropInvalidationReason.DeviceLost,
            renderTargetDeviceChanged: true,
            externalResourceMismatch: true));
        return true;
    }

    /// <summary>
    /// Tells the owners of external resources that one of another device was drawn, which failed the whole pass. The
    /// device itself is fine and stays.
    /// </summary>
    internal void NotifyExternalResourceMismatch(nint hwnd)
    {
        DiagLog.Write($"[D2D] pass failed: a resource of another device was drawn hwnd=0x{hwnd:X}");
        OnGpuInteropInvalidated(new GpuInteropInvalidatedEventArgs(
            GpuInteropInvalidationReason.ExternalResourceMismatch,
            externalResourceMismatch: true,
            renderTargetHandle: hwnd));
    }

    internal bool TryRecoverGpuDeviceChain()
    {
        lock (_gpuDeviceInitLock)
        {
            return TryRecoverGpuDeviceChainCore();
        }
    }

    private bool TryRecoverGpuDeviceChainCore()
    {
        if (_gpuDeviceState == GpuDeviceState.Disposed)
        {
            return false;
        }

        ResetGpuDeviceChain();
        return TryEnsureGpuDeviceChainCore();
    }

    /// <summary>
    /// Whether a failure comes from losing the device in use. Not every call names the loss, so for any other result
    /// the device is asked. The caller holds <c>_gpuDeviceInitLock</c>.
    /// </summary>
    private bool IsCausedByDeviceLossLocked(int hr)
        => hr is D2DERR_RECREATE_TARGET
            or DXGI_ERROR_DEVICE_REMOVED
            or DXGI_ERROR_DEVICE_HUNG
            or DXGI_ERROR_DEVICE_RESET
            or DXGI_ERROR_DRIVER_INTERNAL_ERROR
        || (_d3dDevice != 0 && _gpuDeviceState == GpuDeviceState.Ready && D2D1VTable.GetDeviceRemovedReason(_d3dDevice) < 0);

    private bool IsCausedByDeviceLoss(int hr)
    {
        lock (_gpuDeviceInitLock)
        {
            return IsCausedByDeviceLossLocked(hr);
        }
    }

    internal void RegisterGpuPixelSurface(Direct2DGpuPixelRenderSurface target)
    {
        lock (_gpuDeviceInitLock)
        {
            for (int i = _trackedGpuPixelSurfaces.Count - 1; i >= 0; i--)
            {
                if (!_trackedGpuPixelSurfaces[i].TryGetTarget(out _))
                {
                    _trackedGpuPixelSurfaces.RemoveAt(i);
                }
            }

            if (target.DeviceGeneration != _gpuDeviceGeneration)
            {
                // The device was lost while the surface was being made, after the others were told.
                target.NotifyDeviceLost();
                return;
            }

            _trackedGpuPixelSurfaces.Add(new WeakReference<Direct2DGpuPixelRenderSurface>(target));
        }
    }

    private void InvalidateTrackedGpuPixelSurfaces()
    {
        foreach (var tracked in _trackedGpuPixelSurfaces)
        {
            if (tracked.TryGetTarget(out var target))
            {
                target.NotifyDeviceLost();
            }
        }

        _trackedGpuPixelSurfaces.Clear();
    }

    private void ResetGpuDeviceChain()
    {
        // A context still in use by a surface or an open pass lives on through the reference that holds.
        foreach (nint dc in _threadDeviceContexts)
        {
            if (dc != 0) ComHelpers.Release(dc);
        }
        _threadDeviceContexts.Clear();
        if (_gpuDeviceState is GpuDeviceState.Ready or GpuDeviceState.Disposed)
        {
            // A lost device moved the generation on when it was lost.
            unchecked { Volatile.Write(ref _gpuDeviceGeneration, _gpuDeviceGeneration + 1); }
        }

        if (_d2dDevice != 0) { ComHelpers.Release(_d2dDevice); _d2dDevice = 0; }
        if (_dxgiDevice != 0) { ComHelpers.Release(_dxgiDevice); _dxgiDevice = 0; }
        if (_d3dDevice != 0) { ComHelpers.Release(_d3dDevice); _d3dDevice = 0; }

        if (_gpuDeviceState != GpuDeviceState.Disposed)
        {
            _gpuDeviceState = GpuDeviceState.Uninitialized;
        }
    }

    private static void TryEnableD3D11MultithreadProtection(nint d3dDeviceContext)
    {
        if (d3dDeviceContext == 0)
        {
            return;
        }

        Guid iid = new("9B7E4E00-342C-4106-A19F-4F2704F689F0");
        if (ComHelpers.QueryInterface(d3dDeviceContext, iid, out var multithread) < 0 || multithread == 0)
        {
            return;
        }

        try
        {
            var vtbl = *(nint**)multithread;
            var setMultithreadProtected = (delegate* unmanaged[Stdcall]<nint, int, int>)vtbl[5];
            _ = setMultithreadProtected(multithread, 1);
        }
        finally
        {
            ComHelpers.Release(multithread);
        }
    }
}
