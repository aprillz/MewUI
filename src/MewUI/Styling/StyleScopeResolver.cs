using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

internal static class StyleScopeResolver
{
    internal static Style? Resolve(
        FrameworkElement control,
        string? styleName,
        StyleSheet? applicationStyleSheet)
        => Resolve(control, styleName, applicationStyleSheet, out _);

    /// <summary>
    /// Resolves the style for a control. <paramref name="unresolvedName"/> reports a style name a type
    /// rule asked for and no scope defined, so the caller treats it the way it treats a control's own
    /// StyleName that resolved to nothing.
    /// </summary>
    internal static Style? Resolve(
        FrameworkElement control,
        string? styleName,
        StyleSheet? applicationStyleSheet,
        out string? unresolvedName)
        => Resolve(control, styleName, applicationStyleSheet, out unresolvedName, out _);

    /// <param name="resolvedName">The name the style was found under; null for a type rule that holds its style.</param>
    internal static Style? Resolve(
        FrameworkElement control,
        string? styleName,
        StyleSheet? applicationStyleSheet,
        out string? unresolvedName,
        out string? resolvedName)
    {
        unresolvedName = null;
        resolvedName = null;
        var style = Resolve(
            control, styleName, applicationStyleSheet, allowNamedTypeRules: true, ref unresolvedName, ref resolvedName);
        if (style != null && styleName != null)
        {
            resolvedName = styleName;
        }

        return style;
    }

    /// <summary>
    /// The style an application defined under <paramref name="name"/>, from the nearest sheet that defines it;
    /// null when only the framework defines the name.
    /// </summary>
    internal static Style? ResolveApplicationDefined(
        FrameworkElement control,
        string name,
        StyleSheet? applicationStyleSheet)
    {
        bool liveLookup = control.FindVisualRoot() is Window;
        for (Element? current = control; current != null; current = current.ContextParent)
        {
            if (current is FrameworkElement { StyleSheet: { } sheet } &&
                sheet.GetApplicationDefined(name, liveLookup) is Style style)
            {
                return style;
            }
        }

        return applicationStyleSheet?.GetApplicationDefined(name, liveLookup);
    }

    private static Style? Resolve(
        FrameworkElement control,
        string? styleName,
        StyleSheet? applicationStyleSheet,
        bool allowNamedTypeRules,
        ref string? unresolvedName,
        ref string? resolvedName)
    {
        ArgumentNullException.ThrowIfNull(control);

        Type controlType = control.GetType();
        FrameworkElement? boundary = null;
        if (styleName == null && !control.StylesByDefault)
        {
            if (!StyleSheet.NonControlTypeRulesExist)
            {
                return null;
            }

            // A type rule reaches an element a template built only from inside that template and from the
            // element that owns it; a name is looked up without this limit.
            boundary = control.TemplatedParent;
        }

        bool liveLookup = control.FindVisualRoot() is Window;
        for (Element? current = control; current != null; current = current.ContextParent)
        {
            bool atBoundary = ReferenceEquals(current, boundary);
            if (current is not FrameworkElement { StyleSheet: { } sheet })
            {
                if (atBoundary)
                {
                    return null;
                }

                continue;
            }

            Style? style = Lookup(sheet, styleName, controlType, liveLookup);
            if (style != null)
            {
                return style;
            }

            if (atBoundary && sheet.GetTypeRuleName(controlType) == null)
            {
                return null;
            }

            // A type rule that names its style rather than holding it: the name is resolved from the
            // control's own chain, so it reaches keys defined further out and a nearer scope can redefine
            // one. The flag, not the shape of the lookup, is what stops that walk naming a rule again.
            if (!allowNamedTypeRules || styleName != null)
            {
                continue;
            }

            if (sheet.GetTypeRuleName(controlType) is not string ruleName)
            {
                continue;
            }

            var named = Resolve(
                control, ruleName, applicationStyleSheet, allowNamedTypeRules: false, ref unresolvedName, ref resolvedName);
            if (named != null)
            {
                resolvedName = ruleName;
                return named;
            }

            // Reported rather than thrown here: the caller knows whether the scope chain is complete yet,
            // and treats this the way it treats a control's own StyleName that resolved to nothing.
            unresolvedName = ruleName;
            return null;
        }

        if (boundary != null)
        {
            return null;
        }

        if (applicationStyleSheet != null &&
            Lookup(applicationStyleSheet, styleName, controlType, liveLookup) is Style applicationStyle)
        {
            return applicationStyle;
        }

        // A framework name belongs to the framework rather than to an application's style sheet, so a tree
        // with no Application behind it - a test host, a tool - still resolves it.
        return styleName != null ? FrameworkNamedStyles.GetStyle(styleName) : null;
    }

    private static Style? Lookup(
        StyleSheet sheet,
        string? styleName,
        Type controlType,
        bool liveLookup)
    {
        if (styleName != null)
        {
            return liveLookup ? sheet.GetLive(styleName) : sheet.Get(styleName);
        }

        return liveLookup ? sheet.GetLiveByType(controlType) : sheet.GetByType(controlType);
    }

    internal static string DescribeScopes(FrameworkElement control, bool includesApplication)
    {
        var scopes = new List<string>(capacity: 4);
        for (Element? current = control; current != null; current = current.ContextParent)
        {
            if (current is FrameworkElement { StyleSheet: not null })
            {
                string suffix = ReferenceEquals(current, control) ? " (self)" : string.Empty;
                scopes.Add(current.GetType().Name + suffix);
            }
        }

        if (includesApplication)
        {
            scopes.Add(nameof(Application));
        }

        return scopes.Count == 0 ? "(none)" : string.Join(" -> ", scopes);
    }
}
