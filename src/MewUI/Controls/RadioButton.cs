using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A radio button control with optional content label.
/// </summary>
public partial class RadioButton : ToggleBase
{
    static RadioButton() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<RadioButton>(DefaultStyles.CreateRadioButtonStyle);

    private Window? _registeredWindow;
    private string? _registeredGroupName;
    private Element? _registeredParentScope;

    public static readonly MewProperty<string?> GroupNameProperty =
        MewProperty<string?>.Register<RadioButton>(nameof(GroupName), null,
            MewPropertyOptions.AffectsRender,
            static (self, oldValue, newValue) => self.OnGroupNameChanged(oldValue, newValue));

    /// <summary>
    /// Ensures the radio button is registered with its group if checked.
    /// </summary>
    internal void EnsureGroupRegistered()
    {
        if (!IsChecked)
        {
            return;
        }

        RegisterToGroup();
    }

    /// <summary>
    /// Gets or sets the group name for mutual exclusion.
    /// </summary>
    public string? GroupName
    {
        get => GetValue(GroupNameProperty);
        set => SetValue(GroupNameProperty, value);
    }

    protected virtual void OnGroupNameChanged(string? oldValue, string? newValue)
    {
        if (IsChecked)
        {
            UnregisterFromGroup();
            RegisterToGroup();
        }
    }

    private readonly PressCaptureHelper _pressCapture;

    public RadioButton()
    {
        _pressCapture = new PressCaptureHelper(this, SetPressed);
    }

    protected override void OnIsCheckedChanged(bool value)
    {
        if (value)
        {
            RegisterToGroup();
        }
        else
        {
            UnregisterFromGroup();
        }
    }

    protected override void ToggleFromKeyboard()
    {
        CommitIsCheckedFromUser(true);
    }

    protected override void OnParentChanged()
    {
        base.OnParentChanged();

        if (IsChecked)
        {
            UnregisterFromGroup();
            RegisterToGroup();
        }
    }

    private void RegisterToGroup()
    {
        if (ProtectsSources())
        {
            // Until the view has all of the next item, a mark left from the previous one would clear another button.
            InvalidateMeasure();
            return;
        }

        var root = FindVisualRoot();
        if (root is not Window window)
        {
            return;
        }

        string? group = string.IsNullOrWhiteSpace(GroupName) ? null : GroupName;
        var parentScope = group == null ? Parent : null;
        if (group == null && parentScope == null)
        {
            return;
        }

        if (_registeredWindow == window &&
            string.Equals(_registeredGroupName, group, StringComparison.Ordinal) &&
            _registeredParentScope == parentScope)
        {
            return;
        }

        UnregisterFromGroup();

        window.RadioGroupChecked(this, group, parentScope);
        _registeredWindow = window;
        _registeredGroupName = group;
        _registeredParentScope = parentScope;
    }

    private void UnregisterFromGroup()
    {
        var window = _registeredWindow;
        if (window == null)
        {
            return;
        }

        window.RadioGroupUnchecked(this, _registeredGroupName, _registeredParentScope);
        _registeredWindow = null;
        _registeredGroupName = null;
        _registeredParentScope = null;
    }

    private const double BoxSize = 14;
    private const double SpacingValue = 6;

    // Gap between the circle and the dot that marks it checked.
    private const double DotInset = 4;

    // Whole device pixels, each rounded on its own as layout rounds a size and a margin, so the
    // indicator keeps one size wherever it lands and a template of the same lengths draws the same pixels.
    private double RoundLength(double value)
    {
        double scale = LayoutRoundingScale;
        return scale > 0 ? LayoutRounding.RoundToPixel(value, scale) : value;
    }

    protected override Size MeasureContent(Size availableSize)
    {
        EnsureGroupRegistered();

        if (IsTemplateApplied)
        {
            return base.MeasureContent(availableSize);
        }

        double boxSize = RoundLength(BoxSize);
        double width = boxSize + RoundLength(SpacingValue);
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
        var textBounds = new Rect(
            contentBounds.X + RoundLength(BoxSize) + RoundLength(SpacingValue),
            contentBounds.Y,
            Math.Max(0, contentBounds.Width - RoundLength(BoxSize) - RoundLength(SpacingValue)),
            contentBounds.Height);
        displayed.Arrange(textBounds);
    }

    /// <inheritdoc/>
    internal override bool FillsBoundsOpaquely
    {
        // The background fills the circle alone; the label stands on whatever is behind the control.
        get => false;
    }

    protected override void OnRender(IGraphicsContext context)
    {
        EnsureGroupRegistered();

        // A template owns the control's entire visuals; the built-in indicator would double-render.
        if (IsTemplateApplied)
        {
            return;
        }

        var bounds = Bounds;
        var contentBounds = bounds.Deflate(Padding);
        var state = CurrentVisualState;

        double boxSize = RoundLength(BoxSize);
        double boxY = contentBounds.Y + (contentBounds.Height - boxSize) / 2;
        // On whole pixels, and through the box drawing every control shares, so the circle has the border
        // weight of a check box beside it and a template built from borders draws the same pixels.
        var circleRect = GetSnappedBorderBounds(new Rect(contentBounds.X, boxY, boxSize, boxSize));
        DrawBackgroundAndBorder(
            context,
            circleRect,
            GetValue(BackgroundProperty),
            GetValue(BorderBrushProperty),
            BorderThickness,
            BoxSize / 2);

        if (IsChecked)
        {
            double dotSize = RoundLength(BoxSize - (DotInset * 2));
            double dotOffset = (boxSize - dotSize) / 2;
            var inner = new Rect(circleRect.X + dotOffset, circleRect.Y + dotOffset, dotSize, dotSize);
            var dot = state.IsEnabled ? Theme.Palette.Accent : Theme.Palette.DisabledAccent;
            DrawBackgroundAndBorder(context, inner, dot, Color.Transparent, 0, (BoxSize / 2) - DotInset);
        }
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
            CommitIsCheckedFromUser(true);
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

    protected override void OnDispose()
    {
        base.OnDispose();
    }

    protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        base.OnThemeChanged(oldTheme, newTheme);
    }
}
