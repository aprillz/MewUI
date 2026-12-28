using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A check box control with optional content label.
/// </summary>
public partial class CheckBox : CommandSourceControl
{
    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<CheckBox>(DefaultStyles.CreateCheckBoxStyle);

    public static readonly MewProperty<bool?> IsCheckedProperty =
        MewProperty<bool?>.Register<CheckBox>(nameof(IsChecked), (bool?)false,
            MewPropertyOptions.AffectsRender | MewPropertyOptions.AffectsVisualState | MewPropertyOptions.BindsTwoWayByDefault,
            static (self, oldValue, newValue) => self.OnIsCheckedChanged(oldValue, newValue));

    public static readonly MewProperty<bool> IsThreeStateProperty =
        MewProperty<bool>.Register<CheckBox>(nameof(IsThreeState), false, MewPropertyOptions.None);

    private readonly PressCaptureHelper _pressCapture;

    static CheckBox()
    {
        FocusableProperty.OverrideDefaultValue<CheckBox>(true);
    }

    public CheckBox()
    {
        _pressCapture = new PressCaptureHelper(this, SetPressed);
    }

    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        if (IsChecked == true)
        {
            return state with { Flags = state.Flags | VisualStateFlags.Checked };
        }
        if (IsChecked == null)
        {
            return state with { Flags = state.Flags | VisualStateFlags.Indeterminate };
        }
        return state;
    }

    /// <summary>
    /// Gets or sets whether the check box supports the indeterminate state.
    /// </summary>
    public bool IsThreeState
    {
        get => GetValue(IsThreeStateProperty);
        set => SetValue(IsThreeStateProperty, value);
    }

    /// <summary>
    /// Gets or sets the checked state; null is indeterminate.
    /// </summary>
    public bool? IsChecked
    {
        get => GetValue(IsCheckedProperty);
        set => SetValue(IsCheckedProperty, value);
    }

    internal override void OnAccessKey()
    {
        Focus(); 
        Toggle();
    }

    protected virtual void OnIsCheckedChanged(bool? oldValue, bool? newValue)
    {
        if (!HotReload.HotReloadState.IsRestoring(this))
        {
            CheckedChanged?.Invoke(newValue);
        }
    }

    /// <summary>
    /// Occurs when the checked state changes.
    /// </summary>
    public event Action<bool?>? CheckedChanged;

    /// <summary>
    /// Toggles the checked state for a user activation, respecting three-state mode, and invokes
    /// the command once. Setting <see cref="IsChecked"/> directly executes nothing.
    /// </summary>
    internal void Toggle()
    {
        if (IsThreeState)
        {
            CommitTargetValue(IsCheckedProperty, IsChecked switch
            {
                false => true,
                true => (bool?)null,
                _ => false
            });
        }
        else
        {
            CommitTargetValue(IsCheckedProperty, IsChecked != true);
        }

        InvokeCommand();
    }

    protected override bool ComputeIsEnabledSuggestion() => QueryCommandCanExecute();

    private const double BoxSize = 14;
    private const double Spacing = 6;
    private const double MarkStrokeThickness = 2;

    // Half the side of the square the mark is drawn in.
    private const double MarkSize = (BoxSize - 6) / 2;

    // Whole device pixels, each rounded on its own as layout rounds a size and a margin, so the
    // indicator keeps one size wherever it lands and a template of the same lengths draws the same pixels.
    private double RoundLength(double value)
    {
        double scale = LayoutRoundingScale;
        return scale > 0 ? LayoutRounding.RoundToPixel(value, scale) : value;
    }

    protected override Size MeasureContent(Size availableSize)
    {
        if (IsTemplateApplied)
        {
            return base.MeasureContent(availableSize);
        }

        double boxSize = RoundLength(BoxSize);
        double width = boxSize + RoundLength(Spacing);
        double height = boxSize;

        var displayed = EffectiveContent;
        if (displayed != null)
        {
            var contentAvailable = new Size(
                Math.Max(0, availableSize.Width - width - Padding.HorizontalThickness),
                double.PositiveInfinity);
            displayed.Measure(contentAvailable);
            width += displayed.DesiredSize.Width;
            height = Math.Max(height, displayed.DesiredSize.Height);
        }

        return new Size(width, height).Inflate(Padding);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        if (IsTemplateApplied)
        {
            base.ArrangeContent(bounds);
            return;
        }

        var displayed = EffectiveContent;
        if (displayed == null)
        {
            return;
        }

        var contentBounds = bounds.Deflate(Padding);
        double indicatorWidth = RoundLength(BoxSize) + RoundLength(Spacing);
        var textBounds = new Rect(
            contentBounds.X + indicatorWidth,
            contentBounds.Y,
            Math.Max(0, contentBounds.Width - indicatorWidth),
            contentBounds.Height);
        displayed.Arrange(textBounds);
    }

    /// <inheritdoc/>
    internal override bool FillsBoundsOpaquely
    {
        // The background fills the check box alone; the label stands on whatever is behind the control.
        get => false;
    }

    protected override void OnRender(IGraphicsContext context)
    {
        // A template owns the control's entire visuals; the built-in box would double-render.
        if (IsTemplateApplied)
        {
            return;
        }

        var bounds = Bounds;
        var contentBounds = bounds.Deflate(Padding);
        var state = CurrentVisualState;

        double boxSize = RoundLength(BoxSize);
        double boxY = contentBounds.Y + (contentBounds.Height - boxSize) / 2;
        // On whole pixels, where the box is drawn, so the mark sits at the centre of what is drawn.
        var boxRect = GetSnappedBorderBounds(new Rect(contentBounds.X, boxY, boxSize, boxSize));

        var fill = GetValue(BackgroundProperty);
        var radius = Math.Max(0, CornerRadius * 0.5);

        var borderColor = GetValue(BorderBrushProperty);
        DrawBackgroundAndBorder(context, boxRect, fill, borderColor, BorderThickness, radius);

        var markColor = state.IsEnabled ? Theme.Palette.Accent : Theme.Palette.DisabledAccent;

        if (IsChecked == true)
        {
            Glyph.Draw(context, GetMarkCenter(boxRect), MarkSize, markColor, GlyphKind.CheckMark, MarkStrokeThickness);
        }
        else if (IsChecked == null)
        {
            Glyph.Draw(context, GetMarkCenter(boxRect), MarkSize, markColor, GlyphKind.IndeterminateMark, MarkStrokeThickness);
        }
    }

    private Point GetMarkCenter(Rect boxRect)
    {
        // The mark's own square, placed the way layout would centre an element of that size in the box.
        double extent = RoundLength(MarkSize * 2);
        double offset = RoundLength((boxRect.Width - extent) / 2);
        var markRect = new Rect(boxRect.X + offset, boxRect.Y + offset, extent, extent);
        return Glyph.SnapCenter(markRect, MarkStrokeThickness, GetDpi() / 96.0);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (!IsEffectivelyEnabled || e.Button != MouseButton.Left)
        {
            return;
        }

        _pressCapture.BeginPress(() => Focus());

        e.Handled = true;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (e.Button != MouseButton.Left || !IsMouseCaptured)
        {
            return;
        }

        bool wasPressed = _pressCapture.EndPress();

        if (wasPressed && IsEffectivelyEnabled && Bounds.Contains(TransformFromRoot(e.Position)))
        {
            Toggle();
        }

        e.Handled = true;
    }

    private protected override void OnMouseEnterCore(ref PointerInput input)
    {
        base.OnMouseEnterCore(ref input);
        _pressCapture.PointerEntered();
    }

    private protected override void OnMouseLeaveCore(ref PointerInput input)
    {
        base.OnMouseLeaveCore(ref input);
        _pressCapture.PointerLeft();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);

        if (!IsEffectivelyEnabled)
        {
            return;
        }

        if (e.Key == Key.Space)
        {
            Toggle();
            e.Handled = true;
        }
    }

    protected override void OnDispose()
    {
        base.OnDispose();
    }

    protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        base.OnThemeChanged(oldTheme, newTheme);
    }
}
