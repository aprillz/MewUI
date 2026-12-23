using System.Runtime.InteropServices;

namespace Aprillz.MewUI.Native;

/// <summary>
/// Optional monitor geometry and refresh-rate queries; callers must handle unavailable extensions.
/// </summary>
internal static partial class XRandrExt
{
    private const string LibraryName = "libXrandr.so.2";

    [LibraryImport(LibraryName)]
    public static partial int XRRQueryExtension(nint display, out int eventBase, out int errorBase);

    [LibraryImport(LibraryName)]
    public static partial int XRRQueryVersion(nint display, out int major, out int minor);

    [LibraryImport(LibraryName)]
    public static partial nint XRRGetMonitors(nint display, nint window, int active, out int count);

    [LibraryImport(LibraryName)]
    public static partial void XRRFreeMonitors(nint monitors);

    [LibraryImport(LibraryName)]
    public static partial nint XRRGetScreenResourcesCurrent(nint display, nint window);

    [LibraryImport(LibraryName)]
    public static partial void XRRFreeScreenResources(nint resources);

    [LibraryImport(LibraryName)]
    public static partial nint XRRGetCrtcInfo(nint display, nint resources, nuint crtc);

    [LibraryImport(LibraryName)]
    public static partial void XRRFreeCrtcInfo(nint crtcInfo);

    [LibraryImport(LibraryName)]
    public static partial void XRRSelectInput(nint display, nint window, int mask);

    internal const int SCREEN_CHANGE_NOTIFY_MASK = 1 << 0;
    internal const int CRTC_CHANGE_NOTIFY_MASK = 1 << 1;

    // Offsets from the extension's event base.
    internal const int SCREEN_CHANGE_NOTIFY = 0;
    internal const int NOTIFY = 1;

    internal const nuint MODE_INTERLACE = 0x10;
    internal const nuint MODE_DOUBLE_SCAN = 0x20;

    [LibraryImport("libXinerama.so.1")]
    public static partial int XineramaIsActive(nint display);

    [LibraryImport("libXinerama.so.1")]
    public static partial nint XineramaQueryScreens(nint display, out int count);

    [StructLayout(LayoutKind.Sequential)]
    internal struct MonitorInfo
    {
        public nuint Name;
        public int Primary;
        public int Automatic;
        public int OutputCount;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public int WidthMillimeters;
        public int HeightMillimeters;
        public nint Outputs;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ScreenResources
    {
        public nuint Timestamp;
        public nuint ConfigTimestamp;
        public int CrtcCount;
        public nint Crtcs;
        public int OutputCount;
        public nint Outputs;
        public int ModeCount;
        public nint Modes;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ModeInfo
    {
        public nuint Id;
        public uint Width;
        public uint Height;
        public nuint DotClock;
        public uint HorizontalSyncStart;
        public uint HorizontalSyncEnd;
        public uint HorizontalTotal;
        public uint HorizontalSkew;
        public uint VerticalSyncStart;
        public uint VerticalSyncEnd;
        public uint VerticalTotal;
        public nint Name;
        public uint NameLength;
        public nuint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CrtcInfo
    {
        public nuint Timestamp;
        public int X;
        public int Y;
        public uint Width;
        public uint Height;
        public nuint Mode;
        public ushort Rotation;
        public int OutputCount;
        public nint Outputs;
        public ushort Rotations;
        public int PossibleCount;
        public nint Possible;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XineramaScreenInfo
    {
        public int ScreenNumber;
        public short X;
        public short Y;
        public short Width;
        public short Height;
    }
}
