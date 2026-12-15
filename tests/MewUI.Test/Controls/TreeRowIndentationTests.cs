using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A tree row takes its padding from its style like any row, and leaves the indentation of its node apart from it:
/// before its content, or where its template binds it.
/// </summary>
[TestClass]
public sealed class TreeRowIndentationTests
{
    private static readonly Thickness ROW_PADDING = new(3, 1, 5, 1);

    [TestMethod]
    public void ARow_LeavesItsIndentation_BeforeThePaddingOfItsStyle()
    {
        var (window, tree) = Show(new StyleSheet());
        var row = Row(tree, depth: 1);

        Assert.AreEqual(window.ThemeInternal.Metrics.ItemPadding, row.Padding);
        Assert.AreEqual(tree.Indent * 2, row.Indentation.Left, 1e-9);
        Assert.AreEqual(row.Bounds.X + row.Indentation.Left + row.Padding.Left, ((FrameworkElement)row.Content!).Bounds.X, 0.5);
    }

    [TestMethod]
    public void ARowStyle_GivesThePadding_AndTheIndentationStays()
    {
        var sheet = new StyleSheet();
        sheet.Define<TreeRowContainer>(new Style(typeof(TreeRowContainer)) { Setters = [Setter.Create(Control.PaddingProperty, ROW_PADDING)] });
        var (_, tree) = Show(sheet);
        var row = Row(tree, depth: 1);

        Assert.AreEqual(ROW_PADDING, row.Padding);
        Assert.AreEqual(row.Bounds.X + tree.Indent * 2 + ROW_PADDING.Left, ((FrameworkElement)row.Content!).Bounds.X, 0.5);
    }

    [TestMethod]
    public void ATreePadding_ReachesTheRows_UnderARowStyle()
    {
        var (window, tree) = Show(new StyleSheet());
        tree.ItemPadding = ROW_PADDING;
        window.PerformLayout();

        Assert.AreEqual(ROW_PADDING, Row(tree, depth: 0).Padding);
    }

    [TestMethod]
    public void ARowTemplate_LeavesTheIndentationWhereItBindsIt()
    {
        var template = new DelegateControlTemplate<TreeRowContainer>(static (_, ctx) =>
        {
            var presenter = new ContentPresenter();
            ctx.Bind(presenter, FrameworkElement.MarginProperty, TreeRowContainer.IndentationProperty);
            return new Border { Child = presenter };
        });
        var sheet = new StyleSheet();
        sheet.Define<TreeRowContainer>(new Style(typeof(TreeRowContainer)) { Setters = [Setter.Create(Control.TemplateProperty, (ControlTemplate?)template)] });
        var (_, tree) = Show(sheet);
        var row = Row(tree, depth: 1);
        var root = (FrameworkElement)VisualTree.FindAll(row, element => element is Border)[0];

        Assert.AreEqual(row.Bounds.X, root.Bounds.X, 0.5, "the template spans the whole row");
        Assert.AreEqual(row.Bounds.X + tree.Indent * 2, ((FrameworkElement)row.Content!).Bounds.X, 0.5);
    }

    [TestMethod]
    public void NamingARowStyle_LeavesTheCornerToIt_AndKeepsTheTreePadding()
    {
        var sheet = new StyleSheet();
        sheet.Define("plain-row", static () => new Style(typeof(TreeRowContainer)) { Setters = [Setter.Create(Control.MinHeightProperty, 30.0)] });
        var (window, tree) = Show(sheet);
        tree.CornerRadius = 9;
        tree.ItemPadding = ROW_PADDING;
        window.PerformLayout();
        Assert.AreEqual(9, Row(tree, depth: 0).CornerRadius, 1e-9);

        tree.ItemContainerStyleName = "plain-row";
        window.PerformLayout();
        window.ForceStyleSnap();

        var row = Row(tree, depth: 0);
        Assert.AreEqual("plain-row", row.StyleName);
        Assert.AreEqual(ROW_PADDING, row.Padding);
        Assert.AreEqual(0, row.CornerRadius, 1e-9, "a row with a named style keeps its own corner");
    }

    private static (Window Window, TreeView Tree) Show(StyleSheet sheet)
    {
        var root = new TreeViewNode("root", [new TreeViewNode("child")]);
        var tree = new TreeView { BorderThickness = 0, Width = 240, Height = 160 }.ItemsSource([root]);
        var window = HeadlessWindow.Create(300, 200);
        BuiltInStyles.Register(sheet);
        window.StyleSheet = sheet;
        window.Content = tree;
        tree.Expand(root);
        window.PerformLayout();
        window.ForceStyleSnap();
        window.PerformLayout();
        return (window, tree);
    }

    private static TreeRowContainer Row(TreeView tree, int depth)
        => tree.GetRealizedContainers().OfType<TreeRowContainer>().First(row => row.Depth == depth);
}
