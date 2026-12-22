extern alias MewVGWin32;

using System.Reflection;

using Aprillz.MewUI.Rendering;
using Aprillz.MewVG;

using MewVGGlyphAtlas = MewVGWin32::Aprillz.MewUI.Rendering.MewVG.MewVGGlyphAtlas;
using MewVGWin32GraphicsFactory = MewVGWin32::Aprillz.MewUI.Rendering.MewVG.MewVGWin32GraphicsFactory;

namespace MewUI.Test.Rendering;

/// <summary>A glyph sampled smoothly reads the texels around its quad, which must hold no neighbour's ink.</summary>
[TestClass]
[DoNotParallelize]
public sealed class GlyphAtlasSpacingTests
{
    // The quad reaches one texel past the glyph, and a sample at its edge reads one more.
    private const int SAMPLED_BORDER = 2;

    [TestMethod]
    public void NeighbouringGlyphs_LieOutsideEachOthersSamples()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The backend is Windows-only.");
        }

        using var factory = new MewVGWin32GraphicsFactory();
        using var renderScope = factory.AcquireBackgroundRenderScope();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(16, 16, 1.0, hasAlpha: true));
        using var context = factory.CreateContext(surface);
        context.BeginFrame(surface);
        var vg = (MewVGContext)context.GetType().GetField("_vg", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(context)!;
        using var atlas = new MewVGGlyphAtlas(vg, linear: true);

        var font = new object();
        var coverage = new byte[8 * 8];
        var boxes = new List<(int Left, int Top)>();

        // Enough glyphs to fill a shelf and start others, so neighbours stand on every side.
        for (uint glyphId = 0; glyphId < 200; glyphId++)
        {
            Assert.IsTrue(atlas.TryAddCoverage(font, glyphId, coverage, 8, 8, out var glyph));
            Assert.IsTrue(glyph.X >= SAMPLED_BORDER && glyph.Y >= SAMPLED_BORDER, $"glyph {glyphId} touches the page's edge at {glyph.X},{glyph.Y}");
            foreach (var (left, top) in boxes)
            {
                bool apart = Math.Abs(glyph.X - left) >= 8 + SAMPLED_BORDER || Math.Abs(glyph.Y - top) >= 8 + SAMPLED_BORDER;
                Assert.IsTrue(apart, $"glyph {glyphId} at {glyph.X},{glyph.Y} is sampled by the one at {left},{top}");
            }

            boxes.Add((glyph.X, glyph.Y));
        }

        context.EndFrame();
    }
}
