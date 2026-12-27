using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// Where a viewer scrolls when something inside it takes the focus. A target that has no arranged box is
/// ignored: it reports Bounds of (0,0,0,0), which reads as the tree origin and drags every viewer to the top.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ScrollViewerFocusIntoViewTests
{
    [TestMethod]
    public void UnarrangedTargetLeavesTheOffsetAlone()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var content = new StackPanel().Vertical();
        for (int index = 0; index < 40; index++)
        {
            content.Add(new TextBox { Text = $"Row {index}", Height = 24 });
        }

        var viewer = new ScrollViewer().VerticalScroll(ScrollMode.Auto).Content(content);
        using var window = HeadlessWindow.Create(320, 200);
        window.Content = viewer;
        window.PerformLayout();

        // Scroll away from the origin first, otherwise a viewport dragged to the top looks unchanged.
        ((IFocusIntoViewHost)viewer).OnDescendantFocused((TextBox)content.Children[30]);
        window.PerformLayout();

        double before = viewer.VerticalOffset;
        Assert.IsGreaterThan(0, before, "The viewer never scrolled, so the guard would not be exercised.");

        // A control can hand focus to an inner editor that the current pass has not arranged yet.
        var unarranged = new TextBox { Text = "editor" };
        content.Add(unarranged);

        ((IFocusIntoViewHost)viewer).OnDescendantFocused(unarranged);

        Assert.AreEqual(before, viewer.VerticalOffset, 0.01,
            $"An unarranged target moved the viewport from {before} to {viewer.VerticalOffset}.");
    }

    [TestMethod]
    [DataRow(700, 700, DisplayName = "It reaches past both edges and stays")]
    [DataRow(100, 200, DisplayName = "Its start is in view and moves to the top edge")]
    [DataRow(1300, 1200, DisplayName = "Its end is in view and moves to the bottom edge")]
    public void TargetLargerThanTheViewportMovesOnlyUntilItFillsIt(double offset, double expected)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var target = new Button { Width = 1200, Height = 1200, Margin = new Thickness(200) };
        var viewer = new ScrollViewer { BorderThickness = 0, Padding = Thickness.Zero }
            .VerticalScroll(ScrollMode.Visible).HorizontalScroll(ScrollMode.Visible).Content(new Border { Child = target });
        using var window = HeadlessWindow.Create(200, 200);
        window.Padding = Thickness.Zero;
        window.Content = viewer;
        window.PerformLayout();
        viewer.SetScrollOffsets(offset, offset);
        window.PerformLayout();

        ((IFocusIntoViewHost)viewer).OnDescendantFocused(target);

        Assert.AreEqual(expected, viewer.VerticalOffset, 0.5);
        Assert.AreEqual(expected, viewer.HorizontalOffset, 0.5);
    }
}
