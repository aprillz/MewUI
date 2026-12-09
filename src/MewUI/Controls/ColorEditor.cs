using System.Globalization;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Edits a color with a color wheel, an alpha slider and numeric inputs. <see cref="ColorPicker"/> shows one in
/// its drop-down; use it on its own where the editor should stay visible.
/// </summary>
/// <remarks>
/// The template lays out the parts and their labels and shows what <see cref="ShowAlpha"/> asks for; the
/// default style hides <see cref="NAME_WHEEL_SECTION"/> or <see cref="NAME_INPUT_SECTION"/> for
/// <see cref="Kind"/>. The editor keeps every part it finds in step with <see cref="Color"/>, and gives each
/// channel input its range and whole-number steps while the template chooses its format.
/// </remarks>
[TemplatePart(PART_WHEEL, typeof(ColorWheel))]
[TemplatePart(PART_ALPHA_SLIDER, typeof(ColorAlphaSlider))]
[TemplatePart(PART_RED_INPUT, typeof(NumericUpDown))]
[TemplatePart(PART_GREEN_INPUT, typeof(NumericUpDown))]
[TemplatePart(PART_BLUE_INPUT, typeof(NumericUpDown))]
[TemplatePart(PART_ALPHA_INPUT, typeof(NumericUpDown))]
[TemplatePart(PART_HUE_INPUT, typeof(NumericUpDown))]
[TemplatePart(PART_SATURATION_INPUT, typeof(NumericUpDown))]
[TemplatePart(PART_VALUE_INPUT, typeof(NumericUpDown))]
[TemplatePart(PART_HEX_TEXT_BOX, typeof(TextBox))]
public sealed class ColorEditor : Control
{
    /// <summary>The wheel that edits the hue, saturation and value.</summary>
    public const string PART_WHEEL = "PART_Wheel";

    /// <summary>The slider that edits the alpha.</summary>
    public const string PART_ALPHA_SLIDER = "PART_AlphaSlider";

    /// <summary>The input of the red channel, from 0 to 255.</summary>
    public const string PART_RED_INPUT = "PART_RedInput";

    /// <summary>The input of the green channel, from 0 to 255.</summary>
    public const string PART_GREEN_INPUT = "PART_GreenInput";

    /// <summary>The input of the blue channel, from 0 to 255.</summary>
    public const string PART_BLUE_INPUT = "PART_BlueInput";

    /// <summary>The input of the alpha, from 0 to 255.</summary>
    public const string PART_ALPHA_INPUT = "PART_AlphaInput";

    /// <summary>The input of the hue, from 0 to 360.</summary>
    public const string PART_HUE_INPUT = "PART_HueInput";

    /// <summary>The input of the saturation, from 0 to 100.</summary>
    public const string PART_SATURATION_INPUT = "PART_SaturationInput";

    /// <summary>The input of the value, from 0 to 100.</summary>
    public const string PART_VALUE_INPUT = "PART_ValueInput";

    /// <summary>The text box that takes the color as hex digits.</summary>
    public const string PART_HEX_TEXT_BOX = "PART_HexTextBox";

    /// <summary>The element the default style hides when <see cref="Kind"/> is <see cref="ColorPickerKind.Panel"/>.</summary>
    public const string NAME_WHEEL_SECTION = "WheelSection";

    /// <summary>The element the default style hides when <see cref="Kind"/> is <see cref="ColorPickerKind.Wheel"/>.</summary>
    public const string NAME_INPUT_SECTION = "InputSection";

    static ColorEditor() { }

