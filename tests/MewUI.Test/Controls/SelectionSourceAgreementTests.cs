using System.Collections.ObjectModel;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A control with an index and an item bound to separate sources keeps both sources at the selection it shows,
/// whichever of them changes and whichever refuses.
/// </summary>
[TestClass]
public sealed class SelectionSourceAgreementTests
{
    private const string LIST_BOX = "ListBox";
    private const string EXTENDED_LIST_BOX = "ListBox extended";
    private const string COMBO_BOX = "ComboBox";
    private const string GRID_VIEW = "GridView";
    private const string TREE_VIEW = "TreeView";
    private const string TAB_CONTROL = "TabControl";
    private const string NAVIGATION_VIEW = "NavigationView";
    private const string ELEMENT = "ListBox bound to an element";
    private const string CONVERTING_ELEMENT = "ListBox bound to an element through a converter";
    private const string SOURCE_ELEMENT = "element a ListBox is bound to";
    private const string TEMPLATE_PART = "ListBox in a template";
    private const string TEMPLATED_CONTROL = "control with a ListBox in its template";

    /// <summary>A control that has a selection and leaves showing it to a list.</summary>
    private sealed class Holder : Control
    {
        public static readonly MewProperty<int> IndexProperty =
            MewProperty<int>.Register<Holder>("Index", -1, MewPropertyOptions.BindsTwoWayByDefault);

        public static readonly MewProperty<object?> ItemProperty =
            MewProperty<object?>.Register<Holder>("Item", null, MewPropertyOptions.BindsTwoWayByDefault);
    }

    private static Selector CreateHeld(string name, string[] letters)
    {
        var list = new ListBox();
        var holder = new Holder();
        switch (name)
        {
            case TEMPLATE_PART:
            case TEMPLATED_CONTROL:
                holder.Template = new DelegateControlTemplate<Holder>((control, context) =>
                {
                    context.Bind(list, ListBox.SelectedIndexProperty, Holder.IndexProperty, BindingMode.TwoWay);
                    context.Bind(list, ListBox.SelectedItemProperty, Holder.ItemProperty, BindingMode.TwoWay);
                    list.ItemsSource = ItemsView.Create(letters);
                    return list;
                });
                var window = HeadlessWindow.Create(200, 200);
                window.Content = holder;
                window.PerformLayout();
                break;

            case CONVERTING_ELEMENT:
                list.ItemsSource = ItemsView.Create(letters);
                list.SetBinding(ListBox.SelectedIndexProperty, holder, Holder.IndexProperty, static index => index, static index => index);
                list.SetBinding(ListBox.SelectedItemProperty, holder, Holder.ItemProperty, static item => item, static item => item);
                break;

            default:
                list.ItemsSource = ItemsView.Create(letters);
                list.SetBinding(ListBox.SelectedIndexProperty, holder, Holder.IndexProperty);
                list.SetBinding(ListBox.SelectedItemProperty, holder, Holder.ItemProperty);
                break;
        }

        bool assignsHolder = name is SOURCE_ELEMENT or TEMPLATED_CONTROL;
        var selector = new Selector
        {
            Items = letters,
            BindIndex = source => holder.SetBinding(Holder.IndexProperty, source, BindingMode.TwoWay),
            BindItem = source => holder.SetBinding(Holder.ItemProperty, source),
            AssignIndex = value => (assignsHolder ? (Control)holder : list).SetValue(assignsHolder ? Holder.IndexProperty : ListBox.SelectedIndexProperty, value),
            AssignItem = value => (assignsHolder ? (Control)holder : list).SetValue(assignsHolder ? Holder.ItemProperty : ListBox.SelectedItemProperty, value),
            SelectNext = () => list.RaiseKeyDown(new KeyEventArgs(Key.Down, 0)),
            Read = () => (holder.GetValue(Holder.IndexProperty), holder.GetValue(Holder.ItemProperty),
                list.SelectedIndex == list.ItemsSource.SelectedIndex && Equals(list.SelectedItem, holder.GetValue(Holder.ItemProperty)) ? list.SelectedIndex : -99),
        };
        list.SelectionChanged += selector.OnChanged;
        return selector;
    }

