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

/// <summary>A look laid over the default style of one element type.</summary>
internal sealed record LayeredLook(Type Target, Style? TypeDefault, Style Layered, LayeredLook? Next)
{
    public override string ToString() => nameof(LayeredLook);
}

internal static class OwnerStyleBuilder
{
    /// <summary>The look as a default style over <paramref name="typeDefault"/>, which the elements that take the look share.</summary>
    internal static Style LayerLook(Style look, Type target, Style? typeDefault)
    {
        if (!look.TargetType.IsAssignableFrom(target))
        {
            throw new InvalidOperationException($"A style targeting {look.TargetType} cannot style {target}.");
        }

        for (var known = look.LayeredLooks; known != null; known = known.Next)
        {
            if (known.Target == target && ReferenceEquals(known.TypeDefault, typeDefault))
            {
                return known.Layered;
            }
        }

        look.Freeze();

        // A default style in the look lies under the default style of the element's own type, the more specific
        // one, as it does for an application style.
        Style? under = look;
        while (under != null && !under.IsDefaultStyle)
        {
            under = under.BasedOn;
        }

        var bottom = under == null || IsInChain(under, typeDefault) ? typeDefault : Rebase(typeDefault, target, until: null, under);
        // The look may also be selected by name, so only the copy is marked as a default.
        var style = Rebase(look, target, under, bottom)!;
        style.MarkAsDefaultStyle();
        look.LayeredLooks = new LayeredLook(target, typeDefault, style, look.LayeredLooks);
        return style;
    }

    private static bool IsInChain(Style style, Style? chain)
    {
        for (var current = chain; current != null; current = current.BasedOn)
        {
            if (ReferenceEquals(current, style))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A copy of the chain down to <paramref name="until"/>, laid on <paramref name="onto"/> instead.</summary>
    private static Style? Rebase(Style? chain, Type target, Style? until, Style? onto)
        => chain == null || ReferenceEquals(chain, until)
            ? onto
            : new Style(target)
            {
                BasedOn = Rebase(chain.BasedOn, target, until, onto),
                Setters = chain.Setters,
                Triggers = chain.Triggers,
                Transitions = chain.Transitions,
            };
}
