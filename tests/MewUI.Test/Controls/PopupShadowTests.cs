using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>A popup's shadow has the corners of the box its content shows.</summary>
[TestClass]
public sealed class PopupShadowTests
{
    [TestMethod]
    public void Border_GivesItsOwnCorner()
        => Assert.AreEqual(12, ShadowRadius(new Border { Width = 120, Height = 60, CornerRadius = 12, Background = Color.White }));

    [TestMethod]
    public void TemplatedControl_GivesTheCornerItsTemplateDraws()
    {
        var content = new ContentControl
        {
            Width = 120,
            Height = 60,
            CornerRadius = 3,
            Template = new DelegateControlTemplate<ContentControl>(static (_, _) => new Border { CornerRadius = 12, Background = Color.White }),
        };
        Assert.AreEqual(12, ShadowRadius(content));
    }

    [TestMethod]
    public void TemplatedControl_KeepsItsCornerWhereTheRootShowsNoBox()
    {
        var content = new ContentControl
        {
            Width = 120,
            Height = 60,
            CornerRadius = 7,
            Template = new DelegateControlTemplate<ContentControl>(static (_, _) => new Grid()),
        };
        Assert.AreEqual(7, ShadowRadius(content));
    }

    [TestMethod]
    public void PanelContent_KeepsTheThemeCorner()
    {
        var content = new Grid { Width = 120, Height = 60 };
        double radius = ShadowRadius(content);
        Assert.AreEqual(content.ThemeInternal.Metrics.ControlCornerRadius, radius);
        Assert.AreNotEqual(0, radius);
    }

    private static double ShadowRadius(FrameworkElement content)
    {
        var owner = new Border { Width = 40, Height = 20 };
        var window = HeadlessWindow.Create();
        window.Content = owner;
        window.PerformLayout();
        var popup = new Popup { Content = content, PlacementTarget = owner };
        popup.IsOpen = true;
        window.PerformLayout();

        var chrome = content.Parent as PopupChrome;
        Assert.IsNotNull(chrome, "the popup did not open");
        var context = new ShadowContext();
        chrome.Render(context);
        popup.IsOpen = false;
        Assert.IsNotNull(context.Radius, "the popup drew no shadow");
        return context.Radius.Value;
    }

    private sealed class ShadowContext : NoOpGraphicsContext
    {
        public double? Radius { get; private set; }

        public override void DrawBoxShadow(Rect bounds, double cornerRadius, double blurRadius, Color shadowColor, double offsetX = 0, double offsetY = 0)
            => Radius ??= cornerRadius;
    }
}
