using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// The element an items control places around one item's templated content, so an application can
/// attach behavior to the whole item rather than to the template it wrote.
/// </summary>
/// <remarks>
/// An items control places one around every realized item, and the container draws that item's
/// background over its row. Which background follows from its visual state through the triggers of
/// its style, as for any control: selected, or under the pointer when its owner shows a row hover. The
/// container is recycled across items, so the properties listed in <see cref="ResetForItem"/> are
/// returned to their defaults before each prepare. It also supplies <see cref="Item"/> as the
/// operand of commands invoked from within it, so a typed handler registered on an ancestor
/// receives the item a context menu or shortcut acted on.
/// </remarks>
public partial class ItemContainer : ContentControl, ICommandArgumentSource
{
    // Removes beforefieldinit so the registration below does not depend on some other static field
    // being read: trimming drops the initializer of a field nothing reads.
    static ItemContainer() { }

    private IItemStyleSource? _styleSource;

    /// <summary>The control whose settings for its items lie under the style of this container.</summary>
    internal IItemStyleSource? StyleSource
    {
        get => _styleSource;
        set
        {
            if (!ReferenceEquals(_styleSource, value))
            {
                _styleSource = value;
                ResolveAndApplyStyle();
            }
        }
    }

    private protected override Style? ResolveDefaultStyle(bool overridden)
        => _styleSource?.GetItemDefaultStyle(this, overridden) ?? base.ResolveDefaultStyle(overridden);

    // The style stands in for the Control base style, whose themed border thickness would otherwise inset the
    // content by a pixel on every side. The padding is the item's own: a control gives its items one only when
    // its ItemPadding is set.
    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<ItemContainer>(static () => CreateRowStyle(HOVER_ACCENT_SHARE,
            Setter.Create(PaddingProperty, theme => theme.Metrics.ItemPadding)));

    internal const double HOVER_ACCENT_SHARE = 0.15;

    // Created on the first hook run: a container nobody hooks records nothing.
    private HookLocalWrites? _hookWrites;

