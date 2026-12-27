using System.Collections.ObjectModel;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Test.Controls;

// GridView.SelectedIndex and TreeView.SelectedNode/SelectedItem are bindable MewProperties
// kept in sync with the underlying selection model without divergence or reentrancy loops.
[TestClass]
public sealed class SelectionBindingTests
{
    [TestMethod]
    public void GridView_SelectedIndex_SetGetAndClamp()
    {
        var grid = new GridView();
        grid.ItemsSource = ItemsView.Create(new[] { "a", "b", "c" });

        Assert.AreEqual(-1, grid.SelectedIndex);

        grid.SelectedIndex = 1;
        Assert.AreEqual(1, grid.SelectedIndex);
        Assert.AreEqual("b", grid.SelectedItem);

        // Out-of-range is coerced by the core and written back to the property.
        grid.SelectedIndex = 99;
        Assert.AreEqual(2, grid.SelectedIndex);

        grid.SelectedIndex = -50;
        Assert.AreEqual(-1, grid.SelectedIndex);
    }

    [TestMethod]
    public void GridView_SelectionChanged_GetterFreshInHandler()
    {
        var grid = new GridView();
        grid.ItemsSource = ItemsView.Create(new[] { "a", "b", "c" });

        int observed = -99;
        grid.SelectionChanged += _ => observed = grid.SelectedIndex;

        grid.SelectedIndex = 2;
        Assert.AreEqual(2, observed);
    }

    [TestMethod]
    public void GridView_ItemsSource_ResetsSelectionProperty()
    {
        var grid = new GridView();
        grid.ItemsSource = ItemsView.Create(new[] { "a", "b", "c" });
        grid.SelectedIndex = 2;
        Assert.AreEqual(2, grid.SelectedIndex);

        // A wholesale replacement with unrelated items clears selection; the bindable
        // property must not stay stale at 2.
        grid.ItemsSource = ItemsView.Create(new[] { "x", "y", "z" });
        Assert.AreEqual(-1, grid.SelectedIndex);
    }

    [TestMethod]
    public void GridView_TwoWayBinding_SelectedIndex()
    {
        var grid = new GridView();
        grid.ItemsSource = ItemsView.Create(new[] { "a", "b", "c" });

        var source = new ObservableValue<int>(0);
        grid.SetBinding(GridView.SelectedIndexProperty, source);

        // source -> control
        source.Value = 2;
        Assert.AreEqual(2, grid.SelectedIndex);
        Assert.AreEqual("c", grid.SelectedItem);

        source.Value = 99;
        Assert.AreEqual(2, grid.SelectedIndex);
        Assert.AreEqual(99, source.Value, "a Binding push is not a target commit");

        // selection model -> source (the control's input path)
        grid.ItemsSource.SelectedIndex = 1;
        Assert.AreEqual(1, source.Value);
    }

    [TestMethod]
    public void GridView_ForwardBinding_FlowsToSelectedIndex()
    {
        var grid = new GridView();
        grid.ItemsSource = ItemsView.Create(new[] { "a", "b", "c" });

        // Property-to-property forward binding writes the Binding slot, so it drives the
        // control's selection without replacing an explicit Local value.
        var source = new IndexSource();
        grid.SetBinding(GridView.SelectedIndexProperty, source, IndexSource.ValueProperty);

        source.Value = 2;
        Assert.AreEqual(2, grid.SelectedIndex);
        Assert.AreEqual("c", grid.SelectedItem);
    }

    [TestMethod]
    public void TreeView_SelectedItem_SetGet()
    {
        var tree = new TreeView();
        var nodes = new[] { new Node("n0"), new Node("n1"), new Node("n2") };
        tree.ItemsSource = TreeItemsView.Create<Node>(
            nodes, node => node.Children, textSelector: node => node.Name);

        tree.SelectedItem = nodes[1];
        Assert.AreSame(nodes[1], tree.SelectedItem);

        tree.SelectedItem = null;
        Assert.IsNull(tree.SelectedItem);
    }

