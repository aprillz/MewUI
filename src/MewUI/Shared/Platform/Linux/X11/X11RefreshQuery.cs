using System.Runtime.InteropServices;
using Aprillz.MewUI.Native;

namespace Aprillz.MewUI.Platform.Linux.X11;

/// <summary>An output that shows a part of the root window, and how often it does.</summary>
internal readonly record struct X11OutputRefresh(Rect Bounds, double Hertz);

/// <summary>
/// Reads refresh rates per output. The screen-wide rate of older RandR is that of one output, whichever the
/// server lists first, so it says nothing about a window on another one.
/// </summary>
internal static class X11RefreshQuery
{
    // A nested or virtual server can report 0 or 1, neither of which is a rate.
    private const double LOWEST_RATE = 1.5;

    private const int SLOWEST_PACE = 60;

    /// <summary>The longest invalidation interval, in milliseconds.</summary>
    internal const int LONGEST_INTERVAL_MS = 16;

    /// <summary>Reads the outputs in use; empty when RandR is absent or reports no usable mode.</summary>
    internal static List<X11OutputRefresh> Read(nint display, nint root)
    {
        var outputs = new List<X11OutputRefresh>();
        if (XRandrExt.XRRQueryVersion(display, out int major, out int minor) == 0 ||
            (major == 1 && minor < 3) || major < 1)
        {
            return outputs;
        }

        nint data = XRandrExt.XRRGetScreenResourcesCurrent(display, root);
        if (data == 0)
        {
            return outputs;
        }

        try
        {
            var resources = Marshal.PtrToStructure<XRandrExt.ScreenResources>(data);
            for (int index = 0; index < resources.CrtcCount; index++)
            {
                nint crtcData = XRandrExt.XRRGetCrtcInfo(display, data, (nuint)Marshal.ReadIntPtr(resources.Crtcs, index * IntPtr.Size));
                if (crtcData == 0)
                {
                    continue;
                }

                try
                {
                    var crtc = Marshal.PtrToStructure<XRandrExt.CrtcInfo>(crtcData);
                    double rate = crtc.Mode == 0 ? 0 : ReadRate(resources, crtc.Mode);
                    if (rate >= LOWEST_RATE)
                    {
                        outputs.Add(new X11OutputRefresh(new Rect(crtc.X, crtc.Y, crtc.Width, crtc.Height), rate));
                    }
                }
                finally
                {
                    XRandrExt.XRRFreeCrtcInfo(crtcData);
                }
            }
        }
        finally
        {
            XRandrExt.XRRFreeScreenResources(data);
        }

        return outputs;
    }

    /// <summary>The rate of a mode in Hz, or 0 when its timings give none.</summary>
    internal static double RateOf(in XRandrExt.ModeInfo mode)
    {
        double lines = mode.VerticalTotal;
        if ((mode.Flags & XRandrExt.MODE_DOUBLE_SCAN) != 0)
        {
            lines *= 2;
        }

        if ((mode.Flags & XRandrExt.MODE_INTERLACE) != 0)
        {
            lines /= 2;
        }

        double dots = mode.HorizontalTotal * lines;
        return dots > 0 ? mode.DotClock / dots : 0;
    }

    /// <summary>
    /// The highest rate among the outputs the windows stand on, rounded to whole Hz. Windows on no output
    /// leave it to the fastest one, and no outputs at all give 0.
    /// </summary>
    internal static int SelectRate(IReadOnlyList<X11OutputRefresh> outputs, IReadOnlyList<Rect> windows)
    {
        double shown = 0;
        double fastest = 0;
        for (int index = 0; index < outputs.Count; index++)
        {
            var output = outputs[index];
            fastest = Math.Max(fastest, output.Hertz);
            for (int windowIndex = 0; windowIndex < windows.Count; windowIndex++)
            {
                if (output.Bounds.IntersectsWith(windows[windowIndex]))
                {
                    shown = Math.Max(shown, output.Hertz);
                }
            }
        }

        return (int)Math.Round(shown > 0 ? shown : fastest);
    }

    /// <summary>
    /// How long repaints asked for by an invalidation are held apart, in ticks of <paramref name="frequency"/> to
    /// the second: a frame of the output, and never longer than one of a 60 Hz screen.
    /// </summary>
    internal static long InvalidationInterval(int hertz, long frequency)
        => hertz > SLOWEST_PACE ? frequency / hertz : LONGEST_INTERVAL_MS * frequency / 1000;

    private static double ReadRate(in XRandrExt.ScreenResources resources, nuint modeId)
    {
        int stride = Marshal.SizeOf<XRandrExt.ModeInfo>();
        for (int index = 0; index < resources.ModeCount; index++)
        {
            var mode = Marshal.PtrToStructure<XRandrExt.ModeInfo>(resources.Modes + index * stride);
            if (mode.Id == modeId)
            {
                return RateOf(in mode);
            }
        }

        return 0;
    }
}
