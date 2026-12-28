using System.Runtime.InteropServices;

using Aprillz.MewUI;

namespace MewUI.WindowAutomationTest;

internal static class WindowPixel
{
    public static (byte B, byte G, byte R, byte A) Sample(Window window, Point location)
    {
        if (OperatingSystem.IsLinux())
        {
            double scale = window.GetDpi() / 96.0;
            nint image = XGetImage(Application.Current.PlatformHost.NativeDisplay, window.Handle,
                (int)(location.X * scale), (int)(location.Y * scale), 1, 1, nuint.MaxValue, 2);
            Assert.AreNotEqual(0, image);
            try
            {
                nuint pixel = XGetPixel(image, 0, 0);
                return ((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16), 255);
            }
            finally
            {
                XDestroyImage(image);
            }
        }

        var screen = window.ClientToScreen(location);
        if (OperatingSystem.IsMacOS())
        {
            // Only sample the test application's own window, in global display points.
            nint native = Send(window.Handle, sel_registerName("window"));
            uint number = (uint)Send(native, sel_registerName("windowNumber"));
            Assert.AreNotEqual(0u, number);
            double scale = MacScreens.ReferenceScale();
            var rect = new MacScreens.NSRect { X = Math.Floor(screen.X / scale),
                Y = Math.Floor(screen.Y / scale), Width = 1, Height = 1 };
            nint image = CGWindowListCreateImage(rect, 8, number, 1);
            Assert.AreNotEqual(0, image, "No image of the test window.");
            try
            {
                nint data = CGDataProviderCopyData(CGImageGetDataProvider(image));
                Assert.AreNotEqual(0, data);
                try
                {
                    Assert.IsTrue(CFDataGetLength(data) >= 4);
                    nint pixel = CFDataGetBytePtr(data);
                    return (Marshal.ReadByte(pixel), Marshal.ReadByte(pixel, 1),
                        Marshal.ReadByte(pixel, 2), Marshal.ReadByte(pixel, 3));
                }
                finally
                {
                    CFRelease(data);
                }
            }
            finally
            {
                CGImageRelease(image);
            }
        }

        var capture = ScreenCapture.OfClientArea(window.Handle);
        double dpiScale = window.GetDpi() / 96.0;
        return capture.At((int)(location.X * dpiScale), (int)(location.Y * dpiScale));
    }

    private const string X11 = "libX11.so.6";
    private const string OBJC = "/usr/lib/libobjc.dylib";
    private const string CORE_GRAPHICS = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CORE_FOUNDATION = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [DllImport(X11)] private static extern nint XGetImage(nint display, nint window, int x, int y, uint width, uint height, nuint planeMask, int format);
    [DllImport(X11)] private static extern nuint XGetPixel(nint image, int x, int y);
    [DllImport(X11)] private static extern int XDestroyImage(nint image);
    [DllImport(OBJC)] private static extern nint sel_registerName(string name);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")] private static extern nint Send(nint receiver, nint selector);
    [DllImport(CORE_GRAPHICS)] private static extern nint CGWindowListCreateImage(MacScreens.NSRect rect, uint listOption, uint windowId, uint imageOption);
    [DllImport(CORE_GRAPHICS)] private static extern nint CGImageGetDataProvider(nint image);
    [DllImport(CORE_GRAPHICS)] private static extern nint CGDataProviderCopyData(nint provider);
    [DllImport(CORE_GRAPHICS)] private static extern void CGImageRelease(nint image);
    [DllImport(CORE_FOUNDATION)] private static extern nint CFDataGetBytePtr(nint data);
    [DllImport(CORE_FOUNDATION)] private static extern nint CFDataGetLength(nint data);
    [DllImport(CORE_FOUNDATION)] private static extern void CFRelease(nint obj);
}
