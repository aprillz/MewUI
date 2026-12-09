using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// The header of one <see cref="GridView"/> column. The grid creates the headers and lays them out; a style
/// or a template for this type changes how they look.
/// </summary>
public sealed class GridViewColumnHeader : ContentControl
{
    // The width kept clear at the trailing edge of a sortable column for the sort mark.
    internal const double SORT_INDICATOR_SLOT_WIDTH = 18;

    private const double SORT_GLYPH_SIZE = 3;

    static GridViewColumnHeader() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<GridViewColumnHeader>(static () => new Style(typeof(GridViewColumnHeader))
        {
            Setters =
            [
                Setter.Create(BackgroundProperty, theme => theme.Palette.ButtonFace),
                Setter.Create(BorderBrushProperty, theme => theme.Palette.ControlBorder),
                Setter.Create(BorderThicknessProperty, 0.0),
                Setter.Create(PaddingProperty, new Thickness(6, 0, 6, 0)),
            ],
        });

    private static readonly MewPropertyKey<GridViewSortDirection> SortDirectionPropertyKey =
        MewProperty<GridViewSortDirection>.RegisterReadOnly<GridViewColumnHeader>(nameof(SortDirection),
            GridViewSortDirection.None, MewPropertyOptions.AffectsRender);

    /// <summary>Identifies <see cref="SortDirection"/>, for a style condition.</summary>
    public static readonly MewProperty<GridViewSortDirection> SortDirectionProperty = SortDirectionPropertyKey.Property;

    internal GridViewColumnHeader()
    {
    }

    /// <summary>Gets the column this header stands for, or null for the header that fills the space past the last column.</summary>
    public GridViewColumn? Column { get; internal set; }

    /// <summary>Gets the direction the rows are sorted in by this column, or <see cref="GridViewSortDirection.None"/>.</summary>
    public GridViewSortDirection SortDirection
    {
        get => GetValue(SortDirectionProperty);
        internal set => SetValue(SortDirectionPropertyKey, value);
    }

    protected override void OnMewPropertyChanged(MewProperty property)
    {
        base.OnMewPropertyChanged(property);

        // The header row draws the rule between two headers over both of them, in this header's border colour.
        if (property == BorderBrushProperty && Parent is UIElement row)
        {
            row.InvalidateVisual();
        }
    }

    protected override void OnRender(IGraphicsContext context)
    {
        // A template owns the header's entire visuals.
        if (IsTemplateApplied)
        {
            return;
        }

        var bounds = GetSnappedBorderBounds(Bounds);
        var background = GetValue(BackgroundProperty);
        if (background.A > 0)
        {
            context.FillRectangle(bounds, background);
        }

        // One device pixel along the bottom, which separates the header row from the rows.
        double dpiScale = GetDpi() / 96.0;
        double thickness = LayoutRounding.SnapThicknessToPixels(1.0 / dpiScale, dpiScale, 1);
        var rule = LayoutRounding.SnapBoundsRectToPixels(
            new Rect(bounds.X, bounds.Bottom - thickness, Math.Max(0, bounds.Width), thickness),
            dpiScale);
        context.FillRectangle(rule, GetValue(BorderBrushProperty));

        var direction = SortDirection;
        if (direction != GridViewSortDirection.None && Bounds.Width >= SORT_INDICATOR_SLOT_WIDTH)
        {
            Glyph.Draw(
                context,
                new Point(Bounds.Right - (SORT_INDICATOR_SLOT_WIDTH / 2), bounds.Y + (bounds.Height / 2)),
                SORT_GLYPH_SIZE,
                Foreground,
                direction == GridViewSortDirection.Ascending ? GlyphKind.ChevronUp : GlyphKind.ChevronDown,
                1);
        }
    }
}
