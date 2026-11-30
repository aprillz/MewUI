using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// The segment container used by <see cref="SegmentedBase"/> (<see cref="SegmentedControl"/> /
/// <see cref="ButtonGroup"/>). A lightweight <see cref="ContentControl"/> that paints only its own
/// background (rounded at the strip ends); the owning control draws the outer border and the
/// dividers on top. State split:
/// <list type="bullet">
/// <item><see cref="IsChecked"/> = the active-fill visual (shared by selection and toggle).</item>
/// <item><see cref="IsCheckable"/> = whether a click flips <see cref="IsChecked"/>.</item>
/// </list>
/// A <see cref="SegmentedControl"/> drives <see cref="IsChecked"/> exclusively (selection); a
/// <see cref="ButtonGroup"/> segment flips it per-click when checkable. Independent action segments
/// can invoke a semantic <see cref="Command"/> and may also raise <see cref="Click"/>.
/// </summary>
public sealed partial class SegmentButton : CommandSourceControl
{
    static SegmentButton() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<SegmentButton>(DefaultStyles.CreateSegmentButtonStyle);

    /// <summary>
    /// Compatibility alias for <see cref="CommandSourceControl.CommandProperty"/>, which now owns the slot.
    /// </summary>
    public static new readonly MewProperty<Command?> CommandProperty = CommandSourceControl.CommandProperty;

    public static readonly MewProperty<bool> IsCheckedProperty =
        MewProperty<bool>.Register<SegmentButton>(nameof(IsChecked), false,
            MewPropertyOptions.AffectsRender | MewPropertyOptions.AffectsVisualState,
            static (self, _, _) => self.RefreshVisualState());

    private readonly PressCaptureHelper _pressCapture;

    public SegmentButton()
    {
        // Height follows the owning control (segments stretch to the panel); carry no min-height so a
        // horizontal StackPanel (Auto sizing) does not over-tall the strip.
        MinHeight = 0;
        _pressCapture = new PressCaptureHelper(this, SetPressed);
    }

    /// <summary>Gets or sets the active-fill visual state (selected or toggled-on).</summary>
    public bool IsChecked
    {
        get => GetValue(IsCheckedProperty);
        set => SetValue(IsCheckedProperty, value);
    }

    /// <summary>Gets or sets whether a mouse click flips <see cref="IsChecked"/> (independent toggle).</summary>
    public bool IsCheckable { get; set; }

    /// <summary>Occurs when the segment is activated by a mouse click or keyboard input.</summary>
    public event Action? Click;

    /// <summary>Occurs when <see cref="IsChecked"/> flips due to a click (checkable segments only).</summary>
    public event Action<bool>? CheckedChanged;

    /// <summary>Index of this segment within the owning control.</summary>
    internal int Index { get; set; }

    /// <summary>Whether this segment is the first in the strip (rounds the leading corners).</summary>
    internal bool IsFirst { get; set; } = true;

    /// <summary>Whether this segment is the last in the strip (rounds the trailing corners).</summary>
    internal bool IsLast { get; set; } = true;

    private double _radius;
    private double? _stripLeft;
    private double? _stripRight;

    /// <summary>Corner radius (in DIPs) applied to the rounded ends. Set by the owner.</summary>
    internal double Radius
    {
        get => _radius;
        set
        {
            // The owner sets it from its arrange, outside any property change, so the recorded fill is dropped here.
            if (_radius != value)
            {
                _radius = value;
                InvalidateVisual();
            }
        }
    }

    /// <summary>Snapped strip edge the first segment pins its leading background edge to, so the strip fills the frame despite per-child pixel snapping.</summary>
    internal double? StripLeft
    {
        get => _stripLeft;
        set
        {
            if (_stripLeft != value)
            {
                _stripLeft = value;
                InvalidateVisual();
            }
        }
    }

