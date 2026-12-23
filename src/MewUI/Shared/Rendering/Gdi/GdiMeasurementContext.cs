using Aprillz.MewUI.Rendering.Win32;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Rendering.Gdi;

/// <summary>
/// A lightweight graphics context for text measurement only.
/// </summary>
internal sealed class GdiMeasurementContext : MeasureGraphicsContextBase, ITextAdvanceSource
{
    public override double DpiScale { get; }

    double[] ITextAdvanceSource.GetUtf16PrefixAdvances(ReadOnlySpan<char> text, IFont font, double letterSpacing)
    {
        if (font is not IWin32TextFace face)
        {
            throw new ArgumentException("Font must be a Win32 text face.", nameof(font));
        }

        if (text.IsEmpty)
        {
            return [];
        }

        var advances = GC.AllocateUninitializedArray<double>(text.Length);
        if (!face.TryGetPrefixAdvances(text, DpiScale, letterSpacing, advances))
        {
            throw new InvalidOperationException("The font could not report prefix advances.");
        }

        return advances;
    }

    bool ITextAdvanceSource.TryGetUtf16PrefixAdvances(ReadOnlySpan<char> text, IFont font, double letterSpacing, Span<double> destination)
        => font is IWin32TextFace face && face.TryGetPrefixAdvances(text, DpiScale, letterSpacing, destination);

    public GdiMeasurementContext(uint dpi)
    {
        DpiScale = dpi <= 0 ? 1.0 : dpi / 96.0;
    }

    public override Size MeasureText(ReadOnlySpan<char> text, IFont font)
        => font is IWin32TextFace face
            ? face.Measure(text, double.PositiveInfinity, TextWrapping.NoWrap, DpiScale)
            : Size.Empty;

    public override Size MeasureText(ReadOnlySpan<char> text, IFont font, double maxWidth)
        => font is IWin32TextFace face
            ? face.Measure(text, maxWidth, TextWrapping.Wrap, DpiScale)
            : Size.Empty;
}