    /// <summary>A control with three items, whose selection binds by its position and by its item.</summary>
    private sealed class Selector
    {
        public required object?[] Items { get; init; }
        public required Action<ObservableValue<int>> BindIndex { get; init; }
        public required Action<ObservableValue<object?>> BindItem { get; init; }
        public required Action<int> AssignIndex { get; init; }
        public required Action<object?> AssignItem { get; init; }

        /// <summary>Selects the next item the way a user does.</summary>
        public required Action SelectNext { get; init; }

        /// <summary>The selection of the properties and of what the control shows.</summary>
        public required Func<(int Index, object? Item, int Shown)> Read { get; init; }

        public List<object?> Changes { get; } = [];

        /// <summary>What an application does when a change is reported.</summary>
        public Action<object?>? Reported { get; set; }

        public void OnChanged(object? item)
        {
            Changes.Add(item);
            Reported?.Invoke(item);
        }
    }

    private static Selector Create(string name)
    {
        string[] letters = ["a", "b", "c"];
        switch (name)
        {
            case ELEMENT:
            case CONVERTING_ELEMENT:
            case SOURCE_ELEMENT:
            case TEMPLATE_PART:
            case TEMPLATED_CONTROL:
                return CreateHeld(name, letters);

            case LIST_BOX:
            case EXTENDED_LIST_BOX:
                var list = new ListBox { ItemsSource = ItemsView.Create(letters) };
                if (name == EXTENDED_LIST_BOX)
                {
                    list.SelectionMode = ItemsSelectionMode.Extended;
                }

                var listSelector = Create(list, letters, ListBox.SelectedIndexProperty, ListBox.SelectedItemProperty, () => list.ItemsSource.SelectedIndex);
                list.SelectionChanged += listSelector.OnChanged;
                return listSelector;

            case COMBO_BOX:
                var combo = new ComboBox { ItemsSource = ItemsView.Create(letters) };
                var comboSelector = Create(combo, letters, ComboBox.SelectedIndexProperty, ComboBox.SelectedItemProperty, () => combo.ItemsSource.SelectedIndex);
                combo.SelectionChanged += comboSelector.OnChanged;
                return comboSelector;

            case GRID_VIEW:
                var grid = new GridView { ItemsSource = ItemsView.Create(letters) };
                var gridSelector = Create(grid, letters, GridView.SelectedIndexProperty, GridView.SelectedItemProperty, () => grid.SelectedIndices.DefaultIfEmpty(-1).Single());
                grid.SelectionChanged += gridSelector.OnChanged;
                return gridSelector;

            case NAVIGATION_VIEW:
                var view = new NavigationView().Items(letters);
                var viewSelector = Create(view, letters, NavigationView.SelectedIndexProperty, NavigationView.SelectedItemProperty, () => view.Pane.ItemsSource.SelectedIndex, view.Pane);
                view.SelectionChanged += viewSelector.OnChanged;
                return viewSelector;

            case TAB_CONTROL:
                TabItem[] tabItems = [.. letters.Select(letter => new TabItem { Header = new TextBlock { Text = letter }, Content = new Border() })];
                var tabs = new TabControl();
                tabs.AddTabs(tabItems);
                var tabSelector = Create(tabs, tabItems, TabControl.SelectedIndexProperty, TabControl.SelectedItemProperty,
                    () => Array.FindIndex(tabItems, tab => ReferenceEquals(tab.Content, tabs.GetValue(TabControl.SelectedContentProperty))));
                tabs.SelectionChanged += tabSelector.OnChanged;
                return tabSelector;

            default:
                TreeViewNode[] nodes = [.. letters.Select(letter => new TreeViewNode(letter))];
                var tree = new TreeView().ItemsSource(nodes);
                var treeSelector = new Selector
                {
                    Items = nodes,
                    BindIndex = source => tree.SetBinding(TreeView.SelectedNodeProperty, source,
                        index => index < 0 ? null : nodes[index], node => Array.IndexOf(nodes, node)),
                    BindItem = source => tree.SetBinding(TreeView.SelectedItemProperty, source),
                    AssignIndex = index => tree.SelectedNode = nodes[index],
                    AssignItem = item => tree.SelectedItem = item,
                    SelectNext = () => tree.RaiseKeyDown(new KeyEventArgs(Key.Down, 0)),
                    Read = () => (Array.IndexOf(nodes, tree.SelectedNode), tree.SelectedItem, tree.ItemsSource.SelectedIndex),
                };
                tree.SelectionChanged += treeSelector.OnChanged;
                return treeSelector;
        }
    }