    /// <summary>Snapped strip edge the last segment pins its trailing background edge to.</summary>
    internal double? StripRight
    {
        get => _stripRight;
        set
        {
            if (_stripRight != value)
            {
                _stripRight = value;
                InvalidateVisual();
            }
        }
    }

    /// <summary>
    /// Single-owner callback raised on click, after <see cref="Click"/>. Used by
    /// <see cref="SegmentedControl"/> to drive exclusive selection by index. Keyboard navigation is
    /// handled by the owning control.
    /// </summary>
    internal Action<int>? ClickedCallback { get; set; }

    protected override bool ComputeIsEnabledSuggestion() => QueryCommandCanExecute();

    private void RefreshVisualState()
    {
        EnsureStyleResolved();
        InvalidateVisualState();
        InvalidateVisual();
    }

    internal void RefreshOwnerState() => RefreshVisualState();

    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        if (IsChecked)
        {
            // Reuse the Selected visual (accent fill) for both selection and toggle-on so the active
            // look is one render path across SegmentedControl and ButtonGroup.
            state = state with { Flags = state.Flags | VisualStateFlags.Selected };
        }
        return state;
    }

    protected override void OnRender(IGraphicsContext context)
    {
        // A template owns the control's entire visuals; the segment fill would double-render.
        if (HasTemplateInstance)
        {
            return;
        }

        var bg = GetValue(BackgroundProperty);
        if (bg.A == 0)
        {
            return;
        }

        double r = Radius;
        var cornerRadius = (IsFirst, IsLast) switch
        {
            (true, true) => new CornerRadius(r, r, r, r),
            (true, false) => new CornerRadius(r, 0, 0, r),
            (false, true) => new CornerRadius(0, r, r, 0),
            _ => new CornerRadius(0),
        };

        var bgBounds = GetSnappedBorderBounds(Bounds);
        double left = StripLeft ?? bgBounds.Left;
        double right = StripRight ?? bgBounds.Right;
        bgBounds = new Rect(left, bgBounds.Y, Math.Max(0, right - left), bgBounds.Height);

        // The container owns the border/divider chrome; segments paint background only.
        DrawBackgroundAndBorder(context, bgBounds, bg, Color.Transparent,
            Thickness.Zero, cornerRadius);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        base.ArrangeContent(bounds);

        var displayed = HasTemplateInstance ? null : EffectiveContent;
        if (displayed == null)
        {
            return;
        }

        // Keep the label vertically centered within the segment.
        var contentBounds = bounds.Deflate(Padding);
        var desired = displayed.DesiredSize;
        if (desired.Height > 0 && contentBounds.Height > desired.Height + 0.5)
        {
            double y = contentBounds.Y + (contentBounds.Height - desired.Height) / 2;
            displayed.Arrange(new Rect(contentBounds.X, y, contentBounds.Width, desired.Height));
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Handled)
        {
            return;
        }

        if (e.Button == MouseButton.Left && IsEffectivelyEnabled)
        {
            if (_pressCapture.BeginPress())
            {
                Activate();
            }

            e.Handled = true;
        }
    }

    private void Activate()
    {
        if (IsCheckable)
        {
            IsChecked = !IsChecked;
            CheckedChanged?.Invoke(IsChecked);
        }

        Click?.Invoke();
        InvokeCommand();
        ClickedCallback?.Invoke(Index);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (e.Button == MouseButton.Left && IsMouseCaptured)
        {
            _pressCapture.EndPress();

            e.Handled = true;
        }
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        _pressCapture.PointerEntered();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _pressCapture.PointerLeft();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if ((e.Key == Key.Space || e.Key == Key.Enter) && IsEffectivelyEnabled)
        {
            SetPressed(true);
            e.Handled = true;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);

        if ((e.Key == Key.Space || e.Key == Key.Enter) && IsPressed)
        {
            SetPressed(false);
            if (IsEffectivelyEnabled)
            {
                Activate();
            }
            e.Handled = true;
        }
    }

}
