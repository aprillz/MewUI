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

    private static Border Item(Color color) => new() { Width = 200, Height = 200, Background = color };

    private static Color PixelAt(IRenderSurface surface, int position, bool isHorizontal)
    {
        var pixels = (ICpuPixelSurface)surface;
        int offset = isHorizontal ? 10 * pixels.StrideBytes + position * 4 : position * pixels.StrideBytes + 40;
        var data = pixels.GetReadOnlyPixelSpan();
        return Color.FromArgb(255, data[offset + 2], data[offset + 1], data[offset]);
    }
}
