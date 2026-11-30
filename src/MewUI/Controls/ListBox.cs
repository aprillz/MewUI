using Aprillz.MewUI.Input;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A scrollable list control with item selection.
/// </summary>
public partial class ListBox : SelectingItemsControl, IVirtualizedTabNavigationHost
{
    static ListBox() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ListBox>(DefaultStyles.CreateListBoxStyle);

    public static readonly MewProperty<bool> ZebraStripingProperty =
        MewProperty<bool>.Register<ListBox>(nameof(ZebraStriping), true, MewPropertyOptions.AffectsRender);

    /// <summary>Gets or sets whether alternating items use a second background color (zebra striping).</summary>
    public bool ZebraStriping
    {
        get => GetValue(ZebraStripingProperty);
        set => SetValue(ZebraStripingProperty, value);
    }

    /// <summary>Visits the containers currently realized, with their item index.</summary>
    internal void VisitRealizedContainers(Action<int, FrameworkElement> visitor) => _presenter.VisitRealized(visitor);

    /// <summary>
    /// Gets the currently selected item text.
    /// </summary>
    public string? SelectedText => SelectedIndex >= 0 && SelectedIndex < ItemsSource.Count ? ItemsSource.GetText(SelectedIndex) : null;

    // Internal commit signal for the ComboBox popup ("user picked a row, close"); not a public
    // feature. The public item-invoke concept lives on NavigationList.ItemInvoked.
    internal event Action<int>? ItemActivated;

    /// <summary>
    /// The item's rectangle in this control's coordinate space, spanning the item's full width.
    /// False when the index is out of range or the list cannot say where the item sits, which a
    /// variable-height list answers for an item it has not measured yet. The rectangle can fall
    /// outside the viewport; intersect it with <see cref="Element.Bounds"/> for the visible part.
    /// </summary>
    public bool TryGetItemBounds(int index, out Rect bounds)
        => TryMapItemIndexToBounds(index, _presenter, out bounds);

    /// <summary>
    /// Gets or sets the horizontal scroll mode, Auto by default, so items wider than the viewport
    /// scroll horizontally.
    /// </summary>
    public ScrollMode HorizontalScroll
    {
        get => GetValue(HorizontalScrollProperty);
        set => SetValue(HorizontalScrollProperty, value);
    }

    public static readonly MewProperty<ScrollMode> HorizontalScrollProperty =
        MewProperty<ScrollMode>.Register<ListBox>(nameof(HorizontalScroll), ScrollMode.Auto, MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.OnHorizontalScrollChanged());

    private void OnHorizontalScrollChanged()
    {
        // Disabled lays items out at the viewport width so Ellipsis trimming can engage;
        // scrollable modes lay out at the natural extent width instead.
        if (_presenter != null)
        {
            _presenter.UseHorizontalExtentForLayout = HorizontalScroll != ScrollMode.Disabled;
        }
    }

    /// <summary>
    /// Initializes a new instance of the ListBox class.
    /// </summary>
    public ListBox()
    {
        // Same policy as TreeView: items wider than the viewport scroll horizontally
        // (the presenter reports its natural width as the scroll extent).
        ScrollHost.SetBinding(ScrollViewer.HorizontalScrollProperty, this, HorizontalScrollProperty);

        _tabFocusHelper = new PendingTabFocusHelper(
            getWindow: () => FindVisualRoot() as Window,
            getContainer: idx =>
            {
                FrameworkElement? container = null;
                _presenter.VisitRealized((i, el) => { if (i == idx) container = el; });
                return container;
            });
    }

    private protected override void ApplyScrollModes(IItemsPresenter presenter) => ScrollHost.VerticalScroll = ScrollMode.Auto;

    private protected override void InitializePresenter(IItemsPresenter presenter)
    {
        base.InitializePresenter(presenter);
        presenter.UseHorizontalExtentForLayout = HorizontalScroll != ScrollMode.Disabled;
    }

    private protected override void OnItemActivated(int index) => ItemActivated?.Invoke(index);

    protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        base.OnThemeChanged(oldTheme, newTheme);