    [TestMethod]
    public void TreeView_SelectionChanged_EventAndFreshGetter()
    {
        var tree = new TreeView();
        var nodes = new[] { new Node("n0"), new Node("n1") };
        tree.ItemsSource = TreeItemsView.Create<Node>(
            nodes, node => node.Children, textSelector: node => node.Name);

        object? observed = "sentinel";
        tree.SelectionChanged += _ => observed = tree.SelectedItem;

        tree.SelectedItem = nodes[1];
        Assert.AreSame(nodes[1], observed);
    }

    [TestMethod]
    public void TreeView_TwoWayBinding_SelectedItem()
    {
        var tree = new TreeView();
        var nodes = new[] { new Node("n0"), new Node("n1") };
        tree.ItemsSource = TreeItemsView.Create<Node>(
            nodes, node => node.Children, textSelector: node => node.Name);

        var source = new ObservableValue<object?>(null);
        tree.SetBinding(TreeView.SelectedItemProperty, source);

        // source -> control
        source.Value = nodes[1];
        Assert.AreSame(nodes[1], tree.SelectedItem);

        // selection model -> source (the control's input path)
        tree.ItemsSource.SelectedItem = nodes[0];
        Assert.AreSame(nodes[0], source.Value);
    }

    [TestMethod]
    public void ListBox_SelectedItem_SetGetAndSyncsWithIndex()
    {
        var list = new ListBox { ItemsSource = ItemsView.Create(new[] { "a", "b", "c" }) };

        list.SelectedItem = "b";
        Assert.AreEqual("b", list.SelectedItem);
        Assert.AreEqual(1, list.SelectedIndex);

        list.SelectedIndex = 2;
        Assert.AreEqual("c", list.SelectedItem);

        // An item not in the source is rejected; SelectedItem self-corrects to the real selection.
        list.SelectedItem = "zzz";
        Assert.AreEqual(2, list.SelectedIndex);
        Assert.AreEqual("c", list.SelectedItem);
    }

    [TestMethod]
    public void GridView_SelectedItem_SetGetAndSyncsWithIndex()
    {
        var grid = new GridView();
        grid.ItemsSource = ItemsView.Create(new[] { "a", "b", "c" });

        grid.SelectedItem = "b";
        Assert.AreEqual("b", grid.SelectedItem);
        Assert.AreEqual(1, grid.SelectedIndex);

        grid.SelectedIndex = 2;
        Assert.AreEqual("c", grid.SelectedItem);
    }

    [TestMethod]
    public void ListBox_SelectedItem_TwoWayBinding()
    {
        var list = new ListBox { ItemsSource = ItemsView.Create(new[] { "a", "b", "c" }) };
        var source = new ObservableValue<object?>(null);
        list.SetBinding(ListBox.SelectedItemProperty, source);

        source.Value = "c";
        Assert.AreEqual("c", list.SelectedItem);
        Assert.AreEqual(2, list.SelectedIndex);

        list.ItemsSource.SelectedIndex = 0;
        Assert.AreEqual("a", source.Value);
    }

    private static readonly string[] _letters = ["a", "b", "c"];

    private static (string Name, Control Control, MewProperty<int> Index, MewProperty<object?> Item)[] Selectors() =>
    [
        ("ListBox", new ListBox { ItemsSource = ItemsView.Create(_letters) }, ListBox.SelectedIndexProperty, ListBox.SelectedItemProperty),
        ("ListBox extended", new ListBox { SelectionMode = ItemsSelectionMode.Extended, ItemsSource = ItemsView.Create(_letters) }, ListBox.SelectedIndexProperty, ListBox.SelectedItemProperty),
        ("ComboBox", new ComboBox { ItemsSource = ItemsView.Create(_letters) }, ComboBox.SelectedIndexProperty, ComboBox.SelectedItemProperty),
        ("GridView", new GridView { ItemsSource = ItemsView.Create(_letters) }, GridView.SelectedIndexProperty, GridView.SelectedItemProperty),
    ];