    private static Selector Create(
        Control control, object?[] items, MewProperty<int> index, MewProperty<object?> item, Func<int> shown, Control? keyTarget = null)
        => new()
        {
            Items = items,
            BindIndex = source => control.SetBinding(index, source, BindingMode.TwoWay),
            BindItem = source => control.SetBinding(item, source),
            AssignIndex = value => control.SetValue(index, value),
            AssignItem = value => control.SetValue(item, value),
            SelectNext = () => (keyTarget ?? control).RaiseKeyDown(new KeyEventArgs(control is TabControl ? Key.Right : Key.Down, 0)),
            Read = () => (control.GetValue(index), control.GetValue(item), shown()),
        };

    private static void AssertSelected(Selector selector, int index, ObservableValue<int> indexSource, ObservableValue<object?> itemSource, string message)
    {
        object? item = index < 0 ? null : selector.Items[index];
        Assert.AreEqual((index, item, index), selector.Read(), $"{message}: the control");
        Assert.AreEqual((index, item), (indexSource.Value, itemSource.Value), $"{message}: the sources");
    }

    [TestMethod]
    [DataRow(LIST_BOX)]
    [DataRow(EXTENDED_LIST_BOX)]
    [DataRow(COMBO_BOX)]
    [DataRow(GRID_VIEW)]
    [DataRow(TREE_VIEW)]
    [DataRow(TAB_CONTROL)]
    [DataRow(NAVIGATION_VIEW)]
    public void AChangeOfOneSource_ReachesTheOther(string name)
    {
        var selector = Create(name);
        var index = new ObservableValue<int>(0);
        var item = new ObservableValue<object?>(selector.Items[0]);
        selector.BindIndex(index);
        selector.BindItem(item);
        selector.Changes.Clear();

        item.Value = selector.Items[2];
        AssertSelected(selector, 2, index, item, "the item changed");

        index.Value = 1;
        AssertSelected(selector, 1, index, item, "the index changed");

        item.Value = null;
        AssertSelected(selector, -1, index, item, "the item was cleared");
        CollectionAssert.AreEqual(new[] { selector.Items[2], selector.Items[1], null }, selector.Changes);
    }

    [TestMethod]
    [DataRow(LIST_BOX)]
    [DataRow(COMBO_BOX)]
    [DataRow(GRID_VIEW)]
    [DataRow(TREE_VIEW)]
    [DataRow(TAB_CONTROL)]
    [DataRow(NAVIGATION_VIEW)]
    public void OfSourcesThatDiffer_TheOneBoundLastIsShownAndToldToTheOther(string name)
    {
        var selector = Create(name);
        var index = new ObservableValue<int>(1);
        var item = new ObservableValue<object?>(selector.Items[2]);

        selector.BindIndex(index);
        selector.BindItem(item);

        AssertSelected(selector, 2, index, item, name);
    }

    [TestMethod]
    [DataRow(LIST_BOX)]
    [DataRow(COMBO_BOX)]
    [DataRow(GRID_VIEW)]
    [DataRow(NAVIGATION_VIEW)]
    public void AnIndexPastTheEnd_StaysInItsSource_AndTheItemShownReachesTheOther(string name)
    {
        var selector = Create(name);
        var index = new ObservableValue<int>(0);
        var item = new ObservableValue<object?>("a");
        selector.BindIndex(index);
        selector.BindItem(item);

        index.Value = 99;

        Assert.AreEqual((2, (object?)"c", 2), selector.Read());
        Assert.AreEqual((99, (object?)"c"), (index.Value, item.Value));
    }

