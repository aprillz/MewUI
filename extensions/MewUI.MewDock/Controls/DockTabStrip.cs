using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// The band the tabs of a group or of an auto-hide strip sit on. Its background fills the band, and its minimum
/// extent across the band is the thickness the band takes.
/// </summary>
public sealed class DockTabStrip : Control
{
    static DockTabStrip() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DockTabStrip>(DockStyles.CreateTabStripStyle);

    private static readonly MewPropertyKey<bool> IsDocumentPropertyKey =
        MewProperty<bool>.RegisterReadOnly<DockTabStrip>(nameof(IsDocument), false, MewPropertyOptions.AffectsRender);

    /// <summary>Identifies <see cref="IsDocument"/>, for a style condition.</summary>
    public static readonly MewProperty<bool> IsDocumentProperty = IsDocumentPropertyKey.Property;

    private static readonly MewPropertyKey<DockEdge> EdgePropertyKey =
        MewProperty<DockEdge>.RegisterReadOnly<DockTabStrip>(nameof(Edge), DockEdge.Top, MewPropertyOptions.AffectsLayout);

    /// <summary>Identifies <see cref="Edge"/>, for a style condition.</summary>
    public static readonly MewProperty<DockEdge> EdgeProperty = EdgePropertyKey.Property;

    /// <summary>Identifies <see cref="Spacing"/>.</summary>
    public static readonly MewProperty<double> SpacingProperty =
        MewProperty<double>.Register<DockTabStrip>(nameof(Spacing), 0.0, MewPropertyOptions.AffectsLayout);

    private bool _isActive;
    private Rect _band = Rect.Empty;

    internal DockTabStrip()
    {
        // The owner takes the pointer over the band: it drags the group and opens the group menu from there.
        IsHitTestVisible = false;
    }

    /// <summary>Gets whether the band holds the tabs of a document group.</summary>
    public bool IsDocument
    {
        get => GetValue(IsDocumentProperty);
        internal set => SetValue(IsDocumentPropertyKey, value);
    }

    /// <summary>
    /// Gets the side the band lies on: the top of a document group, the bottom of a tool group, or the edge an
    /// auto-hide strip is on.
    /// </summary>
    public DockEdge Edge
    {
        get => GetValue(EdgeProperty);
        internal set => SetValue(EdgePropertyKey, value);
    }

    /// <summary>Gets or sets the gap between neighboring tabs on the band.</summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>Sets whether the band's group is the active one.</summary>
    internal void SetActive(bool isActive)
    {
        if (_isActive != isActive)
        {
            _isActive = isActive;
            InvalidateVisualState();
        }
    }

    /// <summary>Gives the band its place: the exact area to fill, which the arranged bounds only approximate on whole pixels.</summary>
    internal void Place(Rect band)
    {
        Arrange(band);
        if (_band != band)
        {
            _band = band;
            InvalidateVisual();
        }
    }

    /// <summary>The extent the band's style asks for across the band, and brings that style up to date.</summary>
    internal double MeasureThickness(bool horizontal)
    {
        // Measuring resolves the style. The minimum is read as set, since a measured size is rounded to whole pixels.
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return horizontal ? MinHeight : MinWidth;
    }

    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        if (_isActive)
        {
            state = state with { Flags = state.Flags | VisualStateFlags.Active };
        }
        return state;
    }

    protected override void OnRender(IGraphicsContext context)
    {
        if (IsTemplateApplied)
        {
            return;
        }

        var background = GetValue(BackgroundProperty);
        if (background.A > 0 && _band.Width > 0 && _band.Height > 0)
        {
            context.FillRectangle(_band, background);
        }
    }
}