    [TestMethod]
    public void OnlyTheItemBound_KeysAndIndexAssignmentsReachTheSource()
    {
        foreach (var (name, control, index, item) in Selectors())
        {
            var source = new ObservableValue<object?>("a");
            control.SetBinding(item, source);

            control.RaiseKeyDown(new KeyEventArgs(Key.Down, 0));
            Assert.AreEqual("b", source.Value, $"{name}: a key press");

            control.SetValue(index, 2);
            Assert.AreEqual("c", source.Value, $"{name}: an assignment to the index");

            source.Value = "a";
            Assert.AreEqual(0, control.GetValue(index), $"{name}: the binding ended");
        }
    }

    [TestMethod]
    public void OnlyTheIndexBound_ItemAssignmentsReachTheSource()
    {
        foreach (var (name, control, index, item) in Selectors())
        {
            var source = new ObservableValue<int>(0);
            control.SetBinding(index, source, BindingMode.TwoWay);

            control.SetValue(item, "c");
            Assert.AreEqual(2, source.Value, name);
        }
    }

    [TestMethod]
    public void IndexAndItemBoundTogether_KeepTheSelectionOfTheirSources()
    {
        foreach (bool indexFirst in new[] { true, false })
        {
            foreach (var (name, control, index, item) in Selectors())
            {
                var indexSource = new ObservableValue<int>(1);
                var itemSource = new ObservableValue<object?>("b");
                if (indexFirst)
                {
                    control.SetBinding(index, indexSource, BindingMode.TwoWay);
                    control.SetBinding(item, itemSource);
                }
                else
                {
                    control.SetBinding(item, itemSource);
                    control.SetBinding(index, indexSource, BindingMode.TwoWay);
                }

                Assert.AreEqual((1, (object?)"b"), (control.GetValue(index), control.GetValue(item)), $"{name}, index first: {indexFirst}");

                control.SetValue(index, 2);
                Assert.AreEqual((2, (object?)"c"), (indexSource.Value, itemSource.Value), $"{name}, index first: {indexFirst}");
            }
        }
    }

    [TestMethod]
    public void AnAssignmentTheControlCorrects_LeavesTheCorrectedSelectionInTheSource()
    {
        foreach (var (name, control, index, item) in Selectors())
        {
            var indexSource = new ObservableValue<int>(0);
            var itemSource = new ObservableValue<object?>("a");
            control.SetBinding(index, indexSource, BindingMode.TwoWay);
            control.SetBinding(item, itemSource);

            control.SetValue(index, 99);
            Assert.AreEqual((2, (object?)"c"), (indexSource.Value, itemSource.Value), $"{name}: an index past the end");

            control.SetValue(item, "not in the list");
            Assert.AreEqual(
                (control.GetValue(index), control.GetValue(item)),
                (indexSource.Value, itemSource.Value),
                $"{name}: an item the list does not have");
        }
    }

    [TestMethod]
    public void TabControl_AssigningEitherProperty_ReachesTheSourceOfTheOther()
    {
        var tabs = new TabControl();
        var first = new TabItem { Header = new TextBlock(), Content = new Border() };
        var second = new TabItem { Header = new TextBlock(), Content = new Border() };
        tabs.AddTabs(first, second);
        var index = new ObservableValue<int>(0);
        var item = new ObservableValue<object?>(first);
        tabs.SetBinding(TabControl.SelectedIndexProperty, index, BindingMode.TwoWay);
        tabs.SetBinding(TabControl.SelectedItemProperty, item);

        tabs.SelectedIndex = 1;
        Assert.AreSame(second, item.Value);

        tabs.SelectedItem = first;
        Assert.AreEqual(0, index.Value);

        tabs.RemoveTabAt(0);
        Assert.AreSame(second, tabs.SelectedItem);
        Assert.AreEqual((0, (object?)second), (index.Value, item.Value), "the tab behind the same index changed");
    }

    [TestMethod]
    public void TreeView_AssigningTheItem_ReachesTheSourceOfTheNode()
    {
        var nodes = new[] { new TreeViewNode("n0"), new TreeViewNode("n1") };
        var tree = new TreeView().ItemsSource(nodes);
        var node = new ObservableValue<TreeViewNode?>(null);
        tree.SetBinding(TreeView.SelectedNodeProperty, node);

        tree.SelectedItem = nodes[1];

        Assert.AreSame(nodes[1], node.Value);
    }

