using System.Runtime.InteropServices;

using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Resources;

using SkiaSharp;

namespace Aprillz.MewUI.Skia.Controls;

/// <summary>
/// MewUI control that hosts Skia rendering. Resolves the active backend's
/// <see cref="ISkiaInteropProvider"/> from <see cref="SkiaInterop"/> at first render; if no
/// provider is registered or the host fails, demotes to a CPU upload path (Skia →
/// pinned <c>byte[]</c> → backend <see cref="IImage"/>) for the remainder of the
/// control's lifetime.
/// </summary>
public class SkiaCanvasView : FrameworkElement, IPixelBufferSource
{
    private PinnedPixelBuffer? _cpuPixels;
    private SKSurface? _cpuSurface;
    private int _cpuPixelWidth;
    private int _cpuPixelHeight;
    private int _cpuVersion;
    private IImage? _cpuImage;

    private ISkiaSurfaceHost? _gpuHost;
    private bool _gpuResolved;
    private bool _gpuDemoted;
    private string? _gpuDemotionReason;
    private IGpuInteropInvalidationSource? _gpuInteropInvalidationSource;

    /// <summary>Whether the control invalidates itself at the end of each render; the default is true.</summary>
    public static readonly MewProperty<bool> ContinuousAnimationProperty =
        MewProperty<bool>.Register<SkiaCanvasView>(nameof(ContinuousAnimation), true, MewPropertyOptions.AffectsRender);

    /// <summary>The color the canvas is cleared with before painting; null clears to transparent.</summary>
    public static readonly MewProperty<Color?> BackgroundProperty =
        MewProperty<Color?>.Register<SkiaCanvasView>(nameof(Background), null, MewPropertyOptions.AffectsRender);

    /// <summary>Occurs on each render pass with the Skia canvas sized to the current bounds.</summary>
    public event Action<SKCanvas, SKImageInfo>? PaintSurface;

    /// <summary>Gets or sets whether the control invalidates itself at the end of each render so animated Skia content keeps
    /// repainting without a render request; the default is true.</summary>
    public bool ContinuousAnimation
    {
        get => GetValue(ContinuousAnimationProperty);
        set => SetValue(ContinuousAnimationProperty, value);
    }

    /// <summary>Gets whether rendering still goes through the backend's surface host rather than the CPU upload path.</summary>
    public bool IsGpuPath => !_gpuDemoted;

    /// <summary>Gets or sets the color the canvas is cleared with before painting; null clears to transparent, and a fully
    /// opaque color allows the faster non-blended present.</summary>
    public Color? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    /// <summary>Gets a description of the active render path for diagnostics.</summary>
    public string PathDescription => _gpuDemoted
        ? (_gpuDemotionReason is null
            ? "CPU upload (Skia → byte[] → backend)"
            : $"CPU upload (Skia → byte[] → backend), GPU demoted: {_gpuDemotionReason}")
        : (_gpuHost is not null ? _gpuHost.Description : "Pending");

    int IRasterSource.PixelWidth => _cpuPixelWidth;
    int IRasterSource.PixelHeight => _cpuPixelHeight;
    int IPixelBufferSource.StrideBytes => _cpuPixelWidth * 4;
    bool IPixelBufferSource.IsPremultiplied => true;
    bool IPixelBufferSource.HasAlpha => true;
    int IRasterSource.Version => _cpuVersion;

    PixelBufferLock IPixelBufferSource.Lock() => new(
        _cpuPixels?.Buffer ?? [], _cpuPixelWidth, _cpuPixelHeight, _cpuPixelWidth * 4,
        _cpuVersion, dirtyRegion: null, release: null);

    protected override Size MeasureContent(Size availableSize) => Size.Empty;

    protected override void OnRender(IGraphicsContext context)
    {
        base.OnRender(context);

        double dpiScale = context.DpiScale;
        int width = (int)Math.Max(1, Math.Ceiling(Bounds.Width * dpiScale));
        int height = (int)Math.Max(1, Math.Ceiling(Bounds.Height * dpiScale));

        if (!_gpuDemoted)
        {
            if (TryRenderGpu(context, width, height))
            {
                if (ContinuousAnimation) InvalidateVisual();
                return;
            }
            DisposeGpu();
            _gpuDemoted = true;
        }

        RenderCpu(context, width, height);
        if (ContinuousAnimation) InvalidateVisual();
    }

