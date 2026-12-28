using System.Reflection;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>The hidden mode scrolls like the automatic one and only leaves the scrollbar out.</summary>
[TestClass]
[DoNotParallelize]
public sealed class ScrollViewerHiddenModeTests
{
    private static (Window Window, ScrollViewer Viewer) Create(ScrollMode mode, double contentHeight)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var viewer = new ScrollViewer { Content = new Border { Width = 50, Height = contentHeight }, VerticalScroll = mode };
        var window = HeadlessWindow.Create(200, 100);
        window.Content = viewer;
        window.PerformLayout();
        return (window, viewer);
    }

    private static int VisibleBarCount(ScrollViewer viewer)
    {
        int count = 0;
        ((IVisualTreeHost)viewer).VisitChildren(child =>
        {
            count += child is ScrollBar { IsVisible: true } ? 1 : 0;
            return true;
        });
        return count;
    }

    [TestMethod]
    public void AutoHide_AllocatesOnDemandAndStopsOnDisableAndDispose()
    {
        const BindingFlags FIELDS = BindingFlags.NonPublic | BindingFlags.Instance;
        var (window, viewer) = Create(ScrollMode.Auto, contentHeight: 400);
        try
        {
            var state = typeof(ScrollViewer).GetField("_barFade", FIELDS)!;
            var bar = (ScrollBar)typeof(ScrollViewer).GetField("_vBar", FIELDS)!.GetValue(viewer)!;
            viewer.SetScrollOffsets(0, 20);
            window.PerformLayout();
            Assert.IsNull(state.GetValue(viewer));
            Assert.AreEqual(1.0, bar.RenderOpacity);

            viewer.AutoHideScrollBars = true;
            window.PerformLayout();
            var fade = state.GetValue(viewer);
            Assert.IsNotNull(fade);
            Assert.AreEqual(0.0, bar.RenderOpacity);
            viewer.SetScrollOffsets(0, 40);
            var timer = (DispatcherTimer)fade.GetType().GetField("_idleTimer", FIELDS)!.GetValue(fade)!;
            var clock = (AnimationClock)fade.GetType().GetField("_fadeClock", FIELDS)!.GetValue(fade)!;
            Assert.IsTrue(timer.IsEnabled);
            Assert.IsTrue(clock.IsRunning);

            viewer.AutoHideScrollBars = false;
            window.PerformLayout();
            Assert.IsFalse(timer.IsEnabled);
            Assert.IsFalse(clock.IsRunning);
            Assert.AreEqual(1.0, bar.RenderOpacity);

            viewer.AutoHideScrollBars = true;
            window.PerformLayout();
            Assert.AreSame(fade, state.GetValue(viewer));
            Assert.AreEqual(0.0, bar.RenderOpacity);
            viewer.SetScrollOffsets(0, 60);
            Assert.IsTrue(timer.IsEnabled);
            Assert.IsTrue(clock.IsRunning);
            viewer.Dispose();
            Assert.IsFalse(timer.IsEnabled);
            Assert.IsFalse(clock.IsRunning);
        }
        finally
        {
            window.Close();
        }
    }

    [TestMethod]
    public void Hidden_ScrollsWithoutABar()
    {
        var (window, viewer) = Create(ScrollMode.Hidden, contentHeight: 400);
        Assert.AreEqual(0, VisibleBarCount(viewer));
        var barPlace = new Point(viewer.Bounds.Right - 2, viewer.Bounds.Y + 20);
        Assert.AreSame(viewer, window.HitTest(barPlace));

        window.SendMouseWheel(barPlace, -1);
        window.PerformLayout();
        Assert.IsGreaterThan(0, viewer.VerticalOffset);

        viewer.SetScrollOffsets(0, 1000);
        window.PerformLayout();
        Assert.AreEqual(viewer.ExtentHeight - viewer.ViewportHeight, viewer.VerticalOffset, 0.001);
    }

    [TestMethod]
    public void Extent_FollowsTheContentAndRaisesScrollChanged()
    {
        var (window, viewer) = Create(ScrollMode.Auto, contentHeight: 400);
        Assert.AreEqual(400, viewer.ExtentHeight, 0.001);
        int raised = 0;
        viewer.ScrollChanged += () => raised++;

        ((Border)viewer.Content!).Height = 600;
        window.PerformLayout();

        Assert.AreEqual(600, viewer.ExtentHeight, 0.001);
        Assert.AreEqual(1, raised);
    }
}
