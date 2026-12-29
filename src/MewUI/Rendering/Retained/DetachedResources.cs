using System.Buffers;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Rendering.Retained;

internal interface IWindowFrameDevice
{
    bool UseRenderThread { get; }

    /// <summary>Captures only the native window identity and dimensions for worker-side creation.</summary>
    Func<IWindowFrameRenderer>? CreateWindowRendererFactory(WindowRenderTarget target);
}

internal interface IWindowFrameRenderer : IDisposable
{
    /// <summary>Presents on the calling thread. Returns false when a lost frame needs a full retry.</summary>
    bool TryPresent(FrameSnapshot frame, Color clear, Rect viewport);
}

internal interface IFrameDevice
{
    Func<IGraphicsFactory> CreateWorkerFactory();
    void FlushFrame();
    bool TryPresent(WindowRenderTarget target, IRenderSurface surface);
    IImage CreateFrameImage(FramePixels pixels);
}

internal interface IRoundedRectangleBatch
{
    /// <summary>Draws a prefix of the solid rounded boxes in order and returns how many commands it consumed.</summary>
    int DrawRoundedRectangles(ReadOnlySpan<RenderCommand> commands, ReadOnlySpan<double> values);
}

internal interface IRectangleBatch
{
    /// <summary>Fills a consecutive run of opaque solid rectangles, or declines without drawing.</summary>
    bool TryFillRectangles(ReadOnlySpan<RenderCommand> commands, ReadOnlySpan<Color> colors);
}

internal interface IFrameImageSource
{
    FramePixels? CapturePixels();
    IImage CopyForRecording();
}

internal sealed record FramePixels(int Width, int Height, byte[] Premultiplied, bool Opaque);

/// <summary>Recreates device resources from immutable inputs on the target thread.</summary>
internal static class DetachedResources
{
    internal static object? Freeze(object? resource)
    {
        switch (resource)
        {
            case PathGeometry path when !path.IsFrozen:
                var copy = RenderResourceSnapshot.SnapshotPath(path);
                copy.Freeze();
                return copy;
            case PathGeometry or SolidColorBrush or GradientBrush or Pen { Brush: SolidColorBrush or GradientBrush }:
                return resource;
            case TextDrawOptions options:
                return options.Owner == null ? resource : options with { Owner = null };
            case ManagedTextLayout layout when layout.Snapshot.Inlines.Length == 0:
                // Complete the lazy hash on the writer before publishing the immutable inputs.
                _ = layout.Snapshot.ContentKey;
                return layout.Snapshot;
            case ImageBrush brush:
                return FreezePaint(brush, null);
            case Pen { Brush: ImageBrush imageBrush } pen:
                return FreezePaint(imageBrush, pen);
            case IImage image when ImageResource.ResolveBackendImage(image) is IFrameImageSource pixels:
                var captured = pixels.CapturePixels();
                return captured == null ? null : new ImageData(captured, image.PixelWidth, image.PixelHeight);
            default:
                return null;
        }
    }

    private static ITextLayout ResolveText(TextLayoutRequestSnapshot snapshot, ITextEngine engine)
    {
        var policy = snapshot.Transient ? TextLayoutCachePolicy.None : TextLayoutCachePolicy.Content;
        if (engine is ManagedTextEngine managed)
        {
            return managed.GetOrCreateLayout(snapshot, policy);
        }

        // An external engine can keep the request or cast its collections back to arrays.
        return engine.GetOrCreateLayout(new TextLayoutRequest
        {
            Text = snapshot.Text.AsMemory(),
            Dpi = snapshot.Dpi,
            Paragraph = snapshot.Paragraph with { TabStops = ArrayCopy.From(snapshot.Paragraph.TabStops) },
            DefaultStyle = snapshot.DefaultStyle,
            Runs = ArrayCopy.From(snapshot.Runs),
            Fidelity = snapshot.Fidelity,
            Revision = snapshot.Revision,
            Transient = snapshot.Transient,
        }, policy);
    }

    private sealed record ImageData(FramePixels Pixels, int Width, int Height);

    private sealed record ImagePaint(ImageData Image, Rect Source, Rect Destination, TileMode TileMode,
        double Opacity, System.Numerics.Matrix3x2? Transform, double? Thickness, StrokeStyle Stroke);

    private static ImagePaint? FreezePaint(ImageBrush brush, Pen? pen)
        => Freeze(brush.Image) is ImageData data
            ? new ImagePaint(data, brush.SourceRect, brush.DestinationRect, brush.TileMode,
                brush.Opacity, brush.Transform, pen?.Thickness, pen?.StrokeStyle ?? default)
            : null;

    internal static bool NeedsDevice(object resource) => resource is TextLayoutRequestSnapshot or ImageData or ImagePaint;

    private static IImage RestoreImage(ImageData image, IGraphicsFactory factory)
    {
        var backend = ((IFrameDevice)factory).CreateFrameImage(image.Pixels);
        return ImageResource.WrapLogical(backend, image.Width, image.Height);
    }

    internal static object?[] Resolve(object?[] frozen, IGraphicsFactory factory)
    {
        var resources = ArrayPool<object?>.Shared.Rent(frozen.Length);
        frozen.CopyTo(resources, 0);
        try
        {
            for (int index = 0; index < frozen.Length; index++)
            {
                if (resources[index] is TextLayoutRequestSnapshot text)
                {
                    resources[index] = ResolveText(text, factory.TextEngine);
                }
                else if (resources[index] is ImageData image)
                {
                    resources[index] = RestoreImage(image, factory);
                }
                else if (resources[index] is ImagePaint paint)
                {
                    var texture = RestoreImage(paint.Image, factory);
                    resources[index] = texture;
                    var brush = new ImageBrush(texture, paint.Source, paint.Destination,
                        paint.TileMode, paint.Opacity, paint.Transform);
                    resources[index] = paint.Thickness is double thickness
                        ? new Pen(brush, thickness, paint.Stroke) : brush;
                }
            }

            return resources;
        }
        catch
        {
            Release(resources, frozen.Length);
            throw;
        }
    }

    internal static void Release(object?[] resources, int length)
    {
        foreach (var resource in resources.AsSpan(0, length))
        {
            var image = resource switch
            {
                IImage direct => direct,
                ImageBrush brush => brush.Image,
                Pen { Brush: ImageBrush stroke } => stroke.Image,
                _ => null,
            };
            image?.Dispose();
        }

        ArrayPool<object?>.Shared.Return(resources, clearArray: true);
    }
}
