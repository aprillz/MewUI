using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Test.Controls;

/// <summary>A selection asked for before its tab is added is kept until the tab is there.</summary>
[TestClass]
public sealed class TabControlAwaitedSelectionTests
{
    private static TabItem[] CreateTabs(int count)
        => Enumerable.Range(0, count)
            .Select(number => new TabItem { Header = new TextBlock { Text = $"{number}" }, Content = new Border() }).ToArray();

    private static void Add(TabControl tabs, TabItem[] items, bool oneByOne)
    {
        if (oneByOne)
        {
            foreach (var item in items)
            {
                tabs.AddTab(item);
            }
        }
        else
        {
            tabs.AddTabs(items);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AnIndexBoundBeforeTheTabs_SelectsItsTab(bool oneByOne)
    {
        var items = CreateTabs(3);
        var index = new ObservableValue<int>(2);
        var item = new ObservableValue<object?>(null);
        var written = new List<int>();
        index.Changed += () => written.Add(index.Value);
        var tabs = new TabControl();
        tabs.SetBinding(TabControl.SelectedIndexProperty, index, BindingMode.TwoWay);
        tabs.SetBinding(TabControl.SelectedItemProperty, item);

        Add(tabs, items, oneByOne);

        Assert.AreEqual((2, (object?)items[2]), (tabs.SelectedIndex, tabs.SelectedItem));
        Assert.AreEqual((2, (object?)items[2]), (index.Value, item.Value));
        Assert.IsEmpty(written, "the source is not told of the tab shown meanwhile");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AnItemBoundBeforeTheTabs_SelectsItsTab(bool oneByOne)
    {
        var items = CreateTabs(3);
        var index = new ObservableValue<int>(-1);
        var item = new ObservableValue<object?>(items[2]);
        var written = new List<object?>();
        item.Changed += () => written.Add(item.Value);
        var tabs = new TabControl();
        tabs.SetBinding(TabControl.SelectedItemProperty, item);
        tabs.SetBinding(TabControl.SelectedIndexProperty, index, BindingMode.TwoWay);

        Add(tabs, items, oneByOne);

        Assert.AreEqual((2, (object?)items[2]), (tabs.SelectedIndex, tabs.SelectedItem));
        Assert.AreEqual((2, (object?)items[2]), (index.Value, item.Value));
        Assert.IsEmpty(written, "the source is not told of the tab shown meanwhile");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ASelectionAssignedBeforeTheTabs_SelectsItsTab(bool bound)
    {
        var items = CreateTabs(3);
        var index = new ObservableValue<int>(-1);
        var byIndex = new TabControl();
        var byItem = new TabControl();
        if (bound)
        {
            byIndex.SetBinding(TabControl.SelectedIndexProperty, index, BindingMode.TwoWay);
        }

        byIndex.SelectedIndex = 1;
        byIndex.TabItems(items);
        Assert.AreSame(items[1], byIndex.SelectedItem);
        Assert.AreEqual(bound ? 1 : -1, index.Value);

        byIndex.ClearTabs();
        byItem.SelectedItem = items[2];
        byItem.TabItems(items);
        Assert.AreEqual(2, byItem.SelectedIndex);
    }

    [TestMethod]
    public void WithoutTheTabAskedFor_TheFirstIsShownAndTheSourceKeepsItsValue()
    {
        var items = CreateTabs(4);
        var index = new ObservableValue<int>(3);
        var shown = new List<object?>();
        var tabs = new TabControl();
        tabs.SelectionChanged += shown.Add;
        tabs.SetBinding(TabControl.SelectedIndexProperty, index, BindingMode.TwoWay);
        Assert.IsEmpty(shown, "nothing is selected yet");

        tabs.AddTabs(items[0], items[1]);
        Assert.AreEqual((0, (object?)items[0], 3), (tabs.SelectedIndex, tabs.SelectedItem, index.Value));

        tabs.RemoveTabAt(0);
        Assert.AreEqual((0, (object?)items[1], 3), (tabs.SelectedIndex, tabs.SelectedItem, index.Value));

        tabs.ClearTabs();
        Assert.AreEqual((null, 3), (tabs.SelectedItem, index.Value));

        tabs.AddTabs(items);
        Assert.AreEqual((3, (object?)items[3], 3), (tabs.SelectedIndex, tabs.SelectedItem, index.Value));
        CollectionAssert.AreEqual(new object?[] { items[0], null, items[3] }, shown);
    }

    [TestMethod]
    public void AnIndexBoundWithOnlySomeOfTheTabs_SelectsItsTabOnceItIsAdded()
    {
        var items = CreateTabs(3);
        var index = new ObservableValue<int>(2);
        var tabs = new TabControl();
        tabs.AddTab(items[0]);
        tabs.SetBinding(TabControl.SelectedIndexProperty, index, BindingMode.TwoWay);

        tabs.AddTab(items[1]);
        Assert.AreEqual((0, 2), (tabs.SelectedIndex, index.Value));

        tabs.AddTab(items[2]);
        Assert.AreEqual((2, (object?)items[2], 2), (tabs.SelectedIndex, tabs.SelectedItem, index.Value));
    }

    [TestMethod]
    public void AnotherSelectionMeanwhile_ReplacesTheOneAskedFor()
    {
        var items = CreateTabs(3);
        var index = new ObservableValue<int>(2);
        var item = new ObservableValue<object?>(items[2]);
        var bySource = new TabControl();
        bySource.SetBinding(TabControl.SelectedIndexProperty, index, BindingMode.TwoWay);
        bySource.AddTab(items[0]);
        index.Value = 0;
        bySource.AddTabs(items[1], items[2]);
        Assert.AreEqual((0, 0), (bySource.SelectedIndex, index.Value));
        bySource.ClearTabs();

        var byUser = new TabControl();
        byUser.SetBinding(TabControl.SelectedItemProperty, item);
        byUser.AddTab(items[0]);
        byUser.SelectFromAutomation(0);
        Assert.AreSame(items[0], item.Value, "the tab shown meanwhile is chosen");
        byUser.AddTabs(items[1], items[2]);
        Assert.AreEqual((0, (object?)items[0]), (byUser.SelectedIndex, item.Value));
    }

    [TestMethod]
    public void WithNothingAskedFor_TheSourceIsToldOfTheFirstTab()
    {
        var items = CreateTabs(2);
        var index = new ObservableValue<int>(-1);
        var tabs = new TabControl();
        tabs.SetBinding(TabControl.SelectedIndexProperty, index, BindingMode.TwoWay);

        tabs.AddTabs(items);

        Assert.AreEqual((0, 0), (tabs.SelectedIndex, index.Value));

        tabs.SelectedIndex = 7;
        Assert.AreEqual((-1, -1), (tabs.SelectedIndex, index.Value), "an index with no tab selects nothing");
    }
}
