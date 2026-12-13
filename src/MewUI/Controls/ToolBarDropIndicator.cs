using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// The mark a <see cref="ToolBar"/> shows where a dragged group would land; a style that targets this type sets
/// its <see cref="Control.Background"/> and <see cref="Control.CornerRadius"/>. The toolbar decides where it stands.
/// </summary>
public sealed class ToolBarDropIndicator : Control
{
    static ToolBarDropIndicator() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ToolBarDropIndicator>(DefaultStyles.CreateToolBarDropIndicatorStyle);

    private readonly ToolBar _owner;

    // The toolbar under it stays the drop surface for the whole drag.
    internal ToolBarDropIndicator(ToolBar owner)
    {
        _owner = owner;
        IsHitTestVisible = false;
    }

    protected override void OnRender(IGraphicsContext context)
    {
        // The mark is laid over the whole band area and draws only the line, so a moving drop needs no layout pass.
        if (!_owner.TryGetDropLine(out var line))
        {
            return;
        }

        double radius = CornerRadius;
        if (radius > 0)
        {
            context.FillRoundedRectangle(line, radius, radius, Background);
        }
        else
        {
            context.FillRectangle(line, Background);
        }
    }
}
