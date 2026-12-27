using Aprillz.MewUI.Platform;

namespace Aprillz.MewUI;

/// <summary>
/// Manages the application's effective <see cref="Theme"/> based on a theme mode (System/Light/Dark)
/// and optional accent overrides.
/// </summary>
public sealed class ThemeManager
{
    private static Theme? _defaultLightTheme;
    private static Theme? _defaultDarkTheme;

    internal static void ResetCachedDefaultThemes()
    {
        _defaultLightTheme = null;
        _defaultDarkTheme = null;
    }

    internal static ThemeVariant ResolveVariant(IPlatformHost platformHost, ThemeVariant variant)
    {
        ArgumentNullException.ThrowIfNull(platformHost);

        if (variant != ThemeVariant.System)
        {
            return variant;
        }

        return platformHost.GetSystemThemeVariant();
    }

    internal static ThemeVariant ResolveVariantForStartup(ThemeVariant variant)
    {
        if (variant != ThemeVariant.System)
        {
            return variant;
        }

        // Application is not initialized yet, but we still want System to reflect the OS theme
        // so windows can be created with the correct initial colors.
        try
        {
            var host = Application.IsRunning ? Application.Current.PlatformHost : Application.DefaultPlatformHost;
            return host.GetSystemThemeVariant();
        }
        catch
        {
            return ThemeVariant.Light;
        }
    }

    /// <summary>
    /// Gets or sets the default seed used to construct the light theme when no custom theme is provided;
    /// setting it after the application starts throws <see cref="InvalidOperationException"/>.
    /// </summary>
    public static ThemeSeed DefaultLightSeed
    {
        get;
        set
        {
            if (Application.IsRunning)
            {
                throw new InvalidOperationException("ThemeManager.DefaultLightSeed cannot be changed after Application is running.");
            }

            ArgumentNullException.ThrowIfNull(value);

            if (ReferenceEquals(field, value))
            {
                return;
            }

            field = value;
            ResetCachedDefaultThemes();
        }
    } = ThemeSeed.DefaultLight;

    /// <summary>
    /// Gets or sets the default seed used to construct the dark theme when no custom theme is provided;
    /// setting it after the application starts throws <see cref="InvalidOperationException"/>.
    /// </summary>
    public static ThemeSeed DefaultDarkSeed
    {
        get;
        set
        {
            if (Application.IsRunning)
            {
                throw new InvalidOperationException("ThemeManager.DefaultDarkSeed cannot be changed after Application is running.");
            }

            ArgumentNullException.ThrowIfNull(value);

            if (ReferenceEquals(field, value))
            {
                return;
            }

            field = value;
            ResetCachedDefaultThemes();
        }
    } = ThemeSeed.DefaultDark;

    /// <summary>
    /// Gets or sets the default metrics used for theme construction; setting it after the application
    /// starts throws <see cref="InvalidOperationException"/>.
    /// </summary>
    public static ThemeMetrics DefaultMetrics
    {
        get;
        set
        {
            if (Application.IsRunning)
            {
                throw new InvalidOperationException("ThemeManager.DefaultMetrics cannot be changed after Application is running.");
            }

            ArgumentNullException.ThrowIfNull(value);

            if (ReferenceEquals(field, value))
            {
                return;
            }

            field = value;
            ResetCachedDefaultThemes();
        }
    } = ThemeMetrics.Default;

    /// <summary>
    /// Gets or sets the default accent used for theme construction; setting it after the application
    /// starts throws <see cref="InvalidOperationException"/>.
    /// </summary>
    public static Accent DefaultAccent
    {
        get;
        set
        {
            if (Application.IsRunning)
            {
                throw new InvalidOperationException("ThemeManager.DefaultAccent cannot be changed after Application is running.");
            }

            if (field == value)
            {
                return;
            }

            field = value;
            ResetCachedDefaultThemes();
        }
    } = Accent.Blue;

