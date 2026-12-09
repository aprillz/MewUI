namespace Aprillz.MewUI.Controls;

/// <summary>
/// The button a <see cref="ToolBar"/> group or band shows for what it could not fit; a style that targets this type
/// sets its look. It reports <see cref="VisualStateFlags.Active"/> while its popup is up, the same state a drop-down
/// reports, so the face stays lit for as long as what it opened is on screen.
/// </summary>
public sealed class ToolBarOverflowButton : Button
{
    static ToolBarOverflowButton() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ToolBarOverflowButton>(DefaultStyles.CreateToolBarOverflowButtonStyle);

    private static readonly MewPropertyKey<bool> IsOverflowOpenPropertyKey =
        MewProperty<bool>.RegisterReadOnly<ToolBarOverflowButton>(nameof(IsOverflowOpen), false,
            MewPropertyOptions.None,
            static (self, _, _) => self.InvalidateVisualState());

    /// <summary>Whether the popup this button opened is on screen.</summary>
    public static readonly MewProperty<bool> IsOverflowOpenProperty = IsOverflowOpenPropertyKey.Property;

    internal ToolBarOverflowButton() { }

    /// <inheritdoc cref="IsOverflowOpenProperty"/>
    public bool IsOverflowOpen
    {
        get => GetValue(IsOverflowOpenProperty);
        internal set => SetValue(IsOverflowOpenPropertyKey, value);
    }

    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        if (IsOverflowOpen)
        {
            return state with { Flags = state.Flags | VisualStateFlags.Active };
        }

        return state;
    }
}
