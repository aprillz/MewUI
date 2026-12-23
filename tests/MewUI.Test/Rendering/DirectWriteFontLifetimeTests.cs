extern alias gdibackend;

using System.Reflection;
using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Direct2D;

using GdiDirectWriteFonts = gdibackend::Aprillz.MewUI.Rendering.DirectWrite.DirectWriteFontFactory;
using TextFace = gdibackend::Aprillz.MewUI.Rendering.Win32.IWin32TextFace;

namespace MewUI.Test.Rendering;

[TestClass]
public sealed class DirectWriteFontLifetimeTests
{
    [TestMethod]
    public void Dispose_ReleasesCachedFontFace()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("DirectWrite is Windows-only.");
            return;
        }

        using var factory = new Direct2DGraphicsFactory();
        var font = factory.CreateFont("Segoe UI", 16);
        var path = new PathGeometry();

        Assert.IsTrue(((IGlyphOutlineFont)font).TryAppendGlyphOutline(path, 'A', new Point(0, 20), out _));
        Assert.AreNotEqual(0, GetHandle(font, "_cachedFontFace"));

        font.Dispose();

        Assert.AreEqual(0, GetHandle(font, "_cachedFontFace"));
    }

    [TestMethod]
    public void Measuring_KeepsOneFormatUntilDispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("DirectWrite is Windows-only.");
            return;
        }

        using var fonts = new GdiDirectWriteFonts();
        var font = fonts.CreateFont("Segoe UI", 16, FontWeight.Normal, false, false, false, 96, gridFitMetrics: true);
        var face = (TextFace)font;

        var before = face.Measure("Measure", double.PositiveInfinity, TextWrapping.NoWrap, 1);
        nint format = GetHandle(font, "_lineMeasureFormat");
        Assert.AreNotEqual(0, format);
        face.Measure("Another text", double.PositiveInfinity, TextWrapping.NoWrap, 1);
        Assert.AreEqual(format, GetHandle(font, "_lineMeasureFormat"));

        font.Dispose();

        Assert.AreEqual(before, face.Measure("Measure", double.PositiveInfinity, TextWrapping.NoWrap, 1));
        Assert.AreEqual(0, GetHandle(font, "_lineMeasureFormat"));
    }

    // The DirectWrite sources are linked into every Win32 backend, so naming the type here would be
    // ambiguous between the assemblies the test references. Reading the field off the
    // font's own type reaches the right copy.
    private static nint GetHandle(IFont font, string field)
        => (nint)(font.GetType()
            .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(font) ?? 0);
}