    /// <summary>
    /// Gets or sets a custom default accent color that takes precedence over <see cref="DefaultAccent"/>
    /// when set; setting it after the application starts throws <see cref="InvalidOperationException"/>.
    /// </summary>
    public static Color? DefaultAccentColor
    {
        get;
        set
        {
            if (Application.IsRunning)
            {
                throw new InvalidOperationException("ThemeManager.DefaultAccentColor cannot be changed after Application is running.");
            }

            if (field == value)
            {
                return;
            }

            field = value;
            ResetCachedDefaultThemes();
        }
    }

    /// <summary>
    /// Gets or sets the default theme variant; setting it after the application starts throws
    /// <see cref="InvalidOperationException"/>.
    /// </summary>
    public static ThemeVariant Default
    {
        get;
        set
        {
            if (Application.IsRunning)
            {
                throw new InvalidOperationException("ThemeManager.Default cannot be changed after Application is running.");
            }

            field = value;
        }
    } = ThemeVariant.System;

    private readonly IPlatformHost _platformHost;
    private Theme? _cachedTheme;
    // The variant the cached theme was built for, which System may since have moved away from.
    private ThemeVariant _cachedVariant;
    private Theme? _explicitTheme;
    private bool _explicitThemeSet;
    private Color? _accentOverride;
    private Accent? _accentEnum;
    private Color? _accentTextOverride;
    private ThemeMetrics? _metricsOverride;

    internal readonly struct ThemeChange
    {
        public Theme OldTheme { get; }
        public Theme NewTheme { get; }
        public bool Changed => !ReferenceEquals(OldTheme, NewTheme);

        public ThemeChange(Theme oldTheme, Theme newTheme)
        {
            OldTheme = oldTheme;
            NewTheme = newTheme;
        }
    }

    internal ThemeManager(IPlatformHost platformHost, ThemeVariant initialMode)
    {
        ArgumentNullException.ThrowIfNull(platformHost);
        _platformHost = platformHost;
        Mode = initialMode;
    }

    /// <summary>
    /// Gets the current theme mode (System/Light/Dark).
    /// </summary>
    public ThemeVariant Mode
    {
        get;
        private set
        {
            if (field != value)
            {
                field = value;
                ThemeModeChanged?.Invoke();
            }
        }
    }

    /// <summary>
    /// Occurs when <see cref="Mode"/> changes.
    /// </summary>
    public event Action? ThemeModeChanged;

    /// <summary>
    /// Gets the current effective theme.
    /// </summary>
    /// <remarks>
    /// The value is cached and recalculated only when its inputs change.
    /// </remarks>
    public Theme CurrentTheme
    {
        get
        {
            if (_explicitThemeSet)
            {
                return _explicitTheme!;
            }

            _cachedTheme ??= ResolveThemeFromMode();
            return _cachedTheme;
        }
    }

    internal ThemeChange SetCustomTheme(Theme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);

        var oldTheme = CurrentTheme;
        if (ReferenceEquals(oldTheme, theme))
        {
            return new ThemeChange(oldTheme, oldTheme);
        }

        _explicitTheme = theme;
        _explicitThemeSet = true;
        _cachedTheme = null;
        _accentEnum = null;
        _accentOverride = null;
        _accentTextOverride = null;
        _metricsOverride = null;
        Mode = Palette.IsDarkBackground(theme.Palette.WindowBackground) ? ThemeVariant.Dark : ThemeVariant.Light;

