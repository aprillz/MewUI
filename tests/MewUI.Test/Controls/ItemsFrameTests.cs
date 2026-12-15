using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// An items control draws its frame the way <see cref="Border"/> does: the background and the items stop at the
/// stroke's centre line, and the stroke goes over them, so it covers the edge the items were clipped at.
/// </summary>
[TestClass]
public sealed class ItemsFrameTests
{
    private const double RADIUS = 10;
    private const double THICKNESS = 2;

    [TestMethod]
    public void ASegmentedControl_ClipsItsSegmentsToTheStrokeAndStrokesOverThem()
    {
        var control = new SegmentedControl().Items("Day", "Week", "Month").SelectedIndex(2);
        AssertFramed(Frame(control));
    }

    [TestMethod]
    public void AList_ClipsItsRowsToTheStrokeAndStrokesOverThem()
    {
        var list = new ListBox { Height = 120 }.Items("A", "B", "C");
        list.SelectedIndex = 0;
        AssertFramed(Frame(list));
    }

    [TestMethod]
    public void ATree_ClipsItsRowsToTheStrokeAndStrokesOverThem()
    {
        var first = new TreeViewNode("A");
        var tree = new TreeView { Height = 120 }.ItemsSource([first, new TreeViewNode("B")]);
        tree.SelectedItem = first;
        AssertFramed(Frame(tree));
    }

    [TestMethod]
    public void TheScroller_ClipsItsContentSquare()
    {
        var list = new ListBox { CornerRadius = RADIUS }.Items("A");
        var window = HeadlessWindow.Create(300, 200);
        window.Content = list;
        window.PerformLayout();

        Assert.AreEqual(0, list.ScrollHost.CornerRadius);
    }

    private static Recorder Frame(Control control)
    {
        control.CornerRadius = RADIUS;
        control.BorderThickness = THICKNESS;
        control.BorderBrush = Color.FromRgb(0, 0, 0);
        control.Background = Color.FromRgb(255, 255, 255);
        control.HorizontalAlignment = HorizontalAlignment.Left;
        control.VerticalAlignment = VerticalAlignment.Top;
        control.Width = 240;

        var window = HeadlessWindow.Create(300, 200);
        window.Content = control;
        window.PerformLayout();
        window.ForceStyleSnap();

        var recorder = new Recorder();
        control.Render(recorder);
        return recorder;
    }

    private static void AssertFramed(Recorder recorder)
    {
        int clip = recorder.Ops.FindIndex(op => op.StartsWith("clip r=" + (RADIUS - THICKNESS / 2)));
        Assert.IsGreaterThanOrEqualTo(0, clip, "the items are clipped at the stroke's centre line: " + string.Join(" | ", recorder.Ops));

        int stroke = recorder.Ops.FindLastIndex(op => op == $"stroke r={RADIUS} t={THICKNESS}");
        int lastItemFill = recorder.Ops.FindLastIndex(op => op.StartsWith("fill"));
        Assert.IsGreaterThan(clip, lastItemFill, "an item fills inside the clip");
        Assert.IsGreaterThan(lastItemFill, stroke, "the stroke goes over the items: " + string.Join(" | ", recorder.Ops));
    }

    private sealed class Recorder : NoOpGraphicsContext
    {
        public List<string> Ops { get; } = [];

        public override void SetClipRoundedRect(Rect rect, double radiusX, double radiusY) => Ops.Add($"clip r={radiusX}");

        public override void SetClipRoundedRect(Rect rect, double radiusX, double radiusY, double borderThickness) => Ops.Add($"clip r={radiusX}");

        public override void FillRectangle(Rect rect, Color color) => Ops.Add("fill");

        public override void FillRoundedRectangle(Rect rect, double radiusX, double radiusY, Color color) => Ops.Add($"fill r={radiusX}");

        public override void DrawRoundedRectangle(Rect rect, double radiusX, double radiusY, Color color, double thickness, bool strokeInset)
            => Ops.Add($"stroke r={radiusX} t={thickness}");
    }
}
