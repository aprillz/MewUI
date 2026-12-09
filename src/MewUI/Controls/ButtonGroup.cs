namespace Aprillz.MewUI.Controls;

/// <summary>
/// A row of independent buttons joined into one rounded frame (tool bar cluster, split action): an items control
/// whose item template builds the button of each item. The default template builds a <see cref="Button"/> showing
/// the item's text; give an <see cref="ItemsControl.ItemTemplate"/> that builds a <see cref="Button"/> or a
/// <see cref="ToggleButton"/> to set its command, click handler or content. For a single mutually exclusive choice
/// use <see cref="SegmentedControl"/>.
/// </summary>
/// <remarks>
/// A button the template builds without a style name takes <see cref="BuiltInStyles.ButtonGroupButton"/> or
/// <see cref="BuiltInStyles.ButtonGroupToggleButton"/>, and <see cref="ItemsControl.ItemPadding"/> as its padding.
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

    private static readonly bool _buttonStyleRegistered =
        FrameworkNamedStyles.Register(BUTTON_STYLE_NAME, DefaultStyles.CreateButtonGroupButtonStyle);
    private static readonly bool _toggleButtonStyleRegistered =
        FrameworkNamedStyles.Register(TOGGLE_BUTTON_STYLE_NAME, DefaultStyles.CreateButtonGroupToggleButtonStyle);

    internal const string BUTTON_STYLE_NAME = "button-group-button";
    internal const string TOGGLE_BUTTON_STYLE_NAME = "button-group-toggle-button";

    private static readonly ItemsLayout _contentWidthRow =
        new PanelLayout { Template = new ItemsPanelTemplate(static () => new StackPanel { Orientation = Orientation.Horizontal }) };

    public ButtonGroup()
    {
        ItemPadding = new Thickness(12, 6);
        ApplyScrollModes(_presenter);
    }

    private protected override ItemsLayout DefaultItemsLayout => _contentWidthRow;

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
            button.StyleName ??= BUTTON_STYLE_NAME;
            button.Padding = ItemPadding;
        }
        else if (container.Content is ToggleButton toggle)
        {
            toggle.StyleName ??= TOGGLE_BUTTON_STYLE_NAME;
            toggle.Padding = ItemPadding;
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