        return new ThemeChange(oldTheme, theme);
    }

    internal ThemeChange SetTheme(ThemeVariant mode)
    {
        var oldTheme = CurrentTheme;

        if (Mode == mode && !_explicitThemeSet)
        {
            return new ThemeChange(oldTheme, oldTheme);
        }

        Mode = mode;
        _explicitThemeSet = false;
        _explicitTheme = null;
        _cachedTheme = ResolveThemeFromMode();

        return new ThemeChange(oldTheme, _cachedTheme);
    }

    internal ThemeChange SetAccent(Accent accent, Color? accentText)
        => SetAccent(accent, null, accentText);

    internal ThemeChange SetAccent(Color accent, Color? accentText)
        => SetAccent(null, accent, accentText);

    private ThemeChange SetAccent(Accent? accentId, Color? color, Color? accentText)
    {
        var oldTheme = CurrentTheme;

        // The same color today can be fixed or follow the next light/dark change.
        _accentEnum = accentId;
        _accentOverride = color;
        if (!_explicitThemeSet && _accentTextOverride == accentText &&
            ResolveAccent(GetDefaultTheme(_cachedVariant)) == oldTheme.Palette.Accent)
        {
            return new ThemeChange(oldTheme, oldTheme);
        }

        _accentTextOverride = accentText;
        _explicitThemeSet = false;
        _explicitTheme = null;
        _cachedTheme = ResolveThemeFromMode();

        return new ThemeChange(oldTheme, _cachedTheme);
    }

    internal ThemeChange SetMetrics(ThemeMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);

        var oldTheme = CurrentTheme;
        if (!_explicitThemeSet && metrics == oldTheme.Metrics)
        {
            return new ThemeChange(oldTheme, oldTheme);
        }

        _metricsOverride = metrics;
        _explicitThemeSet = false;
        _explicitTheme = null;
        _cachedTheme = ResolveThemeFromMode();

        return new ThemeChange(oldTheme, _cachedTheme);
    }

    internal ThemeChange ApplySystemThemeChanged()
    {
        var oldTheme = CurrentTheme;

        if (Mode != ThemeVariant.System || _explicitThemeSet)
        {
            return new ThemeChange(oldTheme, oldTheme);
        }

        if (ResolveVariant(_platformHost, Mode) == _cachedVariant)
        {
            return new ThemeChange(oldTheme, oldTheme);
        }

        _cachedTheme = ResolveThemeFromMode();
        return new ThemeChange(oldTheme, _cachedTheme);
    }

    private Color? ResolveAccent(Theme baseTheme) => _accentEnum is Accent accentId
        ? BuiltInAccent.GetAccentColor(accentId, baseTheme.IsDark)
        : _accentOverride;

    private Theme ResolveThemeFromMode()
    {
        var baseTheme = ResolveBaseThemeForMode(Mode);
        if (_metricsOverride != null)
        {
            baseTheme = baseTheme with { Metrics = _metricsOverride };
        }

        Color? accent = ResolveAccent(baseTheme);
        if (accent != null)
        {
            return baseTheme with
            {
                Palette = baseTheme.Palette.WithAccent(accent.Value, _accentTextOverride)
            };
        }

        return baseTheme;
    }

    private Theme ResolveBaseThemeForMode(ThemeVariant mode)
    {
        _cachedVariant = ResolveVariant(_platformHost, mode);

        return GetDefaultTheme(_cachedVariant);
    }

    internal static Theme GetDefaultTheme(ThemeVariant variant)
    {
        if (variant == ThemeVariant.System)
        {
            throw new ArgumentException("ThemeVariant.System must be resolved before requesting a default Theme.", nameof(variant));
        }

        if (variant == ThemeVariant.Light)
        {
            return _defaultLightTheme ??= CreateDefaultTheme(isDark: false);
        }

        return _defaultDarkTheme ??= CreateDefaultTheme(isDark: true);
    }

    private static Theme CreateDefaultTheme(bool isDark)
    {
        var seed = isDark ? DefaultDarkSeed : DefaultLightSeed;
        var accentColor = DefaultAccentColor ?? DefaultAccent.GetColor(isDark);
        var palette = new Palette(seed, accentColor);

        return new Theme
        {
            Name = isDark ? "Dark" : "Light",
            Palette = palette,
            Metrics = DefaultMetrics
        };
    }
}
