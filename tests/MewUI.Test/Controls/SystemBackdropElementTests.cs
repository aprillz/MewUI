using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using Aprillz.MewUI.Rendering;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A <see cref="SystemBackdropElement"/> asks its window for a material on its own box, and clears that box where the
/// material shows; elsewhere, and inside a faded part of the tree, its fallback brush fills the box.
/// </summary>
[TestClass]
public sealed class SystemBackdropElementTests
{
    private static readonly Color _fallback = Color.FromArgb(255, 30, 60, 90);

    private sealed class EraseRecorder : NoOpGraphicsContext, ITransparentShapeEraseContext
    {
        internal List<(Rect Box, CornerRadius Corners)> Erased { get; } = [];

        internal List<Rect> Filled { get; } = [];

        public bool TryEraseShape(Rect box, CornerRadius corners)
        {
            Erased.Add((box, corners));
            return true;
        }

        public override void FillRectangle(Rect rect, Brush brush) => Filled.Add(rect);

        public override void FillRectangle(Rect rect, Color color) => Filled.Add(rect);
    }

    private static (Window Window, HeadlessWindowBackend Backend) CreateWindow(
        UIElement content,
        bool allowsTransparency = true,
        bool showsMaterial = false)
    {
        var backend = new HeadlessWindowBackend();
        var window = new Window { AllowsTransparency = allowsTransparency };
        backend.ShowsMaterialFor = showsMaterial ? window : null;
        window.AttachBackend(backend);
        window.SetClientSizeDip(300, 200);
        window.Content = content;
        window.PerformLayout();
        return (window, backend);
    }

    private static SystemBackdropElement CreateElement(SystemBackdrop? material = null) => new()
    {
        Margin = new Thickness(20, 30, 40, 50),
        SystemBackdrop = material ?? SystemBackdrop.Acrylic,
        CornerRadius = new CornerRadius(8),
        BackdropFallbackBrush = new SolidColorBrush(_fallback),
    };

    [TestMethod]
    public void TheWindowAsksForTheMaterialOnTheElementsBox()
    {
        var element = CreateElement();
        var (window, backend) = CreateWindow(element);

        Assert.AreEqual(SystemMaterial.Acrylic, backend.RequestedMaterial);
        Assert.AreEqual(new SystemBackdropArea(element.Bounds, 8), backend.RequestedArea);
        var before = element.Bounds;

        element.Margin = new Thickness(10);
        window.PerformLayout();
        Assert.AreNotEqual(before, element.Bounds);
        Assert.AreEqual(new SystemBackdropArea(element.Bounds, 8), backend.RequestedArea, "the area did not follow the box");

        element.SystemBackdrop = SystemBackdrop.None;
        Assert.AreEqual(SystemMaterial.None, backend.RequestedMaterial);
        Assert.IsNull(backend.RequestedArea);
    }

    [TestMethod]
    public void WithoutTransparency_NoMaterialIsAskedFor()
    {
        var (window, backend) = CreateWindow(CreateElement(), allowsTransparency: false);
        Assert.AreEqual(SystemMaterial.None, backend.RequestedMaterial);

        window.AllowsTransparency = true;
        Assert.AreEqual(SystemMaterial.Acrylic, backend.RequestedMaterial);
    }

    [TestMethod]
    public void TheWindowsOwnMaterialComesFirst()
    {
        var (window, backend) = CreateWindow(CreateElement());

        window.SystemBackdrop = SystemBackdrop.Mica;
        Assert.AreEqual(SystemMaterial.Mica, backend.RequestedMaterial);
        Assert.IsNull(backend.RequestedArea, "the window's material did not cover the whole window");

        window.SystemBackdrop = SystemBackdrop.None;
        Assert.AreEqual(SystemMaterial.Acrylic, backend.RequestedMaterial, "the element's material did not come back");
    }

    [TestMethod]
    public void SeveralElements_ShareOneAreaOverTheirBoxes()
    {
        var first = new SystemBackdropElement { Width = 50, Height = 40, SystemBackdrop = SystemBackdrop.Blur, CornerRadius = new CornerRadius(6) };
        var second = new SystemBackdropElement { Width = 80, Height = 40, SystemBackdrop = SystemBackdrop.Mica };
        var panel = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        panel.Children(first, second);
        var (window, backend) = CreateWindow(panel);

        Assert.AreEqual(SystemMaterial.Blur, backend.RequestedMaterial, "the first element's material");
        Assert.AreEqual(new SystemBackdropArea(first.Bounds.Union(second.Bounds), 0), backend.RequestedArea);

        second.IsVisible = false;
        window.PerformLayout();
        Assert.AreEqual(new SystemBackdropArea(first.Bounds, 6), backend.RequestedArea, "a hidden element kept its box in the area");
    }

    [TestMethod]
    public void AnElementThatLeavesTheWindow_WithdrawsItsMaterial()
    {
        var (window, backend) = CreateWindow(CreateElement());

        window.Content = new Border();
        window.PerformLayout();

        Assert.AreEqual(SystemMaterial.None, backend.RequestedMaterial);
        Assert.IsNull(backend.RequestedArea);
    }

    [TestMethod]
    public void WithoutTheMaterial_TheFallbackBrushFillsTheBox()
    {
        var element = CreateElement();
        CreateWindow(element);

        var context = new EraseRecorder();
        element.Render(context);

        Assert.IsEmpty(context.Erased, "cleared with no material behind the window");
        CollectionAssert.Contains(context.Filled, element.Bounds, "the fallback brush did not fill the box");
    }

    [TestMethod]
    public void WhereTheMaterialShows_TheBoxIsCleared()
    {
        var element = CreateElement();
        var (window, _) = CreateWindow(element, showsMaterial: true);
        Assert.AreEqual(SystemMaterial.Acrylic, window.ActualSystemBackdrop);

        var shown = new EraseRecorder();
        element.Render(shown);
        Assert.HasCount(1, shown.Erased);
        Assert.AreEqual(element.Bounds, shown.Erased[0].Box);
        Assert.AreEqual(new CornerRadius(8), shown.Erased[0].Corners);
        Assert.IsEmpty(shown.Filled, "the fallback brush was drawn over the material");
    }

    [TestMethod]
    public void AnOpaqueParent_OpensNoScopeOverTheElement()
    {
        var element = CreateElement();
        var parent = new Border { Background = Color.FromArgb(255, 250, 250, 250), Child = element };
        CreateWindow(parent);
        Assert.IsFalse(parent.OpensOpaqueBackdropScope, "a scope held in a layer would keep the box from being cleared");

        element.SystemBackdrop = SystemBackdrop.None;
        Assert.IsTrue(parent.OpensOpaqueBackdropScope, "the scope did not come back without the material");
    }

    [TestMethod]
    public void InsideAFadedParent_TheFallbackBrushFillsTheBox()
    {
        var element = CreateElement();
        var parent = new Grid { Opacity = 0.5 };
        parent.Children(element);
        var (window, _) = CreateWindow(parent, showsMaterial: true);
        Assert.AreEqual(SystemMaterial.Acrylic, window.ActualSystemBackdrop);

        var context = new EraseRecorder();
        element.Render(context);

        Assert.IsEmpty(context.Erased, "cleared inside a faded parent, whose group would not let the material through");
        CollectionAssert.Contains(context.Filled, element.Bounds);
    }
}