    private bool TryRenderGpu(IGraphicsContext context, int width, int height)
    {
        if (!_gpuResolved)
        {
            _gpuResolved = true;
            var factory = GetGraphicsFactory();
            if (SkiaInterop.TryResolve(factory.Backend, out var provider))
            {
                _gpuHost = provider.TryCreateSurfaceHost(factory);
            }
        }

        if (_gpuHost is null) return false;

        if (_gpuHost is IOpaqueAwareSurfaceHost opaqueAware)
            opaqueAware.IsOpaque = Background is { A: 255 };

        try
        {
            if (!_gpuHost.EnsureSurface(width, height)) return false;

            var image = _gpuHost.Paint(surface => InvokePainter(surface, width, height));

            if (image is null)
            {
                if (_gpuHost.SurfaceInvalidated && _gpuHost.EnsureSurface(width, height))
                {
                    image = _gpuHost.Paint(surface => InvokePainter(surface, width, height));
                }
                if (image is null) return false;
            }

            context.DrawImage(image, Bounds);
            return true;
        }
        catch (Exception ex)
        {
            // Demotion is permanent for this control; keep the reason observable instead of
            // failing silently (PathDescription surfaces it, debugger output logs it once).
            _gpuDemotionReason = ex.Message;
            System.Diagnostics.Debug.WriteLine($"[SkiaCanvasView] GPU path demoted: {ex}");
            return false;
        }
    }

    private void InvokePainter(SKSurface surface, int width, int height)
    {
        var canvas = surface.Canvas;
        var clear = Background is Color bg ? new SKColor(bg.R, bg.G, bg.B, bg.A) : SKColors.Transparent;
        canvas.Clear(clear);
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        PaintSurface?.Invoke(canvas, info);
    }

    private void DisposeGpu()
    {
        _gpuHost?.Dispose();
        _gpuHost = null;
    }

    private void RenderCpu(IGraphicsContext context, int width, int height)
    {
        EnsureCpuSurface(width, height);
        if (_cpuSurface is null) return;

        InvokePainter(_cpuSurface, width, height);
        _cpuSurface.Canvas.Flush();

        _cpuVersion++;
        _cpuImage ??= GetGraphicsFactory().CreateImageView((IPixelBufferSource)this);
        context.DrawImage(_cpuImage, Bounds);
    }

    private void EnsureCpuSurface(int width, int height)
    {
        if (_cpuSurface != null && width == _cpuPixelWidth && height == _cpuPixelHeight) return;

        DisposeCpuSurface();
        _cpuPixelWidth = width;
        _cpuPixelHeight = height;
        _cpuPixels = new PinnedPixelBuffer(checked(width * height * 4));

        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        _cpuSurface = SKSurface.Create(info, _cpuPixels.Address, info.RowBytes);
    }

    private void DisposeCpuSurface()
    {
        _cpuImage?.Dispose();
        _cpuImage = null;
        _cpuSurface?.Dispose();
        _cpuSurface = null;
        _cpuPixels?.Dispose();
        _cpuPixels = null;
        _cpuPixelWidth = 0;
        _cpuPixelHeight = 0;
    }

    // Finalizer backstop: if the view is never disposed the pin must not outlive the buffer's
    // reachability, otherwise the GC could never move or reclaim it.
    private sealed class PinnedPixelBuffer : IDisposable
    {
        private GCHandle _pin;

        public PinnedPixelBuffer(int byteCount)
        {
            Buffer = new byte[byteCount];
            _pin = GCHandle.Alloc(Buffer, GCHandleType.Pinned);
        }

        public byte[] Buffer { get; }

        public nint Address => _pin.AddrOfPinnedObject();

        public void Dispose()
        {
            if (_pin.IsAllocated) _pin.Free();
            GC.SuppressFinalize(this);
        }

        ~PinnedPixelBuffer()
        {
            if (_pin.IsAllocated) _pin.Free();
        }
    }

    protected override void OnDispose()
    {
        UnsubscribeGpuInteropInvalidation();
        DisposeGpu();
        DisposeCpuSurface();
        base.OnDispose();
    }

    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);
        UnsubscribeGpuInteropInvalidation();

        if (newRoot is Window window && window.GraphicsFactory is IGpuInteropInvalidationSource source)
        {
            _gpuInteropInvalidationSource = source;
            source.GpuInteropInvalidated += OnGpuInteropInvalidated;
        }
    }

    private void UnsubscribeGpuInteropInvalidation()
    {
        if (_gpuInteropInvalidationSource is null) return;
        _gpuInteropInvalidationSource.GpuInteropInvalidated -= OnGpuInteropInvalidated;
        _gpuInteropInvalidationSource = null;
    }

    private void OnGpuInteropInvalidated(object? sender, GpuInteropInvalidatedEventArgs e)
    {
        var dispatcher = Application.IsRunning ? Application.Current.Dispatcher : null;
        if (dispatcher is not null && !dispatcher.IsOnUIThread)
        {
            dispatcher.BeginInvoke(() => OnGpuInteropInvalidated(sender, e));
            return;
        }

        DisposeGpu();
        _gpuResolved = false;
        _gpuDemoted = false;
        InvalidateVisual();
    }
}
