namespace Aprillz.MewUI.Controls;

public partial class ItemsControl
{
    /// <summary>
    /// Gets or sets the height of each item; obsolete form of a <see cref="RowsLayout"/> in <see cref="ItemsLayout"/>,
    /// where a height that is not a positive size returns to the control's own layout.
    /// </summary>
    [Obsolete("Use ItemsLayout = new RowsLayout { ItemHeight = ... }.")]
    public double ItemHeight
    {
        get => RowsLayout.HeightOf(ItemsLayout, double.NaN);
        set => ItemsLayout = RowsLayout.WithItemHeight(ItemsLayout, value);
    }

    /// <summary>
    /// Lays the items out in rows of one height for the obsolete fixed-height presenter extensions. A NaN height keeps
    /// the height of fixed rows already set, else takes the theme's; a null anchor keeps the anchor of those rows.
    /// </summary>
    internal void UseFixedRows(double itemHeight, ItemsAnchor? anchor)
    {
        var rows = ItemsLayout is RowsLayout current && !double.IsNaN(current.ItemHeight) ? current : null;
        var itemsAnchor = anchor ?? rows?.Anchor ?? ItemsAnchor.Top;
        if (double.IsFinite(itemHeight) && itemHeight > 0)
        {
            ItemsLayout = new RowsLayout { ItemHeight = itemHeight, Anchor = itemsAnchor };
        }
        else if (rows != null)
        {
            ItemsLayout = rows with { Anchor = itemsAnchor };
        }
        else if (itemsAnchor == ItemsAnchor.Top && DefaultItemsLayout is RowsLayout defaultRows && !double.IsNaN(defaultRows.ItemHeight))
        {
            // The control's own rows follow the theme, which rows of a copied height would not.
            ItemsLayout = null;
        }
        else
        {
            ItemsLayout = new RowsLayout { ItemHeight = RowsLayout.DefaultListRowHeight(Theme), Anchor = itemsAnchor };
        }
    }
}
