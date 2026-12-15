namespace Aprillz.MewUI.Controls;

/// <summary>
/// A row of independent buttons joined into one rounded frame (tool bar cluster, split action): an items control
/// whose item template builds the button of each item. The default template builds a <see cref="Button"/> showing
/// the item's text; give an <see cref="ItemsControl.ItemTemplate"/> that builds a <see cref="Button"/> or a
/// <see cref="ToggleButton"/> to set its command, click handler or content. For a single mutually exclusive choice
/// use <see cref="SegmentedControl"/>.
/// </summary>
/// <remarks>
/// A button the template builds without a style name takes <see cref="ButtonStyleName"/> or
/// <see cref="ToggleButtonStyleName"/>, and <see cref="ItemsControl.ItemPadding"/> as its padding when that is set.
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

    /// <summary>Name of the style a button of the group wears unless it names its own.</summary>
    public static readonly string ButtonStyleName =
        FrameworkNamedStyles.RegisterName("button-group-button", DefaultStyles.CreateButtonGroupButtonStyle);

    /// <summary>Name of the style a toggle button of the group wears unless it names its own.</summary>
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

        if (container.Content is Button button)
        {
            button.StyleName ??= ButtonStyleName;
            if (ItemPadding is Thickness padding)
            {
                button.Padding = padding;
            }
        }
        else if (container.Content is ToggleButton toggle)
        {
            toggle.StyleName ??= ToggleButtonStyleName;
            if (ItemPadding is Thickness padding)
            {
                toggle.Padding = padding;
            }
        }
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
