using System.Runtime.InteropServices;

namespace Aprillz.MewUI.Native;

// Linux OpenGL + GLX entrypoints.
internal static partial class LibGL
{
    private const string LibraryName = "libGL.so.1";

    // GLX
    [LibraryImport(LibraryName)]
    public static partial nint glXChooseVisual(nint display, int screen, nint attribList);

    [LibraryImport(LibraryName)]
    public static partial nint glXChooseFBConfig(
        nint display,
        int screen,
        [MarshalAs(UnmanagedType.LPArray)] int[] attribList,
        out int nelements);

    [LibraryImport(LibraryName)]
    public static partial nint glXGetVisualFromFBConfig(nint display, nint config);

    [LibraryImport(LibraryName)]
    public static partial int glXGetFBConfigAttrib(nint display, nint config, int attribute, out int value);

    [LibraryImport(LibraryName)]
    public static partial nint glXCreateContext(nint display, nint visualInfo, nint shareList, int direct);

    // Resolve the frame operations together on first use, independently of the active context.
    private static unsafe class Context
    {
        internal static readonly nint Library = NativeLibrary.TryLoad(LibraryName, typeof(LibGL).Assembly, null, out var library)
            ? library : NativeLibrary.Load("libGL.so", typeof(LibGL).Assembly, null);
        internal static readonly delegate* unmanaged<void> Finish =
            (delegate* unmanaged<void>)NativeLibrary.GetExport(Library, nameof(glFinish));
        internal static readonly delegate* unmanaged<nint> GetCurrent = (delegate* unmanaged<nint>)NativeLibrary.GetExport(Library, nameof(glXGetCurrentContext));
        internal static readonly delegate* unmanaged<nint, nint, nint, int> MakeCurrent =
            (delegate* unmanaged<nint, nint, nint, int>)NativeLibrary.GetExport(Library, nameof(glXMakeCurrent));
        internal static readonly delegate* unmanaged<nint, nint, void> SwapBuffers =
            (delegate* unmanaged<nint, nint, void>)NativeLibrary.GetExport(Library, nameof(glXSwapBuffers));
    }

    internal static nint GetExport(string name) => NativeLibrary.GetExport(Context.Library, name);

    internal static bool TryGetExport(string name, out nint address)
        => NativeLibrary.TryGetExport(Context.Library, name, out address);

    public static unsafe bool glXMakeCurrent(nint display, nint drawable, nint ctx)
        => Context.MakeCurrent(display, drawable, ctx) != 0;

    [LibraryImport(LibraryName)]
    public static partial void glXDestroyContext(nint display, nint ctx);

    public static unsafe void glXSwapBuffers(nint display, nint drawable) => Context.SwapBuffers(display, drawable);

    public static unsafe nint glXGetCurrentContext() => Context.GetCurrent();

    // GL core
    [LibraryImport(LibraryName)]
    public static partial void glMatrixMode(uint mode);

    [LibraryImport(LibraryName)]
    public static partial void glLoadIdentity();

    [LibraryImport(LibraryName)]
    public static partial void glOrtho(double left, double right, double bottom, double top, double zNear, double zFar);

    [LibraryImport(LibraryName)]
    public static partial void glBlendFunc(uint sfactor, uint dfactor);

    [LibraryImport(LibraryName)]
    public static partial void glBlendFuncSeparate(uint srcRgb, uint dstRgb, uint srcAlpha, uint dstAlpha);

    [LibraryImport(LibraryName)]
    public static partial void glStencilFunc(uint func, int @ref, uint mask);

    [LibraryImport(LibraryName)]
    public static partial void glStencilOp(uint sfail, uint dpfail, uint dppass);

    [LibraryImport(LibraryName)]
    public static partial void glStencilMask(uint mask);

    [LibraryImport(LibraryName)]
    public static partial void glClearStencil(int s);

    [LibraryImport(LibraryName)]
    public static partial void glHint(uint target, uint mode);

    public static unsafe void glFinish() => Context.Finish();

    [LibraryImport(LibraryName)]
    public static partial void glLineWidth(float width);

    [LibraryImport(LibraryName)]
    public static partial void glBegin(uint mode);

    [LibraryImport(LibraryName)]
    public static partial void glEnd();

    [LibraryImport(LibraryName)]
    public static partial void glVertex2f(float x, float y);

    [LibraryImport(LibraryName)]
    public static partial void glTexCoord2f(float s, float t);

    [LibraryImport(LibraryName)]
    public static partial void glColor4ub(byte red, byte green, byte blue, byte alpha);

    [LibraryImport(LibraryName)]
    public static partial void glTexImage2D(uint target, int level, int internalformat, int width, int height, int border, uint format, uint type, nint pixels);

    [LibraryImport(LibraryName)]
    public static partial void glReadPixels(int x, int y, int width, int height, uint format, uint type, nint pixels);

    [LibraryImport(LibraryName)]
    public static partial void glPixelStorei(uint pname, int param);

    [LibraryImport(LibraryName)]
    public static partial nint glGetString(uint name);

    [LibraryImport(LibraryName)]
    public static partial uint glGetError();

    [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint glXGetProcAddress(string procName);
}
