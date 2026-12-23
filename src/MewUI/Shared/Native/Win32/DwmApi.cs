using System.Runtime.InteropServices;

namespace Aprillz.MewUI.Native;

internal static partial class Dwmapi
{
    private const string LibraryName = "dwmapi.dll";

    /// <summary>
    /// DWMWINDOWATTRIBUTE enumeration for DwmSetWindowAttribute.
    /// </summary>
    internal enum DwmWindowAttribute : uint
    {
        /// <summary>
        /// Lets a host backdrop brush of the system compositor show what is behind the window. Value is BOOL.
        /// </summary>
        DWMWA_USE_HOSTBACKDROPBRUSH = 17,

        /// <summary>
        /// Use immersive dark mode (Windows 10 build 17763-18985).
        /// </summary>
        DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19,

        /// <summary>
        /// Use immersive dark mode (Windows 10 build 18985+).
        /// </summary>
        DWMWA_USE_IMMERSIVE_DARK_MODE = 20,

        /// <summary>
        /// Sets the window border color (Windows 11+). Value is COLORREF.
        /// </summary>
        DWMWA_BORDER_COLOR = 34,

        /// <summary>
        /// Sets the window caption (title bar) color (Windows 11+). Value is COLORREF.
        /// </summary>
        DWMWA_CAPTION_COLOR = 35,

        /// <summary>
        /// Sets the window caption text color (Windows 11+). Value is COLORREF.
        /// </summary>
        DWMWA_TEXT_COLOR = 36,
    }

    /// <summary>
    /// Sets the value of Desktop Window Manager (DWM) attributes for a window.
    /// </summary>
    [LibraryImport(LibraryName)]
    internal static partial int DwmSetWindowAttribute(
        nint hwnd,
        DwmWindowAttribute dwAttribute,
        ref int pvAttribute,
        int cbAttribute);

    /// <summary>The leading fields of DWM_TIMING_INFO; the ones after them are not read.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1, Size = 292)]
    internal struct DWM_TIMING_INFO
    {
        public uint cbSize;
        public uint rateRefreshNumerator;
        public uint rateRefreshDenominator;
        public ulong qpcRefreshPeriod;
        public uint rateComposeNumerator;
        public uint rateComposeDenominator;
        public ulong qpcVBlank;
    }

    /// <summary>
    /// Reads the refresh times of the desktop composition; <paramref name="hwnd"/> has to be 0.
    /// </summary>
    [LibraryImport(LibraryName)]
    internal static partial int DwmGetCompositionTimingInfo(nint hwnd, ref DWM_TIMING_INFO pTimingInfo);

    [StructLayout(LayoutKind.Sequential)]
    internal struct MARGINS
    {
        public int cxLeftWidth;
        public int cxRightWidth;
        public int cyTopHeight;
        public int cyBottomHeight;
    }

    [LibraryImport(LibraryName)]
    internal static partial int DwmExtendFrameIntoClientArea(nint hwnd, ref MARGINS pMarInset);

    [LibraryImport(LibraryName)]
    internal static partial int DwmIsCompositionEnabled(out int pfEnabled);
}
