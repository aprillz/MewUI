namespace Aprillz.MewUI.Controls;

/// <summary>
/// A row of independent buttons joined into one rounded frame (tool bar cluster, split action): an items control
/// whose item template builds the button of each item. The default template builds a <see cref="Button"/> showing
/// the item's text; give an <see cref="ItemsControl.ItemTemplate"/> that builds a <see cref="Button"/> or a
/// <see cref="ToggleButton"/> to set its command, click handler or content. For a single mutually exclusive choice
/// use <see cref="SegmentedControl"/>.
/// </summary>
/// <remarks>
/// A button the template builds takes the style of a group button under its own style, and over that style
/// <see cref="ItemsControl.ItemPadding"/> as its padding when that is set: a style the button selects still states
/// what it wants. An application gives the buttons of every group its own style by defining
/// <see cref="ButtonStyleName"/> or <see cref="ToggleButtonStyleName"/> in a style sheet.
/// Each button is its own Tab stop. The items sit in <see cref="SegmentedItem"/> containers, which draw the dividers.
/// </remarks>
public sealed partial class ButtonGroup : ItemsControl
{
    static ButtonGroup()
    {
        // The buttons take the focus, one Tab stop each.
        FocusableProperty.OverrideDefaultValue<ButtonGroup>(false);
    }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ButtonGroup>(DefaultStyles.CreateButtonGroupStyle);

    /// <summary>Name of the style of a button of the group: a style the application defines under it replaces the framework's for a button that names no style.</summary>
    public static readonly string ButtonStyleName =
        FrameworkNamedStyles.RegisterName("button-group-button", DefaultStyles.CreateButtonGroupButtonStyle);

    /// <summary>Name of the style of a toggle button of the group: a style the application defines under it replaces the framework's for a toggle button that names no style.</summary>
    public static readonly string ToggleButtonStyleName =
        FrameworkNamedStyles.RegisterName("button-group-toggle-button", DefaultStyles.CreateButtonGroupToggleButtonStyle);

    private static readonly ItemsLayout _contentWidthRow =
        new PanelLayout { Template = new ItemsPanelTemplate(static () => new StackPanel { Orientation = Orientation.Horizontal }) };

    public ButtonGroup()
    {
        ApplyScrollModes(_presenter);
    }

    private protected override ItemsLayout DefaultItemsLayout => _contentWidthRow;

    // The button carries the padding, so the segment around it takes none.
    private protected override Thickness? ItemPaddingFor(ItemContainer container)
        => container is SegmentedItem ? Thickness.Zero : base.ItemPaddingFor(container);

    private protected override void ApplyScrollModes(IItemsPresenter presenter)
    {
        // The strip takes the size of its buttons and never scrolls.
        ScrollHost.HorizontalScroll = ScrollMode.Disabled;
        ScrollHost.VerticalScroll = ScrollMode.Disabled;
    }

    protected override ItemContainer CreateContainerForItem() => new SegmentedItem();

    protected override void PrepareContainerForItem(ItemContainer container, object? item, int index)
    {
        base.PrepareContainerForItem(container, item, index);

        if (container is SegmentedItem segment)
        {
            segment.SetStripPlace(index, LayoutPanel);
        }

        // The button shows its own states, so the container shows none of a row.
        container.ShowsRowState = false;

        if (container.Content is Button or ToggleButton)
        {
            ((FrameworkElement)container.Content).StyleSource = this;
        }
    }

    protected override void ClearContainerForItem(ItemContainer container, object? item)
    {
        // A button that leaves the group takes its own style back.
        if (container.Content is FrameworkElement content && ReferenceEquals(content.StyleSource, this))
        {
            content.StyleSource = null;
        }

        base.ClearContainerForItem(container, item);
    }

    // The style of a group button, as the default style it is: apart from the style of the same name, which a
    // button selects.
    private static Style? _buttonDefaultStyle;
    private static Style? _toggleButtonDefaultStyle;

    private readonly ItemStyleCache _buttonStyles = new();
    private readonly ItemStyleCache _toggleButtonStyles = new();

    private protected override string? GetItemContentStyleName(FrameworkElement element)
        => element is Button ? ButtonStyleName : element is ToggleButton ? ToggleButtonStyleName : null;

    private protected override Style? GetItemContentDefaultStyle(FrameworkElement element, DefaultStyleLayers layers)
    {
        bool isToggle = element is ToggleButton;
        Style? basedOn = layers switch
        {
            DefaultStyleLayers.Full => isToggle
                ? DefaultStyles.OwnerDefaultStyle(ref _toggleButtonDefaultStyle, DefaultStyles.CreateButtonGroupToggleButtonStyle, element.GetType())
                : DefaultStyles.OwnerDefaultStyle(ref _buttonDefaultStyle, DefaultStyles.CreateButtonGroupButtonStyle, element.GetType()),
            DefaultStyleLayers.WithoutOwnerStyle => DefaultStyles.GetStyleForTypeChain(element.GetType()),
            _ => null,
        };

        // The padding of the items goes over the group style, so it stays when a style replaces the group style.
        return (isToggle ? _toggleButtonStyles : _buttonStyles).Get(element.GetType(), layers, basedOn, ItemPadding, radius: null);
    }

    private protected override void ClearItemContentStyles()
    {
        _buttonStyles.Clear();
        _toggleButtonStyles.Clear();
    }

    private protected override IDataTemplate CreateDefaultItemTemplate()
        => new DelegateTemplate<object?>(
            build: _ => new Button
            {
                Content = new TextBlock
                {
                    IsHitTestVisible = false,
                    TextWrapping = TextWrapping.NoWrap,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            },
            bind: (view, _, index, _) =>
                DefaultItemTemplates.SyncTextAndFont((TextBlock)((Button)view).Content!, ItemsSource.GetText(index), this));
}
