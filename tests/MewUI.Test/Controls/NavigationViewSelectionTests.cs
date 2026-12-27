using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>The selection of a <see cref="NavigationView"/> spans two lists and binds as one value.</summary>
[TestClass]
public sealed class NavigationViewSelectionTests
{
    private static readonly string[] ITEMS = ["Home", "Files", "Settings"];
    private static readonly string[] FOOTER = ["Account", "About"];

    private static void Click(NavigationView view, NavigationList list, int index)
    {
        var window = HeadlessWindow.Create(1400, 500);
        window.Content = view;
        window.PerformLayout();
        var row = (ItemContainer)VisualTree.Find(list, element => element is ItemContainer container && container.Index == index)!;
        window.SendClick(row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window));
    }

    [TestMethod]
    public void ASourceSelectsAnItem_AndAClickReachesTheSource()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var index = new ObservableValue<int>(1);
        var item = new ObservableValue<object?>(null);
        var view = new NavigationView().Items(ITEMS).FooterItems(FOOTER);
        view.SetBinding(NavigationView.SelectedIndexProperty, index);
        Assert.AreEqual((1, (object?)"Files"), (view.SelectedIndex, view.SelectedItem));
        Assert.AreEqual(1, view.Pane.SelectedIndex);

        view.SetBinding(NavigationView.SelectedItemProperty, item);
        item.Value = "Home";
        Assert.AreEqual((0, 0), (view.SelectedIndex, index.Value));

        Click(view, view.Pane, 2);
        Assert.AreEqual((2, (object?)"Settings"), (index.Value, item.Value));
    }

    [TestMethod]
    public void AFooterItem_IsSelectedThroughTheItem_AndClearsTheMainList()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var item = new ObservableValue<object?>("Home");
        var view = new NavigationView().Items(ITEMS).FooterItems(FOOTER);
        view.SetBinding(NavigationView.SelectedItemProperty, item);
        var changes = new List<object?>();
        view.SelectionChanged += changes.Add;

        item.Value = "About";
        Assert.AreEqual((-1, 1), (view.SelectedIndex, view.FooterPane.SelectedIndex));

        Click(view, view.FooterPane, 0);
        Assert.AreEqual("Account", item.Value);
        Assert.AreEqual(-1, view.Pane.SelectedIndex);
        CollectionAssert.AreEqual(new object?[] { "About", "Account" }, changes);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ASelectionBoundBeforeTheItems_WaitsForThem(bool byIndex)
    {
        var index = new ObservableValue<int>(byIndex ? 2 : -1);
        var item = new ObservableValue<object?>(byIndex ? null : "Settings");
        var view = new NavigationView();
        if (byIndex)
        {
            view.SetBinding(NavigationView.SelectedIndexProperty, index);
        }
        else
        {
            view.SetBinding(NavigationView.SelectedItemProperty, item);
        }

        view.Items(ITEMS);

        Assert.AreEqual((2, (object?)"Settings"), (view.SelectedIndex, view.SelectedItem));
        Assert.AreEqual(byIndex ? 2 : -1, index.Value);
        Assert.AreEqual(byIndex ? null : "Settings", item.Value);
    }

    [TestMethod]
    public void AnItemOfNeitherList_IsSelectedOnceItIsThere()
    {
        var items = new System.Collections.ObjectModel.ObservableCollection<string>(ITEMS);
        var item = new ObservableValue<object?>("Later");
        var view = new NavigationView().Items(items);
        view.SetBinding(NavigationView.SelectedItemProperty, item);
        Assert.AreEqual((-1, (object?)null), (view.SelectedIndex, view.SelectedItem));

        items.Add("Later");

        Assert.AreEqual((3, (object?)"Later"), (view.SelectedIndex, view.SelectedItem));
        Assert.AreEqual("Later", item.Value);
    }

    [TestMethod]
    public void AnElementBoundToTheSelection_ShowsTheOneMadeWhileAnotherIsReported()
    {
        var view = new NavigationView().Items(["a", "b", "c"]);
        var follower = new ListBox { ItemsSource = ItemsView.Create(new[] { "a", "b", "c" }) };
        follower.SetBinding(ListBox.SelectedIndexProperty, view, NavigationView.SelectedIndexProperty, BindingMode.OneWay);
        view.SelectionChanged += item => view.SelectedIndex = Equals(item, "c") ? 0 : view.SelectedIndex;

        view.SelectedIndex = 2;

        Assert.AreEqual((0, 0), (view.SelectedIndex, follower.SelectedIndex));
    }

    [TestMethod]
    [DataRow("index")]
    [DataRow("item")]
    [DataRow("key")]
    [DataRow("click")]
    [DataRow("footer")]
    public void AnExceptionOfAPageOrAHandler_ReachesWhoeverSelected(string way)
    {
        if (way == "click" && !OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (bool byPage in new[] { true, false })
        {
            Element Build(string text) => byPage && text != "Home" ? throw new InvalidOperationException(text) : new Border();
            var view = new NavigationView().Items(ITEMS, text => text, content: Build).FooterItems(FOOTER, text => text, content: Build);
            view.SelectedIndex = 0;
            if (!byPage)
            {
                view.SelectionChanged += item => throw new InvalidOperationException((string?)item);
            }

            string expected = way == "footer" ? "Account" : "Files";
            var failure = Assert.ThrowsExactly<InvalidOperationException>(() =>
            {
                switch (way)
                {
                    case "index":
                        view.SelectedIndex = 1;
                        break;
                    case "item":
                        view.SelectedItem = "Files";
                        break;
                    case "key":
                        view.Pane.RaiseKeyDown(new KeyEventArgs(Key.Down, 0));
                        break;
                    case "click":
                        Click(view, view.Pane, 1);
                        break;
                    default:
                        view.SelectedItem = "Account";
                        break;
                }
            });

            Assert.AreEqual(expected, failure.Message);
            Assert.AreEqual((expected, view.SelectedIndex), (view.SelectedItem, view.Pane.SelectedIndex), $"by the page: {byPage}");
        }
    }

    [TestMethod]
    public void AnAssignmentToABoundSelection_PassesTheExceptionOn_AndTheSourceKeepsTheValue()
    {
        var index = new ObservableValue<int>(0);
        var view = new NavigationView().Items(ITEMS);
        view.SetBinding(NavigationView.SelectedIndexProperty, index);
        view.SelectionChanged += _ => throw new InvalidOperationException();

        Assert.ThrowsExactly<InvalidOperationException>(() => view.SelectedIndex = 1);

        Assert.AreEqual((1, 1, 1), (view.SelectedIndex, view.Pane.SelectedIndex, index.Value));
    }

    [TestMethod]
    public void ASourceBoundToThePane_AndTheViewStayAtOneSelection()
    {
        var index = new ObservableValue<int>(0);
        var item = new ObservableValue<object?>(null);
        var view = new NavigationView().Items(ITEMS);
        view.SetBinding(NavigationView.SelectedItemProperty, item);
        view.Pane.SetBinding(SelectingItemsControl.SelectedIndexProperty, index);
        Assert.AreEqual((0, (object?)"Home"), (view.SelectedIndex, item.Value));

        view.SelectedIndex = 2;
        Assert.AreEqual((2, 2, 2), (view.SelectedIndex, view.Pane.SelectedIndex, index.Value));

        index.Value = 1;
        Assert.AreEqual((1, 1, (object?)"Files", (object?)"Files"), (view.SelectedIndex, view.Pane.SelectedIndex, view.SelectedItem, item.Value));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AViewGivenOtherItems_AndItsPaneStayAtOneSelection(bool isBound)
    {
        var item = new ObservableValue<object?>("Settings");
        var view = new NavigationView().Items(ITEMS);
        if (isBound)
        {
            view.SetBinding(NavigationView.SelectedItemProperty, item);
        }
        else
        {
            view.SelectedIndex = 2;
        }

        view.BeginProtectingSources();
        try
        {
            view.Items(["Settings", "Home"]);
        }
        finally
        {
            MewObject.EndProtectingSources();
        }

        Assert.AreEqual(isBound ? (0, 0, "Settings") : (-1, -1, (object?)null), (view.SelectedIndex, view.Pane.SelectedIndex, view.SelectedItem));
        Assert.AreEqual("Settings", item.Value);
    }

    [TestMethod]
    public void AnItemInsertedBeforeTheSelectedOne_ReportsNoOtherItem()
    {
        var items = new System.Collections.ObjectModel.ObservableCollection<string>(ITEMS);
        var view = new NavigationView().Items(items);
        view.SelectedIndex = 99;
        var changes = new List<object?>();
        view.SelectionChanged += changes.Add;

        items.Insert(0, "First");

        Assert.AreEqual((3, 3, (object?)"Settings"), (view.SelectedIndex, view.Pane.SelectedIndex, view.SelectedItem));
        Assert.IsTrue(changes.All(item => Equals(item, "Settings")), string.Join(", ", changes));
    }
}
