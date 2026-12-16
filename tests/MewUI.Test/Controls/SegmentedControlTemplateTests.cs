using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// The segmented controls are items controls: a control template frames the strip, and the style of
/// <see cref="SegmentedItem"/> draws one segment and its divider.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SegmentedControlTemplateTests
{
    private static DelegateControlTemplate<TControl> HostTemplate<TControl>(Border host) where TControl : ItemsControl
        => new((owner, ctx) =>
        {
            ctx.Register(ItemsControl.PART_ITEMS_HOST, host);
            return host;
        });

    private static bool SkipWithoutBackend()
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        Assert.Inconclusive("GDI backend is Windows-only.");
        return true;
    }

    private static List<SegmentedItem> Segments(Element root)
        => VisualTree.FindAll(root, static element => element is SegmentedItem).Cast<SegmentedItem>().ToList();

    private static int DividersDrawnBy(Control control)
    {
        var recorder = new LineRecordingContext();
        control.Render(recorder);
        return recorder.Lines;
    }

    [TestMethod]
    public void ItemsHostPart_ReceivesTheSegments()
    {
        if (SkipWithoutBackend())
        {
            return;
        }

        var host = new Border { Padding = new Thickness(0), BorderThickness = 0 };
        var window = HeadlessWindow.Create(400, 100);
        window.Padding = new Thickness(0);
        var control = new SegmentedControl().Items("Day", "Week", "Month").SelectedIndex(0);
        control.Template = HostTemplate<SegmentedControl>(host);
        control.HorizontalAlignment = HorizontalAlignment.Left;
        control.VerticalAlignment = VerticalAlignment.Top;
        window.Content = control;
        window.PerformLayout();

        var segments = Segments(host);
        Assert.HasCount(3, segments, "the segments are not inside the host part");
        Assert.AreEqual(host.Bounds.Left, segments[0].Bounds.Left, 0.5, "the first segment does not start at the host's edge");
        Assert.AreEqual(segments[0].Bounds.Width, segments[2].Bounds.Width, 0.5, "the segments do not share the width");

        window.SendClick(segments[2].CenterOf());
        Assert.AreEqual(2, control.SelectedIndex, "a click on a hosted segment did not select it");
        Assert.IsTrue(segments[2].IsSelected, "the container of the selected segment does not say so");
    }

    [TestMethod]
    public void Segments_DrawADividerOnEveryOneButTheFirst()
    {
        if (SkipWithoutBackend())
        {
            return;
        }

        var window = HeadlessWindow.Create(400, 100);
        var control = new SegmentedControl().Items("Day", "Week", "Month").SelectedIndex(0);
        window.Content = control;
        window.PerformLayout();

        Assert.AreEqual(2, DividersDrawnBy(control), "three segments need two dividers between them");
    }

    [TestMethod]
    public void ControlTemplate_LeavesTheDividersToTheSegments()
    {
        if (SkipWithoutBackend())
        {
            return;
        }

        var window = HeadlessWindow.Create(400, 100);
        var control = new SegmentedControl().Items("Day", "Week", "Month").SelectedIndex(0);
        control.Template = HostTemplate<SegmentedControl>(new Border { BorderThickness = 0 });
        window.Content = control;
        window.PerformLayout();

        Assert.AreEqual(2, DividersDrawnBy(control), "a template on the control took the dividers of the segments away");
    }

    [TestMethod]
    public void SegmentRule_WithoutBorderThickness_RemovesTheDividers()
    {
        if (SkipWithoutBackend())
        {
            return;
        }

        var sheet = new StyleSheet();
        sheet.Define<SegmentedItem>(Style.DeriveFromDefault<SegmentedItem>(setters:
        [
            Setter.Create(Control.BorderThicknessProperty, 0.0),
        ]));
        var window = HeadlessWindow.Create(400, 100);
        window.StyleSheet = sheet;
        var control = new SegmentedControl().Items("Day", "Week", "Month").SelectedIndex(0);
        control.Template = HostTemplate<SegmentedControl>(new Border { BorderThickness = 1 });
        window.Content = control;
        window.PerformLayout();

        Assert.AreEqual(0, DividersDrawnBy(control), "a segment without a border thickness still drew its divider");
    }

    [TestMethod]
    public void SegmentTemplate_ReplacesTheDivider()
    {
        if (SkipWithoutBackend())
        {
            return;
        }

        var sheet = new StyleSheet();
        sheet.Define<SegmentedItem>(Style.DeriveFromDefault<SegmentedItem>(setters:
        [
            Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<SegmentedItem>(
                static (_, _) => new Border().Child(new ContentPresenter()))),
        ]));
        var window = HeadlessWindow.Create(400, 100);
        window.StyleSheet = sheet;
        var control = new SegmentedControl().Items("Day", "Week", "Month").SelectedIndex(0);
        window.Content = control;
        window.PerformLayout();

        Assert.AreEqual(0, DividersDrawnBy(control), "a templated segment still drew the divider of the default look");
    }

    [TestMethod]
    public void ClearTemplate_KeepsTheSegments()
    {
        if (SkipWithoutBackend())
        {
            return;
        }

        var host = new Border();
        var window = HeadlessWindow.Create(400, 100);
        var control = new SegmentedControl().Items("Day", "Week").SelectedIndex(0);
        control.Template = HostTemplate<SegmentedControl>(host);
        window.Content = control;
        window.PerformLayout();
        var before = Segments(control);

        control.Template = null;
        window.PerformLayout();

        Assert.IsNull(host.Child, "the discarded host still holds the items");
        CollectionAssert.AreEqual(before, Segments(control), "the segments were rebuilt when the template went away");
        window.SendClick(before[1].CenterOf());
        Assert.AreEqual(1, control.SelectedIndex, "a click after the template went away did not select");
    }

    [TestMethod]
    public void MissingItemsHostPart_Throws()
    {
        if (SkipWithoutBackend())
        {
            return;
        }

        var window = HeadlessWindow.Create(400, 100);
        var control = new ButtonGroup().Items("A", "B");
        control.Template = new DelegateControlTemplate<ButtonGroup>((_, _) => new Border());
        window.Content = control;

        Assert.ThrowsExactly<InvalidOperationException>(() => window.PerformLayout());
    }

    [TestMethod]
    public void ArrowKeys_MoveTheSelection_PastADisabledSegment()
    {
        if (SkipWithoutBackend())
        {
            return;
        }

        var window = HeadlessWindow.Create(400, 100);
        var control = new SegmentedControl()
            .Items("Day", "Week", "Month")
            .PrepareContainer<string>(static (container, item, _, _) => container.IsEnabled = item != "Week")
            .SelectedIndex(0);
        window.Content = control;
        window.PerformLayout();
        window.FocusManager.SetFocus(control);

        window.SendKeyPress(Key.Right);
        Assert.AreEqual(2, control.SelectedIndex, "Right did not pass the disabled segment");

        window.SendKeyPress(Key.Right);
        Assert.AreEqual(2, control.SelectedIndex, "Right at the last segment moved the selection");

        window.SendKeyPress(Key.Home);
        Assert.AreEqual(0, control.SelectedIndex, "Home did not select the first segment");

        window.SendClick(Segments(control)[1].CenterOf());
        Assert.AreEqual(0, control.SelectedIndex, "a click selected a disabled segment");
    }

    [TestMethod]
    public void ButtonGroup_BuildsOneTabStopPerButton()
    {
        if (SkipWithoutBackend())
        {
            return;
        }

        var window = HeadlessWindow.Create(400, 100);
        var group = new ButtonGroup().Items("Cut", "Copy", "Paste");
        window.Content = group;
        window.PerformLayout();

        var buttons = VisualTree.FindAll(group, static element => element is Button).Cast<Button>().ToList();
        Assert.HasCount(3, buttons);
        Assert.IsFalse(group.Focusable, "the group itself takes the focus");
        foreach (var button in buttons)
        {
            Assert.IsTrue(button.Focusable && button.IsTabStop, "a button of the group is not a Tab stop");
            Assert.IsNull(button.StyleName, "the group names no style for its button");
            Assert.AreEqual(new Thickness(12, 6), button.Padding, "a button takes the padding of the look of a group button");
        }

        Assert.AreEqual(2, DividersDrawnBy(group), "three buttons need two dividers between them");

        int clicks = 0;
        buttons[1].Click += () => clicks++;
        window.SendClick(buttons[1].CenterOf());
        Assert.AreEqual(1, clicks, "a click did not reach the button of the group");
    }

    [TestMethod]
    public void FirstLayout_ShowsTheBoundStatesWithoutATransition()
    {
        if (SkipWithoutBackend())
        {
            return;
        }

        var window = HeadlessWindow.Create(400, 100);
        var control = new SegmentedControl().Items("Day", "Week", "Month").SelectedIndex(2);
        var group = new ButtonGroup().Items("Cut", "Copy", "Paste");
        window.Content = new StackPanel().Vertical().Children(control, group);
        window.PerformLayout();

        var segments = VisualTree.FindAll(control, static element => element is SegmentedItem).Cast<SegmentedItem>().ToList();
        Assert.AreEqual(255, segments[2].Background.A, "the selected segment is still fading in after the first layout");

        var button = VisualTree.FindAll(group, static element => element is Button).Cast<Button>().First();
        Assert.AreEqual(0, button.Background.A, "a button of the group is still fading from the look of a plain button");
    }

    private sealed class LineRecordingContext : NoOpGraphicsContext
    {
        public int Lines { get; private set; }

        public override void DrawLine(Point start, Point end, Color color, double thickness, bool pixelSnap) => Lines++;
    }
}
