using Aprillz.MewUI.Platform.Win32;

namespace MewUI.Test.Core;

[TestClass]
public sealed class DisplayClockTests
{
    [TestMethod]
    public void AlignedDeadlines_StepByOneRefreshWhateverTheRefreshReportedLast()
    {
        const long PERIOD = 83_417;
        long lastRefresh = 5_000_000;
        long deadline = DisplayClock.Align(4_321_000, lastRefresh, PERIOD);

        for (int frame = 0; frame < 1000; frame++)
        {
            // The refresh read may be a few back or ahead of the frame being timed.
            long reported = lastRefresh + (frame + frame % 5 - 2) * PERIOD;
            long next = DisplayClock.Align(deadline + PERIOD, reported, PERIOD);
            Assert.AreEqual(PERIOD, next - deadline);
            deadline = next;
        }

        Assert.AreEqual(PERIOD / 4, (deadline - lastRefresh) % PERIOD);
    }
}
