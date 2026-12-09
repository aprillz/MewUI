namespace Aprillz.MewUI.Controls;

/// <summary>
/// A rule that divides the elements around it. Its default style gives it the theme's control border
/// colour as <see cref="Control.Background"/>, the border thickness as its width or height, and a margin
/// that keeps it clear of its neighbours.
/// </summary>
public sealed class Separator : Control
{
    // Clear space on either side of the rule, measured along the run it divides.
    private const double GAP = 3;

    // How far the rule stops short of each end of its slot.
    private const double INSET = 2;

    static Separator() { }

    /// <summary>
    /// Direction of the run this rule divides, as in <see cref="SplitPanel.Orientation"/>:
    /// <see cref="Orientation.Horizontal"/> divides a left-to-right run and so draws a vertical rule.
    /// </summary>
    public static readonly MewProperty<Orientation> OrientationProperty =
        MewProperty<Orientation>.Register<Separator>(nameof(Orientation), Orientation.Horizontal,
            MewPropertyOptions.AffectsLayout);

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<Separator>(static () => new Style(typeof(Separator))
        {
            Setters =
            [
                Setter.Create(BackgroundProperty, theme => theme.Palette.ControlBorder),
                Setter.Create(BorderThicknessProperty, 0.0),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(OrientationProperty, Orientation.Horizontal)],
                    Setters =
                    [
                        Setter.Create(WidthProperty, theme => theme.Metrics.ControlBorderThickness),
                        Setter.Create(MarginProperty, new Thickness(GAP, INSET)),
                        Setter.Create(HorizontalAlignmentProperty, HorizontalAlignment.Center),
                    ],
                },
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(OrientationProperty, Orientation.Vertical)],
                    Setters =
                    [
                        Setter.Create(HeightProperty, theme => theme.Metrics.ControlBorderThickness),
                        Setter.Create(MarginProperty, new Thickness(INSET, GAP)),
                        Setter.Create(VerticalAlignmentProperty, VerticalAlignment.Center),
                    ],
                },
            ],
        });

    /// <summary>
    /// Gets or sets the direction of the run this rule divides;
    /// <see cref="Orientation.Horizontal"/> divides a left-to-right run and so draws a vertical
    /// rule.
    /// </summary>
    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }
}
