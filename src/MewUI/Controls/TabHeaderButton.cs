using Aprillz.MewUI.Rendering;


namespace Aprillz.MewUI.Controls;

/// <summary>
/// Tab header presenter used by <see cref="TabControl"/> to render and interact with individual tab headers.
/// </summary>
public sealed partial class TabHeaderButton : ContentControl
{
    static TabHeaderButton() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<TabHeaderButton>(DefaultStyles.CreateTabHeaderButtonStyle);

    private static readonly MewPropertyKey<bool> IsSelectedPropertyKey =
        MewProperty<bool>.RegisterReadOnly<TabHeaderButton>(nameof(IsSelected), false,
            MewPropertyOptions.AffectsRender | MewPropertyOptions.AffectsVisualState,
            static (self, _, _) => self.OnIsSelectedChanged());

    /// <summary>Identifies <see cref="IsSelected"/>, for a style condition.</summary>
    public static readonly MewProperty<bool> IsSelectedProperty = IsSelectedPropertyKey.Property;

    private static readonly MewPropertyKey<TabPlacement> PlacementPropertyKey =
        MewProperty<TabPlacement>.RegisterReadOnly<TabHeaderButton>(nameof(Placement), TabPlacement.Top,
            MewPropertyOptions.AffectsRender);

    /// <summary>Identifies <see cref="Placement"/>, for a style condition.</summary>
    public static readonly MewProperty<TabPlacement> PlacementProperty = PlacementPropertyKey.Property;

    private void OnIsSelectedChanged() => RefreshVisualState();

    /// <summary>Gets the index of the tab this header stands for.</summary>
    public int Index { get; internal set; }

    /// <summary>Gets whether the tab this header stands for is the selected one.</summary>
    public bool IsSelected
    {
        get => GetValue(IsSelectedProperty);
        internal set => SetValue(IsSelectedPropertyKey, value);
    }

    /// <summary>Gets the side of the tab control the header row sits on.</summary>
    public TabPlacement Placement
    {
        get => GetValue(PlacementProperty);
        internal set => SetValue(PlacementPropertyKey, value);
    }

    /// <summary>
    /// Called when the header is clicked (tab selection request).
    /// Single-owner callback - no multicast, no cleanup needed.
    /// </summary>
    internal Action<int>? ClickedCallback { get; set; }

    private readonly PressCaptureHelper _pressCapture;

    internal TabHeaderButton()
    {
        _pressCapture = new PressCaptureHelper(this, SetPressed);
    }

    private void RefreshVisualState()
    {
        EnsureStyleResolved();
        InvalidateVisualState();
        InvalidateVisual();
    }

    internal void RefreshOwnerState()
    {
        RefreshVisualState();
    }

    /// <summary>The TabControl this header belongs to; the header sits in its header row, not directly under it.</summary>
    internal TabControl? OwnerTabControl => FindOwnerTabControl();

    private TabControl? FindOwnerTabControl()
    {
        for (Element? current = Parent; current != null; current = current.Parent)
        {
            if (current is TabControl tabControl)
            {
                return tabControl;
            }
        }

        return null;
    }

    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        if (FindOwnerTabControl() is TabControl tabControl && tabControl.IsFocusWithin)
            state = state with { Flags = state.Flags | VisualStateFlags.Focused };
        if (IsSelected)
            state = state with { Flags = state.Flags | VisualStateFlags.Selected };
        return state;
    }

    internal override void OnAccessKey() => ClickedCallback?.Invoke(Index);

    protected override void OnRender(IGraphicsContext context)
    {
        // A template owns the header's entire visuals; the placement-shaped chrome would double-render.
        if (IsTemplateApplied)
        {
            return;
        }

        var bg = GetValue(BackgroundProperty);
        var borderBrush = GetValue(BorderBrushProperty);
        double r = CornerRadius;
        double bt = BorderThickness;

        var (thickness, cornerRadius) = Placement switch
        {
            TabPlacement.Bottom => (
                new Thickness(bt, 0, bt, bt),
                new CornerRadius(0, 0, r, r)),
            TabPlacement.Left => (
                new Thickness(bt, bt, 0, bt),
                new CornerRadius(r, 0, 0, r)),
            TabPlacement.Right => (
                new Thickness(0, bt, bt, bt),
                new CornerRadius(0, r, r, 0)),
            _ => (
                new Thickness(bt, bt, bt, 0),
                new CornerRadius(r, r, 0, 0)),
        };

        DrawBackgroundAndBorder(context, GetSnappedBorderBounds(Bounds), bg, borderBrush,
            thickness, cornerRadius);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        base.ArrangeContent(bounds);

        if (IsTemplateApplied || Content == null)
        {
            return;
        }

        // Re-arrange what the base just placed, to keep the tab label vertically centered.
        var contentBounds = bounds.Deflate(Padding).Deflate(GetBorderVisualInset());
        var desired = Content.DesiredSize;
        if (desired.Height > 0 && contentBounds.Height > desired.Height + 0.5)
        {
            double y = contentBounds.Y + (contentBounds.Height - desired.Height) / 2;
            Content.Arrange(new Rect(contentBounds.X, y, contentBounds.Width, desired.Height));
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
                ClickedCallback?.Invoke(Index);
            }

            e.Handled = true;
        }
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

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsEffectivelyEnabled)
        {
            return;
        }

        if (e.Key is Key.Space or Key.Enter)
        {
            SetPressed(true);
            e.Handled = true;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Handled || !IsEffectivelyEnabled)
        {
            return;
        }

        if (e.Key is Key.Space or Key.Enter)
        {
            if (IsPressed)
            {
                SetPressed(false);
                ClickedCallback?.Invoke(Index);
            }

            e.Handled = true;
        }
    }
}
