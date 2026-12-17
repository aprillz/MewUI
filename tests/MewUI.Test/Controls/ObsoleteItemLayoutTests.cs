using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

#pragma warning disable CS0618 // The members under test are the obsolete forms kept for 0.22 code.

namespace MewUI.Test.Controls;

/// <summary>
/// The item heights, presenters, column methods and mouse handlers removed in 0.23.0 come back as obsolete forms
/// that set the layout or collection that replaced them, so code written for 0.22 compiles with a warning.
/// </summary>
[TestClass]
public sealed class ObsoleteItemLayoutTests
{
    private const double ITEM_HEIGHT = 26;
    private const double OTHER_HEIGHT = 40;

    [TestMethod]
    public void RowHeight_SetsRowsOfThatHeight_AndReadsThemBack()
    {
        var grid = new GridView().RowHeight(ITEM_HEIGHT);

        Assert.AreEqual(new RowsLayout { ItemHeight = ITEM_HEIGHT }, grid.ItemsLayout);
        Assert.AreEqual(ITEM_HEIGHT, grid.RowHeight);
    }

    [TestMethod]
    public void RowHeight_KeepsTheAnchorOfRowsAlreadySet()
    {
        var grid = new GridView { ItemsLayout = new RowsLayout { ItemHeight = OTHER_HEIGHT, Anchor = ItemsAnchor.Bottom } };

        grid.RowHeight = ITEM_HEIGHT;

        Assert.AreEqual(new RowsLayout { ItemHeight = ITEM_HEIGHT, Anchor = ItemsAnchor.Bottom }, grid.ItemsLayout);
    }

    [TestMethod]
    public void AHeightThatIsNotAPositiveSize_ReturnsToTheControlsOwnLayout()
    {
        var grid = new GridView().RowHeight(ITEM_HEIGHT);
        var list = new ListBox().ItemHeight(ITEM_HEIGHT);

        grid.RowHeight = double.NaN;
        list.ItemHeight = 0;

        Assert.IsNull(grid.ItemsLayout);
        Assert.IsNull(list.ItemsLayout);
        Assert.IsTrue(double.IsNaN(grid.RowHeight), "a grid without rows of its own reads no height");
    }

    [TestMethod]
    public void ItemHeight_SetsRowsOfThatHeight_OnEveryControlThatHadIt()
    {
        var items = new ItemsControl().ItemHeight(ITEM_HEIGHT);
        var list = new ListBox().ItemHeight(ITEM_HEIGHT);
        var tree = new TreeView().ItemHeight(ITEM_HEIGHT);
        var combo = new ComboBox().ItemHeight(ITEM_HEIGHT);
        var navigation = new NavigationList { ItemHeight = ITEM_HEIGHT };

        var expected = new RowsLayout { ItemHeight = ITEM_HEIGHT };
        Assert.AreEqual(expected, items.ItemsLayout);
        Assert.AreEqual(expected, list.ItemsLayout);
        Assert.AreEqual(expected, tree.ItemsLayout);
        Assert.AreEqual(expected, combo.ItemsLayout);
        Assert.AreEqual(expected, navigation.ItemsLayout);
        Assert.AreEqual(ITEM_HEIGHT, combo.ItemHeight);
    }

    [TestMethod]
    public void FixedHeightPresenter_WithAHeight_KeepsTheAnchorOfFixedRows()
    {
        var control = new ItemsControl().FixedHeightPresenter(OTHER_HEIGHT, ItemsAnchor.Bottom);

        control.FixedHeightPresenter(ITEM_HEIGHT);

        Assert.AreEqual(new RowsLayout { ItemHeight = ITEM_HEIGHT, Anchor = ItemsAnchor.Bottom }, control.ItemsLayout);
    }

    [TestMethod]
    public void FixedHeightPresenter_WithAnAnchor_KeepsTheHeightOfFixedRows()
    {
        var control = new ItemsControl().FixedHeightPresenter(ITEM_HEIGHT);

        control.FixedHeightPresenter(ItemsAnchor.Bottom);

        Assert.AreEqual(new RowsLayout { ItemHeight = ITEM_HEIGHT, Anchor = ItemsAnchor.Bottom }, control.ItemsLayout);
    }

