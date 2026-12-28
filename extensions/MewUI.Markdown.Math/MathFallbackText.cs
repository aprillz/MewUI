using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Text;
using CSharpMath.Rendering.BackEnd;

namespace Aprillz.MewUI.Markdown;

/// <summary>The font a formula's non-math text falls back to, with what its layouts depend on.</summary>
internal readonly record struct MathTextFont(ITextEngine Engine, string Family, uint Dpi)
{
    /// <summary>Returns the font family, DPI and text engine <paramref name="element"/> draws its own text with.</summary>
    public static MathTextFont From(TextElement element)
    {
        var factory = Application.IsRunning ? Application.Current.GraphicsFactory : Application.DefaultGraphicsFactory;
        return new MathTextFont(factory.TextEngine, element.FontFamily, element.GetDpi());
    }
}

/// <summary>
/// Lays out the text of a formula that the math fonts have no glyph for, such as Chinese or Korean in <c>\text{...}</c>,
/// with MewUI's text engine, so the family's own fallback fonts apply as in any other text.
/// </summary>
internal sealed class MathFallbackText : IHostTextSource
{
    // The em box East Asian fonts place their ideographs in, relative to the baseline.
    private const float IDEOGRAPH_ASCENT = 0.88f;
    private const float IDEOGRAPH_DESCENT = 0.12f;

    private readonly Dictionary<(HostText Text, float PointSize), ITextLayout> _layouts = new();

    public MathFallbackText(MathTextFont font)
    {
        Font = font;
    }

    public MathTextFont Font { get; }

    /// <summary>Gets whether a formula asked for any text.</summary>
    public bool IsUsed => _layouts.Count > 0;

    /// <summary>Returns the kept layout of the text, creating it when there is none.</summary>
    public ITextLayout GetLayout(HostText text, float pointSize)
    {
        if (!_layouts.TryGetValue((text, pointSize), out ITextLayout? layout))
        {
            layout = Font.Engine.CreateLayout(new TextLayoutRequest
            {
                Text = text.Text.AsMemory(),
                Dpi = Font.Dpi,
                DefaultStyle = new TextRunStyle(Font.Family, pointSize, text.Bold ? FontWeight.Bold : FontWeight.Normal, text.Italic),
            });
            _layouts.Add((text, pointSize), layout);
        }
        return layout;
    }

    public (float Width, float Ascent, float Descent) Measure(HostText text, float pointSize)
    {
        ITextLayout layout = GetLayout(text, pointSize);
        double ascent = layout.Lines[0].Baseline;
        double descent = layout.MeasuredSize.Height - ascent;
        if (IsIdeographic(text.Text))
        {
            // A line box keeps room for accents above, which would push braces and arrows away from the text.
            ascent = Math.Min(ascent, pointSize * IDEOGRAPH_ASCENT);
            descent = Math.Min(descent, pointSize * IDEOGRAPH_DESCENT);
        }
        return ((float)layout.MeasuredSize.Width, (float)ascent, (float)descent);
    }

    /// <summary>Returns whether every character is drawn inside the East Asian em box: ideographs, kana, hangul and full-width forms.</summary>
    private static bool IsIdeographic(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            bool inEmBox = rune.Value is (>= 0x1100 and <= 0x11FF) or (>= 0x2E80 and <= 0xA4CF) or (>= 0xA960 and <= 0xA97F)
                or (>= 0xAC00 and <= 0xD7FF) or (>= 0xF900 and <= 0xFAFF) or (>= 0xFE30 and <= 0xFE4F)
                or (>= 0xFF00 and <= 0xFFEF) or (>= 0x20000 and <= 0x3FFFF);
            if (!inEmBox)
            {
                return false;
            }
        }
        return true;
    }
}
