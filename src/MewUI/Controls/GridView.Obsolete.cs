namespace Aprillz.MewUI.Controls;

public partial class GridView
{
    /// <summary>
    /// Gets or sets the height of each row; obsolete form of a <see cref="RowsLayout"/> in <see cref="ItemsLayout"/>,
    /// where a height that is not a positive size returns to rows of the theme's height.
    /// </summary>
    [Obsolete("Use ItemsLayout = new RowsLayout { ItemHeight = ... }.")]
    public double RowHeight
    {
        get => RowsLayout.HeightOf(ItemsLayout, double.NaN);
        set => ItemsLayout = RowsLayout.WithItemHeight(ItemsLayout, value);
    }

    /// <summary>Replaces the columns with <paramref name="columns"/>; obsolete form of the <see cref="Columns"/> collection.</summary>
    [Obsolete("Use Columns.Clear() and then the Columns(...) extension or Columns.Add.")]
    public void SetColumns<TItem>(IReadOnlyList<GridViewColumn<TItem>> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        Columns.Clear();
        AddColumnRange(columns);
    }

    /// <summary>Adds <paramref name="columns"/> after the columns there are; obsolete form of the Columns(...) extension.</summary>
    [Obsolete("Use the Columns(...) extension or Columns.Add.")]
    public void AddColumns<TItem>(params GridViewColumn<TItem>[] columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        AddColumnRange(columns);
    }
}
