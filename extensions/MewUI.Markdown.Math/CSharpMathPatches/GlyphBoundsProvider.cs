// Patched copy of CSharpMath 67d5b474 CSharpMath.Rendering/BackEnd/GlyphBoundsProvider.cs: measures host text through the host text source.
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using CSharpMath.Display;
using CSharpMath.Display.FrontEnd;

namespace CSharpMath.Rendering.BackEnd {
  public class GlyphBoundsProvider : IGlyphBoundsProvider<Fonts, Glyph> {
    private GlyphBoundsProvider() { }
    public static GlyphBoundsProvider Instance { get; } = new GlyphBoundsProvider();
    public (IEnumerable<float> Advances, float Total) GetAdvancesForGlyphs
      (Fonts font, IEnumerable<Glyph> glyphs, int nGlyphs) {
      var advances = new List<float>(nGlyphs);
      foreach (var glyph in glyphs)
        advances.Add(glyph.HostText != null
          ? font.HostTextSource!.Measure(glyph.HostText, font.PointSize).Width
          : glyph.Typeface.GetAdvanceWidthFromGlyphIndex(glyph.Info.GlyphIndex) *
          glyph.Typeface.CalculateScaleToPixelFromPointSize(font.PointSize));
      return (advances, advances.Sum());
    }
    public IEnumerable<RectangleF> GetBoundingRectsForGlyphs
      (Fonts font, IEnumerable<Glyph> glyphs, int nVariants) {
      var rects = new List<RectangleF>(nVariants);
      foreach (var glyph in glyphs) {
        if (glyph.HostText != null) {
          var (width, ascent, descent) = font.HostTextSource!.Measure(glyph.HostText, font.PointSize);
          rects.Add(RectangleF.FromLTRB(0, -descent, width, ascent));
          continue;
        }
        var scale = glyph.Typeface.CalculateScaleToPixelFromPointSize(font.PointSize);
        var bounds = glyph.Info.Bounds;
        rects.Add(RectangleF.FromLTRB
          (bounds.XMin * scale, bounds.YMin * scale, bounds.XMax * scale, bounds.YMax * scale));
      }
      return rects;
    }
    public float GetTypographicWidth(Fonts fonts, AttributedGlyphRun<Fonts, Glyph> run) =>
      GetAdvancesForGlyphs(fonts, run.Glyphs, run.GlyphInfos.Count).Total
      + run.GlyphInfos.Sum(g => g.KernAfterGlyph);
  }
}