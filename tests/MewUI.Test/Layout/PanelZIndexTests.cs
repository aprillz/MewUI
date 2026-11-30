using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Layout;

/// <summary>A z-index moves a child among its siblings on screen and leaves layout and focus order alone.</summary>
[TestClass]
[DoNotParallelize]
public sealed class PanelZIndexTests
{
    private const int WIDTH = 100;
    private const int HEIGHT = 60;

    private static Border Layer(Color color) => new() { Background = color };

    private static List<Element> PaintOrder(Panel panel)
    {
        var order = new List<Element>();
        panel.VisitChildrenInPaintOrder(child =>
        {
            order.Add(child);
            return true;
        });
        return order;
    }

    [TestMethod]
    public void PaintOrder_FollowsZIndexAndKeepsTheListOrderBetweenEqualValues()
    {
        var first = Layer(Color.Red).ZIndex(1);
        var second = Layer(Color.Green);
        var third = Layer(Color.Blue).ZIndex(1);
        var fourth = Layer(Color.White).ZIndex(-1);
        var grid = new Grid().Children(first, second, third, fourth);

        CollectionAssert.AreEqual(new Element[] { fourth, second, first, third }, PaintOrder(grid));
        CollectionAssert.AreEqual(new Element[] { first, second, third, fourth }, grid.Children.ToArray());

        var visited = new List<Element>();
        ((IVisualTreeHost)grid).VisitChildren(child =>
        {
            visited.Add(child);
            return true;
        });
        CollectionAssert.AreEqual(new Element[] { first, second, third, fourth }, visited, "focus and automation keep the list order");

        Panel.SetZIndex(first, 0);
        grid.Remove(fourth);
        CollectionAssert.AreEqual(new Element[] { first, second, third }, PaintOrder(grid));
    }

    [TestMethod]
    public void ChildThatArrivesWithAZIndex_IsOrdered()
    {
        var late = Layer(Color.Red).ZIndex(-1);
        var resident = Layer(Color.Green);
        var grid = new Grid().Children(resident);
        Assert.HasCount(1, PaintOrder(grid));

        grid.Add(late);

        CollectionAssert.AreEqual(new Element[] { late, resident }, PaintOrder(grid));
    }

    [TestMethod]
    public void HitTest_TakesTheTopmost()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var bottom = Layer(Color.Red);
        var top = Layer(Color.Green);
        var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        window.Content = new Grid().Children(bottom, top);
        window.PerformLayout();
        Assert.AreSame(top, window.HitTest(new Point(50, 30)));

        bottom.ZIndex(1);

        Assert.AreSame(bottom, window.HitTest(new Point(50, 30)));
    }

    [TestMethod]
    public void ChangedZIndex_RepaintsTheRetainedFrame()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        var bottom = Layer(Color.Red);
        bottom.Margin = new Thickness(0, 0, 20, 10);
        var top = Layer(Color.Green);
        top.Margin = new Thickness(20, 10, 0, 0);
        var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        window.Content = new Grid().Children(bottom, top);
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(WIDTH, HEIGHT, 1.0, hasAlpha: false));
        using var reference = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(WIDTH, HEIGHT, 1.0, hasAlpha: false));
        window.PerformLayout();
        window.RenderFrameToSurface(surface);

        foreach (int zIndex in new[] { 1, 0 })
        {
            bottom.ZIndex(zIndex);
            window.PerformLayout();
            window.RenderFrameToSurface(surface);
            window.RenderReferenceFrameToSurface(reference);
            TestBackendSession.AssertSurfacesEqual(reference, surface, WIDTH, 0, $"after z-index {zIndex}");
        }
    }
}