    /// <summary>Identifies <see cref="Color"/>.</summary>
    public static readonly MewProperty<Color> ColorProperty =
        MewProperty<Color>.Register<ColorEditor>(nameof(Color), Color.FromRgb(255, 0, 0),
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newValue) => self.OnColorChanged(newValue));

    /// <summary>Identifies <see cref="Kind"/>.</summary>
    public static readonly MewProperty<ColorPickerKind> KindProperty =
        MewProperty<ColorPickerKind>.Register<ColorEditor>(nameof(Kind), ColorPickerKind.Both);

    /// <summary>Identifies <see cref="ShowAlpha"/>.</summary>
    public static readonly MewProperty<bool> ShowAlphaProperty =
        MewProperty<bool>.Register<ColorEditor>(nameof(ShowAlpha), false,
            MewPropertyOptions.None,
            static (self, _, _) => self.SyncParts(EditSource.None));

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ColorEditor>(static () => new Style(typeof(ColorEditor))
        {
            Setters =
            [
                Setter.Create(BackgroundProperty, theme => theme.Palette.ButtonFace),
                Setter.Create(BorderBrushProperty, theme => theme.Palette.ControlBorder),
                Setter.Create(CornerRadiusProperty, theme => theme.Metrics.ControlCornerRadius),
                Setter.Create(BorderThicknessProperty, theme => theme.Metrics.ControlBorderThickness),
                Setter.Create(PaddingProperty, new Thickness(12)),
                Setter.Create(TemplateProperty, (ControlTemplate?)ColorEditorTemplate.Instance),
            ],
            Triggers =
            [
                DefaultStyles.CreateMaterialTintTrigger(theme => theme.Palette.ButtonFace),
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(KindProperty, ColorPickerKind.Panel)],
                    Setters = [Setter.ForTarget(NAME_WHEEL_SECTION, IsVisibleProperty, false)],
                },
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(KindProperty, ColorPickerKind.Wheel)],
                    Setters = [Setter.ForTarget(NAME_INPUT_SECTION, IsVisibleProperty, false)],
                },
            ],
        });

    // The editor keeps HSV rather than the color, so a gray keeps the hue and saturation it was edited from.
    private float _hue;
    private float _saturation = 1f;
    private float _value = 1f;
    private byte _alpha = 255;

    private bool _committingColor;
    private bool _syncingParts;

    private ColorWheel? _wheel;
    private ColorAlphaSlider? _alphaSlider;
    private NumericUpDown? _redInput;
    private NumericUpDown? _greenInput;
    private NumericUpDown? _blueInput;
    private NumericUpDown? _alphaInput;
    private NumericUpDown? _hueInput;
    private NumericUpDown? _saturationInput;
    private NumericUpDown? _valueInput;
    private TextBox? _hexTextBox;

    public ColorEditor()
    {
        TakeColor(Color);
    }

    /// <summary>Gets or sets the edited color.</summary>
    public Color Color
    {
        get => GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    /// <summary>Gets or sets which sections the editor shows.</summary>
    public ColorPickerKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>Gets or sets whether the editor offers alpha editing; without it an edit yields an opaque color.</summary>
    public bool ShowAlpha
    {
        get => GetValue(ShowAlphaProperty);
        set => SetValue(ShowAlphaProperty, value);
    }

    /// <summary>Raised when <see cref="Color"/> changes.</summary>
    public event Action<Color>? ColorChanged;

    private HsvColor Hsv => new(_hue, _saturation, _value);

    // The part an edit came from, which keeps what the user typed there instead of a rounded copy.
    private enum EditSource
    {
        None,
        Rgb,
        Hsv,
        Alpha,
        Hex,
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _wheel = GetTemplateChild<ColorWheel>(PART_WHEEL);
        if (_wheel != null)
        {
            _wheel.HsvChanged += OnWheelHsvChanged;
        }

        _alphaSlider = GetTemplateChild<ColorAlphaSlider>(PART_ALPHA_SLIDER);
        if (_alphaSlider != null)
        {
            _alphaSlider.AlphaChanged += OnAlphaSliderChanged;
        }

        _redInput = TakeInput(PART_RED_INPUT, 255, OnRgbInputChanged);
        _greenInput = TakeInput(PART_GREEN_INPUT, 255, OnRgbInputChanged);
        _blueInput = TakeInput(PART_BLUE_INPUT, 255, OnRgbInputChanged);
        _alphaInput = TakeInput(PART_ALPHA_INPUT, 255, OnAlphaInputChanged);
        _hueInput = TakeInput(PART_HUE_INPUT, 360, OnHsvInputChanged);
        _saturationInput = TakeInput(PART_SATURATION_INPUT, 100, OnHsvInputChanged);
        _valueInput = TakeInput(PART_VALUE_INPUT, 100, OnHsvInputChanged);

        _hexTextBox = GetTemplateChild<TextBox>(PART_HEX_TEXT_BOX);
        if (_hexTextBox != null)
        {
            _hexTextBox.TextChanged += OnHexChanged;
            _hexTextBox.LostFocus += OnHexLostFocus;
        }

        SyncParts(EditSource.None);
    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();

        if (_wheel != null)
        {
            _wheel.HsvChanged -= OnWheelHsvChanged;
            _wheel = null;
        }

        if (_alphaSlider != null)
        {
            _alphaSlider.AlphaChanged -= OnAlphaSliderChanged;
            _alphaSlider = null;
        }

        _redInput = ReleaseInput(_redInput, OnRgbInputChanged);
        _greenInput = ReleaseInput(_greenInput, OnRgbInputChanged);
        _blueInput = ReleaseInput(_blueInput, OnRgbInputChanged);
        _alphaInput = ReleaseInput(_alphaInput, OnAlphaInputChanged);
        _hueInput = ReleaseInput(_hueInput, OnHsvInputChanged);
        _saturationInput = ReleaseInput(_saturationInput, OnHsvInputChanged);
        _valueInput = ReleaseInput(_valueInput, OnHsvInputChanged);

        if (_hexTextBox != null)
        {
            _hexTextBox.TextChanged -= OnHexChanged;
            _hexTextBox.LostFocus -= OnHexLostFocus;
            _hexTextBox = null;
        }
    }

    private NumericUpDown? TakeInput(string name, double maximum, Action<double> handler)
    {
        var input = GetTemplateChild<NumericUpDown>(name);
        if (input == null)
        {
            return null;
        }

        input.Minimum = 0;
        input.Maximum = maximum;
        input.IsInteger = true;
        input.ValueChanged += handler;
        return input;
    }

    private static NumericUpDown? ReleaseInput(NumericUpDown? input, Action<double> handler)
    {
        if (input != null)
        {
            input.ValueChanged -= handler;
        }

        return null;
    }

    private void OnColorChanged(Color color)
    {
        // An edit already holds the hue and saturation the color cannot carry (a gray has neither), so it is not taken back.
        if (!_committingColor)
        {
            TakeColor(color);
            SyncParts(EditSource.None);
        }

        ColorChanged?.Invoke(color);
    }

    private void TakeColor(Color color)
    {
        var hsv = HsvColor.FromColor(color);
        _hue = hsv.H;
        _saturation = hsv.S;
        _value = hsv.V;
        _alpha = color.A;
    }

    private void CommitColor()
    {
        var rgb = Hsv.ToRgb();
        var color = ShowAlpha ? Color.FromArgb(_alpha, rgb.R, rgb.G, rgb.B) : rgb;
        _committingColor = true;
        try
        {
            CommitTargetValue(ColorProperty, color);
        }
        finally
        {
            _committingColor = false;
        }
    }

    private void OnWheelHsvChanged(HsvColor hsv)
    {
        if (_syncingParts)
        {
            return;
        }

        _hue = hsv.H;
        _saturation = hsv.S;
        _value = hsv.V;
        CommitColor();
        SyncParts(EditSource.None);
    }

    private void OnAlphaSliderChanged(byte alpha)
    {
        if (_syncingParts)
        {
            return;
        }

        _alpha = alpha;
        CommitColor();
        SyncParts(EditSource.None);
    }

    private void OnRgbInputChanged(double _)
    {
        if (_syncingParts)
        {
            return;
        }

        var current = Hsv.ToRgb();
        var rgb = Color.FromRgb(
            (byte)(_redInput?.Value ?? current.R),
            (byte)(_greenInput?.Value ?? current.G),
            (byte)(_blueInput?.Value ?? current.B));
        var hsv = HsvColor.FromColor(rgb);

        // Sliding the channels through a gray keeps the hue instead of snapping it to 0.
        if (rgb.R != rgb.G || rgb.G != rgb.B)
        {
            _hue = hsv.H;
        }

        _saturation = hsv.S;
        _value = hsv.V;
        CommitColor();
        SyncParts(EditSource.Rgb);
    }

    private void OnHsvInputChanged(double _)
    {
        if (_syncingParts)
        {
            return;
        }

        _hue = (float)(_hueInput?.Value ?? _hue);
        _saturation = (float)((_saturationInput?.Value ?? _saturation * 100) / 100.0);
        _value = (float)((_valueInput?.Value ?? _value * 100) / 100.0);
        CommitColor();
        SyncParts(EditSource.Hsv);
    }

    private void OnAlphaInputChanged(double alpha)
    {
        if (_syncingParts)
        {
            return;
        }

        _alpha = (byte)alpha;
        CommitColor();
        SyncParts(EditSource.Alpha);
    }

    private void OnHexChanged(string text)
    {
        if (_syncingParts || !TryParseHex(text, ShowAlpha, out byte red, out byte green, out byte blue, out byte alpha, out bool hasAlpha))
        {
            return;
        }

        var hsv = HsvColor.FromRgb(red, green, blue);
        if (red != green || green != blue)
        {
            _hue = hsv.H;
        }

        _saturation = hsv.S;
        _value = hsv.V;
        if (ShowAlpha && hasAlpha)
        {
            _alpha = alpha;
        }

        CommitColor();
        SyncParts(EditSource.Hex);
    }

    private void OnHexLostFocus()
    {
        SyncHex();
    }

    private void SyncParts(EditSource source)
    {
        _syncingParts = true;
        try
        {
            var rgb = Hsv.ToRgb();
            if (_wheel != null)
            {
                _wheel.Hsv = Hsv;
            }

            if (_alphaSlider != null)
            {
                _alphaSlider.Color = rgb;
                _alphaSlider.Alpha = _alpha;
            }

            if (source != EditSource.Rgb)
            {
                SetInput(_redInput, rgb.R);
                SetInput(_greenInput, rgb.G);
                SetInput(_blueInput, rgb.B);
            }

            if (source != EditSource.Hsv)
            {
                SetInput(_hueInput, Math.Round(_hue));
                SetInput(_saturationInput, Math.Round(_saturation * 100));
                SetInput(_valueInput, Math.Round(_value * 100));
            }

            if (source != EditSource.Alpha)
            {
                SetInput(_alphaInput, _alpha);
            }

            if (source != EditSource.Hex)
            {
                SetHexText(FormatHex(rgb, _alpha, ShowAlpha));
            }
        }
        finally
        {
            _syncingParts = false;
        }
    }

    private static void SetInput(NumericUpDown? input, double value)
    {
        if (input != null)
        {
            input.Value = value;
        }
    }

    private void SetHexText(string text)
    {
        if (_hexTextBox != null)
        {
            _hexTextBox.Text = text;
        }
    }

    private void SyncHex()
    {
        _syncingParts = true;
        try
        {
            SetHexText(FormatHex(Hsv.ToRgb(), _alpha, ShowAlpha));
        }
        finally
        {
            _syncingParts = false;
        }
    }

    private static string FormatHex(Color rgb, byte alpha, bool showAlpha)
    {
        if (showAlpha && alpha < 255)
        {
            return $"#{alpha:X2}{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}";
        }

        return $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}";
    }

    private static bool TryParseHex(string? text, bool allowAlpha,
        out byte r, out byte g, out byte b, out byte a, out bool hasAlpha)
    {
        r = g = b = 0;
        a = 255;
        hasAlpha = false;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim();
        if (s.StartsWith('#'))
        {
            s = s[1..];
        }

        if (s.Length == 0)
        {
            return false;
        }

        switch (s.Length)
        {
            case 3:
                if (!TryHex(s[0], out int r3) || !TryHex(s[1], out int g3) || !TryHex(s[2], out int b3))
                {
                    return false;
                }

                r = (byte)((r3 << 4) | r3);
                g = (byte)((g3 << 4) | g3);
                b = (byte)((b3 << 4) | b3);
                return true;
            case 6:
                return byte.TryParse(s.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)
                    && byte.TryParse(s.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)
                    && byte.TryParse(s.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b);
            case 8 when allowAlpha:
                if (!byte.TryParse(s.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a)
                    || !byte.TryParse(s.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)
                    || !byte.TryParse(s.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)
                    || !byte.TryParse(s.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
                {
                    return false;
                }

                hasAlpha = true;
                return true;
            default:
                return false;
        }
    }

    private static bool TryHex(char c, out int value)
    {
        if (c >= '0' && c <= '9') { value = c - '0'; return true; }
        if (c >= 'a' && c <= 'f') { value = c - 'a' + 10; return true; }
        if (c >= 'A' && c <= 'F') { value = c - 'A' + 10; return true; }
        value = 0;
        return false;
    }
}
