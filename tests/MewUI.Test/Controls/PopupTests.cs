using System.ComponentModel;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// Contract coverage for the <see cref="Popup"/> control: what writing <see cref="Popup.IsOpen"/> means,
/// anchor placement and re-placement, focus neutrality and the close policy.
/// </summary>
[TestClass]
public sealed class PopupTests
{
    private const double WINDOW_WIDTH = 800;
    private const double WINDOW_HEIGHT = 600;

    [TestMethod]
    public void Open_PlacesBelowTheAnchorAndReportsPlacedBounds()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var popup = CreatePopup(120, 60);
        var anchor = new Rect(100, 100, 40, 20);
        Rect boundsAtOpened = default;
        popup.Opened += (_, _) => boundsAtOpened = popup.PlacedBounds;

        Open(popup, owner, anchor);

        var bounds = popup.PlacedBounds;
        Assert.AreEqual(anchor.Bottom, bounds.Y, "the popup opened somewhere other than under the anchor");
        Assert.AreEqual(anchor.X, bounds.X);
        Assert.AreEqual(120, bounds.Width);
        Assert.AreEqual(bounds, boundsAtOpened, "PlacedBounds was not current inside Opened");
        Assert.IsTrue(popup.IsOpen);

        popup.IsOpen = false;
        Assert.AreEqual(default, popup.PlacedBounds, "a closed popup reported a placement");
    }

    [TestMethod]
    public void Open_FlipsAboveWhenBelowHasNoRoom()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var popup = CreatePopup(120, 200);
        var anchor = new Rect(100, WINDOW_HEIGHT - 40, 40, 20);

        Open(popup, owner, anchor);

        Assert.IsLessThanOrEqualTo(anchor.Y, popup.PlacedBounds.Bottom, "the popup stayed below an anchor with no room under it");
        popup.IsOpen = false;
    }

    [TestMethod]
    public void Open_WithoutPlacementRectUsesTheTargetBounds()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var target = new Border { Width = 50, Height = 30, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(40, 70, 0, 0) };
        owner.Child = target;
        window.PerformLayout();
        var popup = CreatePopup(80, 40);
        popup.PlacementTarget = target;
        popup.HorizontalOffset = 5;
        popup.VerticalOffset = 3;

        popup.IsOpen = true;

        Assert.AreEqual(target.Bounds.X + 5, popup.PlacedBounds.X);
        Assert.AreEqual(target.Bounds.Bottom + 3, popup.PlacedBounds.Y);
        popup.IsOpen = false;
    }

    [TestMethod]
    public void Open_DoesNotMoveTheFocus()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var focusable = new Button().Content("focus me");
        var popup = new Popup { Content = focusable };
        var focusHolder = new Button().Content("holder");
        owner.Child = focusHolder;
        window.PerformLayout();
        focusHolder.Focus();
        var focusedBefore = window.FocusManager.FocusedElement;

        Open(popup, owner, new Rect(10, 10, 20, 20));

        Assert.AreSame(focusedBefore, window.FocusManager.FocusedElement, "opening the popup moved the keyboard focus");
        popup.IsOpen = false;
    }

    [TestMethod]
    public void IsOpen_IsWritableAndBindsTwoWayByDefault()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var popup = CreatePopup(80, 40);
        popup.PlacementTarget = owner;

        Assert.IsFalse(Popup.IsOpenProperty.IsReadOnly);
        Assert.IsTrue(Popup.IsOpenProperty.BindsTwoWayByDefault);

        popup.IsOpen = true;
        Assert.AreEqual(1, window.OpenPopupCount, "writing true did not open the surface");

        popup.IsOpen = false;
        Assert.AreEqual(0, window.OpenPopupCount, "writing false did not close the surface");
    }

    [TestMethod]
    public void Opening_CancelKeepsThePopupClosedAndWritesFalse()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var popup = CreatePopup(80, 40);
        popup.PlacementTarget = owner;
        int opened = 0;
        int closed = 0;
        popup.Opening += (_, e) => e.Cancel = true;
        popup.Opened += (_, _) => opened++;
        popup.Closed += (_, _) => closed++;

        popup.IsOpen = true;

        Assert.IsFalse(popup.IsOpen, "a cancelled open left the value true");
        Assert.AreEqual(0, window.OpenPopupCount);
        Assert.AreEqual(0, opened);
        Assert.AreEqual(0, closed, "a popup that never opened reported a close");
    }

    [TestMethod]
    public void IsOpen_SetBeforeTheWindowOpensOnTheNextLayoutPass()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var popup = CreatePopup(80, 40);
        int opened = 0;
        popup.Opened += (_, _) => opened++;

        popup.IsOpen = true;
        Assert.IsTrue(popup.IsOpen, "the value was dropped before the popup reached a window");
        Assert.AreEqual(0, opened);

        owner.Child = popup;
        window.PerformLayout();

        Assert.AreEqual(1, opened, "the popup did not open once it was in a window");
        Assert.AreEqual(1, window.OpenPopupCount);
        Assert.AreEqual(owner.Bounds.Bottom, popup.PlacedBounds.Y, "a popup with no target was not placed against its parent");
        popup.IsOpen = false;
    }

    [TestMethod]
    public void OutsidePress_ClosesOnlyWhenStaysOpenIsFalse()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();

        var transient = CreatePopup(80, 40);
        Open(transient, owner, new Rect(10, 10, 20, 20));
        window.RequestClosePopups(PopupCloseRequest.PointerDown(pointerLeaf: null));
        Assert.IsFalse(transient.IsOpen, "an outside press left a transient popup open");

        var pinned = CreatePopup(80, 40);
        pinned.StaysOpen = true;
        Open(pinned, owner, new Rect(10, 10, 20, 20));
        window.RequestClosePopups(PopupCloseRequest.PointerDown(pointerLeaf: null));
        Assert.IsTrue(pinned.IsOpen, "an outside press closed a popup that opted out of the policy");
        pinned.IsOpen = false;
    }

    [TestMethod]
    public void PolicyClose_WritesFalseThroughATwoWayBinding()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var popup = CreatePopup(80, 40);
        popup.PlacementTarget = owner;
        var source = new ObservableValue<bool>(false);
        popup.SetBinding(Popup.IsOpenProperty, source);

        source.Value = true;
        Assert.AreEqual(1, window.OpenPopupCount, "the binding did not open the popup");

        window.RequestClosePopups(PopupCloseRequest.PointerDown(pointerLeaf: null));
        Assert.IsFalse(popup.IsOpen);
        Assert.IsFalse(source.Value, "the close did not reach the binding source");

        source.Value = true;
        Assert.AreEqual(1, window.OpenPopupCount, "the binding was lost when the framework closed the popup");
        popup.IsOpen = false;
    }

    [TestMethod]
    public void Close_RaisesClosedOnceWithTheCloseKind()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var popup = CreatePopup(80, 40);
        int closedCount = 0;
        PopupCloseKind observed = PopupCloseKind.Policy;
        popup.Closed += (_, e) => { closedCount++; observed = e.Kind; };

        Open(popup, owner, new Rect(10, 10, 20, 20));
        popup.IsOpen = false;
        popup.IsOpen = false;
        popup.Close();

        Assert.AreEqual(1, closedCount, "Closed did not fire exactly once");
        Assert.AreEqual(PopupCloseKind.UserInitiated, observed);
        Assert.IsFalse(popup.IsOpen);
    }

    [TestMethod]
    public void TargetLeavingTheTree_ClosesWithLifecycleAndDoesNotReopen()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var target = new Border { Width = 50, Height = 30 };
        owner.Child = target;
        window.PerformLayout();
        var popup = CreatePopup(80, 40);
        popup.StaysOpen = true;
        popup.PlacementTarget = target;
        PopupCloseKind observed = PopupCloseKind.Policy;
        popup.Closed += (_, e) => observed = e.Kind;
        popup.IsOpen = true;

        owner.Child = null;

        Assert.IsFalse(popup.IsOpen, "the popup outlived its target");
        Assert.AreEqual(PopupCloseKind.Lifecycle, observed);

        owner.Child = target;
        window.PerformLayout();
        Assert.AreEqual(0, window.OpenPopupCount, "the popup reopened when its target came back");
    }

    [TestMethod]
    public void PopupLeavingTheTree_ClosesWithLifecycle()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var popup = CreatePopup(80, 40);
        owner.Child = popup;
        window.PerformLayout();
        PopupCloseKind observed = PopupCloseKind.Policy;
        popup.Closed += (_, e) => observed = e.Kind;
        popup.IsOpen = true;
        Assert.AreEqual(1, window.OpenPopupCount);

        owner.Child = null;

        Assert.IsFalse(popup.IsOpen);
        Assert.AreEqual(PopupCloseKind.Lifecycle, observed);
        Assert.AreEqual(0, window.OpenPopupCount);
    }

    [TestMethod]
    public void ReentrantWrites_SettleOnTheLastValue()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var popup = CreatePopup(80, 40);
        popup.PlacementTarget = owner;
        int opened = 0;
        int closed = 0;
        popup.Opened += (_, _) => opened++;
        popup.Closed += (_, _) => { closed++; if (closed == 1) { popup.IsOpen = true; } };

        popup.IsOpen = true;
        popup.IsOpen = false;

        Assert.IsTrue(popup.IsOpen, "a reopen from inside Closed was lost");
        Assert.AreEqual(2, opened);
        Assert.AreEqual(1, window.OpenPopupCount);

        popup.Opening += (_, _) => popup.IsOpen = false;
        popup.IsOpen = false;
        popup.IsOpen = true;
        Assert.IsFalse(popup.IsOpen);
        Assert.AreEqual(0, window.OpenPopupCount, "a close from inside Opening still opened the surface");
    }

    [TestMethod]
    public void InheritedValues_ReachTheContentThroughThePopup()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var holder = new StackPanel();
        owner.Child = holder;
        var text = new TextBlock { Text = "content" };
        var popup = new Popup { Content = text };
        holder.Add(popup);
        popup.SetValue(TextElement.FontSizeProperty, 31.0);
        window.PerformLayout();

        popup.IsOpen = true;

        Assert.AreEqual(31, text.FontSize, "the content did not resolve inherited values through the popup");
        popup.IsOpen = false;
    }

    [TestMethod]
    public void PlacementRectChange_MovesTheOpenPopupAtOnce()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var popup = CreatePopup(80, 40);
        int updated = 0;
        popup.PlacementUpdated += (_, _) => updated++;
        Open(popup, owner, new Rect(10, 10, 20, 20));
        Assert.AreEqual(0, updated, "the first placement was reported as an update");

        popup.PlacementRect = new Rect(200, 300, 20, 20);

        Assert.AreEqual(200, popup.PlacedBounds.X);
        Assert.AreEqual(320, popup.PlacedBounds.Y);
        Assert.AreEqual(1, updated);

        popup.PlacementRect = new Rect(200, 300, 20, 20);
        window.PerformLayout();
        Assert.AreEqual(1, updated, "an unchanged placement was reported as an update");
        popup.IsOpen = false;
    }

    [TestMethod]
    public void ContentSizeChange_ReplacesOnTheNextLayoutPass()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var content = new Border { Width = 80, Height = 40 };
        var popup = new Popup { Content = content };
        int updated = 0;
        popup.PlacementUpdated += (_, _) => updated++;
        Open(popup, owner, new Rect(10, 10, 20, 20));

        content.Height = 120;
        window.PerformLayout();

        Assert.AreEqual(120, popup.PlacedBounds.Height, "the popup kept its old size after its content grew");
        Assert.AreEqual(1, updated);

        window.PerformLayout();
        Assert.AreEqual(1, updated, "a layout pass with nothing changed reported an update");
        popup.IsOpen = false;
    }

    [TestMethod]
    public void TargetMove_ReplacesOnTheNextLayoutPass()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var target = new Border { Width = 50, Height = 30, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        owner.Child = target;
        window.PerformLayout();
        var popup = CreatePopup(80, 40);
        popup.PlacementTarget = target;
        popup.StaysOpen = true;
        popup.IsOpen = true;
        var before = popup.PlacedBounds;
        Assert.AreEqual(target.Bounds.Bottom, before.Y);

        target.Margin = new Thickness(60, 90, 0, 0);
        window.PerformLayout();

        Assert.AreEqual(before.X + 60, popup.PlacedBounds.X, "the popup did not follow its target");
        Assert.AreEqual(before.Y + 90, popup.PlacedBounds.Y);
        popup.IsOpen = false;
    }

    [TestMethod]
    public void TransformedTarget_AnchorsWhereTheTargetIsDrawn()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var target = new Border { Width = 50, Height = 30, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var shifted = new TransformDecorator { Child = target, Transform = System.Numerics.Matrix3x2.CreateTranslation(100, 200) };
        owner.Child = shifted;
        window.PerformLayout();
        var popup = CreatePopup(80, 40);
        popup.PlacementTarget = target;

        popup.IsOpen = true;

        Assert.AreEqual(target.Bounds.X + 100, popup.PlacedBounds.X, "the anchor ignored the transform above the target");
        Assert.AreEqual(target.Bounds.Bottom + 200, popup.PlacedBounds.Y);
        popup.IsOpen = false;
    }

    [TestMethod]
    public void TargetInsideAnotherPopup_PlacesInOwnerWindowCoordinates()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var inner = new Border { Width = 60, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var first = new Popup { Content = new Border { Width = 120, Height = 60, Child = inner }, StaysOpen = true };
        Open(first, owner, new Rect(100, 100, 40, 20));
        window.PerformLayout();

        var second = CreatePopup(80, 40);
        second.StaysOpen = true;
        second.PlacementTarget = inner;
        second.Placement = PopupAnchorSide.Right;
        second.IsOpen = true;

        Assert.AreEqual(first.PlacedBounds.X + 60, second.PlacedBounds.X, "the nested popup was not placed beside its target");
        Assert.AreEqual(first.PlacedBounds.Y, second.PlacedBounds.Y);

        first.IsOpen = false;
        Assert.IsFalse(second.IsOpen, "a popup opened from inside another outlived it");
    }

    [TestMethod]
    public void PlacementUpdated_HandlerMayOpenAndCloseOtherPopups()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var content = new Border { Width = 80, Height = 40 };
        var popup = new Popup { Content = content, StaysOpen = true };
        var follower = CreatePopup(30, 30);
        follower.StaysOpen = true;
        follower.PlacementTarget = owner;
        var bystander = CreatePopup(30, 30);
        bystander.StaysOpen = true;
        Open(bystander, owner, new Rect(300, 300, 10, 10));
        Open(popup, owner, new Rect(10, 10, 20, 20));
        popup.PlacementUpdated += (_, _) =>
        {
            bystander.IsOpen = false;
            follower.IsOpen = true;
        };

        content.Height = 90;
        window.PerformLayout();

        Assert.IsFalse(bystander.IsOpen);
        Assert.IsTrue(follower.IsOpen);
        Assert.AreEqual(2, window.OpenPopupCount);
        popup.IsOpen = false;
        follower.IsOpen = false;
    }

    [TestMethod]
    public void ContentReplacedWhileOpen_KeepsTheOpenStateWithoutEvents()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var popup = CreatePopup(80, 40);
        int opened = 0;
        int closed = 0;
        popup.Opened += (_, _) => opened++;
        popup.Closed += (_, _) => closed++;
        Open(popup, owner, new Rect(10, 10, 20, 20));

        popup.Content = new Border { Width = 150, Height = 70 };

        Assert.IsTrue(popup.IsOpen);
        Assert.AreEqual(1, opened);
        Assert.AreEqual(0, closed);
        Assert.AreEqual(150, popup.PlacedBounds.Width, "the surface still shows the old content");

        popup.Content = null;
        Assert.IsFalse(popup.IsOpen, "a popup with nothing to show stayed open");
        Assert.AreEqual(1, closed);
    }

    [TestMethod]
    public void Popup_TakesNoRoomWhereItSits()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        var (window, owner) = CreateWindow();
        var popup = CreatePopup(80, 40);
        var panel = new StackPanel();
        panel.Add(popup);
        owner.Child = panel;
        window.PerformLayout();

        Assert.AreEqual(0, popup.DesiredSize.Width);
        Assert.AreEqual(0, popup.DesiredSize.Height);
        Assert.IsNull(popup.Content!.Parent, "closed content was attached under the popup");
        Assert.AreSame(popup, popup.Content.LogicalParent);
    }

    private static void Open(Popup popup, UIElement target, Rect anchor)
    {
        popup.PlacementTarget = target;
        popup.PlacementRect = anchor;
        popup.IsOpen = true;
    }

    private static (Window window, Border owner) CreateWindow()
    {
        var window = HeadlessWindow.Create(WINDOW_WIDTH, WINDOW_HEIGHT);
        var owner = new Border();
        window.Content = owner;
        window.PerformLayout();
        return (window, owner);
    }

    private static Popup CreatePopup(double width, double height)
        => new() { Content = new Border { Width = width, Height = height } };
}
