namespace Aprillz.MewUI;

/// <summary>Receives the declarations of a style chain in the order they apply; a later one replaces an earlier one.</summary>
internal interface IStyleDeclarationVisitor
{
    /// <summary>
    /// Visits the setters of <paramref name="style"/> itself when <paramref name="trigger"/> is null, and the
    /// setters of that trigger otherwise. <paramref name="reachedFromDefaultStyle"/> is true for a style found
    /// from the element's default style rather than from its application style.
    /// </summary>
    void Visit(Style style, StateTrigger? trigger, bool reachedFromDefaultStyle);
}

/// <summary>The one definition of the order style declarations apply in.</summary>
internal static class StyleDeclarationOrder
{
    private enum Phase
    {
        DefaultSetters,
        DefaultConditionalDefaults,
        ApplicationSetters,
        DefaultStateTriggers,
        ApplicationTriggers,
    }

    /// <summary>
    /// Visits every declaration of the default style chain and the application style chain, lowest first.
    /// </summary>
    /// <remarks>
    /// A trigger outranks the setters of its own layer. Across layers an application setter outranks what a
    /// default style states for a property or a surface, and a state trigger of a default style outranks an
    /// application setter, so a style that sets one value keeps the states of the default look.
    /// </remarks>
    internal static void Visit<TVisitor>(
        Style? defaultStyle,
        Style? applicationStyle,
        HashSet<Style>? applicationChain,
        ref TVisitor visitor)
        where TVisitor : struct, IStyleDeclarationVisitor
    {
        for (var phase = Phase.DefaultSetters; phase <= Phase.ApplicationTriggers; phase++)
        {
            // A default style an application style is based on still belongs to the default layer, under the
            // element's own default style: that one is the more specific, the default of the element's own type or
            // a style its owner lays over that.
            VisitChain(applicationStyle, phase, skipped: null, reachedFromDefaultStyle: false, ref visitor);

            if (IsDefaultLayer(phase))
            {
                VisitChain(defaultStyle, phase, applicationChain, reachedFromDefaultStyle: true, ref visitor);
            }
        }
    }

    private static bool IsDefaultLayer(Phase phase)
        => phase is Phase.DefaultSetters or Phase.DefaultConditionalDefaults or Phase.DefaultStateTriggers;

    private static void VisitChain<TVisitor>(
        Style? style,
        Phase phase,
        HashSet<Style>? skipped,
        bool reachedFromDefaultStyle,
        ref TVisitor visitor)
        where TVisitor : struct, IStyleDeclarationVisitor
    {
        if (style == null || skipped?.Contains(style) == true)
        {
            return;
        }

        VisitChain(style.BasedOn, phase, skipped, reachedFromDefaultStyle, ref visitor);

        if (style.IsDefaultStyle != IsDefaultLayer(phase))
        {
            return;
        }

        if (phase is Phase.DefaultSetters or Phase.ApplicationSetters)
        {
            visitor.Visit(style, trigger: null, reachedFromDefaultStyle);
        }
        else
        {
            var triggers = style.Triggers;
            for (int i = 0; i < triggers.Count; i++)
            {
                var trigger = triggers[i];
                bool included = phase == Phase.ApplicationTriggers ||
                    trigger.IsConditionalDefault == (phase == Phase.DefaultConditionalDefaults);
                if (included)
                {
                    visitor.Visit(style, trigger, reachedFromDefaultStyle);
                }
            }
        }
    }
}
