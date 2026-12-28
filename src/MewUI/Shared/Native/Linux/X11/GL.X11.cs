namespace Aprillz.MewUI.Native;

/// <summary>
/// OpenGL entrypoints for X11/Linux (GLX / libGL).
/// </summary>
internal static partial class GLNative
{
    private static nint GetFrameProc(string name) => LibGL.GetExport(name);

    public static void MatrixMode(uint mode) => LibGL.glMatrixMode(mode);

    public static void LoadIdentity() => LibGL.glLoadIdentity();

    public static void Ortho(double left, double right, double bottom, double top, double zNear, double zFar) => LibGL.glOrtho(left, right, bottom, top, zNear, zFar);

    public static void BlendFunc(uint sfactor, uint dfactor) => LibGL.glBlendFunc(sfactor, dfactor);

    public static void BlendFuncSeparate(uint srcRgb, uint dstRgb, uint srcAlpha, uint dstAlpha)
        => LibGL.glBlendFuncSeparate(srcRgb, dstRgb, srcAlpha, dstAlpha);

    public static void StencilFunc(uint func, int @ref, uint mask) => LibGL.glStencilFunc(func, @ref, mask);

    public static void StencilOp(uint sfail, uint dpfail, uint dppass) => LibGL.glStencilOp(sfail, dpfail, dppass);

    public static void StencilMask(uint mask) => LibGL.glStencilMask(mask);

    public static void ClearStencil(int s) => LibGL.glClearStencil(s);

    public static void Hint(uint target, uint mode) => LibGL.glHint(target, mode);

    public static void Finish() => LibGL.glFinish();

    public static void LineWidth(float width) => LibGL.glLineWidth(width);

    public static void Begin(uint mode) => LibGL.glBegin(mode);

    public static void End() => LibGL.glEnd();

    public static void Vertex2f(float x, float y) => LibGL.glVertex2f(x, y);

    public static void TexCoord2f(float s, float t) => LibGL.glTexCoord2f(s, t);

    public static void Color4ub(byte red, byte green, byte blue, byte alpha) => LibGL.glColor4ub(red, green, blue, alpha);

    public static void TexImage2D(uint target, int level, int internalformat, int width, int height, int border, uint format, uint type, nint pixels) => LibGL.glTexImage2D(target, level, internalformat, width, height, border, format, type, pixels);

    public static void ReadPixels(int x, int y, int width, int height, uint format, uint type, nint pixels) => LibGL.glReadPixels(x, y, width, height, format, type, pixels);

    public static nint GetString(uint name) => LibGL.glGetString(name);

    public static uint GetError() => LibGL.glGetError();
}
