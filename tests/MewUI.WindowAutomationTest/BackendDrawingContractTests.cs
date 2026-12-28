using System.Numerics;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Retained;

namespace MewUI.WindowAutomationTest;

/// <summary>
/// What every backend of every platform draws alike: an opacity scope fades its drawing once as a group,
/// a pen strokes with an image brush, and a visual that reads its transform draws again at a new scale.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class BackendDrawingContractTests
{
    private const int SIZE = 60;
    private const int TOLERANCE = 3;
    private static readonly Color _red = Color.FromRgb(220, 30, 30);

    // Half the red over white.
    private static readonly Color _halfRed = Color.FromRgb(238, 143, 143);

    [TestMethod]
    public Task SolidFills_KeepTheirOwnColorsAndAlphaWithinOneFrame() => CaptureScene.RunAsync(async scene =>
    {
        var window = await scene.ShowAsync(new Border { Background = Color.White }, activate: false);
        var factory = window.GraphicsFactory;
        static Color Tile(int x, int y) => Color.FromRgb((byte)(x * 12), (byte)(y * 12), 90);
        var pixels = DrawOffscreen(factory, context =>
        {
            for (int y = 0; y < 19; y++)
            {
                for (int x = 0; x < 20; x++)
                {
                    context.FillRectangle(new Rect(3 * x, 3 * y, 3, 3), Tile(x, y));
                }
            }

            context.GlobalAlpha = 0.5f;
            context.FillRectangle(new Rect(0, 57, 30, 3), _red);
            context.GlobalAlpha = 1;
            context.FillRectangle(new Rect(30, 57, 30, 3), _red);
        });

        for (int y = 0; y < 19; y++)
        {
            for (int x = 0; x < 20; x++)
            {
                AssertClose(Tile(x, y), PixelAt(pixels, 3 * x + 1, 3 * y + 1), $"{factory.Backend}: tile {x},{y}");
            }
        }

        AssertClose(_halfRed, PixelAt(pixels, 15, 58), $"{factory.Backend}: faded fill");
        AssertClose(_red, PixelAt(pixels, 45, 58), $"{factory.Backend}: opaque fill");
    });

    [TestMethod]
    public Task AnOpacityScope_FadesOverlappingFillsOnce() => CaptureScene.RunAsync(async scene =>
    {
        // A GL backend draws offscreen under the context of a window, so one is shown first.
        var window = await scene.ShowAsync(new Border { Background = Color.White });
        var factory = window.GraphicsFactory;
        var pixels = DrawOffscreen(factory, context =>
        {
            context.BeginOpacity(0.5);
            context.FillRectangle(new Rect(0, 0, 40, SIZE), _red);
            context.FillRectangle(new Rect(20, 0, 40, SIZE), _red);
            context.EndOpacity();
        });

        AssertClose(_halfRed, PixelAt(pixels, 10, SIZE / 2), $"{factory.Backend}: one fill under the scope");
        AssertClose(_halfRed, PixelAt(pixels, 30, SIZE / 2), $"{factory.Backend}: two overlapping fills under the scope");
    });

    [TestMethod]
    public Task AnOpacityScopeAControlDraws_FadesOnceInTheWindow() => CaptureScene.RunAsync(async scene =>
    {
        var control = new ScopedFills();
        var window = await scene.ShowAsync(new Border { Background = Color.White, Child = control });
        await Task.Delay(400);

        string backend = window.GraphicsFactory.Backend;
        foreach (bool reference in new[] { true, false })
        {
            var (pixels, width, scale) = CaptureWindow(window, reference);
            string label = reference ? "a frame drawn straight from the visuals" : "a retained frame";
            var bounds = control.Bounds;
            int row = (int)Math.Round((bounds.Y + 20) * scale);
            AssertClose(_halfRed, PixelAt(pixels, width, (int)Math.Round((bounds.X + 10) * scale), row), $"{backend}, {label}: one fill");
            AssertClose(_halfRed, PixelAt(pixels, width, (int)Math.Round((bounds.X + 30) * scale), row), $"{backend}, {label}: two overlapping fills");
        }
    });

    [TestMethod]
    public Task APathStrokedWithAnImageBrush_ShowsTheImage() => CaptureScene.RunAsync(async scene =>
    {
        var window = await scene.ShowAsync(new Border { Background = Color.White });
        var factory = window.GraphicsFactory;
        using var renderScope = factory.AcquireBackgroundRenderScope();
        using var tileSurface = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(8, 8, dpiScale: 1.0, debugName: "StrokeTile"));
        using (var tileContext = factory.CreateContext(tileSurface))
        {
            tileContext.BeginFrame(tileSurface);
            tileContext.FillRectangle(new Rect(0, 0, 8, 8), _red);
            tileContext.EndFrame();
        }

        using var tile = factory.CreateImageView(tileSurface);
        var pixels = DrawOffscreen(factory, context =>
        {
            var line = new PathGeometry();
            line.MoveTo(5, SIZE / 2);
            line.LineTo(SIZE - 5, SIZE / 2);
            context.DrawPath(line, new Pen(new ImageBrush(tile, new Rect(0, 0, 8, 8), new Rect(0, 0, 8, 8)), 20));
        });

        AssertClose(_red, PixelAt(pixels, SIZE / 2, SIZE / 2), $"{factory.Backend}: the middle of the stroke");
    });

    [TestMethod]
    public Task AChildThatReadsItsTransform_DrawsAgainAtANewScale() => CaptureScene.RunAsync(async scene =>
    {
        var child = new ScaleReader();
        var decorator = new TransformDecorator
        {
            Child = child,
            Transform = Matrix3x2.CreateScale(1.5f),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        var window = await scene.ShowAsync(new Border { Background = Color.White, Child = decorator });
        await Task.Delay(400);
        float before = child.LastScale;

        decorator.Transform = Matrix3x2.CreateScale(3f);
        await Task.Delay(400);

        Assert.AreEqual(1.5f, before, 0.01f, $"{window.GraphicsFactory.Backend}: the scale the child first drew at");
        Assert.AreEqual(3f, child.LastScale, 0.01f, $"{window.GraphicsFactory.Backend}: the child did not draw again at the new scale");
    });

    [TestMethod]
    public Task RectangleBatches_MatchIndividualFills() => CaptureScene.RunAsync(async scene =>
    {
        var window = await scene.ShowAsync(new Border { Background = Color.White }, activate: false);
        var factory = window.GraphicsFactory;
        if (!factory.Backend.StartsWith("MewVG", StringComparison.Ordinal) && factory.Backend != "Direct2D")
        {
            Assert.Inconclusive("Requires a backend supporting rectangle batches.");
        }

        var commands = new RenderCommand[300];
        var colors = new Color[commands.Length];
        for (int index = 0; index < commands.Length; index++)
        {
            var rect = new Rect(index % 20 * 3, index / 20 * 2, 4, 3);
            commands[index] = new RenderCommand(RenderCommandKind.FillRectangle, rect, default, default,
                Color.FromRgb((byte)index, 88, 132), 0, 0, -1, -1);
            colors[index] = Color.FromRgb(63, (byte)index, 180);
        }

        byte[] Draw(bool batched) => DrawOffscreen(factory, context =>
        {
            for (int pass = 0; pass < 2; pass++)
            {
                context.Save();
                context.SetClip(new Rect(4, 2, 51, 54));
                context.Translate(0.25, pass * 25 + 0.5);
                if (batched)
                {
                    var batch = (IRectangleBatch)context;
                    Assert.IsTrue(batch.TryFillRectangles(commands, pass == 0 ? default : colors));
                }
                else
                {
                    for (int index = 0; index < commands.Length; index++)
                    {
                        context.FillRectangle(commands[index].Bounds, pass == 0 ? commands[index].Color : colors[index]);
                    }
                }

                context.Restore();
            }
        });

        var expected = Draw(false);
        Assert.AreNotEqual(Color.White, PixelAt(expected, 10, 10));
        Assert.AreNotEqual(PixelAt(expected, 10, 10), PixelAt(expected, 10, 40));
        CollectionAssert.AreEqual(expected, Draw(true));
        Array.Reverse(colors);
        CollectionAssert.AreEqual(Draw(false), Draw(true));

        DrawOffscreen(factory, context =>
        {
            var batch = (IRectangleBatch)context;
            context.BeginOpacity(0.5);
            try
            {
                Assert.IsFalse(batch.TryFillRectangles(commands, default));
            }
            finally
            {
                context.EndOpacity();
            }

            context.GlobalAlpha = 0.5f;
            Assert.IsFalse(batch.TryFillRectangles(commands, default));
            context.GlobalAlpha = 1;
            context.Rotate(0.1);
            Assert.IsFalse(batch.TryFillRectangles(commands, default));
        });
    });

    [TestMethod]
    [DataRow(1.25)]
    [DataRow(1.5)]
    public Task RectangleBatches_MatchAtFractionalDpi(double scale) => CaptureScene.RunAsync(async scene =>
    {
        var window = await scene.ShowAsync(new Border { Background = Color.White }, activate: false);
        var factory = window.GraphicsFactory;
        if (factory.Backend != "Direct2D")
        {
            Assert.Inconclusive("Tests Direct2D sprite coverage.");
        }

        const int width = 640;
        const int height = 420;
        var commands = new RenderCommand[1200];
        for (int i = 0; i < commands.Length; i++)
        {
            var box = new Rect(i % 40 * 10, i / 40 * 9, 8, 7);
            commands[i] = new RenderCommand(RenderCommandKind.FillRectangle, box, default, default,
                Color.FromRgb((byte)i, (byte)(i * 3), 132), 0, 0, -1, -1);
        }

        using var scope = factory.AcquireBackgroundRenderScope();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(width, height, scale, hasAlpha: false));
        using var context = factory.CreateContext(surface);

        byte[] Draw(bool batch)
        {
            context.BeginFrame(surface);
            try
            {
                context.Clear(Color.FromRgb(53, 55, 57));
                if (batch)
                {
                    Assert.IsTrue(((IRectangleBatch)context).TryFillRectangles(commands, default));
                }
                else
                {
                    foreach (var command in commands)
                    {
                        context.FillRectangle(command.Bounds, command.Color);
                    }
                }
            }
            finally
            {
                context.EndFrame();
            }

            var bytes = new byte[width * height * 4];
            Assert.IsTrue(((IRenderDevice)factory).TryReadPixels(surface, bytes, width * 4));
            return bytes;
        }

        var expected = Draw(false);
        var actual = Draw(true);
        int differences = 0;
        int max = 0;
        for (int i = 0; i < actual.Length; i++)
        {
            if (expected[i] != actual[i])
            {
                differences++;
                max = Math.Max(max, Math.Abs(expected[i] - actual[i]));
            }
        }

        Assert.AreEqual(0, differences, $"Maximum channel difference {max}");
    });

    private static byte[] DrawOffscreen(IGraphicsFactory factory, Action<IGraphicsContext> draw)
    {
        // A GL backend renders offscreen only under a current context.
        using var renderScope = factory.AcquireBackgroundRenderScope();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(SIZE, SIZE, 1.0, hasAlpha: false));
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

        return pixels;
    }

    private static (byte[] Pixels, int Width, double Scale) CaptureWindow(Window window, bool reference)
    {
        var factory = window.GraphicsFactory;
        double scale = window.GetDpi() / 96.0;
        int width = (int)Math.Round(window.ClientSize.Width * scale);
        int height = (int)Math.Round(window.ClientSize.Height * scale);
        using var renderScope = factory.AcquireBackgroundRenderScope();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(width, height, scale, hasAlpha: false));
        if (reference)
        {
            window.RenderReferenceFrameToSurface(surface);
        }
        else
        {
            // The first frame into a new surface is whole; the second goes through the kept frame.
            window.RenderFrameToSurface(surface);
            window.RenderFrameToSurface(surface);
        }

        var pixels = new byte[width * height * 4];
        if (!((IRenderDevice)factory).TryReadPixels(surface, pixels, width * 4))
        {
            Assert.Inconclusive($"{factory.Backend} cannot read an offscreen surface back.");
        }

        return (pixels, width, scale);
    }

    private static Color PixelAt(byte[] pixels, int x, int y) => PixelAt(pixels, SIZE, x, y);

    private static Color PixelAt(byte[] pixels, int width, int x, int y)
    {
        int offset = (y * width + x) * 4;
        return Color.FromRgb(pixels[offset + 2], pixels[offset + 1], pixels[offset]);
    }

    private static void AssertClose(Color expected, Color actual, string where)
    {
        bool close = Math.Abs(expected.R - actual.R) <= TOLERANCE &&
            Math.Abs(expected.G - actual.G) <= TOLERANCE &&
            Math.Abs(expected.B - actual.B) <= TOLERANCE;
        Assert.IsTrue(close, $"{where}: expected about {expected}, found {actual}");
    }

    /// <summary>Two overlapping fills under one opacity scope, drawn by the control itself.</summary>
    private sealed class ScopedFills : FrameworkElement
    {
        protected override Size MeasureContent(Size availableSize) => new(60, 40);

        protected override void OnRender(IGraphicsContext context)
        {
            var bounds = Bounds;
            context.BeginOpacity(0.5);
            context.FillRectangle(new Rect(bounds.X, bounds.Y, 40, 40), _red);
            context.FillRectangle(new Rect(bounds.X + 20, bounds.Y, 40, 40), _red);
            context.EndOpacity();
        }
    }

    /// <summary>Notes the scale it is drawn at, as a vector image picking its raster size does.</summary>
    private sealed class ScaleReader : FrameworkElement
    {
        internal float LastScale { get; private set; }

        protected override Size MeasureContent(Size availableSize) => new(40, 30);

        protected override void OnRender(IGraphicsContext context)
        {
            LastScale = context.GetTransform().M11;
            context.FillRectangle(Bounds, Color.FromRgb(30, 120, 200));
        }
    }
}
