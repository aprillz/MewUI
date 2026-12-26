using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;

using Aprillz.MewUI.Native.Com;
using Aprillz.MewUI.Native.Direct2D;
using Aprillz.MewUI.Native.DirectWrite;
using Aprillz.MewUI.Text;
using Aprillz.MewUI.Rendering.DirectWrite;

using static Aprillz.MewUI.Rendering.GradientBrushHelper;

namespace Aprillz.MewUI.Rendering.Direct2D;

internal sealed unsafe class Direct2DGraphicsContext : GraphicsContextBase, ITransparentDirtyRectContext, IOpaqueDirtyRectContext, IGroupOpacityContext, IBoundedOpaqueBackdropContext, ITargetSnapshotContext, ITargetReadScopeContext, ITransparentShapeEraseContext, IFrameFailureContext
{
    // Far beyond any render target, so a clip using it bounds only the other axis.
    private const float UNBOUNDED_CLIP_EXTENT = 1 << 20;

    // ENABLE_COLOR_FONT is a Windows 8.1+ DrawText/DrawTextLayout option. On Win7 / Win8.0 the
    // D2D runtime rejects it with a deferred E_INVALIDARG at EndDraw, which silently drops the
    // whole frame (blank window). Resolve the supported flag once at startup.
    private static readonly D2D1_DRAW_TEXT_OPTIONS _colorFontOption =
        Native.Dxgi.IsWindows81OrLater
            ? D2D1_DRAW_TEXT_OPTIONS.ENABLE_COLOR_FONT
            : D2D1_DRAW_TEXT_OPTIONS.NONE;

    private readonly Direct2DGraphicsFactory _ownerFactory;
    private readonly nint _hwnd;
    private readonly nint _d2dFactory;
    private readonly nint _dwriteFactory;
    private readonly nint _defaultStrokeStyle;
    private readonly Action? _onRecreateTarget;
    private readonly Func<int>? _onPresentTarget;
    private readonly bool _ownsRenderTarget;
    private readonly DWriteTextFormatCache? _textFormatCache;
    private readonly Func<IRenderTarget, (nint renderTarget, int generation, int deviceGeneration)>? _resolveRenderTarget;
    /// <summary>
    /// True when the active render target's alpha mode is <c>IGNORE</c>, which is the only
    /// case in which D2D ClearType subpixel AA produces correct output. Set per-frame by
    /// <see cref="ConfigureRenderTargetForFrame"/> from the bound RT's pixel format.
    /// Consumed by text AA mode selection and by layer creation
    /// (<see cref="D2D1_LAYER_OPTIONS.INITIALIZE_FOR_CLEARTYPE"/>).
    /// </summary>
    private bool _clearTypeEnabled;
    private nint _deviceContext; // ID2D1DeviceContext* (0 if D2D 1.1 unavailable)

    private int _renderTargetGeneration;
    // Solid brushes are valid for the render target's lifetime (not just one frame). These
    // track which (target, generation) the cache was built against so it flushes only when
    // the render target is actually recreated, mirroring the (renderTarget, generation) key
    // pattern used by GetOrCreateBitmap on IImage.
    private nint _solidBrushRenderTarget;
    private int _solidBrushGeneration;
    private readonly Dictionary<uint, nint> _solidBrushes;
    private readonly Stack<(Matrix3x2 transform, float globalAlpha, int clipCount, Rect? clipBoundsWorld, bool textPixelSnap)> _states;
    private readonly Stack<ClipEntry> _clipStack;
    private nint _renderTarget; // ID2D1RenderTarget*

    /// <summary>Internal handle to the underlying ID2D1RenderTarget. Exposed so backend
    /// filter executors can QI to <c>ID2D1DeviceContext</c> and run effects against the
    /// same target without setting up a parallel D2D pipeline.</summary>
    internal nint RenderTargetHandle => _renderTarget;
    private Matrix3x2 _transform = Matrix3x2.Identity;

    private float _globalAlpha = 1f;
    private bool _textPixelSnap = true;
    private Rect? _clipBoundsWorld;

    public Direct2DGraphicsContext(
        Direct2DGraphicsFactory ownerFactory,
        nint hwnd,
        nint d2dFactory,
        nint dwriteFactory,
        nint defaultStrokeStyle,
        Action? onRecreateTarget,
        Func<int>? onPresentTarget,
        bool ownsRenderTarget,
        DWriteTextFormatCache? textFormatCache = null,
        Func<IRenderTarget, (nint renderTarget, int generation, int deviceGeneration)>? resolveRenderTarget = null)
    {
        _ownerFactory = ownerFactory;
        _hwnd = hwnd;
        _d2dFactory = d2dFactory;
        _dwriteFactory = dwriteFactory;
        _defaultStrokeStyle = defaultStrokeStyle;
        _onRecreateTarget = onRecreateTarget;
        _onPresentTarget = onPresentTarget;
        _ownsRenderTarget = ownsRenderTarget;
        _textFormatCache = textFormatCache;
        _resolveRenderTarget = resolveRenderTarget;

        _solidBrushes = RentBrushDict();
        _states = RentStateStack();
        _clipStack = RentClipStack();
    }

    // GPU pixel-surface mode: when the active target is a Direct2DGpuPixelRenderSurface, we
    // render via that surface's own device context (no DC RT, no DIB), with the GPU bitmap
    // set as the device target via dc.SetTarget. Subsequent draws and any effect pass land
    // directly on GPU memory - full zero-copy parity with MewVG's FBO path.
    private nint _gpuPixelSurfaceBitmap; // ID2D1Bitmap1* currently set as target (0 = DIB/normal mode)
    private Direct2DGpuPixelRenderSurface? _gpuPixelSurfaceTarget;
    private nint _previousDeviceTarget; // saved for SetTarget restore at EndFrame
    private float _previousDcDpiX; // saved DC dpi for restore at EndFrame (GPU pixel-surface path)
    private float _previousDcDpiY;
    private D2D1_MATRIX_3X2_F _previousDcTransform; // saved DC transform for restore at EndFrame
    private D2D1_TEXT_ANTIALIAS_MODE _previousDcTextMode; // saved text state for restore at EndFrame
    private nint _previousDcTextParams;
    private bool _hasPreviousDcTransform;

    // The reference a frame holds on the target resolved for it (0 for a GPU surface, which holds its own).
    private nint _frameRenderTarget;

    // The generation of the device this frame draws on.
    private int _frameDeviceGeneration;

    private void ReleaseFrameRenderTarget()
    {
        if (_frameRenderTarget != 0)
        {
            ComHelpers.Release(_frameRenderTarget);
            _frameRenderTarget = 0;
        }
    }

    private IRenderTarget? _frameTarget;
    private bool _frameFailed;

    bool IFrameFailureContext.HasFrameFailed
    {
        get => _frameFailed;
        set => _frameFailed = value;
    }

    protected override void OnBeginFrame(IRenderTarget target)
    {
        _frameTarget = target;
        _dpiScale = target.DpiScale;
        _issuedBeginDraw = false;

        if (target is Direct2DGpuPixelRenderSurface gpuTarget)
        {
            BeginGpuPixelSurfaceFrame(gpuTarget);
            return;
        }

        if (_resolveRenderTarget != null)
        {
            ReleaseFrameRenderTarget();
            var (rt, generation, deviceGeneration) = _resolveRenderTarget(target);
            _frameRenderTarget = rt;
            _renderTarget = rt;
            _renderTargetGeneration = generation;
            _frameDeviceGeneration = deviceGeneration;
            if (rt == 0)
            {
                _frameFailed = true;
            }
        }

        EnsureSolidBrushCacheValid();

        // Re-QI device context if render target changed.
        if (_deviceContext != 0)
        {
            ComHelpers.Release(_deviceContext);
            _deviceContext = 0;
        }

        if (_renderTarget != 0 &&
            ComHelpers.QueryInterface(_renderTarget, D2D1.IID_ID2D1DeviceContext, out var dc) >= 0 && dc != 0)
        {
            _deviceContext = dc;
        }

        _globalAlpha = 1f;
        _textPixelSnap = true;
        _transform = Matrix3x2.Identity;
        _clipBoundsWorld = null;
        _opaqueBackdropLayers.Clear();
        _opacityLayers.Clear();
        _opacityTextModes.Clear();

        if (_renderTarget != 0)
        {
            D2D1VTable.BeginDraw((ID2D1RenderTarget*)_renderTarget);
            _issuedBeginDraw = true;
            ConfigureRenderTargetForFrame();

            if (target is Direct2DPixelRenderSurface pixelTarget &&
                !pixelTarget.PreserveContentsOnBeginFrame)
            {
                pixelTarget.HasFailedPass = false;
                D2D1VTable.Clear((ID2D1RenderTarget*)_renderTarget, new D2D1_COLOR_F(0, 0, 0, 0));
            }
        }
    }

    /// <summary>
    /// Picks the text anti-alias mode (and any other RT-state that depends on the bound
    /// surface's alpha mode) from the actual <c>ID2D1RenderTarget</c> pixel format. ClearType
    /// requires <see cref="D2D1_ALPHA_MODE.IGNORE"/>; on a <c>PREMULTIPLIED</c> target the
    /// subpixel coverage cannot be composed correctly with per-pixel destination alpha and
    /// produces visibly broken (dark / muddy) glyphs, so we degrade to
    /// <see cref="D2D1_TEXT_ANTIALIAS_MODE.GRAYSCALE"/>. Querying the RT directly keeps the
    /// decision authoritative regardless of how the target was selected (window swap-chain,
    /// HwndRT, GPU offscreen bitmap, …).
    /// </summary>
    private void ConfigureRenderTargetForFrame()
    {
        if (_renderTarget == 0)
        {
            _clearTypeEnabled = false;
            return;
        }

        var pixelFormat = D2D1VTable.GetPixelFormat((ID2D1RenderTarget*)_renderTarget);
        _clearTypeEnabled = pixelFormat.alphaMode == D2D1_ALPHA_MODE.IGNORE;
        var textAa = _clearTypeEnabled
            ? D2D1_TEXT_ANTIALIAS_MODE.CLEARTYPE
            : D2D1_TEXT_ANTIALIAS_MODE.GRAYSCALE;
        D2D1VTable.SetTextAntialiasMode((ID2D1RenderTarget*)_renderTarget, textAa);

        // Tuned params applied to every target, so grayscale (popup / cached bitmap) surfaces get the
        // same glyph weight as the window. 0 leaves the target on its default params.
        nint textParams = _ownerFactory.TextRenderingParams;
        if (textParams != 0)
        {
            D2D1VTable.SetTextRenderingParams((ID2D1RenderTarget*)_renderTarget, textParams);
        }
        _appliedTextRenderingParams = textParams;
    }

    // True when this context's BeginGpuPixelSurfaceFrame was the outermost entry on the
    // calling thread's device context and therefore issued the BeginDraw. OnEndFrame uses
    // this to decide whether to issue the matching EndDraw. Nested offscreen/filter entries
    // skip both: they only swap the DC's target, leaving the outer BeginDraw active to cover
    // all draws.
    private bool _calledBeginDrawOnGpuPixelSurface;

    // True while a BeginDraw issued by this frame's OnBeginFrame is open. If OnBeginFrame
    // throws before BeginDraw (e.g. render target recreation fails), EndFrame still runs
    // from the render loop's finally; EndDraw must be skipped then or D2D reports
    // WRONG_STATE and masks the original exception.
    private bool _issuedBeginDraw;

    private void BeginGpuPixelSurfaceFrame(Direct2DGpuPixelRenderSurface gpuTarget)
    {
        // Release any device context held from a previous BeginFrame on this same context
        // instance - keeps refcounting balanced when the context is reused across frames.
        if (_deviceContext != 0)
        {
            ComHelpers.Release(_deviceContext);
            _deviceContext = 0;
        }

        // Bitmap and DC must stay paired (cross-DC bitmap usage is undefined) - use the creating DC.
        nint dc = gpuTarget.DeviceContext;
        nint bitmap = gpuTarget.Bitmap;
        if (dc == 0 || bitmap == 0)
        {
            // The surface's device is lost: nothing drawn into it can be shown any more.
            _renderTarget = 0;
            return;
        }

        // Validated (and the nested-draw depth bumped) before any native call touches dc -
        // EnterCurrentThreadDcDraw throws if dc isn't the calling thread's own context, which
        // must happen before we mutate it, not after.
        _calledBeginDrawOnGpuPixelSurface = _ownerFactory.EnterCurrentThreadDcDraw(dc);

        // _renderTarget and _deviceContext point at the SAME COM object (DeviceContext IS-A
        // RenderTarget) - existing draw methods that take ID2D1RenderTarget* operate on it
        // transparently. _renderTarget is borrowed (matches _ownsRenderTarget=false set at
        // ctor - no Release in OnDispose). _deviceContext is AddRef'd because the existing
        // OnDispose unconditionally Releases it; the AddRef balances that release so the
        // factory-owned DC isn't accidentally disposed.
        ComHelpers.AddRef(dc);
        _renderTarget = dc;
        _deviceContext = dc;
        _renderTargetGeneration = gpuTarget.RenderTargetGeneration;
        _frameDeviceGeneration = gpuTarget.DeviceGeneration;
        EnsureSolidBrushCacheValid();

        // Save the DC's previous target so we can restore it on EndFrame. Multiple nested
        // GPU passes (filter source then scratch) chain through the same DC - preserving
        // the parent's target lets nesting work without a per-context push/pop stack.
        D2D1VTable.GetTarget((ID2D1DeviceContext*)dc, out _previousDeviceTarget);
        D2D1VTable.SetTarget((ID2D1DeviceContext*)dc, bitmap);
        _gpuPixelSurfaceBitmap = bitmap;
        _gpuPixelSurfaceTarget = gpuTarget;

        // Sync the DC's DPI to the bound bitmap's DPI. SetTarget does NOT auto-adopt the
        // bitmap's DPI - the DC keeps whatever DPI was last set on it (default 96). If the
        // bitmap's effective scale is e.g. 6× but the DC stays at 96 DPI, user-space
        // drawing coords map 1:1 to pixels, only filling the upper-left 1/6 of the bitmap.
        // We push the bitmap's DPI here so user-space coords scale correctly into pixel
        // coords across the full bitmap. Per-pass: restored from the previous DPI in
        // OnEndFrame so nested frames each see the right DPI for their own bitmap.
        var prevDpiX = 96f;
        var prevDpiY = 96f;
        D2D1VTable.GetDpi((ID2D1RenderTarget*)dc, out prevDpiX, out prevDpiY);
        _previousDcDpiX = prevDpiX;
        _previousDcDpiY = prevDpiY;
        float bitmapDpi = (float)(96.0 * gpuTarget.DpiScale);
        D2D1VTable.SetDpi((ID2D1RenderTarget*)dc, bitmapDpi, bitmapDpi);

        // Save the parent's transform on the DC so we can restore it on EndFrame. This pass
        // is about to push Identity onto the DC for its own clear/draws - without restore,
        // the parent pass continues with our Identity instead of its own translate/scale,
        // and any subsequent draws (cache hits, post-filter content) end up at the wrong
        // pixel positions.
        _previousDcTransform = D2D1VTable.GetTransform((ID2D1RenderTarget*)dc);
        _hasPreviousDcTransform = true;

        // How text is drawn is set for each pass from its own target, so the parent's is kept as well: with it lost,
        // the parent's text would lose ClearType, or its grid fitting, for the rest of the pass.
        _previousDcTextMode = D2D1VTable.GetTextAntialiasMode((ID2D1RenderTarget*)dc);
        _previousDcTextParams = D2D1VTable.GetTextRenderingParams((ID2D1RenderTarget*)dc);

        _globalAlpha = 1f;
        _textPixelSnap = true;
        _transform = Matrix3x2.Identity;
        _clipBoundsWorld = null;

        // Outermost pass on this thread's DC issues BeginDraw; nested offscreen/filter passes
        // just swap the target (see _calledBeginDrawOnGpuPixelSurface field comment).
        if (_calledBeginDrawOnGpuPixelSurface)
        {
            D2D1VTable.BeginDraw((ID2D1RenderTarget*)_renderTarget);
            _issuedBeginDraw = true;
        }
        // Reset DC transform - the DC carries state across BeginDraw cycles AND
        // across nested SetTarget swaps. Push Identity now so the upcoming Clear / first
        // draw can't accidentally inherit a stale matrix from a parent pass.
        D2D1VTable.SetTransform((ID2D1RenderTarget*)_renderTarget, D2D1_MATRIX_3X2_F.Identity);
        // GPU bitmaps allocate with undefined contents (and a recycled bitmap from the
        // pool may hold the previous filter's residue). Clear to transparent up front so
        // the SVG element renders against a clean slate.
        if (!gpuTarget.PreserveContentsOnBeginFrame)
        {
            gpuTarget.HasFailedPass = false;
            D2D1VTable.Clear((ID2D1RenderTarget*)_renderTarget, new D2D1_COLOR_F(0, 0, 0, 0));
        }
        ConfigureRenderTargetForFrame();
    }

