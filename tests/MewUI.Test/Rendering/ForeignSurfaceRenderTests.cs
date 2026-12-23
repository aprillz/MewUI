using System.Reflection;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Rendering;

/// <summary>
/// A control may draw a live subtree into a surface of its own while the window paints. What misses that
/// surface is still shown by the window, so it must stay able to repaint and keep its cached bitmap.
/// Not parallelizable: assigns the process-wide Application.DefaultGraphicsFactory.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ForeignSurfaceRenderTests
{
    private const int WIDTH = 200;
    private const int HEIGHT = 160;

    private sealed class Fill : Control
    {
        internal int RenderCount { get; private set; }

        internal Color Shade { get; set; } = Color.FromArgb(255, 200, 40, 40);

        protected override void OnRender(IGraphicsContext context)
        {
            RenderCount++;
            context.FillRectangle(Bounds, Shade);
        }
    }

    /// <summary>Shows a crop of <see cref="Source"/>, taken again whenever it draws.</summary>
    private sealed class Magnifier(IGraphicsFactory factory) : Control
    {
        internal UIElement? Source { get; set; }

        private byte _shade;

        internal bool DrewWhilePainting { get; private set; }

        protected override void OnRender(IGraphicsContext context)
        {
            DrewWhilePainting = RenderCullViewport != null;

            // A drawing that comes out different every frame is what stops being recorded.
            _shade++;
            context.FillRectangle(Bounds, Color.FromArgb(255, _shade, 0, 0));

            // The crop starts past the first child, which lands outside the surface.
            using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(30, 30, 1.0, hasAlpha: true));
            using (var crop = factory.CreateContext(surface))
            {
                crop.BeginFrame(surface);
                crop.Translate(-400, -400);
                Source!.Render(crop);
                crop.EndFrame();
            }

            using var image = factory.CreateImageView(surface);
            context.DrawImage(image, Bounds);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ALiveSubtreeDrawnElsewhere_StillRepaintsInItsWindow(bool cached)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        var fill = new Fill { Width = 50, Height = 50, CacheMode = cached ? new BitmapCache() : null };
        var source = new Border { Child = fill };
        var magnifier = new Magnifier(factory) { Width = 60, Height = 60, Source = source };
        Canvas.SetLeft(magnifier, 100);
        var canvas = new Canvas();
        canvas.Children(source, magnifier);
        var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        window.Content = canvas;
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(WIDTH, HEIGHT, 1.0, hasAlpha: false));

        // Drawn every frame, the magnifier stops being recorded and draws while the frame is painted.
        for (int frame = 0; frame < 40; frame++)
        {
            magnifier.InvalidateVisual();
            window.PerformLayout();
            window.RenderFrameToSurface(surface);
        }

        Assert.IsTrue(magnifier.DrewWhilePainting, "the crop has to be taken while the frame is painted for this case");
        int before = fill.RenderCount;
        magnifier.InvalidateVisual();
        window.PerformLayout();
        window.RenderFrameToSurface(surface);
        if (cached)
        {
            Assert.AreEqual(before, fill.RenderCount, "the cached bitmap the window shows was thrown away by the crop");
        }

        fill.Shade = Color.FromArgb(255, 40, 200, 40);
        fill.InvalidateVisual();
        Assert.IsNotEmpty(window.RenderDirtyQueue.Queued, "a visual the window shows could not ask for a repaint");
        window.PerformLayout();
        window.RenderFrameToSurface(surface);
        var pixels = ((ICpuPixelSurface)surface).GetReadOnlyPixelSpan();
        Assert.AreEqual(200, pixels[(((20 * WIDTH) + 20) * 4) + 1], "the window still shows the old colour");
    }

    [TestMethod]
    public void ALiveSubtreeDrawnBetweenFrames_KeepsTheBitmapItsWindowShows()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        var fill = new Fill { Width = 50, Height = 50, CacheMode = new BitmapCache() };
        var canvas = new Canvas();
        canvas.Children(fill);
        var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        window.Content = canvas;
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(WIDTH, HEIGHT, 1.0, hasAlpha: false));
        window.PerformLayout();
        window.RenderFrameToSurface(surface);

        var shown = CachedBitmap(fill);
        int before = fill.RenderCount;
        Assert.IsNotNull(shown);

        // A picture at twice the scale, taken from a click rather than while the window paints.
        using var picture = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(100, 100, 2.0, hasAlpha: true));
        using (var context = factory.CreateContext(picture))
        {
            context.BeginFrame(picture);
            fill.Render(context);
            context.EndFrame();
        }

        Assert.AreEqual(before + 1, fill.RenderCount, "the picture has to be drawn at its own scale");
        Assert.AreSame(shown, CachedBitmap(fill), "the picture replaced the bitmap the window shows");
    }

    [TestMethod]
    public void AHiddenSubtreeDrawnBetweenFrames_StillLeavesItsWindowAsleep()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        var fill = new Fill { Width = 50, Height = 50 };
        var scroll = new ScrollViewer
        {
            VerticalScroll = ScrollMode.Auto,
            Content = new StackPanel().Vertical().Children(fill, new Border { Width = 50, Height = 1000 }),
        };
        var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        window.Content = scroll;
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(WIDTH, HEIGHT, 1.0, hasAlpha: false));
        window.PerformLayout();
        window.RenderFrameToSurface(surface);
        scroll.SetScrollOffsets(0, 300);
        for (int frame = 0; frame < 2; frame++)
        {
            window.PerformLayout();
            window.RenderFrameToSurface(surface);
        }

        fill.InvalidateVisual();
        Assert.IsEmpty(window.RenderDirtyQueue.Queued, "the element has to be outside the window for this case");

        int before = fill.RenderCount;
        using var picture = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(50, 50, 1.0, hasAlpha: true));
        using (var context = factory.CreateContext(picture))
        {
            context.BeginFrame(picture);
            context.Translate(-fill.Bounds.X, -fill.Bounds.Y);
            fill.Render(context);
            context.EndFrame();
        }

        Assert.AreEqual(before + 1, fill.RenderCount, "the picture has to show the element");
        fill.InvalidateVisual();
        Assert.IsEmpty(window.RenderDirtyQueue.Queued, "a picture of the element made the window repaint for it");
    }

    private static object? CachedBitmap(UIElement element)
        => typeof(UIElement).GetField("_cache", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(element);
}
