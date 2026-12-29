using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Direct2D;

namespace MewUI.Test.Rendering;

[TestClass]
[DoNotParallelize]
public sealed class Direct2DRoundedRectangleTests
{
    private const int Width = 608;
    private const int Height = 304;

    [TestMethod]
    [DataRow(1.0)]
    [DataRow(1.5)]
    [DataRow(2.0)]
    public void TranslatedPill_FollowsTheCircleAtDeviceResolution(double dpi)
    {
        byte[] pixels = Render(dpi, context =>
        {
            context.Translate(8, 6);
            context.FillRoundedRectangle(new Rect(4, 2, 100, 36), 18, 18, Color.White);
            // A subsequent native draw still uses the same transform and DPI.
            context.FillRectangle(new Rect(4, 40, 2, 2), Color.White);
        });

        int left = (int)(12 * dpi);
        int top = (int)(8 * dpi);
        int radius = (int)(18 * dpi);
        int right = left + (int)(100 * dpi);
        Assert.IsGreaterThanOrEqualTo(252, Alpha(pixels, left, top + radius));
        Assert.IsGreaterThanOrEqualTo(252, Alpha(pixels, right - 1, top + radius));
        Assert.AreEqual(0, Alpha(pixels, right, top + radius));
        Assert.AreEqual(0, Alpha(pixels, left + radius, top - 1));
        Assert.AreEqual(255, Alpha(pixels, left, (int)(46 * dpi)));

        // Estimate the true area covered by the arc independently of the shader's distance ramp.
        for (int y = 0; y < radius; y++)
        {
            for (int x = 0; x < radius; x++)
            {
                int expected = CircleAlpha(radius - x, radius - y, radius);
                int actual = Alpha(pixels, left + x, top + y);
                Assert.IsLessThanOrEqualTo(15, Math.Abs(actual - expected),
                    $"Corner ({x}, {y}) at {dpi}x, expected alpha near {expected}, got {actual}.");
            }
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WholePixelScroll_MatchesDrawingTheRoundedButtonAtItsFinalPosition(bool horizontal)
    {
        const double dpi = 1.25;
        const double scroll = 16 / dpi;

        byte[] Draw(bool replay) => Render(dpi, context =>
        {
            // The recorded button starts at 116 px. Its inset stroke is centred
            // at 116.5 px and must land at 100.5 px after moving 16 pixels.
            double start = replay ? 116 / dpi : 100 / dpi;
            var bounds = horizontal
                ? new Rect(start, 22 / dpi, 35 / dpi, 240 / dpi)
                : new Rect(22 / dpi, start, 331 / dpi, 35 / dpi);
            if (replay)
                context.Translate(horizontal ? -scroll : 0, horizontal ? 0 : -scroll);
            context.FillRoundedRectangle(bounds.Deflate(new Thickness(.5 / dpi)), 3.6, 3.6,
                Color.FromRgb(232, 232, 232));
            context.DrawRoundedRectangle(bounds, 4, 4, Color.FromRgb(195, 198, 205), 1, strokeInset: true);
        });

        CollectionAssert.AreEqual(Draw(false), Draw(true));
    }

    [TestMethod]
    public void ThinInsetStroke_AppliesOpacityOnceAndLeavesTheInteriorTransparent()
    {
        byte[] pixels = Render(1, context =>
        {
            context.GlobalAlpha = 0.5f;
            var red = Color.FromArgb(192, 255, 0, 0);
            context.DrawRoundedRectangle(new Rect(8, 8, 368, 144), 26, 26, red, 1, strokeInset: true);
        });

        // Check both sides of the joins between the curved ends and the straight side strips.
        foreach (int y in new[] { 33, 34, 80, 125, 126 })
        {
            Assert.IsLessThanOrEqualTo(1, Math.Abs(96 - Alpha(pixels, 8, y)), $"Left edge at y={y}");
            Assert.IsLessThanOrEqualTo(1, Math.Abs(96 - Alpha(pixels, 375, y)), $"Right edge at y={y}");
        }
        Assert.AreEqual(96, Alpha(pixels, 192, 8));
        Assert.AreEqual(96, (int)pixels[(8 * Width + 192) * 4 + 2]); // Premultiplied red.
        Assert.AreEqual(96, Alpha(pixels, 192, 151));
        Assert.AreEqual(0, Alpha(pixels, 192, 7));
        Assert.AreEqual(0, Alpha(pixels, 192, 9));
        Assert.AreEqual(0, Alpha(pixels, 192, 80));
        Assert.AreEqual(0, Alpha(pixels, 8, 8));
    }

    [TestMethod]
    public void LargeOutline_LeavesTheFillVisibleAndHasNoSeamAtTheBandBoundaries()
    {
        byte[] pixels = Render(1, context =>
        {
            context.FillRoundedRectangle(new Rect(10, 8, 540, 280), 26, 26, Color.White);
            context.DrawRoundedRectangle(new Rect(10, 8, 540, 280), 26, 26,
                Color.FromArgb(128, 0, 0, 0), 2, strokeInset: true);
            context.FillRoundedRectangle(new Rect(562, 8, 32, 32), 8, 8, Color.FromArgb(64, 0, 0, 255));
        });

        for (int y = 34; y < 262; y++)
        {
            Assert.AreEqual(127, (int)pixels[(y * Width + 10) * 4]);
            Assert.AreEqual(127, (int)pixels[(y * Width + 549) * 4]);
            Assert.AreEqual(255, (int)pixels[(y * Width + 12) * 4]);
        }
        Assert.AreEqual(127, (int)pixels[(8 * Width + 120) * 4]);
        Assert.AreEqual(127, (int)pixels[(287 * Width + 120) * 4]);
        Assert.AreEqual(255, (int)pixels[(145 * Width + 280) * 4]);
        Assert.AreEqual(64, Alpha(pixels, 578, 24));
        Assert.AreEqual(0, Alpha(pixels, 560, 24));
    }

    [TestMethod]
    public void EllipticalCorners_KeepBothRadii()
    {
        byte[] pixels = Render(1, context =>
            context.FillRoundedRectangle(new Rect(8, 8, 64, 32), 30, 4, Color.White));

        Assert.AreEqual(0, Alpha(pixels, 14, 8));
        Assert.AreEqual(255, Alpha(pixels, 9, 13));
        Assert.AreEqual(255, Alpha(pixels, 40, 8));
    }

    private static int CircleAlpha(int x, int y, int radius)
    {
        const int Samples = 16;
        int covered = 0;
        for (int i = 0; i < Samples; i++)
        {
            double dx = x - (i + 0.5) / Samples;
            for (int j = 0; j < Samples; j++)
            {
                double dy = y - (j + 0.5) / Samples;
                if (dx * dx + dy * dy <= radius * radius) covered++;
            }
        }

        return (int)Math.Round(covered * 255.0 / (Samples * Samples));
    }

    private static int Alpha(byte[] pixels, int x, int y) => pixels[(y * Width + x) * 4 + 3];

    private static byte[] Render(double dpi, Action<IGraphicsContext> draw)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Direct2D is only available on Windows.");
        }

        using var factory = new Direct2DGraphicsFactory();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(Width, Height, dpi, hasAlpha: true));
        Assert.IsInstanceOfType<Direct2DGpuPixelRenderSurface>(surface);
        using (var context = factory.CreateContext(surface))
        {
            context.BeginFrame(surface);
            context.Clear(Color.Transparent);
            draw(context);
            context.EndFrame();
        }

        var pixels = new byte[Width * Height * 4];
        Assert.IsTrue(factory.TryReadPixels(surface, pixels, Width * 4));
        return pixels;
    }
}