    [TestMethod]
    [DataRow(LIST_BOX)]
    [DataRow(EXTENDED_LIST_BOX)]
    [DataRow(COMBO_BOX)]
    [DataRow(GRID_VIEW)]
    [DataRow(TREE_VIEW)]
    [DataRow(TAB_CONTROL)]
    [DataRow(NAVIGATION_VIEW)]
    public void ASelectionASourceRefuses_IsNotShown(string name)
    {
        foreach (bool itemRefuses in new[] { true, false })
        {
            foreach (string way in new[] { "a key", "an assigned index", "an assigned item", "the other source" })
            {
                var selector = Create(name);
                object? last = selector.Items[2];
                ObservableValue<int> index = null!;
                ObservableValue<object?> item = null!;
                index = new ObservableValue<int>(1, value => !itemRefuses && value == 2 ? index.Value : value);
                item = new ObservableValue<object?>(selector.Items[1], value => itemRefuses && Equals(value, last) ? item.Value : value);
                selector.BindIndex(index);
                selector.BindItem(item);
                selector.Changes.Clear();

                switch (way)
                {
                    case "a key":
                        selector.SelectNext();
                        break;
                    case "an assigned index":
                        selector.AssignIndex(2);
                        break;
                    case "an assigned item":
                        selector.AssignItem(last);
                        break;
                    default:
                        if (itemRefuses)
                        {
                            index.Value = 2;
                        }
                        else
                        {
                            item.Value = last;
                        }

                        break;
                }

                string message = $"{way}, refused by the {(itemRefuses ? "item" : "index")}";
                AssertSelected(selector, 1, index, item, message);
                Assert.IsEmpty(selector.Changes, message);

                selector.AssignIndex(0);
                AssertSelected(selector, 0, index, item, $"{message}, then one it takes");
                CollectionAssert.AreEqual(new[] { selector.Items[0] }, selector.Changes, message);
            }
        }
    }

    [TestMethod]
    [DataRow(LIST_BOX)]
    [DataRow(COMBO_BOX)]
    [DataRow(GRID_VIEW)]
    [DataRow(TREE_VIEW)]
    [DataRow(TAB_CONTROL)]
    [DataRow(NAVIGATION_VIEW)]
    public void ASourceThatAnswersWithAnotherItem_SelectsThatOne(string name)
    {
        foreach (bool byKey in new[] { true, false })
        {
            var selector = Create(name);
            var index = new ObservableValue<int>(1);
            var item = new ObservableValue<object?>(selector.Items[1], value => Equals(value, selector.Items[2]) ? selector.Items[0] : value);
            selector.BindIndex(index);
            selector.BindItem(item);
            selector.Changes.Clear();

            if (byKey)
            {
                selector.SelectNext();
            }
            else
            {
                selector.AssignIndex(2);
            }

            AssertSelected(selector, 0, index, item, $"by key: {byKey}");
            CollectionAssert.AreEqual(new[] { selector.Items[0] }, selector.Changes, $"by key: {byKey}");
        }
    }

    [TestMethod]
    [DataRow(LIST_BOX)]
    [DataRow(COMBO_BOX)]
    [DataRow(GRID_VIEW)]
    [DataRow(TREE_VIEW)]
    [DataRow(TAB_CONTROL)]
    [DataRow(NAVIGATION_VIEW)]
    public void SourcesThatInsistOnDifferentItems_LeaveTheControlAtOneOfThem(string name)
    {
        var selector = Create(name);
        var index = new ObservableValue<int>(0, _ => 0);
        var item = new ObservableValue<object?>(null, _ => selector.Items[1]);
        selector.BindIndex(index);
        selector.BindItem(item);

        selector.SelectNext();
        selector.AssignIndex(2);

        var (shownIndex, shownItem, shown) = selector.Read();
        Assert.AreEqual((shown, selector.Items[shown]), (shownIndex, shownItem));
    }

    /// <summary>A view model whose selection properties raise a change each, one after the other.</summary>
    private sealed class Page(string[] items, string? selected) : System.ComponentModel.INotifyPropertyChanged
    {
        private int _index = selected == null ? -1 : Array.IndexOf(items, selected);
        private object? _item = selected;

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public ISelectableItemsView Items { get; } = ItemsView.Create(items);

        public int Index
        {
            get => _index;
            set => Set(ref _index, value, nameof(Index));
        }

        public object? Item
        {
            get => _item;
            set => Set(ref _item, value, nameof(Item));
        }

        public (int, object?) Selection => (_index, _item);

        private void Set<T>(ref T field, T value, string name)
        {
            if (!Equals(field, value))
            {
                field = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
            }
        }
    }

