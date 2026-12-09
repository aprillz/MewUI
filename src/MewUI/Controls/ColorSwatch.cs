using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A rounded colour sample that fills its bounds; with <see cref="ShowAlpha"/> a translucent colour
/// shows over a checkerboard.
/// </summary>
internal sealed class ColorSwatch : FrameworkElement
{
    private const double CORNER_RADIUS = 2;

    public static readonly MewProperty<Color> ColorProperty =
        MewProperty<Color>.Register<ColorSwatch>(nameof(Color), default, MewPropertyOptions.AffectsRender);

    public static readonly MewProperty<bool> ShowAlphaProperty =
        MewProperty<bool>.Register<ColorSwatch>(nameof(ShowAlpha), false, MewPropertyOptions.AffectsRender);

    public Color Color
    {
        get => GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public bool ShowAlpha
    {
        get => GetValue(ShowAlphaProperty);
        set => SetValue(ShowAlphaProperty, value);
    }

    protected override void OnRender(IGraphicsContext context)
    {
        var bounds = Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var color = Color;
        if (ShowAlpha && color.A != 255)
        {
            context.Save();
            context.SetClipRoundedRect(bounds, CORNER_RADIUS, CORNER_RADIUS);
            AlphaCheckerboard.Fill(context, bounds, Theme.IsDark);
            context.Restore();
        }

        context.FillRoundedRectangle(bounds, CORNER_RADIUS, CORNER_RADIUS, color);
    }
}
