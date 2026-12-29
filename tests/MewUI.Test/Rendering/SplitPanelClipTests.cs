using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Rendering;

/// <summary>Content laid out past its pane is neither drawn nor hit outside that pane (issue #334).</summary>
[TestClass]
[DoNotParallelize]
public sealed class SplitPanelClipTests
{
    private const int SIZE = 108;
    private const int SPLITTER = 8;

    [TestMethod]
    [DataRow(Orientation.Horizontal)]
    [DataRow(Orientation.Vertical)]
    public void OverflowingChild_StaysInItsPane(Orientation orientation)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        bool isHorizontal = orientation == Orientation.Horizontal;
        var firstItem = Item(Color.Red);
        var secondItem = Item(Color.Blue);
        secondItem.HorizontalAlignment = isHorizontal ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        secondItem.VerticalAlignment = isHorizontal ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        var panel = new SplitPanel
        {
            Orientation = orientation,
            SplitterThickness = SPLITTER,
            First = new StackPanel { Orientation = orientation }.Children(firstItem),
            Second = secondItem,
        };
        var window = HeadlessWindow.Create(SIZE, SIZE);
        window.Padding = default;
        window.Content = panel;
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(SIZE, SIZE, 1.0, hasAlpha: false));
        using var reference = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(SIZE, SIZE, 1.0, hasAlpha: false));

        foreach (int length in new[] { 50, 20, 0, 80 })
        {
            panel.FirstLength = GridLength.Pixels(length);
            window.PerformLayout();
            window.RenderFrameToSurface(surface);
            window.RenderReferenceFrameToSurface(reference);
            TestBackendSession.AssertSurfacesEqual(reference, surface, SIZE, 0, $"first pane {length}");

            for (int position = 0; position < SIZE; position++)
            {
                bool isInFirst = position < length;
                bool isInSecond = position >= length + SPLITTER;
                var color = PixelAt(surface, position, isHorizontal);
                Assert.AreEqual(isInFirst, color == Color.Red, $"first item at {position}, pane {length}");
                Assert.AreEqual(isInSecond, color == Color.Blue, $"second item at {position}, pane {length}");

                var point = isHorizontal ? new Point(position + 0.5, 10) : new Point(10, position + 0.5);
                var hit = window.HitTest(point);
                Assert.AreEqual(isInFirst, ReferenceEquals(hit, firstItem), $"first hit at {position}, pane {length}");
                Assert.AreEqual(isInSecond, ReferenceEquals(hit, secondItem), $"second hit at {position}, pane {length}");
            }
        }
    }

    [TestMethod]
    [DataRow(96u)]
    [DataRow(120u)]
    [DataRow(144u)]
    public void EveryPixelOfAPane_HitsItsChild_AtFractionalLengths(uint dpi)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        double scale = dpi / 96.0;
        var panel = new SplitPanel { SplitterThickness = SPLITTER, First = new Border(), Second = new Border() };
        var window = HeadlessWindow.Create(SIZE, SIZE);
        window.SetDpi(dpi);
        window.Padding = default;
        window.Content = panel;

        for (int step = 0; step < 20; step++)
        {
            double length = 50 + step * 0.1;
            panel.FirstLength = GridLength.Pixels(length);
            window.PerformLayout();

            for (int pixel = 0; pixel < (int)(SIZE * scale); pixel++)
            {
                var hit = window.HitTest(new Point(pixel / scale, 10));
                Assert.AreNotSame(panel, hit, $"pixel {pixel}, pane {length}");
            }
        }
    }

    [TestMethod]
    public void PaneLongerThanThePanel_StaysInThePanel()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        var panel = new SplitPanel
        {
            Width = 60,
            HorizontalAlignment = HorizontalAlignment.Left,
            SplitterThickness = SPLITTER,
            First = Item(Color.Red),
            Second = new Border { Background = Color.Blue },
            MinSecond = 90,
        };
        var window = HeadlessWindow.Create(SIZE, SIZE);
        window.Padding = default;
        window.Content = panel;
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(SIZE, SIZE, 1.0, hasAlpha: false));
        window.PerformLayout();
        window.RenderFrameToSurface(surface);

        for (int position = SPLITTER; position < SIZE; position++)
        {
            Assert.AreEqual(position < 60, PixelAt(surface, position, isHorizontal: true) == Color.Blue, $"at {position}");
        }
    }

    [TestMethod]
    [DataRow("TextBlock")]
    [DataRow("Label")]
    [DataRow("StackPanel")]
    public void ContentInsideItsPane_KeepsGlyphsThatLeanOut(string kind)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        FrameworkElement content = kind switch
        {
            "Label" => new Label { Text = "jjj", FontSize = 40, FontFamily = "Segoe UI", Foreground = Color.Red },
            "StackPanel" => new StackPanel().Children(LeaningText()),
            _ => LeaningText(),
        };
        content.HorizontalAlignment = HorizontalAlignment.Left;
        var panel = new SplitPanel { SplitterThickness = 20, FirstLength = GridLength.Pixels(20), First = new Border(), Second = content };
        var window = HeadlessWindow.Create(SIZE, SIZE);
        window.Padding = default;
        window.Content = panel;
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(SIZE, SIZE, 1.0, hasAlpha: false));

        window.PerformLayout();
        window.RenderFrameToSurface(surface);
        Assert.IsTrue(HasInk(surface, 36, 40), "the tail of the first letter was cut at the pane edge");

        // Moved half out of the pane, the content no longer fits and stays inside it.
        content.Margin = new Thickness(-15, 0, 0, 0);
        window.PerformLayout();
        window.RenderFrameToSurface(surface);
        Assert.IsFalse(HasInk(surface, 20, 40), "content larger than its pane was drawn over the splitter");
    }

    [TestMethod]
    public void OverflowThatStartsDeepInAPane_IsClippedInTheRetainedFrame()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        var deep = new Border { Width = 20, Height = 20, Background = Color.Red };
        var row = new StackPanel { Orientation = Orientation.Horizontal }.Children(deep);
        var panel = new SplitPanel
        {
            SplitterThickness = SPLITTER,
            FirstLength = GridLength.Pixels(40),
            First = new Border { Child = new Border { Child = row } },
        };
        panel.Second = new Border();
        var window = HeadlessWindow.Create(SIZE, SIZE);
        window.Padding = default;
        window.Content = panel;
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(SIZE, SIZE, 1.0, hasAlpha: false));

        foreach (int width in new[] { 20, 80, 30, 41, 40 })
        {
            deep.Width = width;
            window.PerformLayout();
            window.RenderFrameToSurface(surface);
            for (int position = 0; position < SIZE; position++)
            {
                Assert.AreEqual(position < Math.Min(width, 40), PixelAt(surface, position, isHorizontal: true) == Color.Red, $"at {position}, width {width}");
            }
        }
    }

    private static TextBlock LeaningText() => new() { Text = "jjj", FontSize = 40, FontFamily = "Segoe UI", Foreground = Color.Red };

    // The columns from first up to end hold a pixel redder than the grey of the window and splitter.
    private static bool HasInk(IRenderSurface surface, int first, int end)
    {
        var pixels = (ICpuPixelSurface)surface;
        var data = pixels.GetReadOnlyPixelSpan();
        for (int row = 0; row < SIZE; row++)
        {
            for (int column = first; column < end; column++)
            {
                int offset = row * pixels.StrideBytes + column * 4;
                if (data[offset + 2] - data[offset + 1] > 40)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static Border Item(Color color) => new() { Width = 200, Height = 200, Background = color };

    private static Color PixelAt(IRenderSurface surface, int position, bool isHorizontal)
    {
        var pixels = (ICpuPixelSurface)surface;
        int offset = isHorizontal ? 10 * pixels.StrideBytes + position * 4 : position * pixels.StrideBytes + 40;
        var data = pixels.GetReadOnlyPixelSpan();
        return Color.FromArgb(255, data[offset + 2], data[offset + 1], data[offset]);
    }
}
