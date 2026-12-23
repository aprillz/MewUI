using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Native;
using Aprillz.MewUI.Platform.Linux.X11;

namespace MewUI.Test.Platform;

[TestClass]
public sealed class X11RefreshQueryTests
{
    private static readonly X11OutputRefresh _slow = new(new Rect(0, 0, 1920, 1080), 59.963);
    private static readonly X11OutputRefresh _fast = new(new Rect(1920, 0, 1920, 1080), 154.964);

    [TestMethod]
    public void AWindow_TakesTheRateOfTheOutputItStandsOn()
    {
        Assert.AreEqual(60, X11RefreshQuery.SelectRate([_slow, _fast], [new Rect(100, 100, 800, 600)]));
        Assert.AreEqual(155, X11RefreshQuery.SelectRate([_slow, _fast], [new Rect(2000, 100, 800, 600)]));
        Assert.AreEqual(155, X11RefreshQuery.SelectRate([_slow, _fast], [new Rect(1800, 100, 800, 600)]));
        Assert.AreEqual(155, X11RefreshQuery.SelectRate([_slow, _fast], []));
        Assert.AreEqual(0, X11RefreshQuery.SelectRate([], [new Rect(0, 0, 10, 10)]));
    }

    [TestMethod]
    public void InvalidatedFrames_FollowAFastOutputAndNoSlowOne()
    {
        const long FREQUENCY = 1_000_000;
        Assert.AreEqual(6451, X11RefreshQuery.InvalidationInterval(155, FREQUENCY));
        Assert.AreEqual(16_000, X11RefreshQuery.InvalidationInterval(60, FREQUENCY));
        Assert.AreEqual(16_000, X11RefreshQuery.InvalidationInterval(30, FREQUENCY));
        Assert.AreEqual(16_000, X11RefreshQuery.InvalidationInterval(0, FREQUENCY));
    }

    [TestMethod]
    public void AModesRate_FollowsItsTimings()
    {
        // As a KWin XWayland server reports an output running at 155 Hz.
        var mode = new XRandrExt.ModeInfo { DotClock = 490250000, HorizontalTotal = 2672, VerticalTotal = 1184 };
        Assert.AreEqual(154.964, X11RefreshQuery.RateOf(in mode), 0.001);

        mode = new XRandrExt.ModeInfo { DotClock = 74250000, HorizontalTotal = 2200, VerticalTotal = 1125, Flags = XRandrExt.MODE_INTERLACE };
        Assert.AreEqual(60, X11RefreshQuery.RateOf(in mode), 0.001);
        Assert.AreEqual(0, X11RefreshQuery.RateOf(default));
    }

    [TestMethod]
    public void RandrStructs_MatchLp64HeaderLayout()
    {
        if (IntPtr.Size != 8)
        {
            Assert.Inconclusive("The expected sizes are those of a 64-bit Xlib.");
        }

        Assert.AreEqual(64, Marshal.SizeOf<XRandrExt.ScreenResources>());
        Assert.AreEqual(80, Marshal.SizeOf<XRandrExt.ModeInfo>());
        Assert.AreEqual(64, Marshal.SizeOf<XRandrExt.CrtcInfo>());
    }
}
