using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>Bringing a row that is taller than the viewport into view, in every layout of the rows.</summary>
[TestClass]
public sealed class ScrollIntoViewTallRowTests
{
    private const double VIEWPORT = 200;
    private const double ROW = 500;
    private const int TARGET = 3;

    [TestMethod]
    [DataRow("fixed")]
    [DataRow("variable")]
    [DataRow("stack")]
    [DataRow("wrap")]
    [DataRow("panel")]
    [DataRow("grid")]
    [DataRow("tree")]
    public void TallRow_MovesOnlyUntilItFillsTheViewport(string layout)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var window = HeadlessWindow.Create(300, VIEWPORT);
        var (control, scrollIntoView) = Create(layout);
        control.BorderThickness = 0;
        control.Padding = Thickness.Zero;
        window.Padding = Thickness.Zero;
        window.Content = control;
        window.PerformLayout();

        ScrollViewer? found = null;
        VisualTree.Visit(control, element => found ??= element as ScrollViewer);
        var viewer = found!;
        double viewport = viewer.ViewportHeight;
        double top = TARGET * ROW;

        // Rows are measured as they are shown, so every offset below is of rows that are known.
        for (double offset = 0; offset < (TARGET + 2) * ROW; offset += VIEWPORT)
        {
            ScrollTo(offset);
        }

        Assert.AreEqual(top + 150, OffsetAfterRequestAt(top + 150), 1, "A row that fills the viewport moved");
        Assert.AreEqual(top, OffsetAfterRequestAt(top - 100), 1, "A row below did not move its top to the top edge");
        Assert.AreEqual(top + ROW - viewport, OffsetAfterRequestAt(top + ROW - 50), 1, "A row above did not move its end to the bottom edge");

        double OffsetAfterRequestAt(double offset)
        {
            ScrollTo(offset);
            scrollIntoView();
            window.PerformLayout();
            window.PerformLayout();
            return viewer.VerticalOffset;
        }

        void ScrollTo(double offset)
        {
            viewer.SetScrollOffsets(0, offset);
            window.PerformLayout();
        }
    }

    [TestMethod]
    public void WideCell_TakingTheFocusStaysWhenItFillsTheViewport()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        Button? cell = null;
        var grid = new GridView { BorderThickness = 0, Padding = Thickness.Zero, ItemsSource = ItemsView.Create(["Row"]) };
        var template = new DelegateTemplate<string>(_ => cell = new Button { Width = 900 }, static (_, _, _, _) => { });
        grid.SetColumns([new GridViewColumn<string> { Header = "Name", Width = 1000, CellTemplate = template }]);
        using var window = HeadlessWindow.Create(300, VIEWPORT);
        window.Padding = Thickness.Zero;
        window.Content = grid;
        window.PerformLayout();
        ScrollViewer? viewer = null;
        VisualTree.Visit(grid, element => viewer ??= element as ScrollViewer);
        viewer!.SetScrollOffsets(400, 0);
        window.PerformLayout();

        ((IFocusIntoViewHost)grid).OnDescendantFocused(cell!);

        Assert.AreEqual(400, viewer.HorizontalOffset, 0.5);
    }

    private static (Control Control, Action ScrollIntoView) Create(string layout)
    {
        var items = Enumerable.Range(0, 8).Select(index => $"Row {index}").ToArray();
        var template = new DelegateTemplate<string>(static _ => new Border { Height = ROW }, static (_, _, _, _) => { });
        switch (layout)
        {
            case "grid":
                var grid = new GridView { HeaderHeight = 0, ItemsLayout = new RowsLayout { ItemHeight = ROW }, ItemsSource = ItemsView.Create(items) };
                grid.SetColumns([new GridViewColumn<string> { Header = "Name", Width = 120, CellTemplate = template }]);
                return (grid, () => grid.ScrollIntoView(TARGET));
            case "tree":
                var tree = new TreeView
                {
                    ItemsLayout = new RowsLayout { ItemHeight = ROW },
                    ItemsSource = TreeItemsView.Create(items, static _ => Array.Empty<string>()),
                };
                return (tree, () => tree.ScrollIntoView(TARGET));
            default:
                var list = new ItemsControl { ItemPadding = Thickness.Zero, ItemTemplate = template, ItemsSource = ItemsView.Create(items) };
                list.ItemsLayout = layout switch
                {
                    "fixed" => new RowsLayout { ItemHeight = ROW },
                    "variable" => new RowsLayout(),
                    "stack" => new StackLayout(),
                    "panel" => new PanelLayout { Template = new ItemsPanelTemplate(static () => new StackPanel()) },
                    _ => new WrapLayout { ItemWidth = 280, ItemHeight = ROW },
                };
                return (list, () => list.ScrollIntoView(TARGET));
        }
    }
}
