using System.Runtime.ExceptionServices;

namespace Aprillz.MewUI;

/// <summary>
/// Registry of named styles and type-based style rules, scoped to the <see cref="Controls.FrameworkElement"/>
/// it is attached to.
/// </summary>
/// <remarks>
/// Attach to any element (typically a window) to provide styles for its descendant controls.
/// </remarks>
public sealed class StyleSheet
{
    private readonly object _sync = new();
    private readonly Dictionary<string, Style> _namedStyles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<Style>> _namedStyleFactories = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ExceptionDispatchInfo> _factoryFailures = new(StringComparer.Ordinal);
    private readonly HashSet<string> _materializingNames = new(StringComparer.Ordinal);

    // The names whose definition here is the framework's own, put in by its registration rather than by the application.
    private HashSet<string>? _frameworkNames;
    private List<(Type Type, Style Style)>? _typeRules;
    private (Type Type, Style Style)[]? _frozenTypeRules;
    private List<(Type Type, string Name)>? _typeRuleNames;
    private bool _isFrozen;
    private static volatile bool _nonControlTypeRulesExist;

    // Whether any sheet holds a type rule for a type that is not a control; until one does, such elements skip the lookup.
    internal static bool NonControlTypeRulesExist => _nonControlTypeRulesExist;

    private static void NoteTypeRule(Type targetType)
    {
        if (!typeof(Controls.Control).IsAssignableFrom(targetType))
        {
            _nonControlTypeRulesExist = true;
        }
    }

    internal bool UsesFrameworkNamedStyles { get; init; }

    /// <summary>Gets whether this sheet has been frozen for live style lookup.</summary>
    public bool IsFrozen
    {
        get
        {
            lock (_sync)
            {
                return _isFrozen;
            }
        }
    }

    /// <summary>
    /// Defines a named style through a factory that is invoked on first lookup.
    /// </summary>
    /// <param name="name">The style name (matched via <see cref="Controls.FrameworkElement.StyleName"/>).</param>
    /// <param name="factory">The style factory to invoke lazily.</param>
    public void Define(string name, Func<Style> factory)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(factory);

