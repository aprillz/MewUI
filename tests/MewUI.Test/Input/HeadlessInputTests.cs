using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Input;

/// <summary>
/// Input-driven end-to-end coverage on the headless window: hover state triggers, click
/// routing/focus, and popup close policy, all through the production input router.
/// Not parallelizable: input routing shares process-wide static state (WindowDragDropRouter),
/// so concurrent injected streams from different windows would interfere.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class HeadlessInputTests
{
    private static readonly Color NORMAL_COLOR = Color.FromRgb(10, 20, 30);
    private static readonly Color HOT_COLOR = Color.FromRgb(200, 40, 40);

    [TestMethod]
    public void PointerRouting_HitTestsWindowOncePerEvent()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = new CountingWindow();
        window.AttachBackend(new HeadlessWindowBackend());
        window.SetClientSizeDip(800, 600);
        window.Content = new Border();
        window.PerformLayout();

        window.SendMouseMove(new Point(10, 10));
        Assert.AreEqual(1, window.HitTestCount, "mouse move");

        window.HitTestCount = 0;
        window.SendMouseDown(new Point(10, 10));
        Assert.AreEqual(1, window.HitTestCount, "mouse button");
    }

    private class PointerObserver : ContentControl
    {
        internal MouseEventArgs? LastMove;
        internal MouseWheelEventArgs? LastWheel;
        internal SizeChangedEventArgs? LastSize;

        protected override void OnMouseMove(MouseEventArgs args)
        {
            LastMove = args;
            base.OnMouseMove(args);
        }

        protected override void OnMouseWheel(MouseWheelEventArgs args)
        {
            LastWheel = args;
            base.OnMouseWheel(args);
        }

        protected override void OnSizeChanged(SizeChangedEventArgs args)
        {
            LastSize = args;
            base.OnSizeChanged(args);
        }
    }

    private sealed class InheritedObserver : PointerObserver { }

    [TestMethod]
    public void PointerAndSizeOverrides_KeepIndependentArgumentsAcrossRoutes()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Requires a headless window.");

        var window = HeadlessWindow.Create(320, 240);
        var leaf = new Border { Background = NORMAL_COLOR };
        var observer = new InheritedObserver { Content = leaf };
        window.Content = observer;
        window.PerformLayout();
        var firstSize = observer.LastSize;
        Assert.IsNotNull(firstSize);
        var point = new Point(16, 18);
        window.SendMouseMove(point);
        window.SendMouseWheel(point, 1);
        var move = observer.LastMove;
        var wheel = observer.LastWheel;
        Assert.IsNotNull(move);
        Assert.IsNotNull(wheel);
        Assert.AreSame(leaf, move.OriginalSource);
        Assert.AreSame(leaf, wheel.OriginalSource);
        window.SendMouseMove(new Point(20, 22));
        window.SendMouseWheel(point, -1);
        Assert.AreNotSame(move, observer.LastMove);
        Assert.AreNotSame(wheel, observer.LastWheel);
        Assert.AreEqual(point, move.Position);
        Assert.AreEqual(1d, wheel.Delta.Y);
        window.SetClientSizeDip(400, 300);
        window.PerformLayout();
        Assert.AreNotSame(firstSize, observer.LastSize);
    }

    [TestMethod]
    public void PointerRoute_LateSubscriptionAndNestedDispatchDoNotReuseArguments()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Requires a headless window.");

        var window = HeadlessWindow.Create(240, 180);
        var leaf = new Border { Background = NORMAL_COLOR };
        var parent = new Border { Child = leaf };
        window.Content = parent;
        window.PerformLayout();
        var point = new Point(17, 14);
        window.SendMouseMove(point);
        window.SendMouseWheel(point, 1);
        var moves = new List<MouseEventArgs>();
        int bubbled = 0;
        window.MouseMove += _ => bubbled++;
        parent.MouseMove += args =>
        {
            Assert.AreSame(leaf, args.OriginalSource);
            Assert.AreSame(parent, args.Source);
            moves.Add(args);
            if (moves.Count == 1)
                window.SendMouseMove(new Point(22, 15));
            args.Handled = true;
        };
        window.SendMouseMove(point);
        Assert.HasCount(2, moves);
        Assert.AreNotSame(moves[0], moves[1]);
        Assert.AreEqual(point, moves[0].Position);
        Assert.AreEqual(0, bubbled);
        MouseWheelEventArgs? first = null;
        leaf.MouseWheel += args => first = args;
        parent.MouseWheel += args =>
        {
            Assert.AreSame(first, args);
            Assert.AreSame(leaf, args.OriginalSource);
            Assert.AreSame(parent, args.Source);
            args.Handled = true;
        };
        window.SendMouseWheel(point, 2);
        Assert.IsNotNull(first);
        Assert.IsTrue(first.Handled);
        Assert.AreSame(parent, first.Source);
    }

    [TestMethod]
    public void UnobservedPointerAndSizeChanges_DoNotAllocatePerEvent()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Requires a headless window.");

        var window = HeadlessWindow.Create(240, 180);
        var target = new Border { Background = NORMAL_COLOR };
        window.Content = target;
        window.PerformLayout();
        var detached = new Border();
        void Exercise(int index)
        {
            var point = new Point(10 + index % 2, 15);
            window.SendMouseMove(point);
            window.SendMouseWheel(point, 1);
            int width = 50 + index % 2;
            detached.Measure(new Size(width, 60));
            detached.Arrange(new Rect(0, 0, width, 60));
        }

        for (int index = 0; index < 100; index++)
            Exercise(index);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 2000; index++)
            Exercise(index);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.IsLessThan(2000L, allocated);
        SizeChangedEventArgs? last = null;
        detached.SizeChanged += args => last = args;
        Exercise(0);
        Assert.IsNotNull(last);
    }

    [TestMethod]
    public void ScrollViewer_WheelHonorsSubscriptionsAndStopsBubbling()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Requires a headless window.");

        var window = HeadlessWindow.Create(240, 180);
        var viewer = new ScrollViewer
        {
            VerticalScroll = ScrollMode.Visible,
            Content = new Border { Background = NORMAL_COLOR, Height = 1200 }
        };
        window.Content = viewer;
        window.PerformLayout();
        int bubbled = 0;
        window.MouseWheel += _ => bubbled++;
        var point = new Point(18, 20);
        window.SendMouseWheel(point, -1);
        double offset = viewer.VerticalOffset;
        Assert.IsGreaterThan(0d, offset);
        MouseWheelEventArgs? retained = null;
        void Consume(MouseWheelEventArgs args)
        {
            retained = args;
            args.Handled = true;
        }

        viewer.MouseWheel += Consume;
        window.SendMouseWheel(point, -1);
        Assert.IsNotNull(retained);
        Assert.AreSame(viewer, retained.Source);
        Assert.AreEqual(offset, viewer.VerticalOffset);
        viewer.MouseWheel -= Consume;
        window.SendMouseWheel(point, -1);
        Assert.IsGreaterThan(offset, viewer.VerticalOffset);
        Assert.AreEqual(0, bubbled);
    }

    [TestMethod]
    public void HoverTransitions_AllocateOnlyWhenObservedAndPreserveSources()
    {
        var first = new Border();
        var second = new Border();
        void Cross()
        {
            first.SetMouseOver(true);
            first.SetMouseOver(false);
            second.SetMouseOver(true);
            second.SetMouseOver(false);
        }

        for (int index = 0; index < 100; index++)
            Cross();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 2000; index++)
            Cross();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.IsLessThan(2000L, allocated);

        MouseEventArgs? enter = null;
        MouseEventArgs? leave = null;
        first.MouseEnter += args => enter = args;
        first.MouseLeave += args => leave = args;
        Cross();
        Assert.IsNotNull(enter);
        Assert.IsNotNull(leave);
        Assert.AreNotSame(enter, leave);
        Assert.AreSame(first, enter.OriginalSource);
        Assert.AreSame(first, leave.Source);
    }

    private sealed class CustomButton : Button
    {
        internal MouseEventArgs? Enter;
        internal MouseEventArgs? Leave;
        internal MouseEventArgs? Move;
        internal bool Forward;

        protected override void OnMouseEnter(MouseEventArgs args)
        {
            Enter = args;
            base.OnMouseEnter(args);
        }

        protected override void OnMouseLeave(MouseEventArgs args)
        {
            Leave = args;
            base.OnMouseLeave(args);
        }

        protected override void OnMouseMove(MouseEventArgs args)
        {
            Move = args;
            if (Forward)
                base.OnMouseMove(args);
        }
    }

    [TestMethod]
    public void DerivedButton_ControlsBaseDispatchAndSharesArgumentsWithSubscribers()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Requires a headless window.");

        var window = HeadlessWindow.Create(240, 180);
        var button = new CustomButton { Width = 100, Height = 80 };
        window.Content = button;
        window.PerformLayout();
        MouseEventArgs? entered = null;
        MouseEventArgs? left = null;
        MouseEventArgs? moved = null;
        button.MouseEnter += args => entered = args;
        button.MouseLeave += args => left = args;
        button.MouseMove += args => moved = args;
        var point = new Point(button.Bounds.X + 12, button.Bounds.Y + 15);
        window.SendMouseMove(point);
        Assert.IsNotNull(entered);
        Assert.AreSame(button.Enter, entered);
        var first = button.Move;
        Assert.IsNotNull(first);
        Assert.IsNull(moved);
        button.Forward = true;
        window.SendMouseMove(new Point(point.X + 1, point.Y));
        Assert.IsNotNull(moved);
        Assert.AreSame(button.Move, moved);
        Assert.AreNotSame(first, moved);
        Assert.AreEqual(point, first.Position);
        window.SendMouseMove(new Point(235, 175));
        Assert.IsNotNull(left);
        Assert.AreSame(button.Leave, left);
        Assert.AreNotSame(entered, left);
    }

    [TestMethod]
    public void Slider_WheelHandlerObservesSubscriberAndUpdatesRetainedArguments()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Requires a headless window.");

        var window = HeadlessWindow.Create(240, 180);
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = 50 };
        window.Content = slider;
        window.PerformLayout();
        var point = new Point(slider.Bounds.X + 6, slider.Bounds.Y + 6);
        int bubbled = 0;
        window.MouseWheel += _ => bubbled++;
        MouseWheelEventArgs? observed = null;
        bool intercept = true;
        void Observe(MouseWheelEventArgs args)
        {
            observed = args;
            args.Handled = intercept;
        }

        slider.MouseWheel += Observe;
        window.SendMouseWheel(point, 1);
        Assert.AreEqual(50d, slider.Value);
        var original = observed;
        Assert.IsNotNull(original);
        Assert.IsTrue(original.Handled);
        intercept = false;
        window.SendMouseWheel(point, 1);
        Assert.IsNotNull(observed);
        Assert.AreNotSame(original, observed);
        Assert.IsTrue(observed.Handled);
        Assert.AreSame(slider, observed.Source);
        Assert.IsTrue(slider.Value > 50);
        Assert.AreEqual(0, bubbled);
        slider.MouseWheel -= Observe;
        slider.ChangeOnWheel = false;
        window.SendMouseWheel(point, 1);
        Assert.AreEqual(1, bubbled);
    }

    [TestMethod]
    public void UnobservedSlider_MoveAndDisabledWheelDoNotAllocateAfterUnsubscribe()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Requires a headless window.");

        var window = HeadlessWindow.Create(240, 180);
        var slider = new Slider { ChangeOnWheel = false };
        window.Content = slider;
        window.PerformLayout();
        var point = new Point(slider.Bounds.X + 8, slider.Bounds.Y + 8);
        int hits = 0;
        void Observe(MouseEventArgs args) => hits++;
        slider.MouseMove += Observe;
        slider.MouseWheel += Observe;
        window.SendMouseMove(point);
        window.SendMouseWheel(point, 1);
        Assert.AreEqual(2, hits);
        slider.MouseMove -= Observe;
        slider.MouseWheel -= Observe;
        for (int index = 0; index < 128; index++)
        {
            window.SendMouseMove(point);
            window.SendMouseWheel(point, 1);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 2048; index++)
        {
            window.SendMouseMove(point);
            window.SendMouseWheel(point, 1);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.AreEqual(0L, allocated);
        Assert.AreEqual(2, hits);
    }

    private sealed class CountingWindow : Window
    {
        public int HitTestCount { get; set; }

        protected override UIElement? OnHitTest(Point point)
        {
            HitTestCount++;
            return base.OnHitTest(point);
        }
    }

    private static StyleSheet HotSheet(double hotWidth = 100)
    {
        var sheet = new StyleSheet();
        sheet.Define("hot", () => new Style(typeof(Border))
        {
            Setters =
            [
                Setter.Create(FrameworkElement.WidthProperty, 100.0),
                Setter.Create(FrameworkElement.HeightProperty, 40.0),
                Setter.Create(Control.BackgroundProperty, NORMAL_COLOR),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, HOT_COLOR),
                        Setter.Create(FrameworkElement.WidthProperty, hotWidth),
                    ],
                },
            ],
        });
        return sheet;
    }

    [TestMethod]
    public void MouseMove_AppliesAndRestoresHotTrigger()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        var container = new Border { StyleSheet = HotSheet() };
        var target = new Border { StyleName = "hot" };
        container.Child = target;
        window.Content = container;
        window.PerformLayout();

        Assert.AreEqual(NORMAL_COLOR, target.Background);

        window.SendMouseMove(target.CenterOf());
        Assert.IsTrue(target.IsMouseOver, "hit test routed mouse-over to the target");
        window.PerformLayout(); // state reconciliation happens in the pre-layout visual-state update
        Assert.AreEqual(HOT_COLOR, target.Background, "Hot trigger applied at the next update pass");

        window.SendMouseMove(new Point(1, 1));
        Assert.IsFalse(target.IsMouseOver);
        window.PerformLayout();
        Assert.AreEqual(NORMAL_COLOR, target.Background, "base setter restored after hover ends");
    }

    // Multiple state changes inside one frame resolve once, to the final state, at the
    // visual-state update.
    [TestMethod]
    public void SameFrameEnterLeave_ResolvesToFinalStateOnly()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        var container = new Border { StyleSheet = HotSheet() };
        var target = new Border { StyleName = "hot" };
        container.Child = target;
        window.Content = container;
        window.PerformLayout();

        window.SendMouseMove(target.CenterOf());
        window.SendMouseMove(new Point(1, 1));
        window.PerformLayout();

        Assert.IsFalse(target.IsMouseOver);
        Assert.AreEqual(NORMAL_COLOR, target.Background, "enter+leave within one frame nets out to the base state");
    }

    [TestMethod]
    public void HotTrigger_LayoutPropertyReflowsOnNextLayout()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        var container = new Border { StyleSheet = HotSheet(hotWidth: 200) };
        var target = new Border { StyleName = "hot", HorizontalAlignment = HorizontalAlignment.Left };
        container.Child = target;
        window.Content = container;
        window.PerformLayout();
        Assert.AreEqual(100, target.Bounds.Width);

        window.SendMouseMove(target.CenterOf());
        window.PerformLayout();
        Assert.AreEqual(200, target.Bounds.Width, "Hot trigger width applied in the following layout pass");
    }

    [TestMethod]
    public void Click_RaisesButtonClickAndFocuses()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        var button = new Button
        {
            Content = new TextBlock { Text = "Click Me" },
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        window.Content = button;
        window.PerformLayout();

        int clicks = 0;
        button.Click += () => clicks++;

        window.SendClick(button.CenterOf());

        Assert.AreEqual(1, clicks, "click routed through hit test and raised Click");
        Assert.IsTrue(button.IsFocused, "pointer down focused the button");
    }

    private sealed class PressableControl : ContentControl
    {
        public void Press(bool pressed) => SetPressed(pressed);
    }

    // On-screen elements animate their state transition; off-screen elements snap at the
    // visual-state update so no animation runs on invisible pixels.
    [TestMethod]
    public void VisualStateUpdate_AnimatesOnScreenAndSnapsOffScreen()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var normal = Color.FromRgb(10, 10, 10);
        var pressed = Color.FromRgb(220, 30, 30);
        var sheet = new StyleSheet();
        sheet.Define("pressable", () => new Style(typeof(ContentControl))
        {
            Transitions = [Transition.Create(Control.BackgroundProperty, durationMs: 500)],
            Setters = [Setter.Create(Control.BackgroundProperty, normal)],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters = [Setter.Create(Control.BackgroundProperty, pressed)],
                },
            ],
        });

        var window = HeadlessWindow.Create();
        var stack = new StackPanel { StyleSheet = sheet };
        var onScreen = new PressableControl { StyleName = "pressable", Height = 40 };
        var spacer = new Border { Height = 2000 };
        var offScreen = new PressableControl { StyleName = "pressable", Height = 40 };
        stack.Add(onScreen);
        stack.Add(spacer);
        stack.Add(offScreen);
        window.Content = stack;
        window.PerformLayout();

        onScreen.Press(true);
        offScreen.Press(true);
        window.PerformLayout();

        Assert.AreEqual(pressed, offScreen.Background, "off-screen element snapped to the target value");
        Assert.AreNotEqual(pressed, onScreen.Background, "on-screen element is animating from the base value");
    }

    [TestMethod]
    public void ClickOutsidePopup_ClosesIt()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();

        // Keep the owner small: clicking the owner counts as "related" and keeps the popup open,
        // so the outside click must land on empty window space.
        var owner = new Border
        {
            Width = 50,
            Height = 50,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        window.Content = owner;
        window.PerformLayout();

        var popupRoot = new Border { Background = Color.FromRgb(1, 2, 3) };
        window.ShowPopup(owner, popupRoot, _ => new Rect(200, 200, 100, 50));
        Assert.AreSame(window, popupRoot.FindVisualRoot(), "popup attached");

        window.SendClick(new Point(600, 500));
        Assert.IsNull(popupRoot.FindVisualRoot(), "pointer-down close policy detached the popup");
    }
}