    private sealed class Book
    {
        public ObservableValue<Page> Current { get; init; } = null!;
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AnotherObjectAtTheHeadOfThePath_BringsItsSelection_AndThePreviousOneKeepsIts(bool indexFirst)
    {
        var first = new Page(["a", "b", "c"], "c");
        var second = new Page(["d", "e", "f"], "e");
        var book = new Book { Current = new ObservableValue<Page>(first) };
        var list = new ListBox();
        var page = BindingPath.From<Book>().Then(static value => value.Current);
        list.SetBinding(ListBox.ItemsSourceProperty, book, page.Then(static value => value.Items), static items => (IItemsView)items);
        if (indexFirst)
        {
            list.SetBinding(ListBox.SelectedIndexProperty, book, page.ThenNotifying(static value => value.Index, static (value, index) => value.Index = index), BindingMode.TwoWay);
        }

        list.SetBinding(ListBox.SelectedItemProperty, book, page.ThenNotifying(static value => value.Item, static (value, item) => value.Item = item));
        if (!indexFirst)
        {
            list.SetBinding(ListBox.SelectedIndexProperty, book, page.ThenNotifying(static value => value.Index, static (value, index) => value.Index = index), BindingMode.TwoWay);
        }

        Assert.AreEqual((2, (object?)"c"), (list.SelectedIndex, list.SelectedItem));

        book.Current.Value = second;
        Assert.AreEqual((1, (object?)"e"), (list.SelectedIndex, list.SelectedItem));
        Assert.AreEqual(((2, (object?)"c"), (1, (object?)"e")), (first.Selection, second.Selection));

        second.Item = "f";
        Assert.AreEqual((2, (object?)"f"), second.Selection);
        list.RaiseKeyDown(new KeyEventArgs(Key.Up, 0));
        Assert.AreEqual((1, (object?)"e"), second.Selection);
        Assert.AreEqual((2, (object?)"c"), first.Selection);
    }

    [TestMethod]
    [DataRow(LIST_BOX)]
    [DataRow(COMBO_BOX)]
    [DataRow(GRID_VIEW)]
    public void ASourceThatKeepsItsItemWhileTheListIsEmpty_GetsItSelectedAgain(string name)
    {
        var items = new ObservableCollection<string>(["a", "b", "c"]);
        var view = ItemsView.Create(items);
        Control control = name switch
        {
            LIST_BOX => new ListBox { ItemsSource = view },
            COMBO_BOX => new ComboBox { ItemsSource = view },
            _ => new GridView { ItemsSource = view },
        };
        MewProperty<object?> item = name switch
        {
            LIST_BOX => ListBox.SelectedItemProperty,
            COMBO_BOX => ComboBox.SelectedItemProperty,
            _ => GridView.SelectedItemProperty,
        };
        ObservableValue<object?> source = null!;
        source = new ObservableValue<object?>("b", value => value ?? source?.Value);
        control.SetBinding(item, source);

        items.Clear();
        Assert.AreEqual((-1, (object?)"b"), (view.SelectedIndex, source.Value));

        items.Add("c");
        items.Add("b");
        Assert.AreEqual((1, (object?)"b", (object?)"b"), (view.SelectedIndex, control.GetValue(item), source.Value));
    }

    [TestMethod]
    public void AnExtendedSelectionTheSourceRefuses_LeavesTheItemItKeeps()
    {
        var list = new ListBox { SelectionMode = ItemsSelectionMode.Extended, ItemsSource = ItemsView.Create(new[] { "a", "b", "c", "d" }) };
        var index = new ObservableValue<int>(1);
        ObservableValue<object?> item = null!;
        item = new ObservableValue<object?>("b", value => Equals(value, "d") ? item.Value : value);
        list.SetBinding(ListBox.SelectedIndexProperty, index, BindingMode.TwoWay);
        list.SetBinding(ListBox.SelectedItemProperty, item);

        list.SelectRange(1, 3);

        CollectionAssert.AreEqual(new[] { 1 }, list.SelectedIndices.ToArray());
        CollectionAssert.AreEqual(new object?[] { "b" }, list.SelectedItems.ToArray());
        Assert.AreEqual((1, (object?)"b"), (index.Value, item.Value));

        list.SelectRange(0, 2);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, list.SelectedIndices.ToArray());
        Assert.AreEqual((2, (object?)"c"), (index.Value, item.Value));
    }

    [TestMethod]
    public void ATabTheSourceRefuses_IsNeverPutInPlaceOfTheShownContent()
    {
        TabItem[] items = [.. Enumerable.Range(0, 2).Select(_ => new TabItem { Header = new TextBlock(), Content = new Border() })];
        var tabs = new TabControl();
        tabs.AddTabs(items);
        var item = new ObservableValue<object?>(items[0], _ => items[0]);
        tabs.SetBinding(TabControl.SelectedItemProperty, item);
        var shown = new List<Element?>();
        tabs.ObserveProperty(TabControl.SelectedContentProperty, shown.Add);

        tabs.RaiseKeyDown(new KeyEventArgs(Key.Right, 0));
        tabs.SelectedIndex = 1;

        Assert.IsEmpty(shown);
        Assert.AreSame(items[0].Content, tabs.GetValue(TabControl.SelectedContentProperty));
    }