    private enum ClipKind
    {
        AxisAligned, Layer
    }

    public override ImageScaleQuality ImageScaleQuality { get; set; } = ImageScaleQuality.Default;

    private double _dpiScale;
    public override double DpiScale => _dpiScale;

    public override float GlobalAlpha
    {
        get => _globalAlpha;
        set => _globalAlpha = Math.Clamp(value, 0f, 1f);
    }

    public override bool TextPixelSnap
    {
        get => _textPixelSnap;
        set
        {
            if (_textPixelSnap == value)
            {
                return;
            }

            _textPixelSnap = value;
            if (_renderTarget == 0)
            {
                return;
            }
            // ClearType forces pixel snapping for subpixel RGB alignment.
            // Switch to grayscale so NO_SNAP actually takes effect.
            if (_clearTypeEnabled && _opacityTextModes.Count == 0)
            {
                D2D1VTable.SetTextAntialiasMode((ID2D1RenderTarget*)_renderTarget,
                    value ? D2D1_TEXT_ANTIALIAS_MODE.CLEARTYPE : D2D1_TEXT_ANTIALIAS_MODE.GRAYSCALE);
            }
            ApplyTextGridFit();
        }
    }

    /// <summary>
    /// Selects the text rendering params for the current snap state. Unsnapped text sits under a transform that may
    /// change every frame; grid-fitted outlines would be refitted at each new scale and their stems would jump between
    /// pixels, so they are drawn unfitted, as Skia and WPF's animated text hinting do.
    /// </summary>
    private void ApplyTextGridFit()
    {
        nint wanted = _textPixelSnap ? _ownerFactory.TextRenderingParams : _ownerFactory.UnsnappedTextRenderingParams;
        if (wanted == 0 || wanted == _appliedTextRenderingParams)
        {
            return;
        }

        D2D1VTable.SetTextRenderingParams((ID2D1RenderTarget*)_renderTarget, wanted);
        _appliedTextRenderingParams = wanted;
    }

    // The params last set on the render target, so a snap change only calls into Direct2D when they differ.
    private nint _appliedTextRenderingParams;

    protected override void OnEndFrame()
    {
        try
        {
            TextTracker?.Cleanup();
            TrimGradientStops();

            if (_renderTarget != 0)
            {
                while (_clipStack.Count > 0)
                {
                    PopClip();
                }

                // GPU pixel-surface path: only the outermost BeginGpuPixelSurfaceFrame issued BeginDraw,
                // so only that one calls EndDraw. Nested inner passes leave EndDraw to the
                // parent. For non-GPU paths (DC RT etc.), each BeginFrame paired its own
                // BeginDraw and must EndDraw here.
                bool shouldEndDraw = _issuedBeginDraw;
                _issuedBeginDraw = false;
                if (_gpuPixelSurfaceBitmap != 0)
                {
                    _ownerFactory.ExitCurrentThreadDcDraw(_renderTarget);
                    shouldEndDraw = _calledBeginDrawOnGpuPixelSurface;
                    _calledBeginDrawOnGpuPixelSurface = false;
                }

                if (shouldEndDraw)
                {
                    int hr = D2D1VTable.EndDraw((ID2D1RenderTarget*)_renderTarget);
                    if (hr < 0)
                    {
                        ReportFrameFailure(hr, "EndDraw");
                    }
                    else if (_onPresentTarget != null)
                    {
                        int presentHr = _onPresentTarget();
                        if (presentHr < 0)
                        {
                            ReportFrameFailure(presentHr, "Present");
                        }
                    }
                }
            }

            if (_gpuPixelSurfaceBitmap != 0 && _renderTarget != 0)
            {
                // Restore parent's target so the next draw on this DC isn't writing into
                // our scratch bitmap. _previousDeviceTarget may be 0 (no parent target) - that
                // also restores cleanly because SetTarget(NULL) resets to "no target".
                D2D1VTable.SetTarget((ID2D1DeviceContext*)_renderTarget, _previousDeviceTarget);
                if (_previousDeviceTarget != 0)
                {
                    ComHelpers.Release(_previousDeviceTarget);
                    _previousDeviceTarget = 0;
                }
                // Restore the DC's DPI to whatever the parent pass had set. Without this,
                // the inner GPU pass's DPI leaks into the outer pass's draws and either
                // shrinks or expands them (e.g. an inner source layer at DPI 1x leaving
                // the DC at 1x when the outer pass continues with a 6x expectation).
                if (_previousDcDpiX > 0 && _previousDcDpiY > 0)
                {
                    D2D1VTable.SetDpi((ID2D1RenderTarget*)_renderTarget, _previousDcDpiX, _previousDcDpiY);
                }
                _previousDcDpiX = 0;
                _previousDcDpiY = 0;

                // Restore the DC's transform so the parent pass continues with its own
                // translate/scale (the C# parent context's _transform field has stayed in
                // sync, but the native DC was clobbered when this pass set Identity).
                if (_hasPreviousDcTransform)
                {
                    D2D1VTable.SetTransform((ID2D1RenderTarget*)_renderTarget, _previousDcTransform);
                    _hasPreviousDcTransform = false;
                }

                D2D1VTable.SetTextAntialiasMode((ID2D1RenderTarget*)_renderTarget, _previousDcTextMode);
                D2D1VTable.SetTextRenderingParams((ID2D1RenderTarget*)_renderTarget, _previousDcTextParams);
                ComHelpers.Release(_previousDcTextParams);
                _previousDcTextParams = 0;
                _gpuPixelSurfaceBitmap = 0;
                _gpuPixelSurfaceTarget = null;
            }
        }
        finally
        {
            // Solid brushes are NOT flushed here - they remain valid for the render target's
            // lifetime and are only released by EnsureSolidBrushCacheValid when the target is
            // actually recreated (see OnBeginFrame/BeginGpuPixelSurfaceFrame), or in OnDispose.
            _states.Clear();
            _clipStack.Clear();
            _frameTarget = null;
            ReleaseFrameRenderTarget();
        }
    }

    /// <summary>
    /// Passes a failed end of this frame on: as a device loss when it is one, as a mismatch when a resource of
    /// another device was drawn, as a frame to draw again when the display was not ready, and as a defect otherwise.
    /// </summary>
    private void ReportFrameFailure(int hr, string operation)
    {
        bool deviceReplaced = _frameDeviceGeneration != _ownerFactory.GpuDeviceGeneration;
        if (_ownerFactory.NotifyGpuDeviceLost(hr, _frameDeviceGeneration))
        {
            if (!deviceReplaced)
            {
                _onRecreateTarget?.Invoke();
            }
        }
        else if (hr == Direct2DGraphicsFactory.D2DERR_WRONG_RESOURCE_DOMAIN)
        {
            NoteFailedPass();
            _ownerFactory.NotifyExternalResourceMismatch(_hwnd);
        }
        else if (hr == Direct2DGraphicsFactory.DXGI_ERROR_NOT_CURRENTLY_AVAILABLE)
        {
            // Returned for a moment on a good device while the display comes back from a driver reset.
            DiagLog.Write($"[D2D] {operation} not available yet hwnd=0x{_hwnd:X}");
            NoteFailedPass();
        }
        else
        {
            AssertHr(hr, operation);
        }
    }

    /// <summary>Marks this frame and its target: nothing of the pass reached it, although the device is fine.</summary>
    private void NoteFailedPass()
    {
        _frameFailed = true;
        if (_frameTarget is Direct2DGpuPixelRenderSurface gpuSurface)
        {
            gpuSurface.HasFailedPass = true;
        }
        else if (_frameTarget is Direct2DPixelRenderSurface pixelSurface)
        {
            pixelSurface.HasFailedPass = true;
        }
    }

    /// <summary>Releases and clears the solid-brush cache. Called when the render target the
    /// cache was built against changes, and once more from <see cref="OnDispose"/>.</summary>
    private void FlushSolidBrushes()
    {
        foreach (var (_, brush) in _solidBrushes)
        {
            ComHelpers.Release(brush);
        }

        _solidBrushes.Clear();
    }

    /// <summary>Flushes <see cref="_solidBrushes"/> only when the (render target, generation)
    /// pair it was built against no longer matches the current one - solid brushes stay valid
    /// for as long as the render target itself is alive, so clearing every frame (the previous
    /// behavior) was unnecessary churn.</summary>
    private void EnsureSolidBrushCacheValid()
    {
        if (_renderTarget == 0)
        {
            return;
        }

        if (_solidBrushRenderTarget == _renderTarget && _solidBrushGeneration == _renderTargetGeneration)
        {
            return;
        }

        FlushSolidBrushes();
        _solidBrushRenderTarget = _renderTarget;
        _solidBrushGeneration = _renderTargetGeneration;
    }

    protected override void OnDispose()
    {
        FlushSolidBrushes();
        FlushGradientStops();
        CollectionPool.Return(_solidBrushes);
        CollectionPool.Return(_states);
        CollectionPool.Return(_clipStack);

        // Release cached geometries eagerly rather than waiting on GC to run each entry's
        // finalizer - this context (and the table) may not be collected for a while after
        // Dispose.
        ClearGeometryCache();

        if (_deviceContext != 0)
        {
            ComHelpers.Release(_deviceContext);
            _deviceContext = 0;
        }

        ReleaseFrameRenderTarget();
        if (_ownsRenderTarget && _renderTarget != 0)
        {
            ComHelpers.Release(_renderTarget);
        }

        _renderTarget = 0;
    }

