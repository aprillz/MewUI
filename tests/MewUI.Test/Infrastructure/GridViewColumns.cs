using Aprillz.MewUI.Controls;

namespace MewUI.Test.Infrastructure;

internal static class GridViewColumns
{
    /// <summary>Replaces the columns of a grid.</summary>
    public static void SetColumns(this GridView grid, params IReadOnlyList<GridViewColumn> columns)
    {
        grid.Columns.Clear();
        grid.AddColumnRange(columns);
    }
}
