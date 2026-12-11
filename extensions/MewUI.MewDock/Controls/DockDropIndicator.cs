using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// The highlight over the place a dragged tab or group would land. The dock sizes it to that place, moves it as
/// the place changes and fades it in and out.
/// </summary>
/// <remarks>Without a template it fills its bounds with the background and outlines them with the border.</remarks>
public sealed class DockDropIndicator : Control
{
    static DockDropIndicator() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DockDropIndicator>(DockStyles.CreateDropIndicatorStyle);

    private Rect _area = Rect.Empty;

    internal DockDropIndicator()
    {
        IsHitTestVisible = false;
    }

    /// <summary>Gives the highlight its place: the exact area to draw, which the arranged bounds only approximate on whole pixels.</summary>
    internal void Place(Rect area)
    {
        Arrange(area);
        if (_area != area)
        {
            _area = area;
            InvalidateVisual();
        }
    }

    protected override void OnRender(IGraphicsContext context)
    {
        var bounds = _area;
        if (IsTemplateApplied || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var fill = GetValue(BackgroundProperty);
        var outline = GetValue(BorderBrushProperty);
        double thickness = BorderThickness;
        double radius = CornerRadius;
        if (radius > 0)
        {
            context.FillRoundedRectangle(bounds, radius, radius, fill);
            if (thickness > 0)
            {
                context.DrawRoundedRectangle(bounds, radius, radius, outline, thickness);
            }
        }
        else
        {
            context.FillRectangle(bounds, fill);
            if (thickness > 0)
            {
                context.DrawRectangle(bounds, outline, thickness);
            }
        }
    }
}
