// Patched copy of CSharpMath 67d5b474 CSharpMath.Rendering/BackEnd/GlyphFinder.cs: hands the text no typeface has to the host text source.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CSharpMath.Rendering.BackEnd {
  public class GlyphFinder : Display.FrontEnd.IGlyphFinder<Fonts, Glyph>, IStyledGlyphFinder<Fonts, Glyph> {
    private GlyphFinder() { }
    //http://unicode.org/charts/PDF/U25A0.pdf
    //U+25A1 WHITE SQUARE may be used to represent a missing ideograph
    //The glyph of this character is in the Latin Modern Math font
    public const char GlyphNotFound = '□';
    public static GlyphFinder Instance { get; } = new GlyphFinder();
    public Glyph Lookup(Fonts fonts, int codepoint) =>
      TryLookup(fonts, codepoint, out var glyph) ? glyph : Lookup(fonts, GlyphNotFound);
    private static bool TryLookup(Fonts fonts, int codepoint, out Glyph glyph) {
      foreach (var font in fonts) {
        var g = font.GetGlyphIndex(codepoint);
        if (g != 0) {
          glyph = new Glyph(font, font.GetGlyph(g));
          return true;
        }
      }
      glyph = default;
      return false;
    }
    public int GetCodepoint(string str, int index) =>
      index + 1 < str.Length
      && char.IsHighSurrogate(str[index])
      && char.IsLowSurrogate(str[index + 1])
      ? char.ConvertToUtf32(str[index], str[index + 1])
      : index > 0
      && char.IsHighSurrogate(str[index - 1])
      && char.IsLowSurrogate(str[index])
      ? char.ConvertToUtf32(str[index - 1], str[index])
      : str[index];
    public Glyph FindGlyphForCharacterAtIndex(Fonts fonts, int index, string str) {
      var codepoint = GetCodepoint(str, index);
      if (TryLookup(fonts, codepoint, out var glyph)) return glyph;
      var missing = Lookup(fonts, GlyphNotFound);
      return fonts.HostTextSource is null || !Rune.IsValid(codepoint)
        ? missing : new Glyph(missing, HostText.Create(new Rune(codepoint).ToString(), Atom.FontStyle.Roman));
    }
    public IEnumerable<Glyph> FindGlyphs(Fonts fonts, string str) => FindGlyphs(fonts, str, Atom.FontStyle.Roman);
    public IEnumerable<Glyph> FindGlyphs(Fonts fonts, string str, Atom.FontStyle style) =>
      fonts.HostTextSource is null
      ? Typography.OpenFont.StringUtils.GetCodepoints(str.ToCharArray()).Select(c => Lookup(fonts, c))
      : FindGlyphsOrHostText(fonts, str, style);
    /// <summary>Neighboring text elements the math fonts lack become one glyph, so the host can shape them together.</summary>
    private List<Glyph> FindGlyphsOrHostText(Fonts fonts, string str, Atom.FontStyle style) {
      var glyphs = new List<Glyph>(str.Length);
      var element = new List<Glyph>();
      int hostStart = -1;
      void AddHostText(int end) {
        if (hostStart < 0) return;
        glyphs.Add(new Glyph(Lookup(fonts, GlyphNotFound), HostText.Create(str.Substring(hostStart, end - hostStart), style)));
        hostStart = -1;
      }
      for (int start = 0, length; start < str.Length; start += length) {
        length = StringInfo.GetNextTextElementLength(str, start);
        element.Clear();
        bool complete = true;
        foreach (var rune in str.AsSpan(start, length).EnumerateRunes()) {
          if (!TryLookup(fonts, rune.Value, out var glyph)) {
            complete = false;
            break;
          }
          element.Add(glyph);
        }
        if (complete) {
          AddHostText(start);
          glyphs.AddRange(element);
        } else if (hostStart < 0) {
          hostStart = start;
        }
      }
      AddHostText(str.Length);
      return glyphs;
    }
    // Host text has no variants and no accent attachment point, like the empty glyph.
    public bool GlyphIsEmpty(Glyph glyph) => glyph.IsEmpty || glyph.HostText != null;
    public Glyph EmptyGlyph => Glyph.Empty;
  }
}