        InvalidateItemBindings();
    }

    private protected override Size MeasureItems(Size availableSize, double borderInset)
    {
        var dpi = GetDpi();
        double widthLimit = double.IsPositiveInfinity(availableSize.Width)
            ? double.PositiveInfinity
            : Math.Max(0, availableSize.Width - Padding.HorizontalThickness - borderInset * 2);

        double maxWidth;
        int count = ItemsSource.Count;

        // Desired width is the natural item width regardless of alignment: stretch is an arrange
        // concern, and echoing the constraint made fit-content sizing impossible.
        {
            var factory = GetGraphicsFactory();
            var style = GetTextRunStyle();

            maxWidth = 0;
            if (count > 4096)
            {
                double itemHeightEstimate = RowHeight;
                double viewportEstimate = double.IsPositiveInfinity(availableSize.Height)
                    ? Math.Min(count * itemHeightEstimate, itemHeightEstimate * 12)
                    : Math.Max(0, availableSize.Height - Padding.VerticalThickness - borderInset * 2);

                int visibleEstimate = itemHeightEstimate <= 0 ? count : (int)Math.Ceiling(viewportEstimate / itemHeightEstimate) + 1;
                int sampleCount = Math.Clamp(visibleEstimate, 32, 256);
                sampleCount = Math.Min(sampleCount, count);
                double itemPadW = ItemPadding.HorizontalThickness;

                for (int i = 0; i < sampleCount; i++)
                {
                    var item = ItemsSource.GetText(i);
                    if (string.IsNullOrEmpty(item))
                    {
                        continue;
                    }

                    maxWidth = Math.Max(maxWidth, TextLayoutOperations.Measure(factory, item, dpi, in style, letterSpacing: LetterSpacing).Width + itemPadW);
                    if (maxWidth >= widthLimit)
                    {
                        // Stop measuring, but keep the uncapped width: the scroll extent must stay
                        // natural (desired is clamped separately) so wide items can h-scroll.
                        break;
                    }
                }

                if (SelectedIndex >= sampleCount && SelectedIndex < count && maxWidth < widthLimit)
                {
                    var item = ItemsSource.GetText(SelectedIndex);
                    if (!string.IsNullOrEmpty(item))
                    {
                        maxWidth = Math.Max(maxWidth, TextLayoutOperations.Measure(factory, item, dpi, in style, letterSpacing: LetterSpacing).Width + itemPadW);
                    }
                }
            }
            else
            {
                double itemPadW = ItemPadding.HorizontalThickness;
                for (int i = 0; i < count; i++)
                {
                    var item = ItemsSource.GetText(i);
                    if (string.IsNullOrEmpty(item))
                    {
                        continue;
                    }

                    maxWidth = Math.Max(maxWidth, TextLayoutOperations.Measure(factory, item, dpi, in style, letterSpacing: LetterSpacing).Width + itemPadW);
                    if (maxWidth >= widthLimit)
                    {
                        // Stop measuring, but keep the uncapped width: the scroll extent must stay
                        // natural (desired is clamped separately) so wide items can h-scroll.
                        break;
                    }
                }
            }
        }

        double itemHeight = RowHeight;

        _presenter.ItemHeightHint = itemHeight;
        _presenter.ExtentWidth = maxWidth;

        ScrollHost.Measure(new Size(
            double.IsPositiveInfinity(availableSize.Width) ? double.PositiveInfinity : Math.Max(0, availableSize.Width - borderInset * 2),
            double.IsPositiveInfinity(availableSize.Height) ? double.PositiveInfinity : Math.Max(0, availableSize.Height - borderInset * 2)));

        double height = _presenter.PreferredViewportHeight;
        if (height <= 0)
            height = count * itemHeight;

        return new Size(
            Math.Max(0, Math.Min(maxWidth, widthLimit) + Padding.HorizontalThickness + borderInset * 2),
            Math.Max(0, height + Padding.VerticalThickness + borderInset * 2));
    }

    /// <summary>
    /// The height the items take at a viewport width, for a caller that sizes the list to them. Counting stops once it
    /// reaches <paramref name="limit"/>.
    /// </summary>
    internal double MeasureItemsHeight(double viewportWidth, double limit)
    {
        _presenter.ItemHeightHint = RowHeight;
        _presenter.ItemBindingGeneration = ItemBindingGeneration;
        return _presenter.MeasureItemsHeight(viewportWidth, limit);
    }

    private protected override void PrepareRowState(ItemContainer container, int index)
    {
        base.PrepareRowState(container, index);
        var theme = Theme;
        container.SetAlternate(
            ZebraStriping && (index & 1) == 1,
            theme.Palette.ControlBackground.Lerp(theme.Palette.ButtonFace, theme.IsDark ? 0.45 : 0.33));
    }

    private protected override IDataTemplate CreateDefaultItemTemplate()
        => new DelegateTemplate<object?>(
            build: _ =>
                new TextBlock
                {
                    IsHitTestVisible = false,
                    TextWrapping = TextWrapping.NoWrap,
                    // Engages only when items are laid out at the viewport width
                    // (HorizontalScroll = Disabled); scrollable modes get the full extent width.
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            bind: (view, _, index, _) =>
            {
                var tb = (TextBlock)view;

                DefaultItemTemplates.SyncTextAndFont(tb, ItemsSource.GetText(index), this);

                var enabled = IsEffectivelyEnabled;
                if (tb.IsEnabled != enabled)
                {
                    tb.IsEnabled = enabled;
                }
            });

    bool IVirtualizedTabNavigationHost.TryMoveFocusFromDescendant(UIElement focusedElement, bool moveForward)
    {
        if (!IsEffectivelyEnabled || ItemsSource.Count == 0)
        {
            return false;
        }

        if (!TryFindRealizedIndex(_presenter, focusedElement, out int found, out var foundContainer))
        {
            return false;
        }

        var edge = moveForward
            ? FocusManager.FindLastFocusable(foundContainer)
            : FocusManager.FindFirstFocusable(foundContainer);
        if (edge != null && !ReferenceEquals(edge, focusedElement))
        {
            return false;
        }

        int target = moveForward ? found + 1 : found - 1;
        if (target < 0 || target >= ItemsSource.Count)
        {
            return false;
        }

        CommitTargetValue(SelectedIndexProperty, target);
        ScrollIntoView(target);
        _tabFocusHelper.Schedule(target, moveForward);
        return true;
    }
}
