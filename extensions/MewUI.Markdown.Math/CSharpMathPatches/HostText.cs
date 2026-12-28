using System.Collections.Generic;
using CSharpMath.Atom;

namespace CSharpMath.Rendering.BackEnd {
  /// <summary>Text that no math typeface has a glyph for, in the weight and slant its LaTeX command asks for.</summary>
  internal sealed record HostText(string Text, bool Bold, bool Italic) {
    /// <summary>Commands without a text font counterpart, such as \mathbb, leave the text upright and regular.</summary>
    public static HostText Create(string text, FontStyle style) =>
      new HostText(text, style is FontStyle.Bold or FontStyle.BoldItalic, style is FontStyle.Italic or FontStyle.BoldItalic);
  }
  /// <summary>Measures host text.</summary>
  internal interface IHostTextSource {
    /// <summary>Returns the advance width, the ascent above the baseline and the descent below it.</summary>
    (float Width, float Ascent, float Descent) Measure(HostText text, float pointSize);
  }
  /// <summary>A canvas that draws the text an <see cref="IHostTextSource"/> measured.</summary>
  internal interface IHostTextCanvas {
    /// <summary>Draws the text with its baseline starting at the current origin.</summary>
    void DrawHostText(HostText text, float pointSize);
  }
  /// <summary>A glyph finder that applies the font style to the text it hands to the host.</summary>
  internal interface IStyledGlyphFinder<TFont, TGlyph> {
    IEnumerable<TGlyph> FindGlyphs(TFont font, string str, FontStyle style);
  }
}
