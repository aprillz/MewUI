using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

[TestClass]
[DoNotParallelize]
public sealed class TextBlockLayoutCostTests
{
    [TestMethod]
    public void SteadyStateFramesDoNotRebuildTheLayout()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var previousFactory = Application.DefaultGraphicsFactory;
        using var gdi = new GdiGraphicsFactory();
        using var factory = new CountingGraphicsFactory(gdi);
        Application.DefaultGraphicsFactory = factory;
        try
        {
            var block = new TextBlock().Text("Steady state label");
            using var window = HeadlessWindow.Create(300, 120);
            window.Content = block;

            RenderFrame(window, factory);
            factory.Reset();

            for (int frame = 0; frame < 5; frame++)
            {
                RenderFrame(window, factory);
            }

            Assert.AreEqual(0, factory.MeasureTextCalls,
                "Repainting an unchanged TextBlock re-measured text.");
            Assert.AreEqual(0, factory.CreateTextLayoutCalls,
                "Repainting an unchanged TextBlock rebuilt a backend layout.");
        }
        finally
        {
            Application.DefaultGraphicsFactory = previousFactory;
        }
    }

    [TestMethod]
    public void PlainLabelLayoutStaysOnTheFastPath()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var previousFactory = Application.DefaultGraphicsFactory;
        using var gdi = new GdiGraphicsFactory();
        using var factory = new CountingGraphicsFactory(gdi);
        Application.DefaultGraphicsFactory = factory;
        try
        {
            var block = new TextBlock().Text("A plain single line label");
            using var window = HeadlessWindow.Create(300, 120);
            window.Content = block;
            factory.Reset();

            RenderFrame(window, factory);

            // The fast path keeps the layout to a single whole-string measurement.
            Assert.IsLessThanOrEqualTo(4, factory.MeasureTextCalls,
                $"Plain label cost {factory.MeasureTextCalls} measure calls.");
        }
        finally
        {
            Application.DefaultGraphicsFactory = previousFactory;
        }
    }

    [TestMethod]
    [DataRow(TextAlignment.Center, TextWrapping.NoWrap, TextTrimming.None)]
    [DataRow(TextAlignment.Right, TextWrapping.NoWrap, TextTrimming.None)]
    [DataRow(TextAlignment.Left, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis)]
    [DataRow(TextAlignment.Left, TextWrapping.Wrap, TextTrimming.None)]
    [DataRow(TextAlignment.Center, TextWrapping.Wrap, TextTrimming.CharacterEllipsis)]
    public void DrawingTextThatFits_UsesTheLayoutMeasureMade(TextAlignment alignment, TextWrapping wrapping, TextTrimming trimming)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var previousFactory = Application.DefaultGraphicsFactory;
        using var gdi = new GdiGraphicsFactory();
        using var factory = new CountingGraphicsFactory(gdi);
        Application.DefaultGraphicsFactory = factory;
        try
        {
            var block = new TextBlock
            {
                Text = "Some words that take more than one line when they wrap in a box this wide",
                TextAlignment = alignment,
                TextWrapping = wrapping,
                TextTrimming = trimming,
            };
            using var window = HeadlessWindow.Create(wrapping == TextWrapping.Wrap ? 200 : 900, 200);
            window.Content = block;
            window.PerformLayout();
            factory.Reset();

            RenderFrame(window, factory);

            Assert.AreEqual(0, factory.MeasureTextCalls, "drawing laid the text out again");
        }
        finally
        {
            Application.DefaultGraphicsFactory = previousFactory;
        }
    }

    [TestMethod]
    [DataRow(TextAlignment.Center, "Caption")]
    [DataRow(TextAlignment.Right, "Caption")]
    [DataRow(TextAlignment.Center, "Caption  ")]
    [DataRow(TextAlignment.Right, "Caption  ")]
    public void AlignedLine_IsDrawnWhereTheEngineAlignsIt(TextAlignment alignment, string text)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var previousFactory = Application.DefaultGraphicsFactory;
        using var factory = new GdiGraphicsFactory();
        Application.DefaultGraphicsFactory = factory;
        try
        {
            // An explicit break takes the path where the engine aligns every line itself.
            CollectionAssert.AreEqual(FirstInkColumns(text + "\n"), FirstInkColumns(text));
        }
        finally
        {
            Application.DefaultGraphicsFactory = previousFactory;
        }

        int[] FirstInkColumns(string content)
        {
            using var window = HeadlessWindow.Create(300, 120);
            window.Background = Color.White;
            window.Content = new TextBlock
            {
                Text = content,
                TextAlignment = alignment,
                Foreground = Color.Black,
                VerticalAlignment = VerticalAlignment.Top,
            };
            window.PerformLayout();
            using var surface = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(300, 120, 1));
            window.RenderFrameToSurface(surface);
            byte[] pixels = new byte[300 * 120 * 4];
            Assert.IsTrue(factory.TryReadPixels(surface, pixels, 300 * 4));
            var columns = Enumerable.Range(0, 300)
                .Where(column => Enumerable.Range(0, 120).Any(row => pixels[(row * 300 + column) * 4] < 128))
                .ToArray();
            Assert.AreNotEqual(0, columns.Length, "nothing was drawn");
            return [columns[0], columns[^1]];
        }
    }

    private static void RenderFrame(Window window, IGraphicsFactory factory)
    {
        window.PerformLayout();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(300, 120, 1));
        window.RenderFrameToSurface(surface);
    }
}
