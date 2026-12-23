using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Resources;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// The widths of the item texts a list has measured, so that a change measures the texts it brings and not all of them.
/// </summary>
internal sealed class ItemTextWidths
{
    // Texts of removed items stay until they outnumber the ones in use, which keeps clearing rare.
    private const int SPARE_TEXTS = 64;

    private readonly Dictionary<string, double> _widths = new(StringComparer.Ordinal);
    private IGraphicsFactory? _factory;
    private TextRunStyle _style;
    private uint _dpi;
    private double _letterSpacing;
    private long _fontVersion;

    /// <summary>Starts a measure pass over at most <paramref name="itemCount"/> items drawn with the given text style.</summary>
    public void Begin(IGraphicsFactory factory, uint dpi, in TextRunStyle style, double letterSpacing, int itemCount)
    {
        long fontVersion = ((long)FontFallback.Version << 32) | (uint)FontRegistry.Version;
        if (!ReferenceEquals(_factory, factory) ||
            _dpi != dpi ||
            _style != style ||
            !_letterSpacing.Equals(letterSpacing) ||
            _fontVersion != fontVersion ||
            _widths.Count > 2L * itemCount + SPARE_TEXTS)
        {
            _widths.Clear();
        }

        _factory = factory;
        _dpi = dpi;
        _style = style;
        _letterSpacing = letterSpacing;
        _fontVersion = fontVersion;
    }

    /// <summary>Returns the width <paramref name="text"/> takes on one line.</summary>
    public double Measure(string text)
    {
        if (!_widths.TryGetValue(text, out double width))
        {
            width = TextLayoutOperations.Measure(_factory!, text, _dpi, in _style, letterSpacing: _letterSpacing).Width;
            _widths.Add(text, width);
        }

        return width;
    }
}
