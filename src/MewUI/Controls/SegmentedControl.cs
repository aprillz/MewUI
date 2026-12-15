namespace Aprillz.MewUI.Controls;

/// <summary>
/// A strip of mutually exclusive segments: an items control that lays its items out in one row of equal widths and
/// selects one of them. Use it for a small fixed set of options (view-mode switches, filters) where a
/// <see cref="ComboBox"/> is too indirect and a <see cref="RadioButton"/> group too large. For independent
/// buttons joined into one frame use <see cref="ButtonGroup"/>.
/// </summary>
/// <remarks>
/// Each item sits in a <see cref="SegmentedItem"/>, whose style draws the selected and hovered background and the
/// divider. <see cref="ItemsControl.ItemsLayout"/> replaces the row with another panel.
/// </remarks>
public partial class SegmentedControl : SelectingItemsControl
{
    // Removes beforefieldinit so the registration below does not depend on some other static field being read.
    static SegmentedControl() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<SegmentedControl>(DefaultStyles.CreateSegmentedControlStyle);

    private static readonly ItemsLayout _equalWidthRow =
        new PanelLayout { Template = new ItemsPanelTemplate(static () => new UniformGrid { Rows = 1 }) };

    public SegmentedControl()
    {
        ApplyScrollModes(_presenter);
    }

    /// <summary>Gets the display text of the selected segment, or <see langword="null"/>.</summary>
    public string? SelectedText =>
        SelectedIndex >= 0 && SelectedIndex < ItemsSource.Count ? ItemsSource.GetText(SelectedIndex) : null;

    private protected override ItemsLayout DefaultItemsLayout => _equalWidthRow;

    private protected override void ApplyScrollModes(IItemsPresenter presenter)
    {
        // The strip takes the size of its segments and never scrolls.
        ScrollHost.HorizontalScroll = ScrollMode.Disabled;
        ScrollHost.VerticalScroll = ScrollMode.Disabled;
    }

    protected override ItemContainer CreateContainerForItem() => new SegmentedItem();

    protected override void PrepareContainerForItem(ItemContainer container, object? item, int index)
    {
        base.PrepareContainerForItem(container, item, index);

        if (container is SegmentedItem segment)
        {
            segment.CentersContent = true;
            segment.SetStripPlace(index, LayoutPanel);
        }
    }

    private protected override Thickness? ItemPaddingFor(ItemContainer container)
        => container is SegmentedItem ? ItemPadding : base.ItemPaddingFor(container);

    /// <summary>Returns false for a segment whose container is disabled.</summary>
    protected override bool CanSelect(int index)
        => !TryGetContainer(index, out var container) || container.IsEnabled;

    private protected override bool SelectsOn(MouseEventArgs e) => e.Button == MouseButton.Left;

    protected override void OnMewPropertyChanged(MewProperty property)
    {
        base.OnMewPropertyChanged(property);

        if (property.Id == SelectionModeProperty.Id && SelectionMode != ItemsSelectionMode.Single)
        {
            SelectionMode = ItemsSelectionMode.Single;
            throw new NotSupportedException("A segmented control selects one segment.");
        }
    }

    private protected override IDataTemplate CreateDefaultItemTemplate()
        => new DelegateTemplate<object?>(
            build: _ => new TextBlock
            {
                IsHitTestVisible = false,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            },
            bind: (view, _, index, _) =>
                DefaultItemTemplates.SyncTextAndFont((TextBlock)view, ItemsSource.GetText(index), this));
}
