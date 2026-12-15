using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// An element is hot while a part of it holds the mouse, wherever the pointer is: a templated slider keeps its
/// hot look while its thumb is dragged off it, and loses it when the drag ends away from it.
/// </summary>
[TestClass]
public sealed class CaptureKeepsOwnerHotTests
{
    private static readonly Color REST = Color.FromRgb(10, 20, 30);
    private static readonly Color HOT = Color.FromRgb(200, 100, 50);

    [TestMethod]
    public void AnElement_IsHotWhileAnElementInsideItHoldsTheMouse_AndNotAfter()
    {
        var window = HeadlessWindow.Create();
        var sheet = new StyleSheet();
        BuiltInStyles.Register(sheet);
        sheet.Define<ContentControl>(new Style(typeof(ContentControl))
        {
            Setters = [Setter.Create(Control.BackgroundProperty, REST)],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters = [Setter.Create(Control.BackgroundProperty, HOT)],
                },
            ],
        });
        window.StyleSheet = sheet;

        var inner = new Button();
        var outer = new ContentControl { Content = inner };
        var other = new ContentControl { Content = new Button() };
        window.Content = new StackPanel().Children(outer, other);
        Settle(window);
        Assert.AreEqual(REST, outer.Background);

        // The pointer is nowhere near: only the capture can make the outer element hot.
        window.CaptureMouse(inner);
        Settle(window);
        Assert.AreEqual(HOT, outer.Background, "the element is not hot while an element inside it holds the mouse");
        Assert.AreEqual(REST, other.Background, "an element the capture is not inside turned hot");

        window.ReleaseMouseCapture();
        Settle(window);
        Assert.AreEqual(REST, outer.Background, "the element stayed hot after the capture ended");
    }

    private static void Settle(Window window)
    {
        window.PerformLayout();
        window.ForceStyleSnap();
    }
}