    [TestMethod]
    public void ACurrentValueOfOneProperty_LeavesTheSourceOfTheOtherAlone()
    {
        foreach (var (name, control, index, item) in Selectors())
        {
            var source = new ObservableValue<object?>("a");
            control.SetBinding(item, source);

            control.SetCurrentValue(index, 2);
            Assert.AreEqual(((object?)"c", (object?)"a"), (control.GetValue(item), source.Value), name);
        }

        var tabs = new TabControl();
        var first = new TabItem { Header = new TextBlock(), Content = new Border() };
        var second = new TabItem { Header = new TextBlock(), Content = new Border() };
        tabs.AddTabs(first, second);
        var tab = new ObservableValue<object?>(first);
        tabs.SetBinding(TabControl.SelectedItemProperty, tab);
        tabs.SetCurrentValue(TabControl.SelectedIndexProperty, 1);
        Assert.AreEqual(((object?)second, (object?)first), (tabs.SelectedItem, tab.Value));

        var node = new TreeViewNode("n0");
        var tree = new TreeView().ItemsSource([node]);
        var selected = new ObservableValue<object?>(null);
        tree.SetBinding(TreeView.SelectedItemProperty, selected);
        tree.SetCurrentValue(TreeView.SelectedNodeProperty, node);
        Assert.AreEqual(((object?)node, null), (tree.SelectedItem, selected.Value));

        var calendar = new Calendar();
        var month = new ObservableValue<DateTime>(new DateTime(2026, 1, 1));
        calendar.SetBinding(Calendar.DisplayDateProperty, month, BindingMode.TwoWay);
        calendar.SetCurrentValue(Calendar.SelectedDateProperty, new DateTime(2026, 5, 5));
        Assert.AreEqual((5, 1), (calendar.DisplayDate.Month, month.Value.Month));
    }

    [TestMethod]
    public void ListBox_SelectedItems_ReflectsSelection()
    {
        var list = new ListBox { ItemsSource = ItemsView.Create(new[] { "a", "b", "c" }) };
        Assert.IsEmpty(list.SelectedItems);

        list.SelectedIndex = 1;
        Assert.HasCount(1, list.SelectedItems);
        Assert.AreEqual("b", list.SelectedItems[0]);

        list.SelectedIndex = -1;
        Assert.IsEmpty(list.SelectedItems);
    }

    [TestMethod]
    public void SelectedItem_IsFreshInSelectionChangedHandler_OnProgrammaticSet()
    {
        // Regression: a consumer that reads the control's SelectedItem getter inside the
        // SelectionChanged handler (e.g. NavigationView.UpdateContent) must see the new item,
        // not a stale value, even when selection was set programmatically via SelectedIndex.
        var list = new ListBox { ItemsSource = ItemsView.Create(new[] { "a", "b", "c" }) };
        object? observed = "sentinel";
        list.SelectionChanged += _ => observed = list.SelectedItem;

        list.SelectedIndex = 1;
        Assert.AreEqual("b", observed);
    }

    [TestMethod]
    public void RemovingSelectedLastItem_DoesNotThrow()
    {
        // Regression: removing the selected last item fires SelectionChanged before the view has
        // remapped its selected set, so the SelectedItems projection briefly saw an out-of-range
        // index and threw from GetItem.
        var data = new ObservableCollection<string> { "a", "b", "c" };
        var list = new ListBox { ItemsSource = ItemsView.Create(data) };
        list.SelectedIndex = 2;

        data.RemoveAt(2);

        Assert.IsLessThan(2, list.SelectedIndex);
        foreach (var item in list.SelectedItems)
            Assert.IsTrue(data.Contains(item));
    }

