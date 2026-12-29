using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Direct2D;
using Aprillz.MewUI.Rendering.Retained;

namespace MewUI.Test.Rendering;

[TestClass]
[DoNotParallelize]
public sealed class Direct2DRoundedMeshTests
{
    private const int Width = 640;
    private const int Height = 360;

    [TestMethod]
    [DataRow(1.0)]
    [DataRow(1.5)]
    [DataRow(2.0)]
    public void MovedSnapshot_AlternatingFillsAndOutlines_UsesMultipleBatches(double dpi)
    {
        // Eighty commands exercise a full batch and a shorter tail. Adjacent shapes
        // overlap so reordering all fills ahead of the outlines changes the result.
        Compare(dpi, new Point(6.25, 4.5), 2, context =>
        {
            for (int i = 0; i < 40; i++)
            {
                var rect = new Rect(4 + i % 8 * 35, 5 + i / 8 * 29, 40, 26);
                double radius = 6 + i % 4;
                context.FillRoundedRectangle(rect, radius, radius,
                    Color.FromArgb(150, (byte)(30 + i * 5), 45, 190));
                context.DrawRoundedRectangle(rect, radius, radius,
                    Color.FromArgb(193, 238, 128, 30), 2, strokeInset: i % 2 == 0);
            }
        });
    }

    [TestMethod]
    public void ClipAndPaintChanges_PreserveOrderAcrossDifferentSizedRuns()
    {
        Compare(1.5, new Point(4, 8), 2, context =>
        {
            context.Save();
            context.SetClip(new Rect(19, 14, 270, 55));
            for (int i = 0; i < 18; i++)
            {
                context.FillRoundedRectangle(new Rect(6 + 16 * i, 6, 25, 86), 8, 8,
                    Color.FromArgb(176, 35, 86, 240));
            }
            context.Restore();

            var brush = new LinearGradientBrush(new Point(5, 0), new Point(310, 0),
                [new GradientStop(0, Color.Black), new GradientStop(1, Color.White)]);
            context.FillRoundedRectangle(new Rect(5, 55, 305, 40), 14, 5, brush);

            for (int i = 0; i < 16; i++)
            {
                context.DrawRoundedRectangle(new Rect(11 + 18 * i, 76, 17, 32), 8, 8,
                    Color.FromArgb(128, 235, 40, 22), 1);
            }
            // A subsequent primitive must see the original DPI and transform.
            context.FillRectangle(new Rect(10, 130, 26, 20), Color.White);
        });
    }

    [TestMethod]
    [DataRow(7, -1, 0)]
    [DataRow(8, -1, 1)]
    [DataRow(8, 7, 0)]
    [DataRow(65, -1, 2)]
    [DataRow(16, 15, 0)]
    [DataRow(80, 79, 1)]
    public void RunLengthAndEllipticalCorners_ReplayOnlyUnsubmittedCommands(int count, int ellipse, int draws)
    {
        Compare(1.25, new Point(3, 5), draws, context =>
        {
            for (int i = 0; i < count; i++)
            {
                var rect = new Rect(i % 10 * 31, i / 10 * 26, 34, 24);
                context.FillRoundedRectangle(rect, 8, i == ellipse ? 4 : 8, Color.FromArgb(145, 81, 141, 51));
            }
        });
    }

    [TestMethod]
    public void TranslucentClippedRun_CullsHiddenCommandsAndKeepsLogicalDrawCounts()
    {
        Compare(1.25, new Point(4.5, 5.25), 1, context =>
        {
            context.Save();
            context.GlobalAlpha = .65f;
            context.SetClip(new Rect(55, 12, 182, 98));
            for (int i = 0; i < 20; i++)
            {
                var rect = new Rect(i % 10 * 31, i / 10 * 36, 29, 32);
                context.FillRoundedRectangle(rect, 8, 8, Color.FromArgb(120, 150, 80, 190));
                context.DrawRoundedRectangle(rect, 8, 8, Color.Black, 1, strokeInset: true);
            }
            context.Restore();
        });
    }

    [TestMethod]
    [DataRow(1, 1)]
    [DataRow(2, 1)]
    [DataRow(7, 1)]
    public void LargeOutlines_ShareOneMeshAndPreserveTranslucentOverlap(int count, int expectedDraws)
    {
        Compare(1, new Point(3.25, 4.5), expectedDraws, context =>
        {
            for (int i = 0; i < count; i++)
            {
                var rect = new Rect(6 + i * 8, 5 + i * 6, 534, 274);
                double radius = 10 + 18.25 * i;
                context.DrawRoundedRectangle(rect, radius, radius,
                    Color.FromArgb((byte)(95 + i * 20), 214, 43, 162), 1 + i % 3, strokeInset: true);
            }
        });
    }

