using System.Reflection;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// The overflow open state belongs to the model: <see cref="ToolBarGroup.IsOverflowOpen"/> and
/// <see cref="ToolBarBand.IsOverflowOpen"/> open and close the popups, every way a popup closes writes false back,
/// and the plate and the overflow button reflect the state for styles and templates.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ToolBarOverflowStateTests
{
    private static readonly Color MARK = Color.FromRgb(0x12, 0xA0, 0x5C);
    private static readonly Color FRAME_MARK = Color.FromRgb(0xA0, 0x12, 0x5C);

    private static bool SkipOnNonWindows()
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        Assert.Inconclusive("GDI backend is Windows-only.");
        return true;
    }

    private static ToolBarItem Text(string id)
        => new(new Command(id, id)) { Presentation = CommandPresentationMode.Text };

    private static ToolBarGroup ThreeEntries(string prefix)
        => new(Text($"{prefix}1"), Text($"{prefix}2"), Text($"{prefix}3"));

    /// <summary>A toolbar whose bands each hold one group of three, narrowed until every group shows only its first entry.</summary>
    private static (Window window, ToolBar bar) HostCut(StyleSheet? sheet, params ToolBarGroup[] groups)
    {
        var window = HeadlessWindow.Create();
        if (sheet != null)
        {
            window.StyleSheet = sheet;
        }

        var bar = new ToolBar { Width = 900 };
        foreach (var group in groups)
        {
            bar.Bands.Add(new ToolBarBand(group));
        }

        window.Content = new StackPanel().Children(bar);
        window.PerformLayout();

        bar.Width = CutWidth(bar);
        window.PerformLayout();
        foreach (var band in bar.VisualsInternal)
        {
            Assert.IsTrue(band.Groups[0].IsTruncated, "the band cut no entries");
        }

        return (window, bar);
    }

    private static double CutWidth(ToolBar bar)
        => ((UIElement)bar.VisualsInternal[0].Groups[0].Entries[1]).Bounds.X - bar.Bounds.X;

    /// <summary>A toolbar with one band of three single-entry groups, narrowed until the band drops a group whole.</summary>
    private static (Window window, ToolBar bar, ToolBarBand band) HostDropped()
    {
        var band = new ToolBarBand(new ToolBarGroup(Text("a")), new ToolBarGroup(Text("b")), new ToolBarGroup(Text("c")));
        var window = HeadlessWindow.Create();
        var bar = new ToolBar { Width = 900 };
        bar.Bands.Add(band);
        window.Content = new StackPanel().Children(bar);
        window.PerformLayout();

        var visual = bar.VisualsInternal[0];
        for (double width = visual.Groups[^1].Bounds.Right; width > 20; width -= 2)
        {
            bar.Width = width;
            window.PerformLayout();
            if (visual.IsOverflowing)
            {
                return (window, bar, band);
            }
        }

        Assert.Fail("no width dropped a group");
        return default;
    }

    private static ToolBar.GroupVisual GroupVisual(ToolBar bar, int band = 0) => bar.VisualsInternal[band].Groups[0];

    private static List<string?> Shown(ToolBar.OverflowPopup popup)
        => popup.Items.OfType<Button>().Select(entry => entry.Command?.Id).ToList();

    private static void AssertOpen(ToolBar.GroupVisual visual, string because)
    {
        Assert.IsTrue(visual.OverflowContent.IsOpen, because);
        Assert.IsTrue(visual.Group.IsOverflowOpen, $"{because}: the model does not say so");
        Assert.IsTrue(visual.Plate.IsOverflowOpen, $"{because}: the plate does not say so");
        Assert.IsTrue(visual.OverflowButton.IsOverflowOpen, $"{because}: the button does not say so");
    }

    private static void AssertClosed(ToolBar.GroupVisual visual, string because)
    {
        Assert.IsFalse(visual.OverflowContent.IsOpen, because);
        Assert.IsFalse(visual.Group.IsOverflowOpen, $"{because}: the model still says open");
        Assert.IsFalse(visual.Plate.IsOverflowOpen, $"{because}: the plate still says open");
        Assert.IsFalse(visual.OverflowButton.IsOverflowOpen, $"{because}: the button still says open");
    }

    /// <summary>The entries past the ones the band shows, which are what the popup has to hold.</summary>
    private static List<Element> Cut(ToolBar.GroupVisual visual)
        => visual.Entries.Skip(visual.VisibleEntryCount).ToList();

    [TestMethod]
    public void OnlyTheOpenedOverflow_CreatesAndReusesItsParts()
    {
        if (SkipOnNonWindows()) return;

        var group = ThreeEntries("g");
        var (window, bar) = HostCut(null, group);
        var visual = GroupVisual(bar);
        var popup = visual.OverflowContent;
        var bandPopup = bar.VisualsInternal[0].OverflowContent;
        var parts = typeof(ToolBar.OverflowPopup).GetField("_parts", BindingFlags.Instance | BindingFlags.NonPublic)!;

        popup.Close();
        popup.SyncBackdrop();
        Assert.IsEmpty(popup.Items);
        Assert.IsEmpty(bandPopup.Items);
        Assert.IsNull(parts.GetValue(popup));
        Assert.IsNull(parts.GetValue(bandPopup));

        var borrowed = Cut(visual);
        var originalParent = borrowed[0].Parent;
        group.IsOverflowOpen = true;
        window.PerformLayout();
        var first = parts.GetValue(popup);
        Assert.IsNotNull(first);
        CollectionAssert.AreEqual(borrowed, popup.Items.ToList());

        group.IsOverflowOpen = false;
        window.PerformLayout();
        Assert.IsEmpty(popup.Items);
        foreach (var entry in borrowed)
        {
            Assert.AreSame(originalParent, entry.Parent);
        }

        group.IsOverflowOpen = true;
        window.PerformLayout();
        Assert.AreSame(first, parts.GetValue(popup));
        CollectionAssert.AreEqual(borrowed, popup.Items.ToList());
        Assert.IsNull(parts.GetValue(bandPopup));
        window.Close();
        Assert.IsNull(parts.GetValue(bandPopup));
    }

    [TestMethod]
    public void TheGroupModel_OpensAndClosesItsPopup()
    {
        if (SkipOnNonWindows()) return;

        var group = ThreeEntries("g");
        var (window, bar) = HostCut(null, group);
        var visual = GroupVisual(bar);

        group.IsOverflowOpen = true;
        window.PerformLayout();
        AssertOpen(visual, "setting the model did not open the popup");
        CollectionAssert.AreEqual(Cut(visual), visual.OverflowContent.Items.ToList(), "the popup does not hold what the band cut");

        group.IsOverflowOpen = false;
        window.PerformLayout();
        AssertClosed(visual, "clearing the model did not close the popup");
    }

    [TestMethod]
    public void TheOverflowButton_WritesTheModel()
    {
        if (SkipOnNonWindows()) return;

        var group = ThreeEntries("g");
        var (window, bar) = HostCut(null, group);
        var visual = GroupVisual(bar);

        visual.OverflowButton.RaiseClick();
        window.PerformLayout();
        AssertOpen(visual, "the button did not open the popup");

        visual.OverflowButton.RaiseClick();
        window.PerformLayout();
        AssertClosed(visual, "the button did not close the popup");
    }

    [TestMethod]
    public void AnOutsidePress_WritesFalseToTheBoundSourceAndKeepsTheBinding()
    {
        if (SkipOnNonWindows()) return;

        var group = ThreeEntries("g");
        var state = new ObservableValue<bool>(false);
        group.SetBinding(ToolBarGroup.IsOverflowOpenProperty, state);
        var (window, bar) = HostCut(null, group);
        var visual = GroupVisual(bar);

        state.Value = true;
        window.PerformLayout();
        AssertOpen(visual, "the bound source did not open the popup");

        window.SendMouseDown(new Point(700, 500));
        window.SendMouseUp(new Point(700, 500));
        window.PerformLayout();
        AssertClosed(visual, "an outside press did not close the popup");
        Assert.IsFalse(state.Value, "the close did not reach the bound source");

        state.Value = true;
        window.PerformLayout();
        AssertOpen(visual, "the binding did not survive the close");
    }

    [TestMethod]
    public void OpeningAnotherOverflow_ClosesTheFirst()
    {
        if (SkipOnNonWindows()) return;

        var first = ThreeEntries("a");
        var second = ThreeEntries("b");
        var (window, bar) = HostCut(null, first, second);

        first.IsOverflowOpen = true;
        window.PerformLayout();
        AssertOpen(GroupVisual(bar, 0), "the first overflow did not open");

        second.IsOverflowOpen = true;
        window.PerformLayout();
        AssertOpen(GroupVisual(bar, 1), "the second overflow did not open");
        AssertClosed(GroupVisual(bar, 0), "two overflows are open at once");
    }

    [TestMethod]
    public void AWidthChange_ClosesAndWritesFalse()
    {
        if (SkipOnNonWindows()) return;

        var group = ThreeEntries("g");
        var (window, bar) = HostCut(null, group);
        var visual = GroupVisual(bar);
        group.IsOverflowOpen = true;
        window.PerformLayout();
        AssertOpen(visual, "the popup did not open");

        bar.Width = 900;
        window.PerformLayout();
        AssertClosed(visual, "a width that changes what is cut left the popup open");
    }

    [TestMethod]
    public void TheToolBarLeavingTheWindow_ClosesAndWritesFalse()
    {
        if (SkipOnNonWindows()) return;

        var group = ThreeEntries("g");
        var (window, bar) = HostCut(null, group);
        var visual = GroupVisual(bar);
        group.IsOverflowOpen = true;
        window.PerformLayout();
        AssertOpen(visual, "the popup did not open");

        window.Content = new Border();
        window.PerformLayout();
        AssertClosed(visual, "the toolbar left the window with its popup open");
    }

    [TestMethod]
    public void RebuiltVisuals_OpenFromTheModel()
    {
        if (SkipOnNonWindows()) return;

        var group = ThreeEntries("g");
        var (window, bar) = HostCut(null, group);
        var before = GroupVisual(bar);
        group.IsOverflowOpen = true;
        window.PerformLayout();
        AssertOpen(before, "the popup did not open");

        // A different presentation builds every entry control again.
        bar.ItemPresentation = CommandPresentationMode.TextAndIcon;
        window.PerformLayout();

        var after = GroupVisual(bar);
        Assert.AreNotSame(before, after, "the visuals were not built again");
        Assert.IsFalse(before.OverflowContent.IsOpen, "the old popup stayed open");
        AssertOpen(after, "the rebuilt group did not open from the model");
        Assert.AreSame(after.Entries[2], after.OverflowContent.Items.OfType<Button>().Last(), "the popup holds the old controls");
    }

    [TestMethod]
    public void ATrueWrittenBeforeTheToolBarIsLaidOut_OpensOnceItIs()
    {
        if (SkipOnNonWindows()) return;

        var (probeWindow, probe) = HostCut(null, ThreeEntries("p"));
        double width = probe.Width;
        probeWindow.Close();

        var group = ThreeEntries("g");
        group.IsOverflowOpen = true;
        var window = HeadlessWindow.Create();
        var bar = new ToolBar { Width = width };
        bar.Bands.Add(new ToolBarBand(group));
        Assert.IsTrue(group.IsOverflowOpen, "the model gave up its value before the toolbar was laid out");

        window.Content = new StackPanel().Children(bar);
        window.PerformLayout();

        var visual = GroupVisual(bar);
        AssertOpen(visual, "the waiting value did not open the popup");
        Assert.IsTrue(visual.IsTruncated, "the band cut nothing at the width it was given");
        CollectionAssert.AreEqual(Cut(visual), visual.OverflowContent.Items.ToList(), "the popup opened before the band was cut");
    }

    [TestMethod]
    public void ATrueWithNothingCut_GoesBackToFalse()
    {
        if (SkipOnNonWindows()) return;

        var group = ThreeEntries("g");
        var window = HeadlessWindow.Create();
        var bar = new ToolBar { Width = 900 };
        bar.Bands.Add(new ToolBarBand(group));
        window.Content = new StackPanel().Children(bar);
        window.PerformLayout();

        group.IsOverflowOpen = true;
        window.PerformLayout();
        AssertClosed(GroupVisual(bar), "a group with nothing cut opened an empty popup");
    }

    [TestMethod]
    public void TheBandModel_OpensItsPopupWithTheDroppedGroups()
    {
        if (SkipOnNonWindows()) return;

        var (window, bar, band) = HostDropped();
        var visual = bar.VisualsInternal[0];

        band.IsOverflowOpen = true;
        window.PerformLayout();
        Assert.IsTrue(visual.OverflowContent.IsOpen, "setting the band model did not open its popup");
        Assert.IsTrue(visual.OverflowButton.IsOverflowOpen, "the band's button does not say open");
        Assert.Contains("c", Shown(visual.OverflowContent), "the dropped group is not in the popup");

        bar.Width = 900;
        window.PerformLayout();
        Assert.IsFalse(visual.OverflowContent.IsOpen, "the band popup stayed open once nothing was dropped");
        Assert.IsFalse(band.IsOverflowOpen, "the band model still says open");
        Assert.IsFalse(visual.OverflowButton.IsOverflowOpen, "the band's button still says open");

        band.IsOverflowOpen = true;
        window.PerformLayout();
        Assert.IsFalse(band.IsOverflowOpen, "a band that dropped nothing kept a true value");
        Assert.IsFalse(visual.OverflowContent.IsOpen, "a band that dropped nothing opened an empty popup");
    }

    [TestMethod]
    public void PlateTriggers_SeeTheOpenGroupAndThePopupFrame()
    {
        if (SkipOnNonWindows()) return;

        var sheet = new StyleSheet();
        sheet.Define<ToolBarGroupPlate>(Style.DeriveFromDefault<ToolBarGroupPlate>(triggers:
        [
            new StateTrigger
            {
                Conditions = [PropertyCondition.When(ToolBarGroupPlate.IsOverflowOpenProperty, true)],
                Setters = [Setter.Create(Control.BorderBrushProperty, MARK)],
            },
            new StateTrigger
            {
                Conditions = [PropertyCondition.When(ToolBarGroupPlate.IsOverflowFrameProperty, true)],
                Setters = [Setter.Create(Control.BorderBrushProperty, FRAME_MARK)],
            },
        ]));
        var group = ThreeEntries("g");
        var (window, bar) = HostCut(sheet, group);
        var visual = GroupVisual(bar);
        Assert.AreNotEqual(MARK, visual.Plate.BorderBrush, "a closed group's plate matched the open condition");

        group.IsOverflowOpen = true;
        window.PerformLayout();
        window.UpdateVisualStates();
        var frame = (ToolBarGroupPlate)((Element)visual.OverflowContent.Items[0]).Parent!.Parent!;
        visual.Plate.ForceStyleSnap();
        frame.ForceStyleSnap();
        Assert.AreEqual(MARK, visual.Plate.BorderBrush, "the open group's plate did not take the trigger");
        Assert.IsTrue(frame.IsOverflowFrame, "the popup frame does not say it is one");
        Assert.AreEqual(FRAME_MARK, frame.BorderBrush, "the popup frame did not take the trigger");

        group.IsOverflowOpen = false;
        window.PerformLayout();
        window.UpdateVisualStates();
        visual.Plate.ForceStyleSnap();
        Assert.AreNotEqual(MARK, visual.Plate.BorderBrush, "the plate kept the open look after closing");
    }

    [TestMethod]
    public void AnOverflowButtonTemplate_BindsToTheOpenState()
    {
        if (SkipOnNonWindows()) return;

        var markers = new List<Border>();
        var sheet = new StyleSheet();
        sheet.Define<ToolBarOverflowButton>(Style.DeriveFromDefault<ToolBarOverflowButton>(setters:
        [
            Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<ToolBarOverflowButton>(
                (_, ctx) =>
                {
                    var marker = new Border { Width = 4, Height = 4 };
                    ctx.Bind(marker, UIElement.IsVisibleProperty, ToolBarOverflowButton.IsOverflowOpenProperty);
                    markers.Add(marker);
                    return new StackPanel().Children(marker, new ContentPresenter());
                })),
        ]));
        var group = ThreeEntries("g");
        var (window, bar) = HostCut(sheet, group);
        var visual = GroupVisual(bar);
        var marker = markers.Single(candidate => candidate.FindVisualRoot() is Window && IsInside(candidate, visual.OverflowButton));
        Assert.IsFalse(marker.IsVisible, "the template shows the open mark on a closed button");

        group.IsOverflowOpen = true;
        window.PerformLayout();
        Assert.IsTrue(marker.IsVisible, "the template binding did not follow the open state");
    }

    private static bool IsInside(Element element, Element ancestor)
    {
        for (var current = element.Parent; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }
}
