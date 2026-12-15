using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// An item takes its padding from its own style unless its control states one, from a local value or a style, and
/// a tree and a segmented control give their rows and segments their settings under the style a row selects.
/// </summary>
[TestClass]
public sealed class OwnerItemSettingsFromStyleTests
{
    private static readonly Thickness STYLE_PADDING = new(5, 1, 7, 3);
    private static readonly Thickness ROW_PADDING = new(2, 2, 2, 2);
    private const double TREE_RADIUS = 6;
    private const double ROW_RADIUS = 11;

    [TestMethod]
    public void WithoutAStyle_ControlsStateNoItemPadding_AndTheRowsTakeTheTheme()
    {
        var window = Create(new StyleSheet());
        var list = new ListBox { Height = 80 }.Items("A", "B");
        var tree = new TreeView().ItemsSource([new TreeViewNode("A")]);
        var grid = new GridView();
        window.Content = new StackPanel().Children(list, tree, grid);
        Settle(window);

        var padding = window.ThemeInternal.Metrics.ItemPadding;
        Assert.IsNull(list.ItemPadding);
        Assert.IsNull(tree.ItemPadding);
        Assert.AreEqual(padding, First<ItemContainer>(list).Padding);
        Assert.AreEqual(padding, grid.CellPadding);
    }

    [TestMethod]
    public void ARowStyle_GivesTheRowsTheirPadding_UnderAListThatStatesNone()
    {
        var sheet = new StyleSheet();
        sheet.Define<ItemContainer>(new Style(typeof(ItemContainer)) { Setters = [Setter.Create(Control.PaddingProperty, ROW_PADDING)] });
        var window = Create(sheet);
        var list = new ListBox { Width = 200, Height = 120 }.Items("A", "B");
        window.Content = list;
        Settle(window);

        Assert.AreEqual(ROW_PADDING, First<ItemContainer>(list).Padding);
    }

    [TestMethod]
    public void AListStyleThatOverridesTheDefault_LeavesTheRowsTheirOwnPadding()
    {
        var sheet = new StyleSheet();
        sheet.Define<ListBox>(new Style(typeof(ListBox)) { OverridesDefaultStyle = true });
        var window = Create(sheet);
        var list = new ListBox { Width = 200, Height = 120 }.Items("A", "B");
        window.Content = list;
        Settle(window);

        Assert.AreEqual(window.ThemeInternal.Metrics.ItemPadding, First<ItemContainer>(list).Padding);
    }

    [TestMethod]
    public void AListStyleThatStatesTheItemPadding_ReachesTheRows()
    {
        var sheet = new StyleSheet();
        sheet.Define<ListBox>(new Style(typeof(ListBox)) { Setters = [Setter.Create(ItemsControl.ItemPaddingProperty, STYLE_PADDING)] });
        var window = Create(sheet);
        var list = new ListBox { Width = 200, Height = 120 }.Items("A", "B");
        window.Content = list;
        Settle(window);

        Assert.AreEqual(STYLE_PADDING, list.ItemPadding);
        Assert.AreEqual(STYLE_PADDING, First<ItemContainer>(list).Padding);
    }

    [TestMethod]
    public void ASegmentedControlStyleThatStatesTheItemPadding_ReachesTheSegments_AndASegmentStyleWins()
    {
        var sheet = new StyleSheet();
        sheet.Define<SegmentedControl>(new Style(typeof(SegmentedControl)) { Setters = [Setter.Create(ItemsControl.ItemPaddingProperty, STYLE_PADDING)] });
        var window = Create(sheet);
        var segments = new SegmentedControl().Items("Day", "Week");
        window.Content = segments;
        Settle(window);

        Assert.AreEqual(STYLE_PADDING, First<SegmentedItem>(segments).Padding);

        var segmentSheet = new StyleSheet();
        segmentSheet.Define<SegmentedItem>(new Style(typeof(SegmentedItem)) { Setters = [Setter.Create(Control.PaddingProperty, ROW_PADDING)] });
        var other = Create(segmentSheet);
        var styled = new SegmentedControl().Items("Day", "Week");
        other.Content = styled;
        Settle(other);

        Assert.AreEqual(ROW_PADDING, First<SegmentedItem>(styled).Padding);
    }

    [TestMethod]
    public void TreeRowsTakeTheTreeRadius_AndARowStyleThatStatesOneWins()
    {
        var window = Create(new StyleSheet());
        var tree = Tree();
        window.Content = tree;
        Settle(window);

        Assert.AreEqual(TREE_RADIUS, First<TreeRowContainer>(tree).CornerRadius, 1e-9);

        tree.CornerRadius = 9;
        Settle(window);
        Assert.AreEqual(9, First<TreeRowContainer>(tree).CornerRadius, 1e-9);

        var sheet = new StyleSheet();
        sheet.Define<TreeRowContainer>(new Style(typeof(TreeRowContainer)) { Setters = [Setter.Create(Control.CornerRadiusProperty, ROW_RADIUS)] });
        var other = Create(sheet);
        var styled = Tree();
        other.Content = styled;
        Settle(other);

        Assert.AreEqual(ROW_RADIUS, First<TreeRowContainer>(styled).CornerRadius, 1e-9);
    }

    private static TreeView Tree()
        => new TreeView { CornerRadius = TREE_RADIUS, BorderThickness = 0, Width = 200, Height = 120 }
            .ItemsSource([new TreeViewNode("A"), new TreeViewNode("B")]);

    private static Window Create(StyleSheet sheet)
    {
        var window = HeadlessWindow.Create();
        BuiltInStyles.Register(sheet);
        window.StyleSheet = sheet;
        return window;
    }

    private static void Settle(Window window)
    {
        window.PerformLayout();
        window.ForceStyleSnap();
    }

    private static T First<T>(Element root) where T : Element
        => (T)VisualTree.FindAll(root, element => element is T)[0];
}