    [TestMethod]
    [DataRow(39.5, 1)]
    [DataRow(39.75, 0)]
    public void InsetCapsules_CompareDiameterAtDevicePrecision(double radius, int expectedDraws)
    {
        // At 125%, subtracting 0.4 DIP twice from 79 and doubling 39.5 - 0.4
        // differ by one double ULP, but describe the same capsule in pixels.
        Compare(1.25, new Point(1.25, 1.5), expectedDraws, context =>
        {
            for (int i = 0; i < 8; i++)
            {
                var rect = new Rect(5 + i % 4 * 115, 6 + i / 4 * 89, 110, 79);
                context.DrawRoundedRectangle(rect, radius, radius, Color.FromArgb(157, 40, 180, 71), 1, strokeInset: true);
            }
        });
    }

    [TestMethod]
    public void LargeOutline_ChangingRadiusMatchesAnalyticCoverageAcrossEveryJoin()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Direct2D is only available on Windows.");
        }

        using var factory = new Direct2DGraphicsFactory();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(Width, Height, 1, hasAlpha: true));
        using var context = (Direct2DGraphicsContext)factory.CreateContext(surface);
        var pixels = new byte[Width * Height * 4];
        const double left = 14.25, top = 22.5, w = 576, h = 304;
        foreach (double radius in new[] { 3, 17.625, 85.5, 151, 8.125 })
        {
            int before = context.RoundedMeshDrawCount;
            context.BeginFrame(surface);
            context.Clear(Color.Transparent);
            context.DrawRoundedRectangle(new Rect(left, top, w, h), radius, radius,
                Color.FromArgb(148, 80, 90, 215), 2, strokeInset: true);
            context.EndFrame();
            Assert.AreEqual(before + 1, context.RoundedMeshDrawCount);
            Assert.IsTrue(factory.TryReadPixels(surface, pixels, Width * 4));

            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                double dx = Math.Abs(x + .5 - left - w * .5) - w * .5 + radius;
                double dy = Math.Abs(y + .5 - top - h * .5) - h * .5 + radius;
                double u = Math.Max(dx, 0), v = Math.Max(dy, 0);
                double d = Math.Sqrt(u * u + v * v) + Math.Min(0, Math.Max(dx, dy)) - radius;
                double alpha = 148 * (Math.Clamp(.5 - d, 0, 1) - Math.Clamp(-1.5 - d, 0, 1));
                byte actual = pixels[(y * Width + x) * 4 + 3];
                if (Math.Abs(actual - alpha) > 2)
                    Assert.Fail($"Radius {radius} at ({x}, {y}): expected alpha {alpha}, got {actual}.");
            }
        }
    }

    private static void Compare(double dpi, Point origin, int expectedDraws, Action<IGraphicsContext> draw)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Direct2D is only available on Windows.");
        }

        using var factory = new Direct2DGraphicsFactory();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(Width, Height, dpi, hasAlpha: true));
        Assert.IsInstanceOfType<Direct2DGpuPixelRenderSurface>(surface);
        using var context = (Direct2DGraphicsContext)factory.CreateContext(surface);
        var expected = new byte[Width * Height * 4];
        var actual = new byte[expected.Length];
        var background = Color.FromArgb(60, 36, 96, 12);

        context.BeginFrame(surface);
        context.Clear(background);
        context.Save();
        context.Translate(origin.X, origin.Y);
        draw(context);
        context.Restore();
        context.EndFrame();
        int calls = context.DrawCallCount, culled = context.CullCount;
        Assert.IsTrue(factory.TryReadPixels(surface, expected, Width * 4));

        context.BeginFrame(surface);
        context.Clear(background);
        var builder = new RenderDataBuilder();
        using var recorder = new RenderDataRecorder(context) { SuppressDrawing = true, Slot = builder };
        draw(recorder);
        Assert.IsTrue(builder.TryBuild(out var data, reuseBuffers: true), builder.RejectionReason);
        RenderData.FrozenSlot? snapshot;
        using (data)
        {
            snapshot = data.FreezeSlot(null);
        }

        Assert.IsNotNull(snapshot);
        int before = context.RoundedMeshDrawCount;
        snapshot.Replay(context, origin, factory);
        context.EndFrame();
        Assert.AreEqual(expectedDraws, context.RoundedMeshDrawCount - before, "Unexpected mesh submission count.");
        Assert.AreEqual(calls, context.DrawCallCount);
        Assert.AreEqual(culled, context.CullCount);
        Assert.IsTrue(factory.TryReadPixels(surface, actual, Width * 4));

        // The mesh may blend into an intermediate BGRA8 surface before source-over.
        // Allow a few units of rounding, but catch gaps, double coverage and stale data.
        for (int i = 0; i < actual.Length; i++)
        {
            if (Math.Abs(actual[i] - expected[i]) > 3)
            {
                Assert.Fail($"Pixel ({i / 4 % Width}, {i / 4 / Width}) channel {i % 4} at {dpi}x: " +
                            $"expected {expected[i]}, got {actual[i]}.");
            }
        }
    }
}
