using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Single-selection vertical list for navigation panes. Rows are typed via <see cref="KindSelector"/>
/// (<see cref="NavigationItemKind"/>); headers and separators are skipped by selection, hover, and keyboard.
/// </summary>
public partial class NavigationList : SelectingItemsControl
{
    static NavigationList() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<NavigationList>(DefaultStyles.CreateNavigationListStyle);

    private Func<object?, NavigationItemKind>? _kindSelector;

    public NavigationList()
    {
        // Nav rows never scroll horizontally.
        ScrollHost.HorizontalScroll = ScrollMode.Disabled;
        // Overlay auto-hiding scroll bar so the narrow rail shows clean centered icons at rest.
        ScrollHost.AutoHideScrollBars = true;
    }

    /// <summary>
    /// Gets or sets the per-item kind selector; null makes every row a selectable
    /// <see cref="NavigationItemKind.Item"/>.
    /// </summary>
    public Func<object?, NavigationItemKind>? KindSelector
    {
        get => _kindSelector;
        set
        {
            _kindSelector = value;
            if (SelectedIndex >= 0 && KindAt(SelectedIndex) != NavigationItemKind.Item)
            {
                CommitTargetValue(SelectedIndexProperty, -1);
            }
            InvalidateItemBindings();
            InvalidateVisual();
        }
    }

    /// <summary>
    /// Occurs when a selectable row is activated by click or Enter, before a click selects it; a handler that
    /// sets <see cref="ItemInvokedEventArgs.Handled"/> keeps the selection as it is.
    /// </summary>
    public event Action<ItemInvokedEventArgs>? ItemInvoked;

    /// <summary>Fully clears the container pool and rebuilds all rows (e.g. after a template-affecting change).</summary>
    public void RefreshItems()
    {
        InvalidateItemBindings();
        // Rebinding can change row sizes; force a re-arrange so the presenter rebuilds its arranged-item
        // list instead of rendering the previous mode's positions (what a manual scroll would otherwise fix).
        InvalidateArrange();
    }

    private NavigationItemKind KindAt(int index)
    {
        if (_kindSelector == null || index < 0 || index >= ItemsSource.Count)
        {
            return NavigationItemKind.Item;
        }
        return _kindSelector(ItemsSource.GetItem(index));
    }

    private protected override bool KeepsSelectedIndex => false;

    protected override bool CanSelect(int index) => KindAt(index) == NavigationItemKind.Item;

    private protected override bool ShowsHover(int index) => KindAt(index) == NavigationItemKind.Item;

    private protected override bool SelectsOn(MouseEventArgs e) => e.Button == MouseButton.Left;

    private protected override ItemsLayout DefaultItemsLayout => new StackLayout();

    private protected override void ApplyScrollModes(IItemsPresenter presenter)
    {
    }

    protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        base.OnThemeChanged(oldTheme, newTheme);
        InvalidateItemBindings();
    }

    private protected override Size MeasureItems(Size availableSize, double borderInset)
    {
        // Publish the binding generation before measuring so SyncContainers rebinds realized rows this pass,
        // not one layout late. A mode switch that only bumps the generation must take effect immediately.
        _presenter.ItemBindingGeneration = ItemBindingGeneration;
        _presenter.ItemHeightHint = RowHeight;
        _presenter.ExtentWidth = double.IsPositiveInfinity(availableSize.Width)
            ? 0
            : Math.Max(0, availableSize.Width - Padding.HorizontalThickness - borderInset * 2);

        ScrollHost.Measure(new Size(
            double.IsPositiveInfinity(availableSize.Width) ? double.PositiveInfinity : Math.Max(0, availableSize.Width - borderInset * 2),
            double.IsPositiveInfinity(availableSize.Height) ? double.PositiveInfinity : Math.Max(0, availableSize.Height - borderInset * 2)));

        double height = _presenter.PreferredViewportHeight;
        if (height <= 0)
        {
            height = ItemsSource.Count * RowHeight;
        }

        double width = double.IsPositiveInfinity(availableSize.Width)
            ? ScrollHost.DesiredSize.Width
            : Math.Max(0, availableSize.Width - borderInset * 2);

        return new Size(
            Math.Max(0, width + borderInset * 2),
            Math.Max(0, height + Padding.VerticalThickness + borderInset * 2));
    }

    private protected override void PrepareRowState(ItemContainer container, int index)
    {
        base.PrepareRowState(container, index);

        // Selection and hover show on selectable items only; headers and separators stay flat, at their own height.
        bool isItem = KindAt(index) == NavigationItemKind.Item;
        container.ShowsRowState = isItem;
        if (container.GetType() == typeof(ItemContainer))
        {
            container.StyleName = isItem ? ItemContainerStyleName ?? ItemStyleName : null;
        }
    }

    /// <summary>Name of the style a selectable row wears unless <see cref="ScrollableItemsBase.ItemContainerStyleName"/> names another.</summary>
    public static readonly string ItemStyleName = RegisterItemStyle("navigation-list-item", static theme => RowsLayout.DefaultListRowHeight(theme), statesCornerRadius: false);

    /// <summary>Registers the style of a selectable row with the least height it takes.</summary>
    /// <remarks>
    /// The list's own style leaves the corner radius to the list, which gives its rows the one that fits its border.
    /// A style another control names for the rows states the radius itself.
    /// </remarks>
    internal static string RegisterItemStyle(string name, Func<Theme, double> minHeight, bool statesCornerRadius)
    {
        FrameworkNamedStyles.Register(name, () => statesCornerRadius
            ? ItemContainer.CreateRowStyle(
                ItemContainer.HOVER_ACCENT_SHARE,
                Setter.Create(MinHeightProperty, minHeight),
                Setter.Create(CornerRadiusProperty, static theme => theme.Metrics.ControlCornerRadius))
            : ItemContainer.CreateRowStyle(
                ItemContainer.HOVER_ACCENT_SHARE,
                Setter.Create(MinHeightProperty, minHeight)));
        return name;
    }

    private protected override void SelectFromInput(int index, ModifierKeys modifiers) => InvokeItem(index);

    private protected override void OnItemActivated(int index) => ItemInvoked?.Invoke(new ItemInvokedEventArgs(SelectedItem));

    private void InvokeItem(int index)
    {
        var args = new ItemInvokedEventArgs(ItemsSource.GetItem(index));
        ItemInvoked?.Invoke(args);
        if (!args.Handled)
        {
            CommitTargetValue(SelectedIndexProperty, index);
        }

        InvalidateVisual();
    }

    private protected override bool TryGetNavigationTarget(Key key, int current, int count, out int target)
    {
        if (LayoutPanel != null)
        {
            return base.TryGetNavigationTarget(key, current, count, out target);
        }

        int step;
        switch (key)
        {
            case Key.Up:
                target = current;
                step = -1;
                break;
            case Key.Down:
                target = current;
                step = 1;
                break;
            case Key.Home:
                target = -1;
                step = 1;
                break;
            case Key.End:
                target = count;
                step = -1;
                break;
            default:
                target = current;
                return false;
        }

        // Headers and separators are passed over; with no row left in that direction the selection stays.
        do
        {
            target += step;
        }
        while (target >= 0 && target < count && KindAt(target) != NavigationItemKind.Item);

        if (target < 0 || target >= count)
        {
            target = current;
        }

        return true;
    }

    private protected override IDataTemplate CreateDefaultItemTemplate()
        => new DelegateTemplate<object?>(
            build: _ => new TextBlock { IsHitTestVisible = false, TextWrapping = TextWrapping.NoWrap },
            bind: (view, _, index, _) =>
            {
                var tb = (TextBlock)view;
                DefaultItemTemplates.SyncTextAndFont(tb, ItemsSource.GetText(index), this);
            });
}

/// <summary>
/// Role of a <see cref="NavigationList"/> row. Only <see cref="Item"/> is selectable; headers and
/// separators are skipped by selection, hover, and keyboard navigation.
/// </summary>
public enum NavigationItemKind
{
    /// <summary>Selectable navigation entry.</summary>
    Item,

    /// <summary>Non-interactive section header.</summary>
    Header,

    /// <summary>Non-interactive divider.</summary>
    Separator,
}

/// <summary>Arguments of <see cref="NavigationList.ItemInvoked"/>.</summary>
public sealed class ItemInvokedEventArgs
{
    public ItemInvokedEventArgs(object? item)
    {
        Item = item;
    }

    /// <summary>Gets the item that was activated.</summary>
    public object? Item { get; }

    /// <summary>
    /// Gets or sets whether a handler performed the activation itself, so the list leaves its
    /// selection unchanged.
    /// </summary>
    /// <remarks>
    /// A row activated with Enter is already selected, and the flag changes nothing there.
    /// </remarks>
    public bool Handled { get; set; }
}
