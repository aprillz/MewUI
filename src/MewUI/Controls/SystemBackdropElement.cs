namespace Aprillz.MewUI.Controls;

/// <summary>
/// Shows a platform material in its own box, cut to <see cref="CornerRadius"/>, and hosts a single child drawn over it.
/// The window shows the material only where such elements stand, and only while <see cref="Window.AllowsTransparency"/>
/// is set; where it cannot show it, <see cref="UIElement.BackdropFallbackBrush"/> fills the box instead.
/// </summary>
/// <remarks>
/// Content drawn before the element in the same place is cleared away. Inside a faded or cached part of the tree the
/// box is filled with the fallback brush, since the material lies behind the window and not behind that part.
/// </remarks>
public sealed class SystemBackdropElement : FrameworkElement, IVisualTreeHost, ILogicalTreeHost
{
    public static readonly MewProperty<SystemBackdrop> SystemBackdropProperty =
        MewProperty<SystemBackdrop>.Register<SystemBackdropElement>(nameof(SystemBackdrop), SystemBackdrop.None,
            MewPropertyOptions.AffectsRender,
            static (self, _, _) => self.OnSystemBackdropChanged());

    public static readonly MewProperty<CornerRadius> CornerRadiusProperty =
        MewProperty<CornerRadius>.Register<SystemBackdropElement>(nameof(CornerRadius), default,
            MewPropertyOptions.AffectsRender,
            static (self, _, _) => self.OwnerWindow?.RefreshElementBackdrop());

    public static readonly MewProperty<UIElement?> ChildProperty =
        MewProperty<UIElement?>.Register<SystemBackdropElement>(nameof(Child), null,
            MewPropertyOptions.AffectsLayout,
            static (self, oldValue, newValue) => self.ChangeLogicalChild(oldValue, newValue),
            validate: static (self, value) => self.ValidateLogicalChild(value, allowTransfer: true));

    // The window this element asked for the material, so a move to another window withdraws it from this one.
    private Window? _registeredWindow;
    private bool _countedAsHole;

    /// <summary>Gets or sets the material shown in the box; <see cref="SystemBackdrop.None"/> shows none.</summary>
    public SystemBackdrop SystemBackdrop
    {
        get => GetValue(SystemBackdropProperty);
        set => SetValue(SystemBackdropProperty, value);
    }

    /// <summary>Gets or sets the corners the box is cut to.</summary>
    public CornerRadius CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    /// <summary>Gets or sets the child element.</summary>
    public UIElement? Child
    {
        get => GetValue(ChildProperty);
        set => SetValue(ChildProperty, value);
    }

    private Window? OwnerWindow => FindVisualRoot() as Window;

    internal override CornerRadius BackdropCornerRadius => CornerRadius;

    internal override bool PunchesSystemBackdrop => SystemBackdrop.Kind != SystemMaterial.None;

    /// <summary>
    /// Whether clearing the box now lets the material show: the window shows one, and nothing between the element
    /// and the window draws into a surface of its own.
    /// </summary>
    internal bool ShowsMaterialThrough()
    {
        if (OwnerWindow is not Window window || window.ActualSystemBackdrop == SystemMaterial.None || IsRenderingToCache)
        {
            return false;
        }

        for (Element? current = this; current != null && current != window; current = current.Parent)
        {
            if (current is UIElement visual && (visual.Opacity < 1 || visual.HasBitmapCache))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether the element and every element above it are visible.</summary>
    internal bool IsShownInTree()
    {
        for (Element? current = this; current != null; current = current.Parent)
        {
            if (current is UIElement { IsVisible: false })
            {
                return false;
            }
        }

        return true;
    }

    private void OnSystemBackdropChanged()
    {
        UpdateHoleCount();
        OwnerWindow?.RefreshElementBackdrop();
        // A control above that fills its bounds opaquely decides from this whether to open a scope of its own.
        for (var current = Parent; current != null; current = current.Parent)
        {
            if (current is Control { FillsBoundsOpaquely: true } control)
            {
                control.InvalidateVisual();
            }
        }
    }

    private void UpdateHoleCount()
    {
        bool isHole = _registeredWindow != null && SystemBackdrop.Kind != SystemMaterial.None;
        if (isHole != _countedAsHole)
        {
            _countedAsHole = isHole;
            NoteSystemBackdropHole(isHole);
        }
    }

    protected override void OnLogicalChildTaken(Element child)
    {
        base.OnLogicalChildTaken(child);

        if (ReferenceEquals(Child, child))
        {
            Child = null;
        }
    }

    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);

        var window = newRoot as Window;
        if (ReferenceEquals(window, _registeredWindow))
        {
            return;
        }

        _registeredWindow?.RemoveSystemBackdropElement(this);
        _registeredWindow = window;
        _registeredWindow?.AddSystemBackdropElement(this);
        UpdateHoleCount();
    }

    protected override Size MeasureContent(Size availableSize)
    {
        if (Child == null)
        {
            return new Size(0, 0);
        }

        Child.Measure(availableSize);
        return Child.DesiredSize;
    }

    protected override void ArrangeContent(Rect bounds)
        => Child?.Arrange(bounds);

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
        => Child == null || visitor(Child);

    bool ILogicalTreeHost.VisitLogicalChildren(Func<Element, bool> visitor)
        => Child == null || visitor(Child);
}