    [TestMethod]
    public void FixedHeightPresenter_WithoutAHeight_LeavesTheControlsOwnRows_WhichFollowTheTheme()
    {
        var control = new ItemsControl().VariableHeightPresenter().FixedHeightPresenter();

        Assert.IsNull(control.ItemsLayout);
    }

    [TestMethod]
    public void FixedHeightPresenter_WithoutAHeight_OnAControlWhoseOwnLayoutIsNotRows_SetsRowsOfTheThemesHeight()
    {
        var navigation = new NavigationList().FixedHeightPresenter();

        Assert.IsInstanceOfType<RowsLayout>(navigation.ItemsLayout);
        var rows = (RowsLayout)navigation.ItemsLayout!;
        Assert.IsTrue(rows.ItemHeight > 0, "rows of one height");
        Assert.AreEqual(ItemsAnchor.Top, rows.Anchor);
    }

    [TestMethod]
    public void TheOtherPresenters_SetTheLayoutThatReplacedThem()
    {
        var variable = new ItemsControl().VariableHeightPresenter(ItemsAnchor.Bottom);
        var stack = new ItemsControl().StackPresenter(ItemsAnchor.Bottom);
        var wrap = new ListBox().WrapPresenter(OTHER_HEIGHT, ITEM_HEIGHT);
        var gridRows = new GridView().VariableHeightPresenter();

        Assert.AreEqual(new RowsLayout { Anchor = ItemsAnchor.Bottom }, variable.ItemsLayout);
        Assert.AreEqual(new StackLayout { Anchor = ItemsAnchor.Bottom }, stack.ItemsLayout);
        Assert.AreEqual(new WrapLayout { ItemWidth = OTHER_HEIGHT, ItemHeight = ITEM_HEIGHT }, wrap.ItemsLayout);
        Assert.AreEqual(new RowsLayout(), gridRows.ItemsLayout);
    }

    [TestMethod]
    public void AStackLayout_PassesItsAnchorToThePresenter()
    {
        var presenter = new StackLayout { Anchor = ItemsAnchor.Bottom }.CreatePresenter();

        Assert.AreEqual(ItemsAnchor.Bottom, presenter.Anchor);
    }

    [TestMethod]
    public void GridViewFixedHeightPresenter_KeepsTheHeightOfRowsAlreadySet()
    {
        var withHeight = new GridView().RowHeight(ITEM_HEIGHT).FixedHeightPresenter();
        var variable = new GridView().VariableHeightPresenter().FixedHeightPresenter();

        Assert.AreEqual(new RowsLayout { ItemHeight = ITEM_HEIGHT }, withHeight.ItemsLayout);
        Assert.IsNull(variable.ItemsLayout, "the grid's own rows have one height");
    }

    [TestMethod]
    public void SetColumns_ReplacesTheColumns_AndAddColumnsAddsAfterThem()
    {
        var first = new GridViewColumn<string>().Header("First");
        var second = new GridViewColumn<string>().Header("Second");
        var third = new GridViewColumn<string>().Header("Third");
        var grid = new GridView().Columns(new GridViewColumn<string>().Header("Old"));

        grid.SetColumns(new[] { first, second });
        grid.AddColumns(third);

        CollectionAssert.AreEqual(new GridViewColumn[] { first, second, third }, grid.Columns.ToArray());
    }

    [TestMethod]
    public void MouseHandlersThatTakeNoArgument_RunOnEnterAndLeave()
    {
        int entered = 0;
        int left = 0;
        var element = new Border().OnMouseEnter(() => entered++).OnMouseLeave(() => left++);

        element.SetMouseOver(true);
        element.SetMouseOver(false);

        Assert.AreEqual(1, entered);
        Assert.AreEqual(1, left);
    }
}
