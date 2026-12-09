using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A lightweight element that displays a <see cref="GlyphKind"/> shape.
/// Foreground color is inherited from ancestors.
/// </summary>
public sealed partial class GlyphElement : FrameworkElement
{
    public static readonly MewProperty<GlyphKind> KindProperty =
        MewProperty<GlyphKind>.Register<GlyphElement>(nameof(Kind), GlyphKind.ChevronDown, MewPropertyOptions.AffectsRender);

    public static readonly MewProperty<double> GlyphSizeProperty =
        MewProperty<double>.Register<GlyphElement>(nameof(GlyphSize), 4.0, MewPropertyOptions.AffectsLayout);

    public static readonly MewProperty<double> StrokeThicknessProperty =
        MewProperty<double>.Register<GlyphElement>(nameof(StrokeThickness), 1.0, MewPropertyOptions.AffectsRender);

    /// <summary>
    /// Gets or sets the foreground color, backed by <see cref="TextElement.ForegroundProperty"/> so it participates
    /// in the same inheritance chain as text-bearing ancestors.
    /// </summary>
    public Color Foreground
    {
        get => GetValue(TextElement.ForegroundProperty);
        set => SetValue(TextElement.ForegroundProperty, value);
    }

    /// <summary>Gets or sets the shape drawn.</summary>
    public GlyphKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>Gets or sets the glyph size in DIPs.</summary>
    public double GlyphSize
    {
        get => GetValue(GlyphSizeProperty);
        set => SetValue(GlyphSizeProperty, value);
    }

    /// <summary>Gets or sets the stroke thickness in DIPs.</summary>
    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    // A centre given by the layout that placed the glyph, drawn as is; the drop-down headers keep their arrow where it has always been drawn.
    private Point? _exactCenter;

    /// <summary>Draws the glyph centred on <paramref name="center"/> instead of the pixel-snapped centre of its bounds; null restores that.</summary>
    internal void SetExactCenter(Point? center)
    {
        if (_exactCenter != center)
        {
            _exactCenter = center;
            InvalidateVisual();
        }
    }

    /// <summary>
    /// Clears a locally set <see cref="Foreground"/>, reverting to the inherited value.
    /// </summary>
    public void ClearForeground()
    {
        PropertyStore.ClearLocalValue(TextElement.ForegroundProperty);
    }

    protected override Size MeasureContent(Size availableSize)
    {
        double size = GlyphSize * 2;
        return new Size(size, size);
    }

    protected override void OnRender(IGraphicsContext context)
    {
        Point center;
        if (_exactCenter.HasValue)
        {
            center = _exactCenter.Value;
        }
        else
        {
            center = Glyph.SnapCenter(Bounds, StrokeThickness, GetDpiScaleCached());
        }

        Glyph.Draw(context, center, GlyphSize, Foreground, Kind, StrokeThickness);
    }
}
