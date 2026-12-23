using System.Diagnostics;
using System.Runtime.InteropServices;

using Aprillz.MewUI.Native;

namespace Aprillz.MewUI.Platform.Win32;

/// <summary>The refresh times of the display, for a loop that paces frames itself.</summary>
internal static class DisplayClock
{
    /// <summary>
    /// Returns the last refresh and the time between two, in <see cref="Stopwatch"/> ticks; false when the system reports
    /// none or reports those of a display that does not run at <paramref name="refreshHz"/>.
    /// </summary>
    internal static bool TryRead(int refreshHz, out long lastRefresh, out long period)
    {
        lastRefresh = 0;
        period = 0;
        var timing = new Dwmapi.DWM_TIMING_INFO { cbSize = (uint)Marshal.SizeOf<Dwmapi.DWM_TIMING_INFO>() };
        if (refreshHz <= 0 || Dwmapi.DwmGetCompositionTimingInfo(0, ref timing) < 0 || timing.qpcRefreshPeriod == 0)
        {
            return false;
        }

        // A rate is a whole number while the display runs at, say, 59.94 Hz.
        double expected = (double)Stopwatch.Frequency / refreshHz;
        if (Math.Abs(timing.qpcRefreshPeriod - expected) > expected * 0.02)
        {
            return false;
        }

        lastRefresh = (long)timing.qpcVBlank;
        period = (long)timing.qpcRefreshPeriod;
        return true;
    }

    /// <summary>Moves <paramref name="deadline"/> to the nearest time a frame should start at.</summary>
    internal static long Align(long deadline, long lastRefresh, long period)
    {
        // A frame starts a quarter in: late enough that an early wake still falls after the refresh, and with most of
        // the time left before the next one.
        long start = lastRefresh + period / 4;
        return start + (long)Math.Round((double)(deadline - start) / period) * period;
    }
}