    [TestMethod]
    public void AFooterItemASourceRefuses_LeavesTheMainItemAndItsContent()
    {
        foreach (bool itemRefuses in new[] { true, false })
        {
            foreach (bool byKey in new[] { true, false })
            {
                var contents = new List<string?>();
                ObservableValue<int> index = null!;
                ObservableValue<object?> item = null!;
                index = new ObservableValue<int>(1, value => !itemRefuses && value < 0 ? index.Value : value);
                item = new ObservableValue<object?>("b", value => itemRefuses && Equals(value, "x") ? item.Value : value);
                var view = new NavigationView().Items(["a", "b"]).FooterItems(["x", "y"]);
                view.SetBinding(NavigationView.SelectedIndexProperty, index);
                view.SetBinding(NavigationView.SelectedItemProperty, item);
                view.FooterContentSelector = value => { contents.Add((string?)value); return new Border(); };
                var changes = new List<object?>();
                view.SelectionChanged += changes.Add;

                if (byKey)
                {
                    view.FooterPane.RaiseKeyDown(new KeyEventArgs(Key.Down, 0));
                }
                else
                {
                    view.SelectedItem = "x";
                }

                string message = $"refused by the {(itemRefuses ? "item" : "index")}, by key: {byKey}";
                Assert.AreEqual((1, (object?)"b", 1, -1), (view.SelectedIndex, view.SelectedItem, view.Pane.SelectedIndex, view.FooterPane.SelectedIndex), message);
                Assert.AreEqual((1, (object?)"b"), (index.Value, item.Value), message);
                Assert.IsEmpty(changes, message);
                Assert.IsEmpty(contents, message);

                item.Value = "a";
                Assert.AreEqual((0, (object?)"a"), (index.Value, view.SelectedItem), message);
                CollectionAssert.AreEqual(new object?[] { "a" }, changes, message);
            }
        }
    }

    [TestMethod]
    public void AMainItemTheSourceRefuses_LeavesTheFooterItem()
    {
        var index = new ObservableValue<int>(-1);
        var item = new ObservableValue<object?>("y", _ => "y");
        var view = new NavigationView().Items(["a", "b"]).FooterItems(["x", "y"]);
        view.SetBinding(NavigationView.SelectedIndexProperty, index);
        view.SetBinding(NavigationView.SelectedItemProperty, item);
        var changes = new List<object?>();
        view.SelectionChanged += changes.Add;

        view.Pane.RaiseKeyDown(new KeyEventArgs(Key.Down, 0));
        view.SelectedIndex = 1;
        index.Value = 0;

        Assert.AreEqual((-1, (object?)"y", -1, 1), (view.SelectedIndex, view.SelectedItem, view.Pane.ItemsSource.SelectedIndex, view.FooterPane.ItemsSource.SelectedIndex));
        Assert.AreEqual(-1, index.Value);
        Assert.IsEmpty(changes);
    }

