namespace Aprillz.MewUI.Controls;

/// <summary>
/// Base class for elements that carry font and foreground text-color properties.
/// </summary>
public abstract class TextElement : FrameworkElement
{
    #region MewProperty Declarations

    /// <summary>The text color; inherited by descendants.</summary>
    public static readonly MewProperty<Color> ForegroundProperty =
        MewProperty<Color>.Register<TextElement>(nameof(Foreground), Color.Black,
            MewPropertyOptions.AffectsRender | MewPropertyOptions.Inherits);

    /// <summary>The font family; an empty value follows the theme's font family, and it is inherited by descendants.</summary>
    public static readonly MewProperty<string> FontFamilyProperty =
        MewProperty<string>.Register<TextElement>(nameof(FontFamily), ThemeMetrics.SystemFontFamily,
            MewPropertyOptions.AffectsLayout | MewPropertyOptions.Inherits);

    /// <summary>The font size; inherited by descendants.</summary>
    public static readonly MewProperty<double> FontSizeProperty =
        MewProperty<double>.Register<TextElement>(nameof(FontSize), 12.0,
            MewPropertyOptions.AffectsLayout | MewPropertyOptions.Inherits);

    /// <summary>The font weight; inherited by descendants.</summary>
    public static readonly MewProperty<FontWeight> FontWeightProperty =
        MewProperty<FontWeight>.Register<TextElement>(nameof(FontWeight), FontWeight.Normal,
            MewPropertyOptions.AffectsLayout | MewPropertyOptions.Inherits);

    /// <summary>The font style; inherited by descendants.</summary>
    public static readonly MewProperty<FontStyle> FontStyleProperty =
        MewProperty<FontStyle>.Register<TextElement>(nameof(FontStyle), FontStyle.Normal,
            MewPropertyOptions.AffectsLayout | MewPropertyOptions.Inherits);

    /// <summary>How text is fitted to device pixels; inherited by descendants.</summary>
    public static readonly MewProperty<TextHintingMode> TextHintingModeProperty =
        MewProperty<TextHintingMode>.Register<TextElement>(nameof(TextHintingMode), TextHintingMode.Auto,
            MewPropertyOptions.AffectsRender | MewPropertyOptions.Inherits);

    /// <summary>The height of a line box; inherited by descendants.</summary>
    public static readonly MewProperty<TextLineHeight> LineHeightProperty =
        MewProperty<TextLineHeight>.Register<TextElement>(nameof(LineHeight), TextLineHeight.Auto,
            MewPropertyOptions.AffectsLayout | MewPropertyOptions.Inherits);

    /// <summary>The extra advance after every character in DIPs; inherited by descendants.</summary>
    public static readonly MewProperty<double> LetterSpacingProperty =
        MewProperty<double>.Register<TextElement>(nameof(LetterSpacing), 0.0,
            MewPropertyOptions.AffectsLayout | MewPropertyOptions.Inherits,
            validate: static (_, value) =>
            {
                if (!double.IsFinite(value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "Letter spacing must be finite.");
                }
            });

    #endregion

    /// <summary>
    /// Gets or sets the foreground (text) color.
    /// </summary>
    public Color Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    /// <summary>
    /// Gets or sets the font family; an empty value follows the theme's font family.
    /// </summary>
    /// <remarks>
    /// A comma-separated list draws with its first installed family; the installed families after it supply the
    /// characters that one lacks, ahead of <see cref="Rendering.FontFallback"/>.
    /// </remarks>
    public string FontFamily
    {
        get
        {
            var family = GetValue(FontFamilyProperty);
            return family.Length == 0 ? ThemeInternal.Metrics.FontFamily : family;
        }
        set => SetValue(FontFamilyProperty, value ?? ThemeMetrics.SystemFontFamily);
    }

    /// <summary>
    /// Gets or sets the font size.
    /// </summary>
    public double FontSize
    {
        get => GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    /// <summary>
    /// Gets or sets the font weight.
    /// </summary>
    public FontWeight FontWeight
    {
        get => GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    /// <summary>
    /// Gets or sets the font style, which selects the family's italic face.
    /// </summary>
    public FontStyle FontStyle
    {
        get => GetValue(FontStyleProperty);
        set => SetValue(FontStyleProperty, value);
    }

    /// <summary>
    /// Gets or sets how text is fitted to device pixels. Set <see cref="TextHintingMode.Animated"/> on an element whose
    /// transform animates (a press scale, a zoom), so its text looks the same moving and at rest.
    /// </summary>
    public TextHintingMode TextHintingMode
    {
        get => GetValue(TextHintingModeProperty);
        set => SetValue(TextHintingModeProperty, value);
    }

    /// <summary>
    /// Gets or sets the height of a line box; <see cref="TextLineHeight.Auto"/> keeps the natural height of each line.
    /// </summary>
    /// <remarks>
    /// Any other value fixes every line at that height, so a larger run or an inline object does not grow its line.
    /// Controls that place lines on a grid of their own, such as code viewers and the calendar, ignore it.
    /// </remarks>
    public TextLineHeight LineHeight
    {
        get => GetValue(LineHeightProperty);
        set => SetValue(LineHeightProperty, value);
    }

    /// <summary>
    /// Gets or sets the extra advance after every character in DIPs; negative values tighten.
    /// </summary>
    /// <remarks>
    /// Controls that place lines on a grid of their own, such as code viewers and the calendar, ignore it.
    /// </remarks>
    public double LetterSpacing
    {
        get => GetValue(LetterSpacingProperty);
        set => SetValue(LetterSpacingProperty, value);
    }

    /// <summary>The line box height in DIPs for the current font size, or null for the natural height.</summary>
    internal double? ResolvedLineHeight => LineHeight.Resolve(FontSize);
}