    /// <summary>The style of a row: a hover tint of the given strength, and the selection over it.</summary>
    internal static Style CreateRowStyle(double hoverAccentShare, params SetterBase[] setters)
        => new(typeof(ItemContainer))
        {
            Setters = setters,
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters = [Setter.Create(BackgroundProperty, theme => theme.Palette.ControlBackground.Lerp(theme.Palette.Accent, hoverAccentShare))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Selected,
                    Setters = [Setter.Create(BackgroundProperty, theme => theme.Palette.SelectionBackground)],
                },
                // A disabled list keeps the disabled text it hands down, selected row included.
                new StateTrigger
                {
                    Match = VisualStateFlags.Selected | VisualStateFlags.Enabled,
                    Setters = [Setter.Create(ForegroundProperty, theme => theme.Palette.SelectionText)],
                },
            ],
        };

    private static readonly MewPropertyKey<int> IndexPropertyKey =
        MewProperty<int>.RegisterReadOnly<ItemContainer>(nameof(Index), -1);

    /// <summary>The index of the item this container currently holds, or -1 when it holds none.</summary>
    public static readonly MewProperty<int> IndexProperty = IndexPropertyKey.Property;

    /// <summary>Whether the item this container holds is selected.</summary>
    public static readonly MewProperty<bool> IsSelectedProperty =
        MewProperty<bool>.Register<ItemContainer>(nameof(IsSelected), false,
            MewPropertyOptions.AffectsRender | MewPropertyOptions.AffectsVisualState,
            static (self, _, newValue) => self.OnIsSelectedChanged(newValue));

    private static readonly MewPropertyKey<object?> ItemPropertyKey =
        MewProperty<object?>.RegisterReadOnly<ItemContainer>(nameof(Item), null);

    /// <summary>The item this container currently holds.</summary>
    public static readonly MewProperty<object?> ItemProperty = ItemPropertyKey.Property;

    /// <summary>
    /// Gets the index of the item this container currently holds, or -1 when it holds none.
    /// </summary>
    public int Index => GetValue(IndexProperty);

    /// <summary>
    /// Gets the item this container currently holds, or null when it holds none.
    /// </summary>
    public object? Item => GetValue(ItemProperty);

    object? ICommandArgumentSource.CommandArgument => Item;

    /// <summary>
    /// Gets or sets whether the item this container holds is selected. A change goes to the selection of the owner,
    /// which brings the value back when it cannot take it.
    /// </summary>
    public bool IsSelected
    {
        get => GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    // The owner writing its own selection, or the container leaving an item, is not a request to select.
    private bool _ownerWritesSelection;

    private void OnIsSelectedChanged(bool isSelected)
    {
        if (_ownerWritesSelection)
        {
            return;
        }

        for (var current = Parent; current != null; current = current.Parent)
        {
            if (current is ScrollableItemsBase items)
            {
                items.OnContainerSelectionRequested(this, isSelected);
                SetIsSelected(Index >= 0 && items.IsItemSelectedInternal(Index));
                return;
            }

            if (current is TreeView tree)
            {
                tree.OnContainerSelectionRequested(this, isSelected);
                return;
            }
        }
    }

    internal void SetIndex(int index) => SetValue(IndexPropertyKey, index);

    internal void SetIsSelected(bool isSelected)
    {
        if (IsSelected != isSelected)
        {
            bool wasWriting = _ownerWritesSelection;
            _ownerWritesSelection = true;
            try
            {
                CommitTargetValue(IsSelectedProperty, isSelected);
            }
            finally
            {
                _ownerWritesSelection = wasWriting;
            }
        }
    }

    private bool _isHovered;
    private bool _showsRowState = true;
    private bool _isAlternate;
    private Color _alternateBackground;

    /// <summary>Whether the owner shows this row as the one under the pointer.</summary>
    internal bool IsHovered => _isHovered;

    internal void SetIsHovered(bool isHovered)
    {
        if (_isHovered != isHovered)
        {
            _isHovered = isHovered;
            InvalidateVisualState();
        }
    }

    /// <summary>False for a row its owner keeps flat whatever happens to it: a header, a separator, a list without a row hover.</summary>
    internal bool ShowsRowState
    {
        get => _showsRowState;
        set
        {
            if (_showsRowState != value)
            {
                _showsRowState = value;
                InvalidateVisualState();
            }
        }
    }

    /// <summary>Whether this row is striped. The visual states have none for it, so the stripe is the owner's colour.</summary>
    internal bool IsAlternate => _isAlternate;

    internal void SetAlternate(bool isAlternate, Color background)
    {
        if (_isAlternate != isAlternate || _alternateBackground != background)
        {
            _isAlternate = isAlternate;
            _alternateBackground = background;
            InvalidateVisual();
        }
    }

    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();

        // The owner decides which row is under the pointer: it may show no row hover at all, and during a
        // keyboard move or a touch scroll the pointer is over a row the owner does not mean.
        var flags = state.Flags & ~VisualStateFlags.Hot;
        if (_isHovered && _showsRowState)
        {
            flags |= VisualStateFlags.Hot;
        }

        if (IsSelected && _showsRowState)
        {
            flags |= VisualStateFlags.Selected;
        }

        return state with { Flags = flags };
    }

    internal void SetItem(object? item) => SetValue(ItemPropertyKey, item);

    protected override void OnRender(IGraphicsContext context)
    {
        // A template owns the container's entire visuals; the row chrome would double-render.
        if (IsTemplateApplied)
        {
            return;
        }

        var row = Bounds;
        var background = Background;
        if (background.A == 0 && _isAlternate)
        {
            // A stripe runs the width of the list, square, under whatever the states put over it.
            context.FillRectangle(row, _alternateBackground);
        }

        DrawBackgroundAndBorder(context, row, background, BorderBrush, BorderThickness, CornerRadius);
    }

    /// <summary>Starts recording what an app prepare hook writes. Pair with <see cref="EndHook"/>.</summary>
    internal void BeginHook() => (_hookWrites ??= new()).BeginHook(this);

    /// <summary>Records what the hook wrote, for <see cref="ResetForItem"/> to put back.</summary>
    internal void EndHook() => _hookWrites!.EndHook(this);

    /// <summary>
    /// Puts back what the previous item's prepare hook wrote, so a recycled container does not carry
    /// that item's state. Bindings survive: the template context clears those.
    /// </summary>
    internal void ResetForItem()
    {
        _ownerWritesSelection = true;
        _hookWrites?.Restore(this);
        _ownerWritesSelection = false;
        SetIsHovered(false);
        SetAlternate(false, default);
        ShowsRowState = true;
    }
}
