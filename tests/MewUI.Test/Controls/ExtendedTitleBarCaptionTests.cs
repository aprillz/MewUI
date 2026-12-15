using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A press on the extended title bar moves the window only on blank space: a button in the bar takes the press over
/// all of itself, wherever the window's padding puts it.
/// </summary>
[TestClass]
public sealed class ExtendedTitleBarCaptionTests
{
    private const double BAR = 40;
    private const double PADDING = 8;

    [TestMethod]
    public void AButtonInTheBar_TakesThePressOverAllOfItself_InsideTheWindowPadding()
    {
        var window = HeadlessWindow.Create();
        window.Padding = new Thickness(PADDING);
        window.ExtendClientAreaTitleBarHeight = BAR;
        var button = new Button { Width = 30, Height = 24, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        window.Content = new DockPanel().Children(new StackPanel { Height = BAR - PADDING }.Children(button).DockTop(), new Border());
        window.PerformLayout();

        var bounds = button.Bounds;
        Assert.AreEqual(PADDING, bounds.X, 1e-9);

        // Just inside each corner of the button, it is the button's.
        Assert.IsFalse(window.IsExtendedTitleBarCaption(new Point(bounds.X + 1, bounds.Y + 1)));
        Assert.IsFalse(window.IsExtendedTitleBarCaption(new Point(bounds.Right - 1, bounds.Bottom - 1)));

        // Beyond its right and lower edges, and before its left edge, the bar moves the window.
        Assert.IsTrue(window.IsExtendedTitleBarCaption(new Point(bounds.Right + 2, bounds.Y + 1)));
        Assert.IsTrue(window.IsExtendedTitleBarCaption(new Point(bounds.X + 1, bounds.Bottom + 2)));
        Assert.IsTrue(window.IsExtendedTitleBarCaption(new Point(bounds.X - 2, bounds.Y + 1)));
    }
}
