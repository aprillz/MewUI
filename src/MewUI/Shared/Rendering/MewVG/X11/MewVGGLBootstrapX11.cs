using Aprillz.MewUI.Native;
using Aprillz.MewVG;

namespace Aprillz.MewUI.Rendering.MewVG;

internal static class MewVGGLBootstrapX11
{
    private static int _initialized;

    public static void EnsureInitialized()
    {
        if (Interlocked.Exchange(ref _initialized, 1) == 1)
        {
            return;
        }

        MewVGGL.Initialize(GetProcAddress);
    }

    private static nint GetProcAddress(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        nint proc = LibGL.glXGetProcAddress(name);
        if (proc != 0)
        {
            return proc;
        }

        return LibGL.TryGetExport(name, out proc) ? proc : 0;
    }
}
