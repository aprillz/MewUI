using System.Collections.ObjectModel;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// The layout of an items control is one value, and what an items control is told can be told in any order, by a
/// binding or by a style.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ItemsLayoutTests
{
    private static Window Show(Element content, int width = 300, int height = 200)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var window = HeadlessWindow.Create(width, height);
        window.Content = content;
        window.PerformLayout();
        return window;
    }

    private static string[] Numbers(int count) => Enumerable.Range(0, count).Select(static index => $"item {index}").ToArray();

    private static ItemContainer ContainerOf(ItemsControl list, int index)
    {
        Assert.IsTrue(list.TryGetContainer(index, out var container), $"item {index} is not realized");
        return container;
    }

    [TestMethod]
    public void Values_CompareByKindAndNumbers()
    {
        Assert.AreEqual(new RowsLayout(), new RowsLayout());
        Assert.AreEqual(new RowsLayout { ItemHeight = 20 }, new RowsLayout { ItemHeight = 20 });
        Assert.AreNotEqual<ItemsLayout>(new RowsLayout { ItemHeight = 20 }, new RowsLayout { ItemHeight = 20, Anchor = ItemsAnchor.Bottom });
        Assert.AreNotEqual<ItemsLayout>(new RowsLayout { ItemHeight = 20 }, new WrapLayout { ItemWidth = 20, ItemHeight = 20 });
    }

    [TestMethod]
    public void SizesThatCannotLayOut_AreRejected()
    {
        foreach (double size in new[] { 0, -1, double.PositiveInfinity })
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new RowsLayout { ItemHeight = size });
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new WrapLayout { ItemWidth = size, ItemHeight = 10 });
        }

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new WrapLayout { ItemWidth = 10, ItemHeight = double.NaN });

        // A loader that sets members by reflection does not honour required.
        var list = new ListBox();
        var layout = Activator.CreateInstance<WrapLayout>();
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list.ItemsLayout = layout);
        Assert.IsNull(list.ItemsLayout);
        Assert.ThrowsExactly<ArgumentNullException>(() => list.ItemsLayout = Activator.CreateInstance<PanelLayout>());
    }

    [TestMethod]
    public void OtherNumbersOfTheSameKind_KeepThePresenterAndTheScrollPosition()
    {
        foreach (var (first, second) in new (ItemsLayout, ItemsLayout)[]
        {
            (new RowsLayout { ItemHeight = 20 }, new RowsLayout { ItemHeight = 30 }),
            (new WrapLayout { ItemWidth = 40, ItemHeight = 20 }, new WrapLayout { ItemWidth = 60, ItemHeight = 30 }),
        })
        {
            var list = new ListBox { ItemsLayout = first, ItemsSource = ItemsView.Create(Numbers(500)) };
            var window = Show(list);
            list.SetScrollOffsets(0, 100);
            window.PerformLayout();
            var presenter = list.ScrollHost.Content;

            list.ItemsLayout = second;
            window.PerformLayout();

            Assert.AreSame(presenter, list.ScrollHost.Content);
            Assert.AreEqual(100, list.VerticalOffset, 0.001);
            Assert.AreEqual(30, list.GetRealizedContainers().First().Bounds.Height, 0.001);

            list.ItemsLayout = new RowsLayout();
            window.PerformLayout();
            Assert.AreNotSame(presenter, list.ScrollHost.Content);
        }
    }

    [TestMethod]
    public void LayoutFromABindingAndAStyle_IsApplied()
    {
        var layout = new ObservableValue<ItemsLayout?>(new RowsLayout { ItemHeight = 40 });
        var bound = new ListBox { ItemsSource = ItemsView.Create(Numbers(5)) };
        bound.SetBinding(ItemsControl.ItemsLayoutProperty, layout);
        var window = Show(bound);
        Assert.AreEqual(40, ContainerOf(bound, 0).Bounds.Height, 0.001);

        layout.Value = new RowsLayout { ItemHeight = 50 };
        window.PerformLayout();
        Assert.AreEqual(50, ContainerOf(bound, 0).Bounds.Height, 0.001);

        var sheet = new StyleSheet();
        sheet.Define<ListBox>(new Style(typeof(ListBox)) { Setters = [Setter.Create<ItemsLayout?>(ItemsControl.ItemsLayoutProperty, new RowsLayout { ItemHeight = 60 })] });
        var styled = new ListBox { ItemsSource = ItemsView.Create(Numbers(5)) };
        Show(new Border { StyleSheet = sheet, Child = styled });
        Assert.AreEqual(60, ContainerOf(styled, 0).Bounds.Height, 0.001);
    }

    [TestMethod]
    public void ItemPadding_IsThePaddingOfAContainerAsWideAsItsRow()
    {
        var list = new ListBox { BorderThickness = 0, ItemPadding = new Thickness(9, 5), ItemsSource = ItemsView.Create(Numbers(5)) };
        var window = Show(list);
        var container = ContainerOf(list, 1);
        Assert.AreEqual(new Thickness(9, 5), container.Padding);
        Assert.AreEqual(container.Bounds.X + 9, container.Content!.Bounds.X, 0.001);
        Assert.AreEqual(ContainerOf(list, 0).Bounds.Bottom, container.Bounds.Y, 0.001, "nothing lies between the rows");

        list.ItemPadding = new Thickness(20, 1);
        window.PerformLayout();
        Assert.AreEqual(container.Bounds.X + 20, container.Content!.Bounds.X, 0.001);
    }

    [TestMethod]
    public void NavigationRows_AreAtLeastTheRowHeightAndOthersAsTallAsTheirContent()
    {
        var list = new NavigationList
        {
            KindSelector = static item => item is "header" ? NavigationItemKind.Header : NavigationItemKind.Item,
            ItemsSource = ItemsView.Create(["header", "entry"]),
            ItemPadding = Thickness.Zero,
            ItemTemplate = new DelegateTemplate<string>(static _ => new Border { Height = 5 }, static (_, _, _, _) => { }),
        };
        Show(list);

        Assert.AreEqual(5, ContainerOf(list, 0).Bounds.Height, 0.001);
        Assert.AreEqual(RowsLayout.DefaultListRowHeight(list.ThemeInternal), ContainerOf(list, 1).Bounds.Height, 0.001);
    }

    [TestMethod]
    public void TreeRows_TakeTheHeightOfTheirContent()
    {
        var root = new TreeViewNode("root", [new TreeViewNode("child")]);
        var tree = new TreeView
        {
            BorderThickness = 0,
            ItemPadding = Thickness.Zero,
            ItemsLayout = new RowsLayout(),
            ItemTemplate = new DelegateTemplate<TreeViewNode>(
                static _ => new Border(),
                static (view, node, _, _) => view.Height = node.Text == "root" ? 50 : 20),
        }.ItemsSource(new[] { root, new TreeViewNode("last") });
        var window = Show(tree);
        tree.Expand(root);
        window.PerformLayout();

        var rows = tree.GetRealizedContainers().OrderBy(static row => row.Index).ToArray();
        CollectionAssert.AreEqual(new[] { 50.0, 20.0, 20.0 }, rows.Select(static row => row.Bounds.Height).ToArray());
        double top = rows[0].Bounds.Y - tree.Bounds.Y;
        Assert.IsTrue(tree.TryGetItemIndexAt(new Point(100, top + 45), out int index));
        Assert.AreEqual(0, index);
        Assert.IsTrue(tree.TryGetItemIndexAt(new Point(100, top + 75), out index));
        Assert.AreEqual(2, index);
        Assert.IsFalse(tree.TryGetItemIndexAt(new Point(100, top + 95), out _));
    }

    [TestMethod]
    public void GridRows_AreHitWhereTheyLie()
    {
        var grid = new GridView { ItemsLayout = new RowsLayout(), CellPadding = default, ItemsSource = ItemsView.Create([60, 20, 20]) };
        grid.Columns(new GridViewColumn<int>
        {
            Width = 100,
            CellTemplate = new DelegateTemplate<int>(static _ => new Border(), static (view, height, _, _) => view.Height = height),
        });
        Show(grid);

        Assert.IsTrue(grid.TryGetContainer(1, out var row));
        Assert.AreEqual(20, row.Bounds.Height, 0.001);
        Assert.IsTrue(grid.TryGetItemIndexAt(new Point(50, row.Bounds.Y - grid.Bounds.Y - 5), out int index));
        Assert.AreEqual(0, index);
        Assert.IsTrue(grid.TryGetItemIndexAt(new Point(50, row.Bounds.Y - grid.Bounds.Y + 5), out index));
        Assert.AreEqual(1, index);
    }

    [TestMethod]
    public void DropDown_IsAsTallAsItsLayout()
    {
        double Open(ItemsLayout? layout, IDataTemplate? template = null)
        {
            var combo = new ComboBox
            {
                ItemsSource = ItemsView.Create(Numbers(6)),
                ItemsLayout = layout,
                ItemTemplate = template,
                MaxDropDownHeight = 220,
                Width = 200,
                VerticalAlignment = VerticalAlignment.Top,
                ItemContainerStyleName = null,
            };
            var window = Show(combo, 300, 600);
            combo.IsDropDownOpen = true;
            window.PerformLayout();
            var list = (ListBox)typeof(ComboBox).GetField("_popupList", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(combo)!;
            double height = list.Bounds.Height - list.Padding.VerticalThickness - list.BorderThickness * 2;
            combo.IsDropDownOpen = false;
            return height;
        }

        Assert.AreEqual(6 * 25, Open(new RowsLayout { ItemHeight = 25 }), 1.01);
        Assert.AreEqual(2 * 40, Open(new WrapLayout { ItemWidth = 60, ItemHeight = 40 }), 1.01);
        var tall = new DelegateTemplate<string>(static _ => new Border { Height = 10 }, static (_, _, _, _) => { });
        // A row takes its padding from the default row style.
        double padding = Show(new ListBox(), 300, 600).ThemeInternal.Metrics.ItemPadding.VerticalThickness;
        Assert.AreEqual(6 * (10 + padding), Open(new RowsLayout(), tall), 1.01);
        Assert.AreEqual(220, Open(new RowsLayout { ItemHeight = 100 }), 12);
    }

    [TestMethod]
    public void SourceAndTemplate_ComeFromBindings()
    {
        var source = new ObservableValue<IItemsView>(null!);
        var template = new ObservableValue<IDataTemplate?>(null);
        var list = new ListBox();
        list.SetBinding(ItemsControl.ItemsSourceProperty, source);
        list.SetBinding(ItemsControl.ItemTemplateProperty, template);
        var window = Show(list);
        Assert.AreEqual(0, list.ItemsSource.Count);

        source.Value = ItemsView.Create(Numbers(3));
        window.PerformLayout();
        Assert.AreSame(source.Value, list.ItemsSource);
        Assert.IsInstanceOfType<TextBlock>(ContainerOf(list, 2).Content);

        template.Value = new DelegateTemplate<string>(static _ => new Border(), static (_, _, _, _) => { });
        window.PerformLayout();
        Assert.IsInstanceOfType<Border>(ContainerOf(list, 2).Content);

        template.Value = null;
        window.PerformLayout();
        Assert.IsInstanceOfType<TextBlock>(ContainerOf(list, 2).Content);
    }

    [TestMethod]
    public void SourceWithoutASelection_IsRejectedWhole()
    {
        var list = new ListBox { ItemsSource = ItemsView.Create(Numbers(2)) };
        Assert.ThrowsExactly<ArgumentException>(() => ((ItemsControl)list).ItemsSource = new PlainView());
        Assert.AreEqual(2, list.ItemsSource.Count);
    }

    private sealed class PlainView : IItemsView
    {
        public int Count => 0;

        public Func<object?, object?>? KeySelector => null;

        public event Action<ItemsChange>? Changed
        {
            add { }
            remove { }
        }

        public object? GetItem(int index) => null;

        public string GetText(int index) => string.Empty;

        public void Invalidate()
        {
        }
    }

    [TestMethod]
    public void SelectionAskedOfAnEmptySource_IsTakenWhenItsItemArrives()
    {
        var byIndex = new ListBox { SelectedIndex = 2 };
        byIndex.ItemsSource = ItemsView.Create(Numbers(4));
        Assert.AreEqual(2, byIndex.SelectedIndex);
        Assert.AreEqual("item 2", byIndex.SelectedItem);

        var byItem = new ListBox { SelectedItem = "item 3" };
        byItem.ItemsSource = ItemsView.Create(Numbers(4));
        Assert.AreEqual(3, byItem.SelectedIndex);

        var items = new ObservableCollection<string>();
        var growing = new ListBox { ItemsSource = new ItemsView<string>(items), SelectedIndex = 1 };
        object? reported = null;
        growing.SelectionChanged += item => reported = item;
        items.Add("a");
        Assert.AreEqual(-1, growing.ItemsSource.SelectedIndex);
        items.Add("b");
        Assert.AreEqual(1, growing.ItemsSource.SelectedIndex);
        Assert.AreEqual("b", reported);
        items.Add("c");
        Assert.AreEqual(1, growing.SelectedIndex);

        var combo = new ComboBox { SelectedItem = "item 1" };
        combo.ItemsSource = ItemsView.Create(Numbers(4));
        Assert.AreEqual(1, combo.SelectedIndex);

        var segments = new SegmentedControl { SelectedIndex = 1 };
        segments.ItemsSource = ItemsView.Create(Numbers(3));
        Assert.AreEqual(1, segments.SelectedIndex);
        Assert.AreEqual("item 1", segments.SelectedItem);

        var grid = new GridView { SelectedIndex = 1 };
        grid.ItemsSource = ItemsView.Create(Numbers(3));
        Assert.AreEqual("item 1", grid.SelectedItem);

        var nodes = new[] { new TreeViewNode("a"), new TreeViewNode("b") };
        var tree = new TreeView { SelectedNode = nodes[1] }.ItemsSource(nodes);
        Assert.AreSame(nodes[1], tree.SelectedNode);
        Assert.AreEqual(1, tree.ItemsSource.SelectedIndex);
    }

    [TestMethod]
    public void SelectionAskedOfAnEmptySource_IsDroppedWhenTheSourceLacksItOrAnotherIsMade()
    {
        var missing = new ListBox { SelectedIndex = 9 };
        missing.ItemsSource = ItemsView.Create(Numbers(2));
        Assert.AreEqual(-1, missing.SelectedIndex);

        var cleared = new ListBox { SelectedIndex = 1 };
        cleared.SelectedIndex = -1;
        cleared.ItemsSource = ItemsView.Create(Numbers(2));
        Assert.AreEqual(-1, cleared.SelectedIndex);

        var items = new ObservableCollection<string>();
        var list = new ListBox { ItemsSource = new ItemsView<string>(items), SelectedIndex = 2 };
        items.Add("a");
        list.SelectedIndex = 0;
        items.Add("b");
        items.Add("c");
        Assert.AreEqual(0, list.SelectedIndex);

        var node = new TreeViewNode("a");
        var tree = new TreeView { SelectedNode = new TreeViewNode("elsewhere") }.ItemsSource(new[] { node });
        Assert.IsNull(tree.SelectedNode);
    }

    [TestMethod]
    public void TwoWaySelection_KeepsItsSourceUntilTheItemsArrive()
    {
        var index = new ObservableValue<int>(2);
        var source = new ObservableValue<IItemsView>(null!);
        var list = new ListBox();
        list.SetBinding(SelectingItemsControl.SelectedIndexProperty, index);
        list.SetBinding(ItemsControl.ItemsSourceProperty, source);
        Assert.AreEqual(2, index.Value);

        source.Value = ItemsView.Create(Numbers(4));
        Assert.AreEqual(2, index.Value);
        Assert.AreEqual("item 2", list.SelectedItem);

        list.SelectFirst();
        Assert.AreEqual(0, index.Value);
    }

    [TestMethod]
    public void AnotherSourceWithTheSameIndex_ReportsItsOwnItem()
    {
        var list = new ListBox { ItemsSource = ItemsView.Create(["a", "b"]), SelectedIndex = 1 };
        list.ItemsSource = ItemsView.Create(["c", "d"]);
        Assert.AreEqual("d", list.SelectedItem);
    }

    [TestMethod]
    public void NamedContainerStyle_GivesTheContainersTheirLook()
    {
        const string NAME = "items-layout-tests-row";
        var sheet = new StyleSheet();
        sheet.Define(NAME, static () => new Style(typeof(ItemContainer)) { Setters = [Setter.Create(Control.CornerRadiusProperty, 7.0)] });

        var list = new ListBox { ItemsSource = ItemsView.Create(Numbers(3)), ItemContainerStyleName = NAME };
        var tree = new TreeView { ItemContainerStyleName = NAME }.ItemsSource(new[] { new TreeViewNode("a") });
        var panel = new StackPanel { StyleSheet = sheet };
        panel.Children(list, tree);
        var window = Show(panel, 300, 400);

        Assert.AreEqual(7, ContainerOf(list, 0).CornerRadius, 0.001);
        Assert.AreEqual(NAME, tree.GetRealizedContainers().First().StyleName);

        list.ItemContainerStyleName = null;
        window.PerformLayout();
        Assert.IsNull(ContainerOf(list, 0).StyleName);
        Assert.AreNotEqual(7, ContainerOf(list, 0).CornerRadius);
    }

    [TestMethod]
    public void Columns_AreElementsThatChangeInPlace()
    {
        var width = new ObservableValue<GridLength>(GridLength.Pixels(80));
        var column = new GridViewColumn { Header = "Text" };
        column.SetBinding(GridViewColumn.WidthProperty, width);
        var grid = new GridView { ItemsSource = ItemsView.Create(Numbers(3)) };
        grid.Columns.Add(column);
        grid.Columns.Add(new GridViewColumn { Width = 50 });
        var window = Show(grid);

        Assert.IsTrue(grid.TryGetContainer(0, out var row));
        Assert.IsTrue(row.TryGetCell(0, out var cell, out _));
        Assert.AreEqual("item 0", ((TextBlock)cell).Text);
        Assert.IsTrue(grid.TryGetColumnIndexAt(new Point(100, 5), out int index));
        Assert.AreEqual(1, index);

        width.Value = GridLength.Pixels(150);
        window.PerformLayout();
        Assert.IsTrue(grid.TryGetColumnIndexAt(new Point(100, 5), out index));
        Assert.AreEqual(0, index);

        column.CellTemplate = new DelegateTemplate<string>(static _ => new Border(), static (_, _, _, _) => { });
        window.PerformLayout();
        Assert.IsTrue(grid.TryGetContainer(0, out row));
        Assert.IsTrue(row.TryGetCell(0, out cell, out _));
        Assert.IsInstanceOfType<Border>(cell);

        Assert.ThrowsExactly<InvalidOperationException>(() => new GridView().Columns.Add(column));
        grid.Columns.Remove(column);
        window.PerformLayout();
        new GridView().Columns.Add(column);
        Assert.IsTrue(grid.TryGetColumnIndexAt(new Point(20, 5), out index));
        Assert.AreEqual(0, index);
        Assert.IsFalse(grid.TryGetColumnIndexAt(new Point(100, 5), out _));
    }

    [TestMethod]
    public void ResizeByTheUser_WritesTheWidthOfTheColumn()
    {
        var width = new ObservableValue<GridLength>(GridLength.Pixels(80));
        var column = new GridViewColumn();
        column.SetBinding(GridViewColumn.WidthProperty, width, BindingMode.TwoWay);
        var grid = new GridView();
        grid.Columns.Add(column);
        Show(grid);

        var session = grid._core.BeginColumnResize(0)!;
        Assert.IsTrue(grid._core.ResizeColumn(session, 130));
        Assert.AreEqual(130, width.Value.Value, 0.001);
    }

    [TestMethod]
    public void ComparerOfTheSortedColumn_CanChange()
    {
        var column = new GridViewColumn<string> { SortComparer = StringComparer.Ordinal };
        var grid = new GridView { ItemsSource = ItemsView.Create(["b", "a", "c"]) };
        grid.Columns.Add(column);
        grid.SortByColumn(0, GridViewSortDirection.Ascending);
        Assert.AreEqual("a", grid._core.ItemsSource.GetItem(0));
        Assert.AreSame(StringComparer.Ordinal, column.SortComparer);

        column.SortComparer = Comparer<string>.Create(static (left, right) => string.CompareOrdinal(right, left));
        Assert.AreEqual("c", grid._core.ItemsSource.GetItem(0));

        column.SortComparer = null;
        Assert.AreEqual("b", grid._core.ItemsSource.GetItem(0));
        Assert.AreEqual(-1, grid.SortColumnIndex);
    }
}

file static class SelectionTestExtensions
{
    /// <summary>Selects the first item as the user would.</summary>
    public static void SelectFirst(this ListBox list)
        => list.ItemsSource.SelectedIndex = 0;
}
