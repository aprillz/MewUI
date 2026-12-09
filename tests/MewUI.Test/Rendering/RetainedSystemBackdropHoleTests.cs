using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Rendering;

/// <summary>
/// A <see cref="SystemBackdropElement"/> in the retained scene: on a backend that cannot clear its box, the fallback
/// brush fills it under the child, as in the frame drawn straight from the visuals.
/// Not parallelizable: assigns the process-wide Application.DefaultGraphicsFactory.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class RetainedSystemBackdropHoleTests
{
    private const int WIDTH = 200;
    private const int HEIGHT = 150;

    [TestMethod]
    public void ABackendThatCannotClear_FillsTheFallbackBrushUnderTheChild()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var fallback = Color.FromArgb(255, 200, 20, 120);
        var child = new Border { Width = 20, Height = 20, Background = Color.FromArgb(255, 10, 200, 10) };
        var element = new SystemBackdropElement
        {
            Width = 100,
            Height = 80,
            SystemBackdrop = SystemBackdrop.Acrylic,
            BackdropFallbackBrush = new SolidColorBrush(fallback),
            Child = child,
        };
        var root = new Border { Background = Color.FromArgb(255, 255, 255, 255), Child = element };

        var previous = Application.DefaultGraphicsFactory;
        using var factory = new GdiGraphicsFactory();
        Application.DefaultGraphicsFactory = factory;
        try
        {
            var window = HeadlessWindow.Create(WIDTH, HEIGHT);
            window.Content = root;
            window.PerformLayout();
            using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(WIDTH, HEIGHT, 1.0, hasAlpha: false));
            window.RenderFrameToSurface(surface);

            var box = element.Bounds;
            Assert.AreEqual(fallback, PixelAt(surface, (int)box.Right - 3, (int)box.Bottom - 3), "the corner of the box away from the child");
            Assert.AreEqual(child.Background, PixelAt(surface, (int)(child.Bounds.X + 10), (int)(child.Bounds.Y + 10)), "the child");
            Assert.AreEqual(Color.FromArgb(255, 255, 255, 255), PixelAt(surface, (int)box.Right + 2, (int)box.Bottom + 2), "beside the box");
        }
        finally
        {
            Application.DefaultGraphicsFactory = previous;
        }
    }

    private static Color PixelAt(IRenderSurface surface, int x, int y)
    {
        ReadOnlySpan<byte> pixels = ((ICpuPixelSurface)surface).GetReadOnlyPixelSpan();
        int offset = (y * WIDTH + x) * 4;
        return Color.FromArgb(255, pixels[offset + 2], pixels[offset + 1], pixels[offset]);
    }
}
