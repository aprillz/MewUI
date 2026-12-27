namespace Aprillz.MewUI;

internal static class FrameworkNamedStyles
{
    private static readonly object _sync = new();
    private static readonly Dictionary<string, Func<Style>> _factories = new(StringComparer.Ordinal);
    // Replaced rather than cleared, so a style built for the old one is not published to the new one.
    private static Dictionary<string, Style> _styles = new(StringComparer.Ordinal);

    internal static bool Register(string name, Func<Style> factory)
    {
        lock (_sync)
        {
            _factories.TryAdd(name, factory);
        }

        return true;
    }

    /// <summary>Registers a style under a name and returns the name, for a field that holds it.</summary>
    internal static string RegisterName(string name, Func<Style> factory)
    {
        Register(name, factory);
        return name;
    }

    /// <summary>The names registered so far.</summary>
    internal static string[] Names
    {
        get
        {
            lock (_sync)
            {
                return _factories.Keys.ToArray();
            }
        }
    }

    internal static bool TryGetFactory(string name, out Func<Style>? factory)
    {
        lock (_sync)
        {
            return _factories.TryGetValue(name, out factory);
        }
    }

    /// <summary>
    /// Materializes a framework style for trees with no application style sheet to hold it. The instance
    /// is shared, so controls wearing one name apply the same style.
    /// </summary>
    internal static Style? GetStyle(string name)
    {
        while (true)
        {
            Func<Style>? factory;
            Dictionary<string, Style> styles;
            lock (_sync)
            {
                styles = _styles;
                if (styles.TryGetValue(name, out var style))
                {
                    return style;
                }

                if (!_factories.TryGetValue(name, out factory))
                {
                    return null;
                }
            }

            var built = StyleFactory.Build(_sync, name, factory, DescribeFactoryCycle);
            lock (_sync)
            {
                // A reset that ran meanwhile asks for a style built again.
                if (ReferenceEquals(styles, _styles))
                {
                    styles.TryAdd(name, built);
                    return styles[name];
                }
            }
        }
    }

    /// <summary>Drops the instantiated styles, so the next lookup runs the factories again.</summary>
    internal static void ClearInstantiatedStyles()
    {
        lock (_sync)
        {
            _styles = new(StringComparer.Ordinal);
        }
    }

    private static string DescribeFactoryCycle(string name)
        => $"The framework style factory '{name}' asked for the style it is building.";
}
