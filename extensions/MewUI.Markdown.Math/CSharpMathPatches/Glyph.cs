// Patched copy of CSharpMath 67d5b474 CSharpMath.Rendering/BackEnd/Glyph.cs: can stand for text the host draws because no math font has it.
namespace CSharpMath.Rendering.BackEnd {

  public readonly struct Glyph {
    public Glyph(Typography.OpenFont.Typeface typeface, Typography.OpenFont.Glyph info) {
      Typeface = typeface ?? throw new System.ArgumentNullException(nameof(typeface));
      Info = info ?? throw new System.ArgumentNullException(nameof(info));
    }
    public Typography.OpenFont.Typeface Typeface { get; }
    public Typography.OpenFont.Glyph Info { get; }
    /// <summary>A stand-in for <paramref name="hostText"/>, keeping the glyph the math fonts show for a missing character.</summary>
    internal Glyph(Glyph missing, HostText hostText) : this(missing.Typeface, missing.Info) => HostText = hostText;
    /// <summary>The text the host measures and draws in place of <see cref="Info"/>, or null for a math font glyph.</summary>
    internal HostText? HostText { get; }
    public bool IsEmpty => Equals(Empty);
    public static readonly Glyph Empty = new Glyph();
  }
}