namespace Aprillz.MewUI.Controls;

/// <summary>How an items control lays its items out. A value: two layouts of the same kind and numbers are equal.</summary>
public abstract record ItemsLayout
{
    private protected ItemsLayout()
    {
    }

    /// <summary>Rejects a layout whose required values were left out.</summary>
    internal virtual void Validate()
    {
    }

    internal abstract IItemsPresenter CreatePresenter();

    /// <summary>Brings a presenter to this layout; false when the layout needs another presenter.</summary>
    internal abstract bool TryApply(IItemsPresenter presenter);

    private protected static double RequirePositive(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(name, value, "The size of an item must be finite and greater than zero.");
        }

        return value;
    }
}

/// <summary>One item per row from top to bottom, realizing only the rows in view.</summary>
public sealed record RowsLayout : ItemsLayout
{
    /// <summary>Gets the height of every row in DIPs; NaN (the default) gives each row the height of its content.</summary>
    public double ItemHeight
    {
        get;
        init => field = double.IsNaN(value) ? value : RequirePositive(value, nameof(ItemHeight));
    } = double.NaN;

    /// <summary>Gets the edge of the viewport the rows rest against and follow.</summary>
    public ItemsAnchor Anchor { get; init; }

    internal override IItemsPresenter CreatePresenter()
    {
        IItemsPresenter presenter = double.IsNaN(ItemHeight) ? new VariableHeightItemsPresenter() : new FixedHeightItemsPresenter();
        TryApply(presenter);
        return presenter;
    }

    internal override bool TryApply(IItemsPresenter presenter)
    {
        if (double.IsNaN(ItemHeight) ? presenter is not VariableHeightItemsPresenter : presenter is not FixedHeightItemsPresenter)
        {
            return false;
        }

        presenter.Anchor = Anchor;
        if (presenter is FixedHeightItemsPresenter rows)
        {
            rows.ItemHeight = ItemHeight;
        }

        return true;
    }

    /// <summary>The row height of a layout, or the default where the layout gives none.</summary>
    internal static double HeightOf(ItemsLayout? layout, double defaultHeight)
        => layout is RowsLayout rows && !double.IsNaN(rows.ItemHeight) ? rows.ItemHeight : defaultHeight;

    /// <summary>
    /// The layout the obsolete item height setters leave: rows of <paramref name="itemHeight"/> keeping the anchor of
    /// rows already set, or null, the control's own layout, for a height that is not a positive size.
    /// </summary>
    internal static RowsLayout? WithItemHeight(ItemsLayout? layout, double itemHeight)
    {
        if (!double.IsFinite(itemHeight) || itemHeight <= 0)
        {
            return null;
        }
        else if (layout is RowsLayout rows)
        {
            return rows with { ItemHeight = itemHeight };
        }
        else
        {
            return new RowsLayout { ItemHeight = itemHeight };
        }
    }

    /// <summary>The row height a list or a tree takes from the theme, the same so the two line up side by side.</summary>
    internal static double DefaultListRowHeight(Theme theme) => Math.Max(18, theme.Metrics.BaseControlHeight - 2);
}

/// <summary>Cells of one size filling each line before the next, realizing only the lines in view.</summary>
public sealed record WrapLayout : ItemsLayout
{
    /// <summary>Gets the width of every cell in DIPs.</summary>
    public required double ItemWidth
    {
        get;
        init => field = RequirePositive(value, nameof(ItemWidth));
    }

    /// <summary>Gets the height of every cell in DIPs.</summary>
    public required double ItemHeight
    {
        get;
        init => field = RequirePositive(value, nameof(ItemHeight));
    }

    internal override void Validate()
    {
        RequirePositive(ItemWidth, nameof(ItemWidth));
        RequirePositive(ItemHeight, nameof(ItemHeight));
    }

    internal override IItemsPresenter CreatePresenter()
        => new WrapItemsPresenter { ItemWidth = ItemWidth, ItemHeight = ItemHeight };

    internal override bool TryApply(IItemsPresenter presenter)
    {
        if (presenter is not WrapItemsPresenter cells)
        {
            return false;
        }

        cells.ItemWidth = ItemWidth;
        cells.ItemHeight = ItemHeight;
        return true;
    }
}

/// <summary>A panel of the application lays the items out, realizing every one.</summary>
public sealed record PanelLayout : ItemsLayout
{
    /// <summary>Gets the template that builds the panel.</summary>
    public required ItemsPanelTemplate Template { get; init; }

    internal override void Validate() => ArgumentNullException.ThrowIfNull(Template);

    internal override IItemsPresenter CreatePresenter() => new PanelItemsPresenter(Template.Build());

    internal override bool TryApply(IItemsPresenter presenter) => false;
}

/// <summary>Builds the panel of a <see cref="PanelLayout"/>, one for each control that uses the layout.</summary>
public sealed class ItemsPanelTemplate
{
    private readonly Func<Panel> _build;

    /// <summary>Initializes a template from a function that returns a new panel.</summary>
    public ItemsPanelTemplate(Func<Panel> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        _build = build;
    }

    internal Panel Build() => _build() ?? throw new InvalidOperationException("The items panel template built no panel.");
}

/// <summary>Every item realized at the height of its content.</summary>
internal sealed record StackLayout : ItemsLayout
{
    /// <summary>Gets the viewport edge the items rest against.</summary>
    internal ItemsAnchor Anchor { get; init; }

    internal override IItemsPresenter CreatePresenter()
    {
        var presenter = new StackItemsPresenter();
        TryApply(presenter);
        return presenter;
    }

    internal override bool TryApply(IItemsPresenter presenter)
    {
        if (presenter is not StackItemsPresenter)
        {
            return false;
        }

        presenter.Anchor = Anchor;
        return true;
    }
}
