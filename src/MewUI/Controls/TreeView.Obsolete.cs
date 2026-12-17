namespace Aprillz.MewUI.Controls;

public partial class TreeView
{
    /// <summary>
    /// Gets or sets the height of each row; obsolete form of a <see cref="RowsLayout"/> in <see cref="ItemsLayout"/>,
    /// where a height that is not a positive size returns to rows of the theme's height.
    /// </summary>
    [Obsolete("Use ItemsLayout = new RowsLayout { ItemHeight = ... }.")]
    public double ItemHeight
    {
        get => RowsLayout.HeightOf(ItemsLayout, double.NaN);
        set => ItemsLayout = RowsLayout.WithItemHeight(ItemsLayout, value);
    }
}
