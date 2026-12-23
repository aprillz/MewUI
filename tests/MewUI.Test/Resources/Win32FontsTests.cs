using System.Reflection;
using Aprillz.MewUI.Rendering.Direct2D;

namespace MewUI.Test.Resources;

[TestClass]
public sealed class Win32FontsTests
{
    /// <summary>Fonts are looked up again for every size and scale, which must not read the folder each time.</summary>
    [TestMethod]
    public void AFamilyLookedUpAgain_DoesNotReadItsFolder()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
        if (!OperatingSystem.IsWindows() || !File.Exists(path))
        {
            Assert.Inconclusive("Needs the Windows font folder.");
        }

        // The Win32 sources are linked into every Win32 backend, so the type is reached through one of them.
        var ensure = typeof(Direct2DGraphicsFactory).Assembly.GetType("Aprillz.MewUI.Native.Win32Fonts")!
            .GetMethod("EnsurePrivateFontFamily", BindingFlags.Static | BindingFlags.Public)!.CreateDelegate<Func<string, bool>>();
        ensure(path);
        ensure(path);

        long before = GC.GetAllocatedBytesForCurrentThread();
        ensure(path);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.IsLessThan(2048, allocated, $"looking the family up again allocated {allocated} bytes");
    }
}