    [TestMethod]
    [DataRow(LIST_BOX)]
    [DataRow(EXTENDED_LIST_BOX)]
    [DataRow(COMBO_BOX)]
    [DataRow(GRID_VIEW)]
    [DataRow(TREE_VIEW)]
    [DataRow(TAB_CONTROL)]
    [DataRow(NAVIGATION_VIEW)]
    [DataRow(ELEMENT)]
    [DataRow(CONVERTING_ELEMENT)]
    [DataRow(SOURCE_ELEMENT)]
    [DataRow(TEMPLATE_PART)]
    [DataRow(TEMPLATED_CONTROL)]
    public void ASelectionMadeWhileAnotherIsReported_IsTheOneThatStays(string name)
    {
        var failures = new List<string>();
        string[] ways = ["key", "index", "item", "index source", "item source"];
        foreach (string start in ways)
        {
            foreach (string answer in ways[1..])
            {
                foreach (int other in new[] { 0, 1 })
                {
                    Check(start, answer, other, isBound: true);
                    if (!start.EndsWith("source") && !answer.EndsWith("source"))
                    {
                        Check(start, answer, other, isBound: false);
                    }
                }
            }
        }

        Assert.IsEmpty(failures, string.Join(Environment.NewLine, failures));

        void Check(string start, string answer, int other, bool isBound)
        {
            var selector = Create(name);
            var index = new ObservableValue<int>(1);
            var item = new ObservableValue<object?>(selector.Items[1]);
            if (isBound)
            {
                selector.BindIndex(index);
                selector.BindItem(item);
            }
            else
            {
                selector.AssignIndex(1);
            }

            selector.Changes.Clear();
            selector.Reported = value =>
            {
                if (Equals(value, selector.Items[2]))
                {
                    Select(answer, other);
                }
            };
            Select(start, 2);

            int source = isBound ? other : 1;
            string expected = $"shows {other} {other} {other}, sources {source} {source}, reported 2 {other}";
            var (shownIndex, shownItem, shown) = selector.Read();
            string actual = $"shows {shownIndex} {IndexOf(shownItem)} {shown}, sources {index.Value} {IndexOf(item.Value)}, reported {string.Join(" ", selector.Changes.Select(IndexOf))}";
            if (expected != actual)
            {
                failures.Add($"{start} answered by {answer} {other}, bound: {isBound}: {actual}");
            }

            int IndexOf(object? value) => Array.IndexOf(selector.Items, value);

            void Select(string way, int position)
            {
                switch (way)
                {
                    case "key":
                        selector.SelectNext();
                        break;
                    case "index":
                        selector.AssignIndex(position);
                        break;
                    case "item":
                        selector.AssignItem(selector.Items[position]);
                        break;
                    case "index source":
                        index.Value = position;
                        break;
                    default:
                        item.Value = selector.Items[position];
                        break;
                }
            }
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ASelectionMadeWhileTheSelectedSetIsReported_IsTheOneThatStays(bool startsAtTheSource)
    {
        string[] letters = ["a", "b", "c"];
        var index = new ObservableValue<int>(1);
        var list = new ListBox { SelectionMode = ItemsSelectionMode.Extended, ItemsSource = ItemsView.Create(letters) };
        list.SetBinding(ListBox.SelectedIndexProperty, index, BindingMode.TwoWay);
        list.SelectedIndicesChanged += () => list.SelectedIndex = list.SelectedIndex == 2 ? 1 : list.SelectedIndex;

        var gridIndex = new ObservableValue<int>(1);
        var grid = new GridView { SelectionMode = ItemsSelectionMode.Extended, ItemsSource = ItemsView.Create(letters) };
        grid.SetBinding(GridView.SelectedIndexProperty, gridIndex, BindingMode.TwoWay);
        grid.SelectedIndicesChanged += () => grid.SelectedIndex = grid.SelectedIndex == 2 ? 1 : grid.SelectedIndex;

        TreeViewNode[] nodes = [.. letters.Select(letter => new TreeViewNode(letter))];
        var node = new ObservableValue<TreeViewNode?>(nodes[1]);
        var tree = new TreeView { SelectionMode = ItemsSelectionMode.Extended };
        tree.ItemsSource(nodes);
        tree.SetBinding(TreeView.SelectedNodeProperty, node, BindingMode.TwoWay);
        tree.SelectedIndicesChanged += () => tree.SelectedNode = tree.SelectedNode == nodes[2] ? nodes[1] : tree.SelectedNode;

        if (startsAtTheSource)
        {
            index.Value = 2;
            gridIndex.Value = 2;
            node.Value = nodes[2];
        }
        else
        {
            list.RaiseKeyDown(new KeyEventArgs(Key.Down, 0));
            grid.RaiseKeyDown(new KeyEventArgs(Key.Down, 0));
            tree.RaiseKeyDown(new KeyEventArgs(Key.Down, 0));
        }

        Assert.AreEqual((1, 1, "1"), (index.Value, list.SelectedIndex, string.Join(",", list.SelectedIndices)), "list");
        Assert.AreEqual((1, 1, "1"), (gridIndex.Value, grid.SelectedIndex, string.Join(",", grid.SelectedIndices)), "grid");
        Assert.AreEqual((nodes[1], nodes[1], "1"), (node.Value, tree.SelectedNode, string.Join(",", tree.SelectedIndices)), "tree");
    }
}
