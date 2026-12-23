using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Test.Controls;

/// <summary>Layout runs whenever anything in a grid changes, so what a pass allocates is garbage per frame.</summary>
[TestClass]
[DoNotParallelize]
public sealed class GridMeasureAllocationTests
{
    [TestMethod]
    public void ARepeatedLayout_AllocatesNothing()
    {
        var grid = new Grid();
        grid.Rows(GridLength.Auto, GridLength.Star, new GridLength(20));
        grid.Columns(GridLength.Auto, GridLength.Star, GridLength.Star);
        for (int index = 0; index < 9; index++)
        {
            var child = new Border { MinWidth = 10, MinHeight = 10 };
            Grid.SetRow(child, index / 3);
            Grid.SetColumn(child, index % 3);
            grid.Add(child);
        }

        Pass(grid, 0);
        Pass(grid, 1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int pass = 0; pass < 100; pass++)
        {
            Pass(grid, pass & 1);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.AreEqual(0, allocated, $"100 layouts allocated {allocated} bytes");
    }

    // The arranged size stays, because a child that changes size reports it, which is not the grid's doing.
    private static void Pass(Grid grid, int widened)
    {
        grid.Measure(new Size(200 + widened, 150));
        grid.Arrange(new Rect(0, 0, 200, 150));
    }
}
