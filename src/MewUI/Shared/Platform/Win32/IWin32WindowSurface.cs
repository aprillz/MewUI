namespace Aprillz.MewUI.Platform.Win32;

/// <summary>
/// Win32 window surface (HWND-based).
/// </summary>
public interface IWin32WindowSurface : IWindowSurface
{
    /// <summary>Gets the window handle (HWND).</summary>
    nint Hwnd { get; }

    /// <summary>
    /// Indicates the surface requires an alpha channel for transparent composition
    /// (e.g., system backdrop effects). Graphics backends should use premultiplied alpha
    /// rendering and alpha-preserving presentation when this is <see langword="true"/>.
    /// </summary>
    bool TransparentComposition => false;

    /// <summary>
    /// Gets the height in device pixels of the strip at the top of the client area that the system
    /// composes with the window frame using the alpha of each pixel. A backend whose buffer leaves
    /// alpha undefined presents this strip opaque.
    /// </summary>
    int FrameCompositedTopPixels => 0;
}

/// <summary>
/// Win32 window surface that provides an HDC valid for the current render pass.
/// </summary>
public interface IWin32HdcWindowSurface : IWin32WindowSurface
{
    /// <summary>Gets the device context (HDC) valid for the current render pass.</summary>
    nint Hdc { get; }
}