    [TestMethod]
    public void MultiSelect_CollectionMutations_StayConsistent()
    {
        var data = new ObservableCollection<string> { "a", "b", "c", "d" };
        var list = new ListBox { ItemsSource = ItemsView.Create(data) };
        list.SelectionMode = ItemsSelectionMode.Multiple;
        list.SelectRange(1, 3);

        data.RemoveAt(3);
        foreach (var item in list.SelectedItems)
            Assert.IsTrue(data.Contains(item));

        data.Insert(0, "z");
        foreach (var item in list.SelectedItems)
            Assert.IsTrue(data.Contains(item));

        data.Clear();
        Assert.IsEmpty(list.SelectedItems);
        Assert.AreEqual(-1, list.SelectedIndex);
    }

    [TestMethod]
    public void Selector_Interfaces_AreSatisfied()
    {
        var list = new ListBox { ItemsSource = ItemsView.Create(new[] { "a", "b", "c" }) };

        ISelector sel = list;
        sel.SelectedItem = "b";
        Assert.AreEqual("b", sel.SelectedItem);

        IIndexedSelector indexed = list;
        indexed.SelectedIndex = 2;
        Assert.AreEqual(2, indexed.SelectedIndex);

        IMultiSelector multi = list;
        multi.SelectionMode = ItemsSelectionMode.Multiple;
        multi.SelectAll();
        Assert.HasCount(3, multi.SelectedItems);
        Assert.IsTrue(multi.IsSelected(0));
        multi.ClearSelection();
        Assert.IsEmpty(multi.SelectedIndices);

        // TreeView is a multi-selector but not an indexed selector (node-based).
        var tree = new TreeView();
        Assert.IsInstanceOfType<ISelector>(tree);
        Assert.IsInstanceOfType<IMultiSelector>(tree);
        Assert.IsNotInstanceOfType<IIndexedSelector>(tree);
    }

    [TestMethod]
    public void ListBox_MultiSelect_OperationsAndProjection()
    {
        var list = new ListBox { ItemsSource = ItemsView.Create(new[] { "a", "b", "c" }) };
        list.SelectionMode = ItemsSelectionMode.Multiple;

        list.SelectAll();
        Assert.HasCount(3, list.SelectedIndices);
        Assert.HasCount(3, list.SelectedItems);
        Assert.IsTrue(list.IsSelected(0));
        Assert.IsTrue(list.IsSelected(2));

        list.ClearSelection();
        Assert.IsEmpty(list.SelectedItems);
        Assert.IsFalse(list.IsSelected(1));

        list.SelectRange(1, 2);
        Assert.HasCount(2, list.SelectedItems);
        Assert.AreEqual("b", list.SelectedItems[0]);
        Assert.AreEqual("c", list.SelectedItems[1]);
        Assert.IsFalse(list.IsSelected(0));
    }

    [TestMethod]
    public void GridView_SelectionMode_SetGetAndPersistsAcrossSourceSwap()
    {
        var grid = new GridView();
        grid.ItemsSource = ItemsView.Create(new[] { "a", "b", "c" });
        Assert.AreEqual(ItemsSelectionMode.Single, grid.SelectionMode);

        grid.SelectionMode = ItemsSelectionMode.Multiple;
        Assert.AreEqual(ItemsSelectionMode.Multiple, grid.SelectionMode);

        // Mode is a control-level setting; it survives a wholesale source swap.
        grid.ItemsSource = ItemsView.Create(new[] { "x", "y", "z" });
        Assert.AreEqual(ItemsSelectionMode.Multiple, grid.SelectionMode);
    }

    [TestMethod]
    public void ListBox_SelectionMode_SourceBinding()
    {
        var list = new ListBox();
        var source = new ObservableValue<ItemsSelectionMode>(ItemsSelectionMode.Single);
        list.SetBinding(ListBox.SelectionModeProperty, source);

        source.Value = ItemsSelectionMode.Multiple;
        Assert.AreEqual(ItemsSelectionMode.Multiple, list.SelectionMode);
    }

    private sealed class IndexSource : MewObject
    {
        public static readonly MewProperty<int> ValueProperty =
            MewProperty<int>.Register<IndexSource>(nameof(Value), 0);

        public int Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }
    }

    private sealed class Node
    {
        public Node(string name) => Name = name;
        public string Name { get; }
        public List<Node> Children { get; } = [];
    }
}
