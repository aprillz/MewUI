using System.Runtime.InteropServices;

namespace Aprillz.MewUI.Native;

internal static partial class OpenGL32
{
    private const string LibraryName = "opengl32.dll";

    // WGL
    [LibraryImport(LibraryName, SetLastError = true)]
    public static partial nint wglCreateContext(nint hdc);

    [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint wglGetProcAddress(string lpszProc);

    // Bind the frame operations once. Deferred native import resolution can allocate a library
    // name when a hot caller is recompiled, including while a frame is being presented.
    private static unsafe class Context
    {
        internal static readonly nint Library = NativeLibrary.Load(LibraryName, typeof(OpenGL32).Assembly, DllImportSearchPath.System32);
        internal static readonly delegate* unmanaged<void> Finish =
            (delegate* unmanaged<void>)NativeLibrary.GetExport(Library, nameof(glFinish));
        internal static readonly delegate* unmanaged<nint> GetCurrent = (delegate* unmanaged<nint>)NativeLibrary.GetExport(Library, nameof(wglGetCurrentContext));
        internal static readonly delegate* unmanaged<nint> GetDC = (delegate* unmanaged<nint>)NativeLibrary.GetExport(Library, nameof(wglGetCurrentDC));
        internal static readonly delegate* unmanaged<nint, nint, int> MakeCurrent =
            (delegate* unmanaged<nint, nint, int>)NativeLibrary.GetExport(Library, nameof(wglMakeCurrent));
    }

    internal static nint GetExport(string name) => NativeLibrary.GetExport(Context.Library, name);

    internal static bool TryGetExport(string name, out nint address)
        => NativeLibrary.TryGetExport(Context.Library, name, out address);

    public static unsafe bool wglMakeCurrent(nint hdc, nint hglrc)
    {
        var makeCurrent = Context.MakeCurrent;
        // Preserve the Win32 error for the caller even with runtime marshalling disabled.
        Marshal.SetLastSystemError(0);
        int result = makeCurrent(hdc, hglrc);
        Marshal.SetLastPInvokeError(Marshal.GetLastSystemError());
        return result != 0;
    }

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool wglDeleteContext(nint hglrc);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool wglShareLists(nint hglrc1, nint hglrc2);

    public static unsafe nint wglGetCurrentContext() => Context.GetCurrent();

    public static unsafe nint wglGetCurrentDC() => Context.GetDC();

    // GL core (minimal subset; fixed-function pipeline)
    [LibraryImport(LibraryName)]
    public static partial void glMatrixMode(uint mode);

    [LibraryImport(LibraryName)]
    public static partial void glLoadIdentity();

    [LibraryImport(LibraryName)]
    public static partial void glOrtho(double left, double right, double bottom, double top, double zNear, double zFar);

    [LibraryImport(LibraryName)]
    public static partial void glPushMatrix();

    [LibraryImport(LibraryName)]
    public static partial void glPopMatrix();

    [LibraryImport(LibraryName)]
    public static partial void glTranslatef(float x, float y, float z);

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
    public static partial void glTexSubImage2D(uint target, int level, int xoffset, int yoffset, int width, int height, uint format, uint type, nint pixels);

    [LibraryImport(LibraryName)]
    public static partial void glPixelStorei(uint pname, int param);

    [LibraryImport(LibraryName)]
    public static partial void glReadPixels(int x, int y, int width, int height, uint format, uint type, nint pixels);

    [LibraryImport(LibraryName)]
    public static partial nint glGetString(uint name);

    [LibraryImport(LibraryName)]
    public static partial uint glGetError();

    public static unsafe void glFinish() => Context.Finish();

}