        lock (_sync)
        {
            ThrowIfFrozen();
            _namedStyles.Remove(name);
            _factoryFailures.Remove(name);
            _namedStyleFactories[name] = factory;
            _frameworkNames?.Remove(name);
        }
    }

    /// <summary>Defines a style of the framework under its name; a later <see cref="Define(string, Func{Style})"/> makes the name the application's.</summary>
    internal void DefineFrameworkStyle(string name, Func<Style> factory)
    {
        lock (_sync)
        {
            Define(name, factory);
            (_frameworkNames ??= new(StringComparer.Ordinal)).Add(name);
        }
    }

    /// <summary>The style the application defined here under <paramref name="name"/>; null when it defined none, whatever the framework defines.</summary>
    internal Style? GetApplicationDefined(string name, bool live)
    {
        lock (_sync)
        {
            if (!_namedStyleFactories.ContainsKey(name) || _frameworkNames?.Contains(name) == true)
            {
                return null;
            }

            return live ? GetLive(name) : Get(name);
        }
    }

    /// <summary>
    /// Defines a type-based style rule that descendant controls of type <typeparamref name="T"/> without an
    /// explicit <see cref="Controls.FrameworkElement.StyleName"/> receive.
    /// </summary>
    public void Define<T>(Style style) where T : Controls.FrameworkElement
    {
        ArgumentNullException.ThrowIfNull(style);
        if (!style.TargetType.IsAssignableFrom(typeof(T)))
        {
            throw new ArgumentException(
                $"Style targeting '{style.TargetType.FullName}' cannot be registered for " +
                $"control type '{typeof(T).FullName}'.",
                nameof(style));
        }

        lock (_sync)
        {
            ThrowIfFrozen();
            _typeRules ??= new();
            _typeRules.Add((typeof(T), style));
            NoteTypeRule(typeof(T));
        }
    }

    /// <summary>
    /// Defines a type-based style rule that names its style instead of holding it.
    /// </summary>
    /// <remarks>
    /// The name is resolved where <see cref="Controls.FrameworkElement.StyleName"/> is resolved, from the control's own
    /// scope chain, so a rule can point at a style defined further out (a built-in key among them) and a
    /// nearer scope can redefine it.
    /// </remarks>
    /// <typeparam name="T">Control type the rule applies to.</typeparam>
    /// <param name="styleName">The style name to resolve when a control takes this rule.</param>
    public void Define<T>(string styleName) where T : Controls.FrameworkElement
    {
        ArgumentException.ThrowIfNullOrEmpty(styleName);

        lock (_sync)
        {
            ThrowIfFrozen();
            _typeRuleNames ??= new();
            _typeRuleNames.Add((typeof(T), styleName));
            NoteTypeRule(typeof(T));
        }
    }

    /// <summary>The name a rule gives the control type, or null when this sheet names none for it.</summary>
    internal string? GetTypeRuleName(Type controlType)
    {
        lock (_sync)
        {
            if (_typeRuleNames == null)
            {
                return null;
            }

            for (Type? candidate = controlType;
                 candidate != null && typeof(Controls.FrameworkElement).IsAssignableFrom(candidate);
                 candidate = candidate.BaseType)
            {
                for (int i = _typeRuleNames.Count - 1; i >= 0; i--)
                {
                    if (_typeRuleNames[i].Type == candidate)
                    {
                        return _typeRuleNames[i].Name;
                    }
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Freezes this sheet for live use, validating and snapshotting the registered type styles and the
    /// already-materialized named styles.
    /// </summary>
    /// <remarks>
    /// Named factories remain lazy and are frozen when first materialized.
    /// </remarks>
    public void Freeze()
    {
        lock (_sync)
        {
            if (_isFrozen)
            {
                return;
            }

            foreach (var style in _namedStyles.Values)
            {
                style.Freeze();
            }

            _frozenTypeRules = _typeRules?.ToArray() ?? [];
            for (int i = 0; i < _frozenTypeRules.Length; i++)
            {
                _frozenTypeRules[i].Style.Freeze();
            }

            _isFrozen = true;
        }
    }

    /// <summary>
    /// Gets a named style, or <see langword="null"/> if not found.
    /// </summary>
    public Style? Get(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        lock (_sync)
        {
            if (_namedStyles.TryGetValue(name, out var style))
            {
                return style;
            }

            if (_factoryFailures.TryGetValue(name, out var failure))
            {
                failure.Throw();
            }

            if (!_namedStyleFactories.TryGetValue(name, out var factory) &&
                (!UsesFrameworkNamedStyles || !FrameworkNamedStyles.TryGetFactory(name, out factory)))
            {
                return null;
            }

            if (!_materializingNames.Add(name))
            {
                throw new InvalidOperationException(
                    $"Named style factory '{name}' recursively requested itself while materializing.");
            }

            try
            {
                if (factory is null)
                {
                    return null;
                }

                style = factory() ?? throw new InvalidOperationException(
                    $"Named style factory '{name}' returned null.");
                if (_isFrozen)
                {
                    style.Freeze();
                }

                _namedStyles[name] = style;
                return style;
            }
            catch (Exception ex)
            {
                _factoryFailures[name] = ExceptionDispatchInfo.Capture(ex);
                throw;
            }
            finally
            {
                _materializingNames.Remove(name);
            }
        }
    }

    /// <summary>
    /// Gets the type rule style for the given control type, checking the exact type first and then its
    /// base types; null when none matches.
    /// </summary>
    public Style? GetByType(Type controlType)
    {
        ArgumentNullException.ThrowIfNull(controlType);
        if (!typeof(Controls.FrameworkElement).IsAssignableFrom(controlType))
        {
            throw new ArgumentException(
                $"Type '{controlType.FullName}' must derive from FrameworkElement.",
                nameof(controlType));
        }

        lock (_sync)
        {
            IReadOnlyList<(Type Type, Style Style)> rules = _isFrozen
                ? _frozenTypeRules!
                : _typeRules ?? [];

            for (Type? candidate = controlType;
                 candidate != null && typeof(Controls.FrameworkElement).IsAssignableFrom(candidate);
                 candidate = candidate.BaseType)
            {
                for (int i = rules.Count - 1; i >= 0; i--)
                {
                    if (rules[i].Type == candidate)
                    {
                        return rules[i].Style;
                    }
                }
            }

            return null;
        }
    }

    internal Style? GetLive(string name)
    {
        Freeze();
        return Get(name);
    }

    internal Style? GetLiveByType(Type controlType)
    {
        Freeze();
        return GetByType(controlType);
    }

    /// <summary>
    /// Drops only results that can be recreated from retained named factories. Immediate type
    /// rules remain frozen and are refreshed by rebuilding and replacing their owning sheet.
    /// </summary>
    internal void InvalidateLazyCache()
    {
        lock (_sync)
        {
            _namedStyles.Clear();
            _factoryFailures.Clear();
        }
    }

    private void ThrowIfFrozen()
    {
        if (_isFrozen)
        {
            throw new InvalidOperationException(
                "This StyleSheet is frozen. Build and assign a new StyleSheet to change live styles.");
        }
    }
}
