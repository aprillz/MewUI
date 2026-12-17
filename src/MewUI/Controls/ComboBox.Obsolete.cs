namespace Aprillz.MewUI.Controls;

public partial class ComboBox
{
    /// <summary>
    /// Gets or sets the height of each item of the drop-down list; obsolete form of a <see cref="RowsLayout"/> in
    /// <see cref="ItemsLayout"/>, where a height that is not a positive size returns to the list's own layout.
    /// </summary>
    [Obsolete("Use ItemsLayout = new RowsLayout { ItemHeight = ... }.")]
    public double ItemHeight
    {
        get => RowsLayout.HeightOf(ItemsLayout, double.NaN);
        set => ItemsLayout = RowsLayout.WithItemHeight(ItemsLayout, value);
    }
}