    public override void Clear(Color color)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        D2D1VTable.Clear((ID2D1RenderTarget*)_renderTarget, ToColorF(color));
    }

    bool ITargetSnapshotContext.TryGetSnapshotTarget(out int pixelWidth, out int pixelHeight, out bool hasAlpha)
    {
        var target = _gpuPixelSurfaceTarget;
        if (target == null || _gpuPixelSurfaceBitmap == 0 || _renderTarget == 0 || HasOpenLayer())
        {
            pixelWidth = 0;
            pixelHeight = 0;
            hasAlpha = false;
            return false;
        }

        pixelWidth = target.PixelWidth;
        pixelHeight = target.PixelHeight;
        hasAlpha = target.HasAlpha;
        return true;
    }

    bool ITargetSnapshotContext.TryCopyTargetPixels(int left, int top, int width, int height, IRenderSurface destination, int destinationLeft, int destinationTop)
    {
        var target = _gpuPixelSurfaceTarget;
        if (target == null || _gpuPixelSurfaceBitmap == 0 || _renderTarget == 0 || HasOpenLayer() ||
            RenderSurfaceResource.ResolveBackendSurface(destination) is not Direct2DGpuPixelRenderSurface destinationSurface ||
            destinationSurface.Bitmap == 0 ||
            // A bitmap is only defined on the device context that made it.
            destinationSurface.DeviceContext != _renderTarget ||
            width <= 0 || height <= 0 || left < 0 || top < 0 || destinationLeft < 0 || destinationTop < 0 ||
            left + width > target.PixelWidth || top + height > target.PixelHeight ||
            destinationLeft + width > destinationSurface.PixelWidth || destinationTop + height > destinationSurface.PixelHeight)
        {
            return false;
        }

        // The draws batched so far have to reach the bitmap before it is read.
        if (D2D1VTable.Flush((ID2D1RenderTarget*)_renderTarget) < 0)
        {
            return false;
        }

        int copied = D2D1VTable.CopyFromBitmap(
            destinationSurface.Bitmap,
            new D2D1_POINT_2U((uint)destinationLeft, (uint)destinationTop),
            _gpuPixelSurfaceBitmap,
            new D2D1_RECT_U((uint)left, (uint)top, (uint)(left + width), (uint)(top + height)));
        if (copied < 0)
        {
            return false;
        }

        destinationSurface.IncrementVersion();
        return true;
    }

    /// <summary>Whether drawing goes into a layer that reaches the target only when it is popped.</summary>
    private bool HasOpenLayer() => CountClipLayers() > 0 || HasOpenScopeLayer();

    private int CountClipLayers()
    {
        int count = 0;
        foreach (var entry in _clipStack)
        {
            if (entry.Kind == ClipKind.Layer)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Whether an opacity or opaque backdrop scope holds its drawing in a layer, which no read may close early.</summary>
    private bool HasOpenScopeLayer()
    {
        foreach (nint layer in _opacityLayers)
        {
            if (layer != 0)
            {
                return true;
            }
        }

        foreach (nint layer in _opaqueBackdropLayers)
        {
            if (layer != 0)
            {
                return true;
            }
        }

        return false;
    }

    // The clips a read of the target closed, innermost first, pushed again when the read ends.
    private readonly List<ClipEntry> _clipsClosedForRead = new();

    void ITargetReadScopeContext.BeginTargetRead()
    {
        // Only a target that can be read is worth closing clips for, and a group layer cannot be closed early.
        if (_renderTarget == 0 || _gpuPixelSurfaceTarget == null || _clipsClosedForRead.Count > 0 || HasOpenScopeLayer())
        {
            return;
        }

        // A layer holds its drawing back from the target until it is popped, and a flush with one open fails
        // the frame. Clips are popped in order, so everything down to the outermost layer is closed.
        int layers = CountClipLayers();
        while (layers > 0)
        {
            var entry = _clipStack.Pop();
            if (entry.Kind == ClipKind.AxisAligned)
            {
                D2D1VTable.PopAxisAlignedClip((ID2D1RenderTarget*)_renderTarget);
            }
            else
            {
                D2D1VTable.PopLayer((ID2D1RenderTarget*)_renderTarget);
                layers--;
            }

            _clipsClosedForRead.Add(entry);
        }
    }

    void ITargetReadScopeContext.EndTargetRead()
    {
        if (_clipsClosedForRead.Count == 0)
        {
            return;
        }

        for (int index = _clipsClosedForRead.Count - 1; index >= 0; index--)
        {
            var entry = _clipsClosedForRead[index];
            D2D1VTable.SetTransform((ID2D1RenderTarget*)_renderTarget, entry.Transform);
            // What the layer held is on the target now, and a layer that starts as a copy of the target blends
            // that copy over it once more as it closes. Only ClearType text needs the copy, and it is drawn only
            // over opaque pixels, where the second blend changes nothing.
            PushNativeClip(in entry, startsFromTarget: DrawsClearTypeText);
            _clipStack.Push(entry);
        }

        _clipsClosedForRead.Clear();
        SyncNativeTransform();
    }

    void ITransparentDirtyRectContext.ClearRectangleToTransparent(Rect rect)
        => ClearRectangleCore(rect, new D2D1_COLOR_F(0, 0, 0, 0));

    void IOpaqueDirtyRectContext.ClearRectangle(Rect rect, Color color)
        => ClearRectangleCore(rect, ToColorF(color));

    private void ClearRectangleCore(Rect rect, D2D1_COLOR_F color)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        // Clear fills the current clip, so the axis-aligned clip is what bounds the erase.
        D2D1VTable.PushAxisAlignedClip((ID2D1RenderTarget*)_renderTarget, ToRectF(rect));
        D2D1VTable.Clear((ID2D1RenderTarget*)_renderTarget, color);
        D2D1VTable.PopAxisAlignedClip((ID2D1RenderTarget*)_renderTarget);
    }

    bool ITransparentShapeEraseContext.TryEraseShape(Rect box, CornerRadius corners)
    {
        // A layer blends what it holds over the target as it closes, so cleared pixels in it clear nothing.
        if (_renderTarget == 0 || _deviceContext == 0 || HasOpenLayer() || box.Width <= 0 || box.Height <= 0)
        {
            return false;
        }

        nint geometry = 0;
        bool ownsGeometry = false;
        if (!corners.IsUniform)
        {
            var outline = PathGeometry.FromRoundedRect(box, corners.TopLeft, corners.TopRight, corners.BottomRight, corners.BottomLeft);
            geometry = BuildD2DPathGeometry(outline, FillRule.NonZero, out ownsGeometry);
            if (geometry == 0)
            {
                return false;
            }
        }

        nint brush = GetSolidBrush(new Color(0, 0, 0, 0));
        // Copy writes the transparent colour itself, and where the edge only partly covers a pixel keeps that
        // share of what was there.
        D2D1VTable.SetPrimitiveBlend((ID2D1DeviceContext*)_deviceContext, D2D1_PRIMITIVE_BLEND.COPY);
        try
        {
            if (geometry != 0)
            {
                D2D1VTable.FillGeometry((ID2D1RenderTarget*)_renderTarget, geometry, brush);
            }
            else if (corners.TopLeft > 0)
            {
                var rounded = new D2D1_ROUNDED_RECT(ToRectF(box), (float)corners.TopLeft, (float)corners.TopLeft);
                D2D1VTable.FillRoundedRectangle((ID2D1RenderTarget*)_renderTarget, rounded, brush);
            }
            else
            {
                D2D1VTable.FillRectangle((ID2D1RenderTarget*)_renderTarget, ToRectF(box), brush);
            }
        }
        finally
        {
            D2D1VTable.SetPrimitiveBlend((ID2D1DeviceContext*)_deviceContext, D2D1_PRIMITIVE_BLEND.SOURCE_OVER);
            if (ownsGeometry)
            {
                ComHelpers.Release(geometry);
            }
        }

        return true;
    }

    public override void DrawPath(PathGeometry path, Color color, double thickness = 1)
    {
        RecordDrawPath();
        if (_renderTarget == 0 || _d2dFactory == 0 || path == null || color.A == 0 || thickness <= 0)
        {
            return;
        }

        nint geometry = BuildD2DPathGeometry(path, FillRule.NonZero, out bool ownsGeometry);
        if (geometry == 0)
        {
            return;
        }

        try
        {
            nint brush = GetSolidBrush(color);
            // Path strokes keep their exact width (see the MewVG backend note);
            // quantization stays on the UI primitives only.
            float stroke = (float)thickness;
            D2D1VTable.DrawGeometry((ID2D1RenderTarget*)_renderTarget, geometry, brush, stroke, _defaultStrokeStyle);
        }
        finally
        {
            if (ownsGeometry)
            {
                ComHelpers.Release(geometry);
            }
        }
    }

    public override void FillPath(PathGeometry path, Color color)
    {
        FillPath(path, color, FillRule.NonZero);
    }

    public override void FillPath(PathGeometry path, Color color, FillRule fillRule)
    {
        RecordFillPath();
        if (_renderTarget == 0 || _d2dFactory == 0 || path == null || color.A == 0)
        {
            return;
        }

        nint geometry = BuildD2DPathGeometry(path, fillRule, out bool ownsGeometry);
        if (geometry == 0)
        {
            return;
        }

        try
        {
            nint brush = GetSolidBrush(color);
            D2D1VTable.FillGeometry((ID2D1RenderTarget*)_renderTarget, geometry, brush);
        }
        finally
        {
            if (ownsGeometry)
            {
                ComHelpers.Release(geometry);
            }
        }
    }

    public override void FillPath(PathGeometry path, Brush brush)
        => FillPath(path, brush, path?.FillRule ?? FillRule.NonZero);

    public override void FillPath(PathGeometry path, Brush brush, FillRule fillRule)
    {
        if (brush is not SolidColorBrush)
        {
            RecordFillPath();
        }
        if (_renderTarget == 0 || _d2dFactory == 0 || path == null)
        {
            return;
        }

        if (brush is SolidColorBrush solid)
        {
            FillPath(path, solid.Color, fillRule);
            return;
        }
        if (brush is GradientBrush gradient)
        {
            nint geometry = BuildD2DPathGeometry(path, fillRule, out bool ownsGeometry);
            if (geometry == 0)
            {
                return;
            }

            var objectBounds = gradient.GradientUnits == GradientUnits.ObjectBoundingBox
                ? path.GetBounds()
                : default;
            nint gradBrush = CreateGradientBrush(gradient, objectBounds);
            try
            {
                if (gradBrush != 0)
                {
                    D2D1VTable.FillGeometry((ID2D1RenderTarget*)_renderTarget, geometry, gradBrush);
                }
            }
            finally
            {
                if (ownsGeometry) { ComHelpers.Release(geometry); }
                ComHelpers.Release(gradBrush);
            }
            return;
        }
        if (brush is ImageBrush imageBrush)
        {
            nint geometry = BuildD2DPathGeometry(path, fillRule, out bool ownsGeometry);
            if (geometry == 0)
            {
                return;
            }

            nint bmpBrush = CreateImageBrushHandle(imageBrush);
            try
            {
                if (bmpBrush != 0)
                {
                    D2D1VTable.FillGeometry((ID2D1RenderTarget*)_renderTarget, geometry, bmpBrush);
                }
            }
            finally
            {
                if (ownsGeometry) { ComHelpers.Release(geometry); }
                ComHelpers.Release(bmpBrush);
            }
        }
    }

    public override void FillRectangle(Rect rect, Brush brush)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        if (brush is SolidColorBrush solid) { FillRectangle(rect, solid.Color); return; }
        if (brush is GradientBrush gradient)
        {
            nint gradBrush = CreateGradientBrush(gradient, rect);
            try
            {
                if (gradBrush != 0)
                {
                    D2D1VTable.FillRectangle((ID2D1RenderTarget*)_renderTarget, ToRectF(rect), gradBrush);
                }
            }
            finally { ComHelpers.Release(gradBrush); }
            return;
        }
        if (brush is ImageBrush imageBrush)
        {
            nint bmpBrush = CreateImageBrushHandle(imageBrush);
            try
            {
                if (bmpBrush != 0)
                {
                    D2D1VTable.FillRectangle((ID2D1RenderTarget*)_renderTarget, ToRectF(rect), bmpBrush);
                }
            }
            finally { ComHelpers.Release(bmpBrush); }
        }
    }

    public override void FillRoundedRectangle(Rect rect, double radiusX, double radiusY, Brush brush)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        if (brush is SolidColorBrush solid) { FillRoundedRectangle(rect, radiusX, radiusY, solid.Color); return; }
        if (brush is GradientBrush gradient)
        {
            nint gradBrush = CreateGradientBrush(gradient, rect);
            try
            {
                if (gradBrush != 0)
                {
                    D2D1VTable.FillRoundedRectangle((ID2D1RenderTarget*)_renderTarget,
                        new D2D1_ROUNDED_RECT(ToRectF(rect), (float)radiusX, (float)radiusY), gradBrush);
                }
            }
            finally { ComHelpers.Release(gradBrush); }
            return;
        }
        if (brush is ImageBrush imageBrush)
        {
            nint bmpBrush = CreateImageBrushHandle(imageBrush);
            try
            {
                if (bmpBrush != 0)
                {
                    D2D1VTable.FillRoundedRectangle((ID2D1RenderTarget*)_renderTarget,
                        new D2D1_ROUNDED_RECT(ToRectF(rect), (float)radiusX, (float)radiusY), bmpBrush);
                }
            }
            finally { ComHelpers.Release(bmpBrush); }
        }
    }

    public override void FillEllipse(Rect bounds, Brush brush)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        if (brush is SolidColorBrush solid) { FillEllipse(bounds, solid.Color); return; }
        if (brush is GradientBrush gradient)
        {
            nint gradBrush = CreateGradientBrush(gradient, bounds);
            try
            {
                if (gradBrush != 0)
                {
                    var center = new D2D1_POINT_2F(
                        (float)(bounds.X + bounds.Width / 2),
                        (float)(bounds.Y + bounds.Height / 2));
                    D2D1VTable.FillEllipse((ID2D1RenderTarget*)_renderTarget,
                        new D2D1_ELLIPSE(center, (float)(bounds.Width / 2), (float)(bounds.Height / 2)), gradBrush);
                }
            }
            finally { ComHelpers.Release(gradBrush); }
            return;
        }
        if (brush is ImageBrush imageBrush)
        {
            nint bmpBrush = CreateImageBrushHandle(imageBrush);
            try
            {
                if (bmpBrush != 0)
                {
                    var center = new D2D1_POINT_2F(
                        (float)(bounds.X + bounds.Width / 2),
                        (float)(bounds.Y + bounds.Height / 2));
                    D2D1VTable.FillEllipse((ID2D1RenderTarget*)_renderTarget,
                        new D2D1_ELLIPSE(center, (float)(bounds.Width / 2), (float)(bounds.Height / 2)), bmpBrush);
                }
            }
            finally { ComHelpers.Release(bmpBrush); }
        }
    }

    public override void DrawPath(PathGeometry path, Pen pen)
    {
        RecordDrawPath();
        if (_renderTarget == 0 || _d2dFactory == 0 || path == null || pen.Thickness <= 0)
        {
            return;
        }

        float stroke = (float)pen.Thickness;
        nint ssHandle = _ownerFactory.GetOrCreateStrokeStyle(pen.StrokeStyle);

        nint geometry = BuildD2DPathGeometry(path, FillRule.NonZero, out bool ownsGeometry);
        if (geometry == 0)
        {
            return;
        }

        try
        {
            if (pen.Brush is GradientBrush gradient)
            {
                var objectBounds = gradient.GradientUnits == GradientUnits.ObjectBoundingBox
                    ? path.GetBounds()
                    : default;
                nint gradBrush = CreateGradientBrush(gradient, objectBounds);
                try
                {
                    if (gradBrush != 0)
                    {
                        D2D1VTable.DrawGeometry((ID2D1RenderTarget*)_renderTarget, geometry, gradBrush, stroke, ssHandle);
                    }
                }
                finally { ComHelpers.Release(gradBrush); }
            }
            else if (pen.Brush is ImageBrush imageBrush)
            {
                nint bmpBrush = CreateImageBrushHandle(imageBrush);
                try
                {
                    if (bmpBrush != 0)
                    {
                        D2D1VTable.DrawGeometry((ID2D1RenderTarget*)_renderTarget, geometry, bmpBrush, stroke, ssHandle);
                    }
                }
                finally { ComHelpers.Release(bmpBrush); }
            }
            else
            {
                Color color = pen.Brush is SolidColorBrush solid ? solid.Color : Color.Black;
                if (color.A == 0)
                {
                    return;
                }

                nint brush = GetSolidBrush(color);
                D2D1VTable.DrawGeometry((ID2D1RenderTarget*)_renderTarget, geometry, brush, stroke, ssHandle);
            }
        }
        finally
        {
            if (ownsGeometry)
            {
                ComHelpers.Release(geometry);
            }
        }
    }

    public override void DrawLine(Point start, Point end, Pen pen)
    {
        if (_renderTarget == 0 || pen.Thickness <= 0)
        {
            return;
        }

        float stroke = QuantizeStrokeDip((float)pen.Thickness);
        nint ssHandle = _ownerFactory.GetOrCreateStrokeStyle(pen.StrokeStyle);
        var p0 = ToPoint2F(start);
        var p1 = ToPoint2F(end);

        if (pen.Brush is GradientBrush gradient)
        {
            Rect objectBounds = default;
            if (gradient.GradientUnits == GradientUnits.ObjectBoundingBox)
            {
                double minX = Math.Min(start.X, end.X);
                double minY = Math.Min(start.Y, end.Y);
                double maxX = Math.Max(start.X, end.X);
                double maxY = Math.Max(start.Y, end.Y);
                objectBounds = new Rect(minX, minY, maxX - minX, maxY - minY);
            }
            nint gradBrush = CreateGradientBrush(gradient, objectBounds);
            try
            {
                if (gradBrush != 0)
                {
                    D2D1VTable.DrawLine((ID2D1RenderTarget*)_renderTarget, p0, p1, gradBrush, stroke, ssHandle);
                }
            }
            finally { ComHelpers.Release(gradBrush); }
        }
        else if (pen.Brush is ImageBrush imageBrush)
        {
            nint bmpBrush = CreateImageBrushHandle(imageBrush);
            try
            {
                if (bmpBrush != 0)
                {
                    D2D1VTable.DrawLine((ID2D1RenderTarget*)_renderTarget, p0, p1, bmpBrush, stroke, ssHandle);
                }
            }
            finally { ComHelpers.Release(bmpBrush); }
        }
        else
        {
            Color color = pen.Brush is SolidColorBrush solid ? solid.Color : Color.Black;
            if (color.A == 0)
            {
                return;
            }

            D2D1VTable.DrawLine((ID2D1RenderTarget*)_renderTarget, p0, p1, GetSolidBrush(color), stroke, ssHandle);
        }
    }

    public override void DrawRectangle(Rect rect, Pen pen)
    {
        if (_renderTarget == 0 || pen.Thickness <= 0)
        {
            return;
        }

        float stroke = QuantizeStrokeDip((float)pen.Thickness);
        nint ssHandle = _ownerFactory.GetOrCreateStrokeStyle(pen.StrokeStyle);
        var rf = ToRectF(rect);

        if (pen.Brush is GradientBrush gradient)
        {
            nint gradBrush = CreateGradientBrush(gradient, rect);
            try
            {
                if (gradBrush != 0)
                {
                    D2D1VTable.DrawRectangle((ID2D1RenderTarget*)_renderTarget, rf, gradBrush, stroke, ssHandle);
                }
            }
            finally { ComHelpers.Release(gradBrush); }
        }
        else if (pen.Brush is ImageBrush imageBrush)
        {
            nint bmpBrush = CreateImageBrushHandle(imageBrush);
            try
            {
                if (bmpBrush != 0)
                {
                    D2D1VTable.DrawRectangle((ID2D1RenderTarget*)_renderTarget, rf, bmpBrush, stroke, ssHandle);
                }
            }
            finally { ComHelpers.Release(bmpBrush); }
        }
        else
        {
            Color color = pen.Brush is SolidColorBrush solid ? solid.Color : Color.Black;
            if (color.A == 0)
            {
                return;
            }

            D2D1VTable.DrawRectangle((ID2D1RenderTarget*)_renderTarget, rf, GetSolidBrush(color), stroke, ssHandle);
        }
    }

    public override void DrawRoundedRectangle(Rect rect, double radiusX, double radiusY, Pen pen)
    {
        if (_renderTarget == 0 || pen.Thickness <= 0)
        {
            return;
        }

        float stroke = QuantizeStrokeDip((float)pen.Thickness);
        nint ssHandle = _ownerFactory.GetOrCreateStrokeStyle(pen.StrokeStyle);
        var rr = new D2D1_ROUNDED_RECT(ToRectF(rect), (float)radiusX, (float)radiusY);

        if (pen.Brush is GradientBrush gradient)
        {
            nint gradBrush = CreateGradientBrush(gradient, rect);
            try
            {
                if (gradBrush != 0)
                {
                    D2D1VTable.DrawRoundedRectangle((ID2D1RenderTarget*)_renderTarget, rr, gradBrush, stroke, ssHandle);
                }
            }
            finally { ComHelpers.Release(gradBrush); }
        }
        else if (pen.Brush is ImageBrush imageBrush)
        {
            nint bmpBrush = CreateImageBrushHandle(imageBrush);
            try
            {
                if (bmpBrush != 0)
                {
                    D2D1VTable.DrawRoundedRectangle((ID2D1RenderTarget*)_renderTarget, rr, bmpBrush, stroke, ssHandle);
                }
            }
            finally { ComHelpers.Release(bmpBrush); }
        }
        else
        {
            Color color = pen.Brush is SolidColorBrush solid ? solid.Color : Color.Black;
            if (color.A == 0)
            {
                return;
            }

            D2D1VTable.DrawRoundedRectangle((ID2D1RenderTarget*)_renderTarget, rr, GetSolidBrush(color), stroke, ssHandle);
        }
    }

    public override void DrawEllipse(Rect bounds, Pen pen)
    {
        if (_renderTarget == 0 || pen.Thickness <= 0)
        {
            return;
        }

        float stroke = QuantizeStrokeDip((float)pen.Thickness);
        nint ssHandle = _ownerFactory.GetOrCreateStrokeStyle(pen.StrokeStyle);

        var center = new D2D1_POINT_2F(
            (float)(bounds.X + bounds.Width / 2),
            (float)(bounds.Y + bounds.Height / 2));
        var ellipse = new D2D1_ELLIPSE(center, (float)(bounds.Width / 2), (float)(bounds.Height / 2));

        if (pen.Brush is GradientBrush gradient)
        {
            nint gradBrush = CreateGradientBrush(gradient, bounds);
            try
            {
                if (gradBrush != 0)
                {
                    D2D1VTable.DrawEllipse((ID2D1RenderTarget*)_renderTarget, ellipse, gradBrush, stroke, ssHandle);
                }
            }
            finally { ComHelpers.Release(gradBrush); }
        }
        else if (pen.Brush is ImageBrush imageBrush)
        {
            nint bmpBrush = CreateImageBrushHandle(imageBrush);
            try
            {
                if (bmpBrush != 0)
                {
                    D2D1VTable.DrawEllipse((ID2D1RenderTarget*)_renderTarget, ellipse, bmpBrush, stroke, ssHandle);
                }
            }
            finally { ComHelpers.Release(bmpBrush); }
        }
        else
        {
            Color color = pen.Brush is SolidColorBrush solid ? solid.Color : Color.Black;
            if (color.A == 0)
            {
                return;
            }

            D2D1VTable.DrawEllipse((ID2D1RenderTarget*)_renderTarget, ellipse, GetSolidBrush(color), stroke, ssHandle);
        }
    }

    public override BackendTextLayout? CreateBackendTextLayout(ReadOnlySpan<char> text,
        BackendTextFormat format, in BackendTextLayoutConstraints constraints)
    {
        if (text.IsEmpty)
        {
            return null;
        }

        if (format.Font is not DirectWriteFont dwFont)
        {
            throw new ArgumentException("Font must be a DirectWriteFont", nameof(format));
        }

        var bounds = constraints.Bounds;
        double maxWidth = double.IsPositiveInfinity(bounds.Width) ? float.MaxValue : Math.Max(0, bounds.Width);

        // Use cached native format when available, fall back to temporary.
        nint nativeFormat;
        bool ownFormat;
        if (_textFormatCache != null)
        {
            nativeFormat = _textFormatCache.GetOrCreate(_dwriteFactory, dwFont,
                format.HorizontalAlignment, format.VerticalAlignment, format.Wrapping);
            ownFormat = false;
        }
        else
        {
            nativeFormat = CreateDWriteTextFormat(dwFont, format.HorizontalAlignment, format.VerticalAlignment, format.Wrapping);
            ownFormat = true;
        }
        if (nativeFormat == 0)
        {
            return null;
        }

        float w = maxWidth >= float.MaxValue ? float.MaxValue : (float)maxWidth;
        float h = bounds.Height > 0 && !double.IsPositiveInfinity(bounds.Height) ? (float)bounds.Height : float.MaxValue;
        int hr = DWriteVTable.CreateGdiCompatibleTextLayout(
            (IDWriteFactory*)_dwriteFactory, text, nativeFormat, w, h, (float)DpiScale, useGdiNatural: false, out nint nativeLayout);

        if (hr < 0 || nativeLayout == 0)
        {
            if (ownFormat)
            {
                ComHelpers.Release(nativeFormat);
            }

            return null;
        }

        ApplyCustomFontFallback(nativeLayout, dwFont);
        DirectWriteTextMeasure.ApplyLetterSpacing(nativeLayout, text.Length, format.LetterSpacing);

        // Apply trimming if requested.
        if (format.Trimming == TextTrimming.CharacterEllipsis)
        {
            DWriteVTable.CreateEllipsisTrimmingSign((IDWriteFactory*)_dwriteFactory, nativeFormat, out nint trimmingSign);
            var dwriteTrimming = new DWRITE_TRIMMING { granularity = DWRITE_TRIMMING_GRANULARITY.CHARACTER };
            DWriteVTable.SetTrimming(nativeLayout, dwriteTrimming, trimmingSign);
            ComHelpers.Release(trimmingSign);
        }

        if (ownFormat)
        {
            ComHelpers.Release(nativeFormat);
        }

        hr = DWriteVTable.GetMetrics(nativeLayout, out var metrics);
        if (hr < 0)
        {
            ComHelpers.Release(nativeLayout);
            return null;
        }

        var height = metrics.height;
        if (metrics.top < 0)
        {
            height += -metrics.top;
        }

        var measured = new Size(metrics.widthIncludingTrailingWhitespace, height);
        double effectiveMaxWidth = bounds.Width > 0 && !double.IsPositiveInfinity(bounds.Width) ? bounds.Width : measured.Width;
        double rasterOriginOffsetY = 0;
        if (DWriteVTable.GetFirstLineMetrics(nativeLayout, out var lineMetrics) >= 0)
        {
            double layoutBaseline = Direct2DMeasurementContext.ResolveRasterBaseline(dwFont, DpiScale);
            rasterOriginOffsetY = layoutBaseline - lineMetrics.baseline;
        }

        var result = new BackendTextLayout
        {
            MeasuredSize = measured,
            EffectiveBounds = bounds,
            EffectiveMaxWidth = effectiveMaxWidth,
            ContentHeight = measured.Height,
            RasterOriginOffsetY = rasterOriginOffsetY
        };
        result.AttachBackendHandle(nativeLayout, static handle => ComHelpers.Release(handle));
        TextTracker?.TrackLayout(result);

        return result;
    }

    public override void DrawBackendTextLayout(ReadOnlySpan<char> text,
        BackendTextFormat format, BackendTextLayout layout, Color color)
    {
        if (layout == null)
        {
            return;
        }

        var bounds = layout.EffectiveBounds;
        if (_renderTarget == 0 || text.IsEmpty)
        {
            return;
        }

        // A text-engine run keeps its box as layout geometry and draws the ink that overhangs it.
        var ink = layout.InkOverhang ?? TextInkOverhang.None;
        if (_clipBoundsWorld.HasValue && bounds.Width < 100_000)
        {
            var clip = _clipBoundsWorld.Value;
            var wv = Vector2.Transform(new Vector2((float)(bounds.X - ink.Left), (float)(bounds.Y - ink.Top)), _transform);
            if (wv.X + bounds.Width + ink.Left + ink.Right <= clip.X || wv.X >= clip.Right ||
                wv.Y + bounds.Height + ink.Top + ink.Bottom <= clip.Y || wv.Y >= clip.Bottom)
            {
                return;
            }
        }

        if (layout.BackendHandle == 0)
        {
            return;
        }

        nint brush = GetSolidBrush(color);
        var options = _textPixelSnap
            ? _colorFontOption
            : D2D1_DRAW_TEXT_OPTIONS.NO_SNAP | _colorFontOption;

        var rt = _deviceContext != 0 ? _deviceContext : _renderTarget;
        double rasterOriginOffsetY = layout.InkOverhang.HasValue ? layout.RasterOriginOffsetY : 0;
        // Glyphs are snapped to the pixel grid only while the translation in effect is a whole number of
        // layout units. Above 100% a whole device pixel is a fraction of a unit, so text scrolled or hosted
        // at such an offset (a popup window) would be drawn unsnapped and come out soft. The translation is
        // therefore taken out of the transform and put into the origin, which may be any fraction.
        bool foldsTranslation = _textPixelSnap && _transform.M11 == 1 && _transform.M22 == 1 && _transform.M12 == 0 && _transform.M21 == 0 &&
            (_transform.M31 != MathF.Floor(_transform.M31) || _transform.M32 != MathF.Floor(_transform.M32));
        double foldedX = foldsTranslation ? _transform.M31 : 0;
        double foldedY = foldsTranslation ? _transform.M32 : 0;
        var origin = new D2D1_POINT_2F((float)(bounds.X + foldedX), (float)(bounds.Y + rasterOriginOffsetY + foldedY));
        if (foldsTranslation)
        {
            D2D1VTable.SetTransform((ID2D1RenderTarget*)_renderTarget, new D2D1_MATRIX_3X2_F(1, 0, 0, 1, 0, 0));
        }

        try
        {
            DrawTextLayoutAt(rt, layout, bounds, origin, foldedX, brush, options);
        }
        finally
        {
            if (foldsTranslation)
            {
                SyncNativeTransform();
            }
        }
    }

    private void DrawTextLayoutAt(nint rt, BackendTextLayout layout, Rect bounds, D2D1_POINT_2F origin, double foldedX, nint brush, D2D1_DRAW_TEXT_OPTIONS options)
    {
        if (layout.InkOverhang.HasValue)
        {
            D2D1VTable.DrawTextLayout((ID2D1RenderTarget*)rt, origin, layout.BackendHandle, brush, options);
            return;
        }

        if (layout.ContentHeight > bounds.Height)
        {
            options |= D2D1_DRAW_TEXT_OPTIONS.CLIP;
            D2D1VTable.DrawTextLayout((ID2D1RenderTarget*)rt, origin, layout.BackendHandle, brush, options);
            return;
        }

        // Clipping at the line box shaves the antialiased edge row of a flush descender, so text that
        // fits is bounded horizontally only.
        var horizontalClip = new D2D1_RECT_F(
            (float)(bounds.X + foldedX),
            -UNBOUNDED_CLIP_EXTENT,
            (float)(bounds.Right + foldedX),
            UNBOUNDED_CLIP_EXTENT);
        D2D1VTable.PushAxisAlignedClip((ID2D1RenderTarget*)rt, horizontalClip);
        try
        {
            D2D1VTable.DrawTextLayout((ID2D1RenderTarget*)rt, origin, layout.BackendHandle, brush, options);
        }
        finally
        {
            D2D1VTable.PopAxisAlignedClip((ID2D1RenderTarget*)rt);
        }
    }

    protected override TextInkOverhang MeasureRunInkOverhang(ReadOnlySpan<char> text, BackendTextFormat format, BackendTextLayout layout)
    {
        // The run layout's box is its max width and height, so the overhangs are relative to the run box.
        if (layout.BackendHandle == 0 ||
            DWriteVTable.GetOverhangMetrics(layout.BackendHandle, out var overhangs) < 0)
        {
            return TextInkOverhang.None;
        }

        return TextInkOverhang.FromEdges(
            overhangs.left,
            overhangs.top - layout.RasterOriginOffsetY,
            overhangs.right,
            overhangs.bottom + layout.RasterOriginOffsetY);
    }

    public override Size MeasureText(ReadOnlySpan<char> text, IFont font)
        => MeasureTextDirect(text, font, float.MaxValue);

    public override Size MeasureText(ReadOnlySpan<char> text, IFont font, double maxWidth)
        => MeasureTextDirect(text, font, maxWidth);

    public override void DrawImage(IImage image, Point location)
    {
        // Size from the logical image: a pooled surface behind it can be larger than the
        // content, and the backend image reports that whole allocation.
        var bounds = new Rect(location.X, location.Y, image.PixelWidth, image.PixelHeight);
        DrawImageCore(ImageResource.ResolveBackendImage(image), bounds, new Rect(0, 0, bounds.Width, bounds.Height));
    }

    protected override void SaveCore()
        => _states.Push((_transform, _globalAlpha, _clipStack.Count, _clipBoundsWorld, _textPixelSnap));

    protected override void RestoreCore()
    {
        if (_states.Count == 0 || _renderTarget == 0)
        {
            return;
        }

        var state = _states.Pop();
        while (_clipStack.Count > state.clipCount)
        {
            PopClip();
        }

        _transform = state.transform;
        _globalAlpha = state.globalAlpha;

        bool snapChanged = _textPixelSnap != state.textPixelSnap;
        _textPixelSnap = state.textPixelSnap;
        _clipBoundsWorld = state.clipBoundsWorld;

        SyncNativeTransform();

        if (snapChanged && _clearTypeEnabled && _opacityTextModes.Count == 0)
        {
            D2D1VTable.SetTextAntialiasMode((ID2D1RenderTarget*)_renderTarget,
                _textPixelSnap ? D2D1_TEXT_ANTIALIAS_MODE.CLEARTYPE : D2D1_TEXT_ANTIALIAS_MODE.GRAYSCALE);
        }
        if (snapChanged && _renderTarget != 0)
        {
            ApplyTextGridFit();
        }
    }

    protected override void SetClipCore(Rect rect)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        // Track bounding box in world space for text-culling heuristics.
        _clipBoundsWorld = IntersectClipBounds(_clipBoundsWorld, TransformRect(rect));

        var entry = new ClipEntry(ClipKind.AxisAligned, ToRectF(rect), NativeTransform());
        PushNativeClip(in entry, startsFromTarget: true);
        _clipStack.Push(entry);
    }

    protected override void SetClipRoundedRectCore(Rect rect, double radiusX, double radiusY)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        if (radiusX <= 0 && radiusY <= 0)
        {
            SetClip(rect);
            return;
        }

        if (_d2dFactory == 0)
        {
            SetClip(rect);
            return;
        }

        _clipBoundsWorld = IntersectClipBounds(_clipBoundsWorld, TransformRect(rect));

        var rr = new D2D1_ROUNDED_RECT(ToRectF(rect), (float)radiusX, (float)radiusY);
        int hr = D2D1VTable.CreateRoundedRectangleGeometry((ID2D1Factory*)_d2dFactory, rr, out var geometry);
        if (hr < 0 || geometry == 0)
        {
            SetClip(rect);
            return;
        }

        if (!TryCreateClipLayer(out nint layer))
        {
            ComHelpers.Release(geometry);
            SetClip(rect);
            return;
        }

        var entry = new ClipEntry(ClipKind.Layer, ToRectF(rect), NativeTransform(), layer, geometry);
        PushNativeClip(in entry, startsFromTarget: DrawsClearTypeText);
        _clipStack.Push(entry);
    }

    protected override void SetClipPathCore(PathGeometry path)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        var bounds = path.GetBounds();
        _clipBoundsWorld = IntersectClipBounds(_clipBoundsWorld, TransformRect(bounds));

        nint geometry = BuildD2DPathGeometry(path, path.FillRule, out bool ownsGeometry);
        if (geometry == 0)
        {
            SetClip(bounds);
            return;
        }

        if (!TryCreateClipLayer(out nint layer))
        {
            if (ownsGeometry)
            {
                ComHelpers.Release(geometry);
            }
            SetClip(bounds);
            return;
        }

        var entry = new ClipEntry(ClipKind.Layer, ToRectF(bounds), NativeTransform(), layer, geometry, ownsGeometry);
        PushNativeClip(in entry, startsFromTarget: DrawsClearTypeText);
        _clipStack.Push(entry);
    }

    /// <summary>
    /// Gets the layer a clip is pushed with. A device context takes none and reuses layers of its own, which an
    /// explicit one keeps it from doing; only the older target needs one created for each clip.
    /// </summary>
    private bool TryCreateClipLayer(out nint layer)
    {
        layer = 0;
        return _deviceContext != 0 ||
            (D2D1VTable.CreateLayer((ID2D1RenderTarget*)_renderTarget, out layer) >= 0 && layer != 0);
    }

    private D2D1_MATRIX_3X2_F NativeTransform()
        => new(_transform.M11, _transform.M12, _transform.M21, _transform.M22, _transform.M31, _transform.M32);

    /// <summary>
    /// Whether text draws with ClearType now: on an opaque target, or inside an opaque backdrop scope, which backs it
    /// with opaque pixels a second blend leaves unchanged.
    /// </summary>
    private bool DrawsClearTypeText
    {
        get
        {
            if (_clearTypeEnabled)
            {
                return true;
            }

            foreach (nint layer in _opaqueBackdropLayers)
            {
                if (layer != 0)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Pushes <paramref name="entry"/> on the target under the current native transform. A layer that
    /// <paramref name="startsFromTarget"/> begins as a copy of what is under it, which ClearType text needs.
    /// </summary>
    private void PushNativeClip(in ClipEntry entry, bool startsFromTarget)
    {
        if (entry.Kind == ClipKind.AxisAligned)
        {
            D2D1VTable.PushAxisAlignedClip((ID2D1RenderTarget*)_renderTarget, entry.Bounds);
            return;
        }

        if (_deviceContext != 0)
        {
            var parameters1 = new D2D1_LAYER_PARAMETERS1(
                contentBounds: entry.Bounds,
                geometricMask: entry.Geometry,
                maskAntialiasMode: D2D1_ANTIALIAS_MODE.PER_PRIMITIVE,
                maskTransform: D2D1_MATRIX_3X2_F.Identity,
                opacity: 1.0f,
                opacityBrush: 0,
                layerOptions: startsFromTarget ? D2D1_LAYER_OPTIONS1.INITIALIZE_FROM_BACKGROUND : D2D1_LAYER_OPTIONS1.NONE);

            D2D1VTable.PushLayer((ID2D1DeviceContext*)_deviceContext, parameters1, entry.Layer);
        }
        else
        {
            var parameters = new D2D1_LAYER_PARAMETERS(
                contentBounds: entry.Bounds,
                geometricMask: entry.Geometry,
                maskAntialiasMode: D2D1_ANTIALIAS_MODE.PER_PRIMITIVE,
                maskTransform: D2D1_MATRIX_3X2_F.Identity,
                opacity: 1.0f,
                opacityBrush: 0,
                layerOptions: _clearTypeEnabled ? D2D1_LAYER_OPTIONS.INITIALIZE_FOR_CLEARTYPE : D2D1_LAYER_OPTIONS.NONE);

            D2D1VTable.PushLayer((ID2D1RenderTarget*)_renderTarget, parameters, entry.Layer);
        }
    }

    protected override void ResetClipCore()
    {
        // Pop clips back to the save-boundary, or all clips if no save was pushed.
        int targetCount = _states.Count > 0 ? _states.Peek().clipCount : 0;
        while (_clipStack.Count > targetCount)
        {
            PopClip();
        }

        _clipBoundsWorld = null;
    }

    protected override void TranslateCore(double dx, double dy)
    {
        _transform = Matrix3x2.CreateTranslation((float)dx, (float)dy) * _transform;
        SyncNativeTransform();
    }

    protected override void RotateCore(double angleRadians)
    {
        _transform = Matrix3x2.CreateRotation((float)angleRadians) * _transform;
        SyncNativeTransform();
    }

    protected override void ScaleCore(double sx, double sy)
    {
        _transform = Matrix3x2.CreateScale((float)sx, (float)sy) * _transform;
        SyncNativeTransform();
    }

    protected override void SetTransformCore(Matrix3x2 matrix)
    {
        _transform = matrix;
        SyncNativeTransform();
    }

    protected override Matrix3x2 GetTransformCore() => _transform;

    protected override void ResetTransformCore()
    {
        _transform = Matrix3x2.Identity;
        SyncNativeTransform();
    }

    protected override void DrawLineCore(Point start, Point end, Color color, double thickness = 1)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        nint brush = GetSolidBrush(color);
        float stroke = QuantizeStrokeDip((float)thickness);
        var p0 = ToPoint2F(start);
        var p1 = ToPoint2F(end);

        D2D1VTable.DrawLine((ID2D1RenderTarget*)_renderTarget, p0, p1, brush, stroke, _defaultStrokeStyle);
    }

    protected override void DrawRectangleCore(Rect rect, Color color, double thickness, bool strokeInset)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        if (strokeInset)
        {
            rect = rect.Deflate(new Thickness(QuantizeHalfStroke(thickness, DpiScale)));
        }

        nint brush = GetSolidBrush(color);
        float stroke = QuantizeStrokeDip((float)thickness);
        D2D1VTable.DrawRectangle((ID2D1RenderTarget*)_renderTarget, ToRectF(rect), brush, stroke, _defaultStrokeStyle);
    }

    protected override void FillRectangleCore(Rect rect, Color color)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        nint brush = GetSolidBrush(color);
        D2D1VTable.FillRectangle((ID2D1RenderTarget*)_renderTarget, ToRectF(rect), brush);
    }

    protected override void DrawRoundedRectangleCore(Rect rect, double radiusX, double radiusY, Color color, double thickness = 1)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        nint brush = GetSolidBrush(color);
        float stroke = QuantizeStrokeDip((float)thickness);
        var rr = new D2D1_ROUNDED_RECT(ToRectF(rect), (float)radiusX, (float)radiusY);
        D2D1VTable.DrawRoundedRectangle((ID2D1RenderTarget*)_renderTarget, rr, brush, stroke, _defaultStrokeStyle);
    }

    protected override void FillRoundedRectangleCore(Rect rect, double radiusX, double radiusY, Color color)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        nint brush = GetSolidBrush(color);
        var rr = new D2D1_ROUNDED_RECT(ToRectF(rect), (float)radiusX, (float)radiusY);
        D2D1VTable.FillRoundedRectangle((ID2D1RenderTarget*)_renderTarget, rr, brush);
    }

    protected override void DrawEllipseCore(Rect bounds, Color color, double thickness = 1)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        nint brush = GetSolidBrush(color);
        float stroke = QuantizeStrokeDip((float)thickness);

        var center = new D2D1_POINT_2F(
            (float)(bounds.X + bounds.Width / 2),
            (float)(bounds.Y + bounds.Height / 2));
        var ellipse = new D2D1_ELLIPSE(center, (float)(bounds.Width / 2), (float)(bounds.Height / 2));
        D2D1VTable.DrawEllipse((ID2D1RenderTarget*)_renderTarget, ellipse, brush, stroke, _defaultStrokeStyle);
    }

    protected override void FillEllipseCore(Rect bounds, Color color)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        nint brush = GetSolidBrush(color);
        var center = new D2D1_POINT_2F(
            (float)(bounds.X + bounds.Width / 2),
            (float)(bounds.Y + bounds.Height / 2));
        var ellipse = new D2D1_ELLIPSE(center, (float)(bounds.Width / 2), (float)(bounds.Height / 2));
        D2D1VTable.FillEllipse((ID2D1RenderTarget*)_renderTarget, ellipse, brush);
    }

    protected override void DrawImageCore(IImage image, Rect destRect) =>
        DrawImageCore(image, destRect, new Rect(0, 0, image.PixelWidth, image.PixelHeight));

    protected override void DrawImageCore(IImage image, Rect destRect, Rect sourceRect)
    {
        switch (image)
        {
            case Direct2DImage d2dImage:
                DrawImageCore(d2dImage, destRect, sourceRect);
                return;
            case Direct2DNativeBitmapImage nativeBitmapImage:
                DrawImageCore(nativeBitmapImage, destRect, sourceRect);
                return;
            case Direct2DDxgiSurfaceImage dxgiSurfaceImage:
                DrawImageCore(dxgiSurfaceImage, destRect, sourceRect);
                return;
            default:
                throw new ArgumentException("Image must be a Direct2D backend image", nameof(image));
        }
    }

    private static Dictionary<uint, nint> RentBrushDict() => CollectionPool<Dictionary<uint, nint>>.Rent();

    private static Stack<(Matrix3x2, float, int, Rect?, bool)> RentStateStack() => CollectionPool<Stack<(Matrix3x2, float, int, Rect?, bool)>>.Rent();

    private static Stack<ClipEntry> RentClipStack() => CollectionPool<Stack<ClipEntry>>.Rent();

    [Conditional("DEBUG")]
    private static void AssertHr(int hr, string op)
    {
        if (hr >= 0)
        {
            return;
        }

        string msg = $"Direct2D: {op} failed: 0x{hr:X8}";
        // Log before Debug.Fail: FailFast would otherwise drop the message from the log.
        DiagLog.Write(msg);
        Debug.Fail(msg);
    }

    private static D2D1_MATRIX_3X2_F ToMatrix3x2F(Matrix3x2 m)
        => new(m.M11, m.M12, m.M21, m.M22, m.M31, m.M32);

    private static D2D1_COLOR_F ToColorF(Color color) =>
        new(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);

    private static D2D1_POINT_2F ToPoint2F(Point point) =>
        new((float)point.X, (float)point.Y);

    private static D2D1_RECT_F ToRectF(Rect rect) =>
        new((float)rect.X, (float)rect.Y, (float)rect.Right, (float)rect.Bottom);

    private static Rect IntersectClipBounds(Rect? current, Rect next)
    {
        if (!current.HasValue)
        {
            return next;
        }

        double left = Math.Max(current.Value.X, next.X);
        double top = Math.Max(current.Value.Y, next.Y);
        double right = Math.Min(current.Value.Right, next.Right);
        double bottom = Math.Min(current.Value.Bottom, next.Bottom);
        return right > left && bottom > top
            ? new Rect(left, top, right - left, bottom - top)
            : new Rect(left, top, 0, 0);
    }

    private void SyncNativeTransform()
    {
        if (_renderTarget == 0)
        {
            return;
        }

        var m = new D2D1_MATRIX_3X2_F(
            _transform.M11, _transform.M12,
            _transform.M21, _transform.M22,
            _transform.M31, _transform.M32);
        D2D1VTable.SetTransform((ID2D1RenderTarget*)_renderTarget, m);
    }

    // PathGeometry re-tessellation cache (report-shared-rendering.md #8, rendering-abstraction
    // #4): PathGeometry is mutable and neutral-layer generic (unlike BackendTextLayout, which is an
    // immutable, backend-created result with a single BackendHandle slot), and the same
    // instance is drawn with either fill rule depending on call site. Route chosen: a
    // conservative keyed cache local to this backend context (ConditionalWeakTable<PathGeometry,
    // GeometryCacheEntry>), leaving the neutral PathGeometry.cs untouched, rather than adding a
    // backend cache slot there. Only frozen paths are cached - Freeze() is one-way
    // (FreezableHelper.ThrowIfFrozen guards every mutator), so a frozen instance's commands can
    // never change again and no separate "version" counter is needed; non-frozen paths bypass
    // the cache and rebuild every call exactly as before. Entries are per fill rule (NonZero and
    // EvenOdd need separate ID2D1Geometry sink fill modes) and are released by the entry's own
    // finalizer once the PathGeometry - or this context, which owns the table - becomes
    // unreachable, so no explicit per-frame sweep is required. Finalizer-thread Release is safe
    // here: the factory is created MULTI_THREADED, and the image wrappers (Direct2DImage et al)
    // already release their D2D bitmaps from finalizers the same way.
    private sealed class GeometryCacheEntry
    {
        public nint NonZeroHandle;
        public nint EvenOddHandle;
        public long AccountedBytes;
        public long LastUse;

        ~GeometryCacheEntry()
        {
            if (NonZeroHandle != 0) ComHelpers.Release(NonZeroHandle);
            if (EvenOddHandle != 0) ComHelpers.Release(EvenOddHandle);
            long bytes = Interlocked.Exchange(ref AccountedBytes, 0);
            if (bytes != 0)
            {
                RenderResourceMetrics.GeometryCacheBytesChanged(-bytes);
            }
        }
    }

    private readonly ConditionalWeakTable<PathGeometry, GeometryCacheEntry> _geometryCache = new();

    // Budget for cached ID2D1PathGeometry objects. Keys live as long as their PathGeometry, so a
    // document holding thousands of frozen paths (an icon list) would otherwise pin an unbounded
    // number of native geometry objects. COM object sizes are opaque; the accounting approximates
    // them from the command count, which tracks the segment data D2D stores.
    private const long GEOMETRY_CACHE_BUDGET_BYTES = 32L * 1024 * 1024;
    private const long GEOMETRY_BYTES_PER_COMMAND = 64;
    private long _geometryCacheBytes;
    private long _geometryCacheStamp;

    private void ClearGeometryCache()
    {
        foreach (var pair in _geometryCache)
        {
            var entry = pair.Value;
            if (entry.NonZeroHandle != 0) { ComHelpers.Release(entry.NonZeroHandle); entry.NonZeroHandle = 0; }
            if (entry.EvenOddHandle != 0) { ComHelpers.Release(entry.EvenOddHandle); entry.EvenOddHandle = 0; }
            long bytes = Interlocked.Exchange(ref entry.AccountedBytes, 0);
            if (bytes != 0)
            {
                RenderResourceMetrics.GeometryCacheBytesChanged(-bytes);
            }
        }
        _geometryCache.Clear();
        _geometryCacheBytes = 0;
    }

    // Evicts least-recently-used cached geometries until the estimate is back under budget. An
    // evicted path rebuilds its ID2D1PathGeometry on the next draw. Handles are released here and
    // zeroed so the entry's finalizer stays a no-op.
    private void EvictGeometryCacheOverBudget(GeometryCacheEntry keep)
    {
        if (_geometryCacheBytes <= GEOMETRY_CACHE_BUDGET_BYTES)
        {
            return;
        }

        var candidates = new List<KeyValuePair<PathGeometry, GeometryCacheEntry>>();
        foreach (var pair in _geometryCache)
        {
            if (!ReferenceEquals(pair.Value, keep))
            {
                candidates.Add(pair);
            }
        }
        candidates.Sort(static (a, b) => a.Value.LastUse.CompareTo(b.Value.LastUse));

        foreach (var victim in candidates)
        {
            if (_geometryCacheBytes <= GEOMETRY_CACHE_BUDGET_BYTES)
            {
                break;
            }

            var entry = victim.Value;
            if (entry.NonZeroHandle != 0) { ComHelpers.Release(entry.NonZeroHandle); entry.NonZeroHandle = 0; }
            if (entry.EvenOddHandle != 0) { ComHelpers.Release(entry.EvenOddHandle); entry.EvenOddHandle = 0; }
            _geometryCacheBytes -= entry.AccountedBytes;
            RenderResourceMetrics.GeometryCacheBytesChanged(-entry.AccountedBytes);
            entry.AccountedBytes = 0;
            _geometryCache.Remove(victim.Key);
        }
    }

    /// <summary>Builds (or reuses, for frozen paths) the native geometry for <paramref name="path"/>.
    /// <paramref name="ownsGeometry"/> is <see langword="true"/> when the caller is responsible
    /// for releasing the returned handle; when <see langword="false"/> the handle is owned by
    /// the cache and must NOT be released by the caller (e.g. via <c>ComHelpers.Release</c> or by
    /// stashing it somewhere that later releases it unconditionally).</summary>
    private nint BuildD2DPathGeometry(PathGeometry path, FillRule fillRule, out bool ownsGeometry)
    {
        if (path.IsFrozen)
        {
            ownsGeometry = false;
            return GetOrBuildCachedGeometry(path, fillRule);
        }

        ownsGeometry = true;
        return BuildD2DPathGeometryCore(path, fillRule);
    }

    private nint GetOrBuildCachedGeometry(PathGeometry path, FillRule fillRule)
    {
        var entry = _geometryCache.GetValue(path, static _ => new GeometryCacheEntry());
        entry.LastUse = ++_geometryCacheStamp;

        if (fillRule == FillRule.EvenOdd)
        {
            if (entry.EvenOddHandle == 0)
            {
                entry.EvenOddHandle = BuildD2DPathGeometryCore(path, fillRule);
                AccountBuiltGeometry(entry, path);
            }
            return entry.EvenOddHandle;
        }

        if (entry.NonZeroHandle == 0)
        {
            entry.NonZeroHandle = BuildD2DPathGeometryCore(path, fillRule);
            AccountBuiltGeometry(entry, path);
        }
        return entry.NonZeroHandle;
    }

    private void AccountBuiltGeometry(GeometryCacheEntry entry, PathGeometry path)
    {
        long bytes = Math.Max(1, path.Commands.Length) * GEOMETRY_BYTES_PER_COMMAND;
        entry.AccountedBytes += bytes;
        _geometryCacheBytes += bytes;
        RenderResourceMetrics.GeometryCacheBytesChanged(bytes);
        EvictGeometryCacheOverBudget(entry);
    }

    private nint BuildD2DPathGeometryCore(PathGeometry path, FillRule fillRule = FillRule.NonZero)
    {
        int hr = D2D1VTable.CreatePathGeometry((ID2D1Factory*)_d2dFactory, out nint geometry);
        if (hr < 0 || geometry == 0)
        {
            return 0;
        }

        hr = D2D1VTable.OpenPathGeometry((ID2D1Geometry*)geometry, out nint sink);
        if (hr < 0 || sink == 0)
        {
            ComHelpers.Release(geometry);
            return 0;
        }

        bool figureOpen = false;
        try
        {
            var d2dFillMode = fillRule == FillRule.EvenOdd ? D2D1_FILL_MODE.ALTERNATE : D2D1_FILL_MODE.WINDING;
            D2D1VTable.SetFillMode((ID2D1GeometrySink*)sink, d2dFillMode);

            foreach (var cmd in path.Commands)
            {
                switch (cmd.Type)
                {
                    case PathCommandType.MoveTo:
                        if (figureOpen)
                        {
                            D2D1VTable.EndFigure((ID2D1GeometrySink*)sink, D2D1_FIGURE_END.OPEN);
                            figureOpen = false;
                        }
                        D2D1VTable.BeginFigure((ID2D1GeometrySink*)sink,
                            new D2D1_POINT_2F((float)cmd.X0, (float)cmd.Y0),
                            D2D1_FIGURE_BEGIN.FILLED);
                        figureOpen = true;
                        break;

                    case PathCommandType.LineTo:
                        if (figureOpen)
                        {
                            D2D1VTable.AddLine((ID2D1GeometrySink*)sink,
                                new D2D1_POINT_2F((float)cmd.X0, (float)cmd.Y0));
                        }

                        break;

                    case PathCommandType.BezierTo:
                        if (figureOpen)
                        {
                            var bezier = new D2D1_BEZIER_SEGMENT(
                                new D2D1_POINT_2F((float)cmd.X0, (float)cmd.Y0),
                                new D2D1_POINT_2F((float)cmd.X1, (float)cmd.Y1),
                                new D2D1_POINT_2F((float)cmd.X2, (float)cmd.Y2));
                            D2D1VTable.AddBezier((ID2D1GeometrySink*)sink, bezier);
                        }
                        break;

                    case PathCommandType.Close:
                        if (figureOpen)
                        {
                            D2D1VTable.EndFigure((ID2D1GeometrySink*)sink, D2D1_FIGURE_END.CLOSED);
                            figureOpen = false;
                        }
                        break;
                }
            }

            if (figureOpen)
            {
                D2D1VTable.EndFigure((ID2D1GeometrySink*)sink, D2D1_FIGURE_END.OPEN);
            }

            hr = D2D1VTable.CloseGeometrySink((ID2D1GeometrySink*)sink);
        }
        finally
        {
            ComHelpers.Release(sink);
        }

        if (hr < 0)
        {
            ComHelpers.Release(geometry);
            return 0;
        }

        return geometry;
    }

    private Size MeasureTextDirect(ReadOnlySpan<char> text, IFont font, double maxWidth)
    {
        if (text.IsEmpty)
        {
            return Size.Empty;
        }

        if (font is not DirectWriteFont dwFont)
        {
            throw new ArgumentException("Font must be a DirectWriteFont", nameof(font));
        }

        nint textFormat = 0;
        nint textLayout = 0;
        bool ownsTextFormat = false;
        try
        {
            if (_textFormatCache != null)
            {
                textFormat = _textFormatCache.GetOrCreate(
                    _dwriteFactory, dwFont, TextAlignment.Left, TextAlignment.Top, TextWrapping.Wrap);
            }
            else
            {
                textFormat = CreateDWriteTextFormat(
                    dwFont, TextAlignment.Left, TextAlignment.Top, TextWrapping.Wrap);
                ownsTextFormat = true;
            }
            if (textFormat == 0)
            {
                return Size.Empty;
            }

            float w = maxWidth >= float.MaxValue ? float.MaxValue : (float)Math.Max(0, maxWidth);
            int hr = DWriteVTable.CreateGdiCompatibleTextLayout(
                (IDWriteFactory*)_dwriteFactory, text, textFormat, w, float.MaxValue, (float)DpiScale, useGdiNatural: false, out textLayout);
            if (hr < 0 || textLayout == 0)
            {
                return Size.Empty;
            }

            ApplyCustomFontFallback(textLayout, dwFont);

            hr = DWriteVTable.GetMetrics(textLayout, out var metrics);
            if (hr < 0)
            {
                return Size.Empty;
            }

            var height = metrics.height;
            if (metrics.top < 0)
            {
                height += -metrics.top;
            }

            return new Size(metrics.widthIncludingTrailingWhitespace, height);
        }
        finally
        {
            ComHelpers.Release(textLayout);
            if (ownsTextFormat)
            {
                ComHelpers.Release(textFormat);
            }
        }
    }

    private nint CreateDWriteTextFormat(DirectWriteFont font, TextAlignment horizontalAlignment,
        TextAlignment verticalAlignment, TextWrapping wrapping)
    {
        var weight = (DWRITE_FONT_WEIGHT)(int)font.Weight;
        var style = font.IsItalic ? DWRITE_FONT_STYLE.ITALIC : DWRITE_FONT_STYLE.NORMAL;
        // Use private font collection if available (for fonts loaded via FontResources.Register)
        int hr = DWriteVTable.CreateTextFormat((IDWriteFactory*)_dwriteFactory, font.Family,
            font.PrivateFontCollection, weight, style, (float)font.Size, out nint textFormat);
        if (hr < 0 || textFormat == 0)
        {
            return 0;
        }

        DWriteVTable.SetTextAlignment(textFormat, horizontalAlignment switch
        {
            TextAlignment.Left => DWRITE_TEXT_ALIGNMENT.LEADING,
            TextAlignment.Center => DWRITE_TEXT_ALIGNMENT.CENTER,
            TextAlignment.Right => DWRITE_TEXT_ALIGNMENT.TRAILING,
            _ => DWRITE_TEXT_ALIGNMENT.LEADING
        });

        DWriteVTable.SetParagraphAlignment(textFormat, verticalAlignment switch
        {
            TextAlignment.Top => DWRITE_PARAGRAPH_ALIGNMENT.NEAR,
            TextAlignment.Center => DWRITE_PARAGRAPH_ALIGNMENT.CENTER,
            TextAlignment.Bottom => DWRITE_PARAGRAPH_ALIGNMENT.FAR,
            _ => DWRITE_PARAGRAPH_ALIGNMENT.NEAR
        });

        DWriteVTable.SetWordWrapping(textFormat,
            wrapping == TextWrapping.NoWrap ? DWRITE_WORD_WRAPPING.NO_WRAP : DWRITE_WORD_WRAPPING.WRAP);
        DirectWriteTextMeasure.ApplyFontLineSpacing(textFormat, font);
        return textFormat;
    }

    /// <summary>
    /// Applies the user-configured font fallback chain to a text layout (if any).
    /// Uses IDWriteTextLayout2::SetFontFallback with a custom IDWriteFontFallback
    /// built from <see cref="FontFallback.FallbackChain"/>.
    /// Safe to call on any layout - silently no-ops if IDWriteFactory2 is unavailable.
    /// </summary>
    private void ApplyCustomFontFallback(nint textLayout, DirectWriteFont font)
    {
        if (textLayout == 0)
        {
            return;
        }

        var fallback = DWriteFontFallbackHelper.GetOrCreate((IDWriteFactory*)_dwriteFactory, font);
        if (fallback == 0)
        {
            return;
        }

        // This may fail if the layout doesn't support IDWriteTextLayout2 - that's fine.
        _ = DWriteTextLayout2VTable.SetFontFallback(textLayout, fallback);
    }

    private void DrawImageCore(Direct2DImage image, Rect destRect, Rect sourceRect)
        => DrawImageBitmapCore(image.GetOrCreateBitmap(_renderTarget, _renderTargetGeneration), destRect, sourceRect);

    private void DrawImageCore(Direct2DNativeBitmapImage image, Rect destRect, Rect sourceRect)
        => DrawImageBitmapCore(image.GetOrCreateBitmap(_renderTarget, _renderTargetGeneration), destRect, sourceRect);

    private void DrawImageCore(Direct2DDxgiSurfaceImage image, Rect destRect, Rect sourceRect)
    {
        if (_hwnd != 0 && _ownerFactory.RequireDeviceContextTargetForExternalDxgiContent(_hwnd))
        {
            _onRecreateTarget?.Invoke();
            return;
        }

        if (!_ownerFactory.IsExternalDxgiImageCompatible(_hwnd, _renderTargetGeneration, image))
        {
            return;
        }

        DrawImageBitmapCore(
            image.GetOrCreateBitmap(_renderTarget, _renderTargetGeneration, _deviceContext),
            destRect,
            sourceRect,
            image.DpiScale);
    }

    // One entry per open scope so End undoes exactly what its Begin did; 0 means the scope pushed
    // nothing (already opaque, already inside a layer, or the layer could not be created).
    private readonly Stack<nint> _opaqueBackdropLayers = new();

    public override void BeginOpaqueBackdrop()
    {
        // Nothing to add when the target is already opaque (ClearType is on anyway) or when an
        // enclosing scope already put us inside such a layer.
        if (_clearTypeEnabled || _renderTarget == 0 || _opaqueBackdropLayers.Count > 0)
        {
            _opaqueBackdropLayers.Push(0);
            return;
        }

        if (D2D1VTable.CreateLayer((ID2D1RenderTarget*)_renderTarget, out nint layer) < 0 || layer == 0)
        {
            _opaqueBackdropLayers.Push(0);
            return;
        }

        // The scope fills its box opaquely as its first act, so that fill lands inside the layer and
        // the text after it has real pixels to blend subpixel coverage against, even though the target
        // itself carries per-pixel alpha. Content bounds stay unbounded: the layer is here for the
        // ClearType option, and clipping to the element box would shave pixel-snapped borders.
        var contentBounds = new D2D1_RECT_F(
            -UNBOUNDED_CLIP_EXTENT,
            -UNBOUNDED_CLIP_EXTENT,
            UNBOUNDED_CLIP_EXTENT,
            UNBOUNDED_CLIP_EXTENT);

        // The layer starts empty. One that starts as a copy of what is under it is blended back over
        // that same content when the scope closes, which darkens every translucent pixel of the target,
        // far outside this scope, once per scope.
        var parameters = new D2D1_LAYER_PARAMETERS(
            contentBounds: contentBounds,
            geometricMask: 0,
            maskAntialiasMode: D2D1_ANTIALIAS_MODE.PER_PRIMITIVE,
            maskTransform: D2D1_MATRIX_3X2_F.Identity,
            opacity: 1.0f,
            opacityBrush: 0,
            layerOptions: D2D1_LAYER_OPTIONS.INITIALIZE_FOR_CLEARTYPE);

        D2D1VTable.PushLayer((ID2D1RenderTarget*)_renderTarget, parameters, layer);

        D2D1VTable.SetTextAntialiasMode((ID2D1RenderTarget*)_renderTarget, D2D1_TEXT_ANTIALIAS_MODE.CLEARTYPE);
        _opaqueBackdropLayers.Push(layer);
    }

    // Room for a border that pixel snapping moved past the box.
    private const double BACKDROP_BOX_MARGIN = 1;

    void IBoundedOpaqueBackdropContext.BeginOpaqueBackdrop(Rect box)
    {
        if (_clearTypeEnabled || _renderTarget == 0 || _deviceContext == 0 || _opaqueBackdropLayers.Count > 0 ||
            box.Width <= 0 || box.Height <= 0)
        {
            BeginOpaqueBackdrop();
            return;
        }

        if (D2D1VTable.CreateLayer((ID2D1RenderTarget*)_renderTarget, out nint layer) < 0 || layer == 0)
        {
            _opaqueBackdropLayers.Push(0);
            return;
        }

        // A device context allows subpixel text only in a layer that starts from the target. Its copy is
        // cleared at once: blended back on close, it would thicken every translucent pixel the owner
        // leaves unpainted, such as those past its rounded corners. The owner's opaque fill backs the text.
        var parameters = new D2D1_LAYER_PARAMETERS1(
            contentBounds: ToRectF(box.Inflate(BACKDROP_BOX_MARGIN, BACKDROP_BOX_MARGIN)),
            geometricMask: 0,
            maskAntialiasMode: D2D1_ANTIALIAS_MODE.PER_PRIMITIVE,
            maskTransform: D2D1_MATRIX_3X2_F.Identity,
            opacity: 1.0f,
            opacityBrush: 0,
            layerOptions: D2D1_LAYER_OPTIONS1.INITIALIZE_FROM_BACKGROUND);

        D2D1VTable.PushLayer((ID2D1DeviceContext*)_deviceContext, parameters, layer);
        D2D1VTable.SetTextAntialiasMode((ID2D1RenderTarget*)_renderTarget, D2D1_TEXT_ANTIALIAS_MODE.CLEARTYPE);
        D2D1VTable.Clear((ID2D1RenderTarget*)_renderTarget, new D2D1_COLOR_F(0, 0, 0, 0));
        _opaqueBackdropLayers.Push(layer);
    }

    public override void EndOpaqueBackdrop()
    {
        if (_opaqueBackdropLayers.Count == 0)
        {
            return;
        }

        nint layer = _opaqueBackdropLayers.Pop();
        if (layer == 0 || _renderTarget == 0)
        {
            return;
        }

        D2D1VTable.SetTextAntialiasMode((ID2D1RenderTarget*)_renderTarget, D2D1_TEXT_ANTIALIAS_MODE.GRAYSCALE);
        D2D1VTable.PopLayer((ID2D1RenderTarget*)_renderTarget);
        ComHelpers.Release(layer);
    }

    // One entry per open scope so End undoes exactly what its Begin did; 0 means no layer was
    // pushed and the scope fell back to the base per-primitive multiply.
    private readonly Stack<nint> _opacityLayers = new();

    // Text mode in effect when each pushed opacity layer opened, restored when it closes.
    private readonly Stack<D2D1_TEXT_ANTIALIAS_MODE> _opacityTextModes = new();

    public override void BeginOpacity(double opacity)
    {
        // Without a reach the content bounds stay unbounded: clipping to the element box would shave
        // pixel-snapped borders.
        BeginOpacityLayer(opacity, new D2D1_RECT_F(
            -UNBOUNDED_CLIP_EXTENT,
            -UNBOUNDED_CLIP_EXTENT,
            UNBOUNDED_CLIP_EXTENT,
            UNBOUNDED_CLIP_EXTENT));
    }

    void IGroupOpacityContext.BeginOpacity(double opacity, Rect reach)
    {
        // The bounds of a layer are read under the transform it is pushed with, and the reach is in surface coordinates.
        var transform = GetTransform();
        SetTransform(Matrix3x2.Identity);
        try
        {
            BeginOpacityLayer(opacity, ToRectF(LayoutRounding.SnapViewportRectToPixels(reach, DpiScale)));
        }
        finally
        {
            SetTransform(transform);
        }
    }

    private void BeginOpacityLayer(double opacity, D2D1_RECT_F contentBounds)
    {
        if (_renderTarget == 0 ||
            D2D1VTable.CreateLayer((ID2D1RenderTarget*)_renderTarget, out nint layer) < 0 ||
            layer == 0)
        {
            base.BeginOpacity(opacity);
            _opacityLayers.Push(0);
            return;
        }

        // A layer composites the scope once, so drawing that overlaps itself fades as one group
        // instead of darkening where it overlaps.
        float layerOpacity = (float)Math.Clamp(opacity, 0.0, 1.0);

        if (_deviceContext != 0)
        {
            var parameters1 = new D2D1_LAYER_PARAMETERS1(
                contentBounds: contentBounds,
                geometricMask: 0,
                maskAntialiasMode: D2D1_ANTIALIAS_MODE.PER_PRIMITIVE,
                maskTransform: D2D1_MATRIX_3X2_F.Identity,
                opacity: layerOpacity,
                opacityBrush: 0,
                layerOptions: D2D1_LAYER_OPTIONS1.NONE);

            D2D1VTable.PushLayer((ID2D1DeviceContext*)_deviceContext, parameters1, layer);
        }
        else
        {
            var parameters = new D2D1_LAYER_PARAMETERS(
                contentBounds: contentBounds,
                geometricMask: 0,
                maskAntialiasMode: D2D1_ANTIALIAS_MODE.PER_PRIMITIVE,
                maskTransform: D2D1_MATRIX_3X2_F.Identity,
                opacity: layerOpacity,
                opacityBrush: 0,
                layerOptions: D2D1_LAYER_OPTIONS.NONE);

            D2D1VTable.PushLayer((ID2D1RenderTarget*)_renderTarget, parameters, layer);
        }

        _opacityLayers.Push(layer);

        // A translucent layer cannot carry subpixel coverage: ClearType text drawn into it makes EndDraw
        // fail and the whole frame is dropped, so text in the layer is antialiased in grayscale.
        _opacityTextModes.Push(D2D1VTable.GetTextAntialiasMode((ID2D1RenderTarget*)_renderTarget));
        D2D1VTable.SetTextAntialiasMode((ID2D1RenderTarget*)_renderTarget, D2D1_TEXT_ANTIALIAS_MODE.GRAYSCALE);
    }

    public override void EndOpacity()
    {
        if (_opacityLayers.Count == 0)
        {
            return;
        }

        nint layer = _opacityLayers.Pop();
        if (layer == 0)
        {
            base.EndOpacity();
            return;
        }

        var textMode = _opacityTextModes.Pop();
        if (_renderTarget == 0)
        {
            ComHelpers.Release(layer);
            return;
        }

        D2D1VTable.PopLayer((ID2D1RenderTarget*)_renderTarget);
        ComHelpers.Release(layer);
        D2D1VTable.SetTextAntialiasMode((ID2D1RenderTarget*)_renderTarget, textMode);
    }

    // Pure translation: the only case where a bitmap can be blitted 1:1 against the device grid.
    private bool IsUnscaledAxisAligned()
        => _transform.M12 == 0f && _transform.M21 == 0f && _transform.M11 == 1f && _transform.M22 == 1f;

    private void DrawImageBitmapCore(nint bmp, Rect destRect, Rect sourceRect, double sourceScale = 1.0)
    {
        if (_renderTarget == 0)
        {
            return;
        }

        if (bmp == 0)
        {
            return;
        }

        // Pixel-snap destination rect in world space to avoid shimmer.
        // Use the translation components of _transform (M31/M32); this gives the correct result
        // for the common pure-translation case and degrades gracefully for rotated transforms.
        double tx = _transform.M31;
        double ty = _transform.M32;
        var worldDest = new Rect(destRect.X + tx, destRect.Y + ty, destRect.Width, destRect.Height);
        var snappedWorldDest = LayoutRounding.SnapRectEdgesToPixels(worldDest, DpiScale);

        // Within a pixel of native size (a BitmapCache at its own DPI): match the source exactly, or
        // D2D resamples the whole bitmap by a sub-pixel factor and softens its pixel-snapped text.
        if (IsUnscaledAxisAligned() &&
            Math.Abs(snappedWorldDest.Width * DpiScale - sourceRect.Width) <= 1.0 &&
            Math.Abs(snappedWorldDest.Height * DpiScale - sourceRect.Height) <= 1.0)
        {
            snappedWorldDest = new Rect(
                snappedWorldDest.X,
                snappedWorldDest.Y,
                sourceRect.Width / DpiScale,
                sourceRect.Height / DpiScale);
        }

        var snappedLocalDest = new Rect(
            snappedWorldDest.X - tx,
            snappedWorldDest.Y - ty,
            snappedWorldDest.Width,
            snappedWorldDest.Height);

        var dst = ToRectF(snappedLocalDest);
        // DrawBitmap takes the source rectangle in the bitmap's own DIPs. Callers pass pixels, which
        // only coincide for 96-DPI bitmaps; a DXGI bridge bitmap carries its surface's DPI, and on a
        // scaled monitor an unconverted rectangle sampled past the content into a pooled surface's
        // stale band, squashing cached elements vertically after a shrink.
        var src = new D2D1_RECT_F(
            left: (float)(sourceRect.X / sourceScale),
            top: (float)(sourceRect.Y / sourceScale),
            right: (float)(sourceRect.Right / sourceScale),
            bottom: (float)(sourceRect.Bottom / sourceScale));

        // When the active target is a DeviceContext, use the DrawBitmap overload
        // that supports the full D2D1_INTERPOLATION_MODE enum.
        //
        // Normal/default rendering uses linear interpolation as the general-purpose
        // balance between image quality and performance. HighQuality uses high-quality
        // cubic interpolation for improved downscaling, while Fast uses nearest-neighbor
        // interpolation for interaction paths that prioritize responsiveness.
        //
        // Apply the context's global alpha so bitmap rendering is consistent with the
        // image-brush path, which already multiplies opacity by _globalAlpha.
        float opacity = _globalAlpha;

        if (_deviceContext != 0)
        {
            var interpolation = ImageScaleQuality switch
            {
                ImageScaleQuality.HighQuality => D2D1_INTERPOLATION_MODE.HIGH_QUALITY_CUBIC,
                ImageScaleQuality.Fast => D2D1_INTERPOLATION_MODE.NEAREST_NEIGHBOR,
                _=> D2D1_INTERPOLATION_MODE.LINEAR,
            };
            D2D1VTable.DrawBitmap(
                (ID2D1DeviceContext*)_deviceContext,
                bmp, dst, opacity, interpolation, src);
            return;
        }

        // Legacy fallback: HwndRenderTarget without DC QI. Only LINEAR / NEAREST available.
        var legacyInterp = ImageScaleQuality switch
        {
            ImageScaleQuality.Fast => D2D1_BITMAP_INTERPOLATION_MODE.NEAREST_NEIGHBOR,
            _ => D2D1_BITMAP_INTERPOLATION_MODE.LINEAR,
        };
        D2D1VTable.DrawBitmap((ID2D1RenderTarget*)_renderTarget, bmp, dst, opacity, legacyInterp, src);
    }

    /// <summary>
    /// Creates a D2D gradient brush over the cached stop collection for <paramref name="brush"/>.
    /// Caller must release the returned brush; the stop collection is owned by the cache.
    /// Returns 0 if creation fails.
    /// </summary>
    private nint CreateGradientBrush(GradientBrush brush, Rect objectBounds)
    {
        // The stop collection depends only on the (immutable) stops and spread method, not on the
        // per-draw geometry or global alpha, so it is cached per brush instead of rebuilt each draw.
        nint stopCollection = GetOrCreateStopCollection(brush);
        if (stopCollection == 0)
        {
            return 0;
        }

        var gt = brush.GradientTransform;
        var bProps = new D2D1_BRUSH_PROPERTIES(
            _globalAlpha,
            gt.HasValue ? ToMatrix3x2F(gt.Value) : D2D1_MATRIX_3X2_F.Identity);

        nint gradBrush = 0;

        if (brush is LinearGradientBrush linear)
        {
            var start = ResolveGradientPoint(linear.StartPoint, brush.GradientUnits, objectBounds);
            var end = ResolveGradientPoint(linear.EndPoint, brush.GradientUnits, objectBounds);
            var linProps = new D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES(
                new D2D1_POINT_2F((float)start.X, (float)start.Y),
                new D2D1_POINT_2F((float)end.X, (float)end.Y));
            D2D1VTable.CreateLinearGradientBrush(
                (ID2D1RenderTarget*)_renderTarget, linProps, bProps, stopCollection, out gradBrush);
        }
        else if (brush is RadialGradientBrush radial)
        {
            var center = ResolveGradientPoint(radial.Center, brush.GradientUnits, objectBounds);
            var origin = ResolveGradientPoint(radial.GradientOrigin, brush.GradientUnits, objectBounds);
            double rx = brush.GradientUnits == GradientUnits.ObjectBoundingBox
                ? radial.RadiusX * objectBounds.Width : radial.RadiusX;
            double ry = brush.GradientUnits == GradientUnits.ObjectBoundingBox
                ? radial.RadiusY * objectBounds.Height : radial.RadiusY;
            var radProps = new D2D1_RADIAL_GRADIENT_BRUSH_PROPERTIES(
                new D2D1_POINT_2F((float)center.X, (float)center.Y),
                new D2D1_POINT_2F((float)(origin.X - center.X), (float)(origin.Y - center.Y)),
                (float)rx, (float)ry);
            D2D1VTable.CreateRadialGradientBrush(
                (ID2D1RenderTarget*)_renderTarget, radProps, bProps, stopCollection, out gradBrush);
        }

        return gradBrush;
    }

    // Keyed by the stops and spread method, so a brush made anew for every draw (an animation, a drawing
    // that builds its gradients inline) finds the collection an equal brush built. Flushed when the render
    // target the collections were built against changes.
    // A collection no frame drew with for this many frames is released, so a gradient animation that ended
    // lets go of the collections it made.
    private const int GRADIENT_STOPS_IDLE_FRAMES = 120;
    // A ceiling only against runaway growth; the collections drawn with in the last frame are always kept.
    private const int MAX_GRADIENT_STOP_COLLECTIONS = 1024;
    private long _gradientStopsFrame;
    private nint _gradientStopsRenderTarget;
    private int _gradientStopsGeneration;
    private readonly Dictionary<GradientStopsKey, LinkedListNode<GradientStopsEntry>> _gradientStops = new();
    private readonly LinkedList<GradientStopsEntry> _gradientStopsByUse = new();

    // The entry each stop list last resolved to, so a brush drawn again skips building its key.
    // An evicted node is in no list, which makes a stale entry a miss.
    private ConditionalWeakTable<IReadOnlyList<GradientStop>, LinkedListNode<GradientStopsEntry>> _gradientStopsByList = new();

    private nint GetOrCreateStopCollection(GradientBrush brush)
    {
        EnsureGradientStopCacheValid();

        var stops = brush.Stops;
        if (stops == null || stops.Count == 0)
        {
            return 0;
        }

        var extendMode = brush.SpreadMethod switch
        {
            SpreadMethod.Reflect => D2D1_EXTEND_MODE.MIRROR,
            SpreadMethod.Repeat => D2D1_EXTEND_MODE.WRAP,
            _ => D2D1_EXTEND_MODE.CLAMP
        };

        if (_gradientStopsByList.TryGetValue(stops, out var known) &&
            ReferenceEquals(known.List, _gradientStopsByUse) &&
            known.Value.Key.ExtendMode == extendMode)
        {
            MarkGradientStopsUsed(known);
            return known.Value.Collection;
        }

        var key = new GradientStopsKey(stops, extendMode);
        if (_gradientStops.TryGetValue(key, out var existing))
        {
            MarkGradientStopsUsed(existing);
            _gradientStopsByList.AddOrUpdate(stops, existing);
            return existing.Value.Collection;
        }

        int stopCount = stops.Count;
        Span<D2D1_GRADIENT_STOP> d2dStops = stopCount <= 8
            ? stackalloc D2D1_GRADIENT_STOP[8]
            : new D2D1_GRADIENT_STOP[stopCount];
        d2dStops = d2dStops[..stopCount];
        for (int i = 0; i < stopCount; i++)
        {
            var s = stops[i];
            d2dStops[i] = new D2D1_GRADIENT_STOP((float)Math.Clamp(s.Offset, 0.0, 1.0), ToColorF(s.Color));
        }

        int hr = D2D1VTable.CreateGradientStopCollection(
            (ID2D1RenderTarget*)_renderTarget,
            d2dStops, D2D1_GAMMA.GAMMA_2_2, extendMode, out nint stopCollection);
        if (hr < 0 || stopCollection == 0)
        {
            return 0;
        }

        var node = _gradientStopsByUse.AddFirst(new GradientStopsEntry(key, stopCollection, _gradientStopsFrame));
        _gradientStops[key] = node;
        _gradientStopsByList.AddOrUpdate(stops, node);
        return stopCollection;
    }

    private void MarkGradientStopsUsed(LinkedListNode<GradientStopsEntry> node)
    {
        node.Value = node.Value with { LastUsedFrame = _gradientStopsFrame };
        if (!ReferenceEquals(_gradientStopsByUse.First, node))
        {
            _gradientStopsByUse.Remove(node);
            _gradientStopsByUse.AddFirst(node);
        }
    }

    /// <summary>
    /// Ends a frame for the collection cache: releases the collections idle too long, then the least recently
    /// used ones while over the ceiling, keeping every collection the frame just over drew with.
    /// </summary>
    private void TrimGradientStops()
    {
        // The list runs from most to least recently used, so the ones to release are all at its end.
        while (_gradientStopsByUse.Last != null)
        {
            var last = _gradientStopsByUse.Last;
            long idleFrames = _gradientStopsFrame - last.Value.LastUsedFrame;
            bool overCeiling = _gradientStops.Count > MAX_GRADIENT_STOP_COLLECTIONS && idleFrames > 0;
            if (idleFrames <= GRADIENT_STOPS_IDLE_FRAMES && !overCeiling)
            {
                break;
            }

            // A brush already made over this collection holds its own reference.
            _gradientStopsByUse.RemoveLast();
            _gradientStops.Remove(last.Value.Key);
            ComHelpers.Release(last.Value.Collection);
        }

        _gradientStopsFrame++;
    }

    private void FlushGradientStops()
    {
        foreach (var entry in _gradientStopsByUse)
        {
            ComHelpers.Release(entry.Collection);
        }

        _gradientStopsByUse.Clear();
        _gradientStops.Clear();
        _gradientStopsByList = new();
    }

    private readonly record struct GradientStopsEntry(GradientStopsKey Key, nint Collection, long LastUsedFrame);

    /// <summary>Value-equality key for a stop set and its spread, so equal gradients share one collection.</summary>
    private readonly struct GradientStopsKey : IEquatable<GradientStopsKey>
    {
        private readonly (long OffsetBits, uint Argb)[] _stops;
        private readonly int _hashCode;

        public GradientStopsKey(IReadOnlyList<GradientStop> stops, D2D1_EXTEND_MODE extendMode)
        {
            var fingerprints = new (long OffsetBits, uint Argb)[stops.Count];
            var hash = new HashCode();
            hash.Add(extendMode);
            for (var index = 0; index < stops.Count; index++)
            {
                var stop = stops[index];
                long offsetBits = BitConverter.DoubleToInt64Bits(stop.Offset);
                uint argb = ((uint)stop.Color.A << 24) | ((uint)stop.Color.R << 16) | ((uint)stop.Color.G << 8) | stop.Color.B;
                fingerprints[index] = (offsetBits, argb);
                hash.Add(offsetBits);
                hash.Add(argb);
            }

            _stops = fingerprints;
            ExtendMode = extendMode;
            _hashCode = hash.ToHashCode();
        }

        public D2D1_EXTEND_MODE ExtendMode { get; }

        public bool Equals(GradientStopsKey other)
            => _hashCode == other._hashCode &&
               ExtendMode == other.ExtendMode &&
               _stops.AsSpan().SequenceEqual(other._stops);

        public override bool Equals(object? obj) => obj is GradientStopsKey other && Equals(other);

        public override int GetHashCode() => _hashCode;
    }

    private void EnsureGradientStopCacheValid()
    {
        if (_renderTarget == 0)
        {
            return;
        }

        if (_gradientStopsRenderTarget == _renderTarget && _gradientStopsGeneration == _renderTargetGeneration)
        {
            return;
        }

        FlushGradientStops();
        _gradientStopsRenderTarget = _renderTarget;
        _gradientStopsGeneration = _renderTargetGeneration;
    }

    /// <summary>
    /// Creates a native ID2D1BitmapBrush for an <see cref="ImageBrush"/>.
    /// Returns 0 if the image is not a Direct2DImage or the bitmap could not be uploaded.
    /// Caller owns the returned brush handle and must Release it.
    /// </summary>
    private nint CreateImageBrushHandle(ImageBrush imageBrush)
    {
        nint bitmap = ImageResource.ResolveBackendImage(imageBrush.Image) switch
        {
            Direct2DImage d2dImage => d2dImage.GetOrCreateBitmap(_renderTarget, _renderTargetGeneration),
            Direct2DNativeBitmapImage nativeBitmapImage => nativeBitmapImage.GetOrCreateBitmap(_renderTarget, _renderTargetGeneration),
            Direct2DDxgiSurfaceImage dxgiSurfaceImage => dxgiSurfaceImage.GetOrCreateBitmap(_renderTarget, _renderTargetGeneration, _deviceContext),
            _ => 0,
        };

        if (bitmap == 0)
        {
            return 0;
        }

        var extendX = imageBrush.TileMode is TileMode.Tile or TileMode.TileX
            ? D2D1_EXTEND_MODE.WRAP : D2D1_EXTEND_MODE.CLAMP;
        var extendY = imageBrush.TileMode is TileMode.Tile or TileMode.TileY
            ? D2D1_EXTEND_MODE.WRAP : D2D1_EXTEND_MODE.CLAMP;

        // D2D BitmapBrush samples at texel coordinates matching the bitmap's DIP size.
        // The brush transform maps sampling space → geometry space. To place one tile at
        // DestinationRect with SourceRect of the bitmap as the tile source, compose:
        //   translate(-src.XY) -> scale(dest/src) -> translate(dest.XY) -> userTransform
        var src = imageBrush.SourceRect;
        var dst = imageBrush.DestinationRect;
        float scaleX = src.Width > 0 ? (float)(dst.Width / src.Width) : 1f;
        float scaleY = src.Height > 0 ? (float)(dst.Height / src.Height) : 1f;

        var transform =
            System.Numerics.Matrix3x2.CreateTranslation(-(float)src.X, -(float)src.Y) *
            System.Numerics.Matrix3x2.CreateScale(scaleX, scaleY) *
            System.Numerics.Matrix3x2.CreateTranslation((float)dst.X, (float)dst.Y);

        if (imageBrush.Transform.HasValue)
        {
            transform *= imageBrush.Transform.Value;
        }

        // Seam avoidance: when the brush transform is purely axis-aligned (scale+translate, no
        // rotation/shear), pixel-snap the translation to destination-pixel grid. Fractional
        // tile origins push every tile boundary onto sub-pixel positions where LINEAR + WRAP
        // sampling blends the first and last texel of the tile, producing visible seams at
        // every boundary. Snapping shifts the whole pattern by <1 DIP (imperceptible) but
        // keeps tile boundaries on integer pixel lines, eliminating the blend artifact.
        bool axisAligned = transform.M12 == 0f && transform.M21 == 0f;
        if (axisAligned)
        {
            transform.M31 = MathF.Round(transform.M31);
            transform.M32 = MathF.Round(transform.M32);
        }

        var bmpProps = new D2D1_BITMAP_BRUSH_PROPERTIES(
            extendX, extendY,
            ImageScaleQuality == ImageScaleQuality.Fast
                ? D2D1_BITMAP_INTERPOLATION_MODE.NEAREST_NEIGHBOR
                : D2D1_BITMAP_INTERPOLATION_MODE.LINEAR);

        float opacity = _globalAlpha * (float)imageBrush.Opacity;
        var brushProps = new D2D1_BRUSH_PROPERTIES(opacity, ToMatrix3x2F(transform));

        int hr = D2D1VTable.CreateBitmapBrush(
            (ID2D1RenderTarget*)_renderTarget, bitmap, bmpProps, brushProps, out nint bitmapBrush);
        return hr >= 0 ? bitmapBrush : 0;
    }

    // Cap for the now-cross-frame solid-brush cache: a themed UI only ever uses a small,
    // finite palette, but per-frame alpha-fade animations multiply GetSolidBrush's ARGB key
    // by up to 256 distinct alpha levels per base color. Clearing on overflow bounds native
    // brush count without needing LRU bookkeeping for what is normally a tiny cache.
    private const int MaxSolidBrushes = 256;

    private nint GetSolidBrush(Color color)
    {
        // Apply global alpha multiplier before looking up or creating the brush.
        if (_globalAlpha < 1f)
        {
            color = Color.FromArgb((byte)(int)(color.A * _globalAlpha), color.R, color.G, color.B);
        }

        uint key = color.ToArgb();
        if (_solidBrushes.TryGetValue(key, out var brush) && brush != 0)
        {
            return brush;
        }

        if (_solidBrushes.Count >= MaxSolidBrushes)
        {
            FlushSolidBrushes();
        }

        int hr = D2D1VTable.CreateSolidColorBrush((ID2D1RenderTarget*)_renderTarget, ToColorF(color), out brush);
        if (hr < 0 || brush == 0)
        {
            return 0;
        }

        _solidBrushes[key] = brush;
        return brush;
    }

    /// <summary>
    /// Snaps a logical (DIP) stroke width to whole device pixels at the current effective
    /// scale (user transform × DPI), and returns the snapped value back in DIP. The default
    /// stroke style uses <see cref="D2D1_STROKE_TRANSFORM_TYPE.NORMAL"/>, so D2D will multiply
    /// the returned DIP by the same effective scale to land on the snapped device-pixel count.
    /// Result: stroke scales with transform like Skia/WPF/SVG while staying crisp on
    /// fractional DPI/zoom.
    /// </summary>
    private float QuantizeStrokeDip(float thickness)
    {
        if (thickness <= 0)
        {
            return 0;
        }

        float sx = MathF.Sqrt(_transform.M11 * _transform.M11 + _transform.M12 * _transform.M12);
        float sy = MathF.Sqrt(_transform.M21 * _transform.M21 + _transform.M22 * _transform.M22);
        float avgScale = (sx + sy) * 0.5f;
        float totalScale = avgScale * (float)DpiScale;
        if (totalScale < 0.001f)
        {
            return thickness;
        }
        float snappedPx = Math.Max(1, MathF.Round(thickness * totalScale, MidpointRounding.AwayFromZero));
        return snappedPx / totalScale;
    }

    /// <summary>
    /// Returns the axis-aligned bounding box of <paramref name="rect"/> after applying
    /// <see cref="_transform"/>. Used for conservative world-space culling tracking.
    /// </summary>
    private Rect TransformRect(Rect rect)
    {
        var tl = Vector2.Transform(new Vector2((float)rect.X, (float)rect.Y), _transform);
        var tr = Vector2.Transform(new Vector2((float)rect.Right, (float)rect.Y), _transform);
        var bl = Vector2.Transform(new Vector2((float)rect.X, (float)rect.Bottom), _transform);
        var br = Vector2.Transform(new Vector2((float)rect.Right, (float)rect.Bottom), _transform);
        float minX = Math.Min(Math.Min(tl.X, tr.X), Math.Min(bl.X, br.X));
        float minY = Math.Min(Math.Min(tl.Y, tr.Y), Math.Min(bl.Y, br.Y));
        float maxX = Math.Max(Math.Max(tl.X, tr.X), Math.Max(bl.X, br.X));
        float maxY = Math.Max(Math.Max(tl.Y, tr.Y), Math.Max(bl.Y, br.Y));
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    private void PopClip()
    {
        if (_clipStack.Count == 0 || _renderTarget == 0)
        {
            return;
        }

        var entry = _clipStack.Pop();
        if (entry.Kind == ClipKind.AxisAligned)
        {
            D2D1VTable.PopAxisAlignedClip((ID2D1RenderTarget*)_renderTarget);
            return;
        }

        D2D1VTable.PopLayer((ID2D1RenderTarget*)_renderTarget);
        if (entry.OwnsGeometry)
        {
            ComHelpers.Release(entry.Geometry);
        }
        ComHelpers.Release(entry.Layer);
    }

    /// <summary>A clip as it was pushed, so a read of the target can close it and push it again.</summary>
    private readonly struct ClipEntry(
        ClipKind kind,
        D2D1_RECT_F bounds,
        D2D1_MATRIX_3X2_F transform,
        nint layer = 0,
        nint geometry = 0,
        bool ownsGeometry = true)
    {
        public ClipKind Kind { get; } = kind;

        /// <summary>The clip rectangle, or the layer's content bounds, under <see cref="Transform"/>.</summary>
        public D2D1_RECT_F Bounds { get; } = bounds;

        /// <summary>The native transform the clip was pushed under.</summary>
        public D2D1_MATRIX_3X2_F Transform { get; } = transform;

        public nint Layer { get; } = layer;

        /// <summary>Whether this entry owns <see cref="Geometry"/> and must release it on pop.
        /// False for geometries borrowed from the per-context path-geometry cache.</summary>
        public bool OwnsGeometry { get; } = ownsGeometry;

        public nint Geometry { get; } = geometry;
    }
}
