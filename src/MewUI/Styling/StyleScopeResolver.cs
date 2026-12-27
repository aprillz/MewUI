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
        ArgumentNullException.ThrowIfNull(control);

        string? name = styleName;
        if (name == null)
        {
            var rule = FindTypeRule(control, applicationStyleSheet);
            if (rule is not StyleTypeRule found)
            {
                return null;
            }

            if (found.Style != null)
            {
                return found.Style;
            }

            // The name is resolved from the control's own chain, so it reaches keys defined further out and a
            // nearer scope can redefine one.
            name = found.Name!;
        }

        var style = ResolveName(control, name, applicationStyleSheet);
        if (style != null)
        {
            resolvedName = name;
        }
        else if (styleName == null)
        {
            // Reported rather than thrown here: the caller knows whether the scope chain is complete yet,
            // and treats this the way it treats a control's own StyleName that resolved to nothing.
            unresolvedName = name;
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

    private static Style? ResolveName(FrameworkElement control, string name, StyleSheet? applicationStyleSheet)
    {
        bool liveLookup = control.FindVisualRoot() is Window;
        for (Element? current = control; current != null; current = current.ContextParent)
        {
            if (current is FrameworkElement { StyleSheet: StyleSheet sheet } && Lookup(sheet, name, liveLookup) is Style style)
            {
                return style;
            }
        }

        // A framework name belongs to the framework rather than to an application's style sheet, so a tree
        // with no Application behind it - a test host, a tool - still resolves it.
        return (applicationStyleSheet != null ? Lookup(applicationStyleSheet, name, liveLookup) : null)
            ?? FrameworkNamedStyles.GetStyle(name);
    }

    private static Style? Lookup(StyleSheet sheet, string name, bool liveLookup)
        => liveLookup ? sheet.GetLive(name) : sheet.Get(name);

    /// <summary>The type rule of the nearest sheet that has one for the control, whether it holds its style or names it.</summary>
    private static StyleTypeRule? FindTypeRule(FrameworkElement control, StyleSheet? applicationStyleSheet)
    {
        FrameworkElement? boundary = null;
        if (!control.StylesByDefault)
        {
            if (!StyleSheet.NonControlTypeRulesExist)
            {
                return null;
            }

            // A type rule reaches an element a template built only from inside that template and from the
            // element that owns it; a name is looked up without this limit.
            boundary = control.TemplatedParent;
        }

        Type controlType = control.GetType();
        bool liveLookup = control.FindVisualRoot() is Window;
        for (Element? current = control; current != null; current = current.ContextParent)
        {
            if (current is FrameworkElement { StyleSheet: StyleSheet sheet } &&
                sheet.FindTypeRule(controlType, liveLookup) is StyleTypeRule rule)
            {
                return rule;
            }

            if (ReferenceEquals(current, boundary))
            {
                return null;
            }
        }

        return boundary == null ? applicationStyleSheet?.FindTypeRule(controlType, liveLookup) : null;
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
