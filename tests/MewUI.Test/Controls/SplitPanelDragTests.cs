using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A splitter drag lives exactly as long as the mouse capture the press took. Losing the capture to
/// another element or to a release outside the framework ends the drag, so later pointer moves with
/// the button up do not keep resizing the panes (issue #259).
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SplitPanelDragTests
{
    private static bool SkipOnNonWindows()
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        Assert.Inconclusive("GDI backend is Windows-only.");
        return true;
    }

    private static (Window window, SplitPanel panel, Border first, Border second, Point splitter) Host()
    {
        var first = new Border();
        var second = new Border();
        var panel = new SplitPanel { First = first, Second = second, SplitterThickness = 8 };

        var window = HeadlessWindow.Create(400, 100);
        window.Content = panel;
        window.PerformLayout();

        var splitter = new Point(first.Bounds.Right + panel.SplitterThickness / 2, 50);
        return (window, panel, first, second, splitter);
    }

    [TestMethod]
    public void DraggingWithTheButtonHeld_MovesTheSplitter()
    {
        if (SkipOnNonWindows()) return;

        var (window, _, first, _, splitter) = Host();
        double startWidth = first.Bounds.Width;

        window.SendMouseMove(splitter);
        window.SendMouseDown(splitter);
        window.SendMouseDrag(new Point(splitter.X + 50, splitter.Y));
        window.PerformLayout();

        Assert.AreEqual(startWidth + 50, first.Bounds.Width, 0.5, "the drag did not follow the pointer");

        window.SendMouseUp(new Point(splitter.X + 50, splitter.Y));
        Assert.IsNull(window.CapturedElement, "the release ended the capture");
    }

    [TestMethod]
    [DataRow(Orientation.Horizontal, true, false, 0)]
    [DataRow(Orientation.Horizontal, false, true, 0)]
    [DataRow(Orientation.Horizontal, true, true, 0)]
    [DataRow(Orientation.Vertical, true, true, 0)]
    [DataRow(Orientation.Horizontal, false, false, 10)]
    public void Dragging_FollowsThePointer_WhenAChildIsSmallerThanItsPane(
        Orientation orientation, bool centerFirst, bool centerSecond, double margin)
    {
        if (SkipOnNonWindows()) return;

        var panel = new SplitPanel
        {
            Orientation = orientation,
            First = CreateChild(centerFirst, margin),
            Second = CreateChild(centerSecond, margin),
            SplitterThickness = 8,
        };
        var window = HeadlessWindow.Create(408, 408);
        window.Content = panel;
        window.PerformLayout();

        bool isHorizontal = orientation == Orientation.Horizontal;
        double totalMain = isHorizontal ? panel.Bounds.Width : panel.Bounds.Height;
        double startLength = (totalMain - panel.SplitterThickness) / 2;
        Point PointAt(double length)
        {
            double main = length + panel.SplitterThickness / 2;
            return isHorizontal
                ? new Point(panel.Bounds.X + main, panel.Bounds.Y + 100)
                : new Point(panel.Bounds.X + 100, panel.Bounds.Y + main);
        }

        window.SendMouseMove(PointAt(startLength));
        window.SendMouseDown(PointAt(startLength));
        foreach (double delta in new[] { 0.0, 120.0, -120.0 })
        {
            window.SendMouseDrag(PointAt(startLength + delta));
            window.PerformLayout();
            Assert.AreEqual(startLength + delta, panel.FirstLength.Value, 0.5, $"after moving by {delta}");
        }
        window.SendMouseUp(PointAt(startLength - 120));
    }

    private static Border CreateChild(bool isCentered, double margin)
    {
        var child = new Border { Margin = new Thickness(margin) };
        if (isCentered)
        {
            child.Width = 30;
            child.Height = 20;
            child.HorizontalAlignment = HorizontalAlignment.Center;
            child.VerticalAlignment = VerticalAlignment.Center;
        }

        return child;
    }

    [TestMethod]
    public void Dragging_WritesTheBoundLengths()
    {
        if (SkipOnNonWindows()) return;

        var (window, panel, first, _, splitter) = Host();
        var length = new ObservableValue<GridLength>(panel.FirstLength);
        panel.SetBinding(SplitPanel.FirstLengthProperty, length, BindingMode.TwoWay);
        double startWidth = first.Bounds.Width;

        window.SendMouseMove(splitter);
        window.SendMouseDown(splitter);
        window.SendMouseDrag(new Point(splitter.X + 30, splitter.Y));
        window.SendMouseDrag(new Point(splitter.X + 50, splitter.Y));
        window.SendMouseUp(new Point(splitter.X + 50, splitter.Y));

        Assert.AreEqual(startWidth + 50, length.Value.Value, 0.5);
        Assert.IsTrue(panel.HasPropertyBinding(SplitPanel.FirstLengthProperty.Id));
    }

    [TestMethod]
    public void CaptureTakenByAnotherElement_EndsTheDrag()
    {
        if (SkipOnNonWindows()) return;

        var (window, _, first, second, splitter) = Host();
        double startWidth = first.Bounds.Width;

        window.SendMouseMove(splitter);
        window.SendMouseDown(splitter);
        Assert.IsNotNull(window.CapturedElement, "the press took the capture");

        window.CaptureMouse(second);
        window.ReleaseMouseCapture();
        WanderOverTheSplitter(window, first, splitter);

        Assert.AreEqual(startWidth, first.Bounds.Width, 0.5, "the splitter kept following the pointer after losing the capture");
    }

    /// <summary>
    /// Button-up moves in steps short enough to stay on the splitter, so a drag that wrongly survived
    /// would keep receiving the moves and walk the splitter along.
    /// </summary>
    private static void WanderOverTheSplitter(Window window, Border first, Point splitter)
    {
        window.SendMouseMove(new Point(splitter.X - 60, splitter.Y));
        window.SendMouseMove(splitter);
        for (int step = 1; step <= 5; step++)
        {
            window.SendMouseMove(new Point(splitter.X + step * 3, splitter.Y));
            window.PerformLayout();
        }
    }

    [TestMethod]
    public void MovesAfterTheCaptureEnded_DoNotResumeTheDrag()
    {
        if (SkipOnNonWindows()) return;

        var (window, _, first, _, splitter) = Host();
        double startWidth = first.Bounds.Width;

        window.SendMouseMove(splitter);
        window.SendMouseDown(splitter);
        window.ReleaseMouseCapture();

        // The pointer comes back over the splitter with the button already up, as after a release the
        // framework never saw.
        WanderOverTheSplitter(window, first, splitter);

        Assert.AreEqual(startWidth, first.Bounds.Width, 0.5, "a button-up move resumed the drag");
    }
}
