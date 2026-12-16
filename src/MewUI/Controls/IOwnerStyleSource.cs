namespace Aprillz.MewUI.Controls;

/// <summary>Which layers of the default style lie under the style an element selects.</summary>
internal enum DefaultStyleLayers
{
    /// <summary>The default style of the type, and over it the style its owner gives it.</summary>
    Full,

    /// <summary>The default style of the type alone: the selected style is the application's own style for the place.</summary>
    WithoutOwnerStyle,

    /// <summary>None: the selected style replaces the default style.</summary>
    None,
}

/// <summary>
/// A control that states values for the elements it owns below their styles: a style an element selects
/// replaces any of them, and an element without one takes them all.
/// </summary>
internal interface IOwnerStyleSource
{
    /// <summary>
    /// The style to lay under the selected style of <paramref name="element"/>, or null to leave the default
    /// style of its type there.
    /// </summary>
    Style? GetDefaultStyle(FrameworkElement element, DefaultStyleLayers layers);

    /// <summary>
    /// The name of the style this control gives <paramref name="element"/>, which an application defines to give
    /// its own; null when the control gives the element no style.
    /// </summary>
    string? GetStyleName(FrameworkElement element);
}
