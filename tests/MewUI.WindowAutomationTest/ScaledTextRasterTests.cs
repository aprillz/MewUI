using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace MewUI.WindowAutomationTest;

/// <summary>
/// Text under a scaling transform is rasterized at the size it is seen at: it has the size and the edge sharpness of
/// the same glyph drawn with a larger font, which its unscaled bitmap enlarged to that size does not.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ScaledTextRasterTests
{
    private const int SIZE = 220;
    private const double BASE_FONT_SIZE = 14;
    private const int INK_THRESHOLD = 32;
    private const int SOLID_THRESHOLD = 224;
    // Grid fitting and where a glyph lands within a pixel move its ink box by about this much.
    private const int MAX_INK_BOX_DIFFERENCE_PX = 3;
    // Soft edge pixels the scaled glyph may have against the larger font's; an enlarged bitmap has several times as many.
    private const double MAX_SOFT_EDGE_RATIO = 1.5;

    [TestMethod]
    [DataRow(3.0)]
    [DataRow(2.5)]
    [DataRow(1.75)]
    public Task TextUnderAScale_IsRasterizedAtItsFinalSize(double scale) => CaptureScene.RunAsync(async scene =>
    {
        var window = await scene.ShowAsync(new Border { Background = Color.White });
        var factory = window.GraphicsFactory;
        using var renderScope = factory.AcquireBackgroundRenderScope();

        var dpiScale = window.DpiScale;
        var reference = Coverage(factory, dpiScale, context => DrawGlyph(context, BASE_FONT_SIZE * scale));
        var scaled = Coverage(factory, dpiScale, context =>
        {
            context.Scale(scale, scale);
            DrawGlyph(context, BASE_FONT_SIZE);
        });

        var referenceBox = InkBox(reference);
        var scaledBox = InkBox(scaled);
        int referenceEdges = SoftEdgePixels(reference);
        int scaledEdges = SoftEdgePixels(scaled);
        string report = $"{factory.Backend} x{scale} at {dpiScale}: ink {scaledBox.Width}x{scaledBox.Height} against " +
            $"{referenceBox.Width}x{referenceBox.Height}, soft edge pixels {scaledEdges} against {referenceEdges}";
        Console.Error.WriteLine($"[scaled-text] {report}");

        Assert.IsTrue(referenceBox.Width > 0 && scaledBox.Width > 0, $"a glyph drew no ink: {report}");
        Assert.IsLessThanOrEqualTo(MAX_INK_BOX_DIFFERENCE_PX, Math.Abs(scaledBox.Width - referenceBox.Width), report);
        Assert.IsLessThanOrEqualTo(MAX_INK_BOX_DIFFERENCE_PX, Math.Abs(scaledBox.Height - referenceBox.Height), report);
        Assert.IsLessThanOrEqualTo(referenceEdges * MAX_SOFT_EDGE_RATIO, scaledEdges, report);
    });

    private static void DrawGlyph(IGraphicsContext context, double fontSize)
    {
        var block = new TextBlock { Text = "R", FontSize = fontSize, Foreground = Color.Black };
        block.Measure(Size.Infinity);
        // Roomier than the glyph, so its ink is never cut by the box.
        block.Arrange(new Rect(4, 4, fontSize * 3, fontSize * 3));
        block.RenderDetached(context);
    }

    /// <summary>The darkness of each pixel of a glyph drawn black on white.</summary>
    private static byte[] Coverage(IGraphicsFactory factory, double dpiScale, Action<IGraphicsContext> draw)
    {
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(SIZE, SIZE, dpiScale, hasAlpha: false));
        using (var context = factory.CreateContext(surface))
        {
            context.BeginFrame(surface);
            try
            {
                context.Clear(Color.White);
                draw(context);
            }
            finally
            {
                context.EndFrame();
            }
        }

        var pixels = new byte[SIZE * SIZE * 4];
        if (!((IRenderDevice)factory).TryReadPixels(surface, pixels, SIZE * 4))
        {
            Assert.Inconclusive($"{factory.Backend} cannot read an offscreen surface back.");
        }

        var coverage = new byte[SIZE * SIZE];
        for (int index = 0; index < coverage.Length; index++)
        {
            coverage[index] = (byte)(255 - pixels[(index * 4) + 1]);
        }

        return coverage;
    }

    /// <summary>Pixels partly covered by the glyph; a magnified bitmap spreads each of its edges over several of them.</summary>
    private static int SoftEdgePixels(byte[] coverage)
    {
        int count = 0;
        foreach (byte value in coverage)
        {
            if (value >= INK_THRESHOLD && value < SOLID_THRESHOLD)
            {
                count++;
            }
        }

        return count;
    }

    private static (int Width, int Height) InkBox(byte[] coverage)
    {
        int left = SIZE, top = SIZE, right = -1, bottom = -1;
        for (int row = 0; row < SIZE; row++)
        {
            for (int column = 0; column < SIZE; column++)
            {
                if (coverage[(row * SIZE) + column] >= INK_THRESHOLD)
                {
                    left = Math.Min(left, column);
                    top = Math.Min(top, row);
                    right = Math.Max(right, column);
                    bottom = Math.Max(bottom, row);
                }
            }
        }

        return right < 0 ? (0, 0) : (right - left + 1, bottom - top + 1);
    }
}
