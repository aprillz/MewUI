using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// Scrolling gives a row another item. What a control in the row selects by itself meanwhile stays out of the items.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ReusedRowSelectionTests
{
    private const int ROW_COUNT = 40;

    private sealed class Node(string name)
    {
        public string Name { get; } = name;

        public Node[] Children { get; } = [];
    }

    private sealed class Row
    {
        public required object[] Options { get; init; }

        public required int Index { get; init; }

        public required ObservableValue<object?> SelectedItem { get; init; }

        public required ObservableValue<int> SelectedIndex { get; init; }
    }

    private static FrameworkElement CreateSelector(string control) => control switch
    {
        nameof(ComboBox) => new ComboBox(),
        nameof(ListBox) => new ListBox { Height = 24 },
        nameof(NavigationList) => new NavigationList { Height = 24 },
        nameof(SegmentedControl) => new SegmentedControl(),
        nameof(GridView) => new GridView { Height = 24 },
        nameof(TreeView) => new TreeView { Height = 24 },
        nameof(TabControl) => new TabControl { Height = 24 },
        _ => throw new ArgumentOutOfRangeException(nameof(control)),
    };

    private static object CreateOption(string control, string text) => control switch
    {
        nameof(TreeView) => new Node(text),
        nameof(TabControl) => new TabItem { Header = new TextBlock { Text = text }, Content = new Border() },
        _ => text,
    };

    private static void SetOptions(FrameworkElement view, object[] options)
    {
        switch (view)
        {
            case ComboBox comboBox:
                comboBox.ItemsSource = ItemsView.Create(options);
                break;
            case SelectingItemsControl list:
                list.ItemsSource = ItemsView.Create(options);
                break;
            case GridView grid:
                grid.ItemsSource = ItemsView.Create(options);
                break;
            case TreeView tree:
                tree.ItemsSource = TreeItemsView.Create<Node>(
                    options.Cast<Node>().ToArray(), node => node.Children, textSelector: node => node.Name);
                break;
            case TabControl tabs:
                tabs.ClearTabs();
                tabs.AddTabs(options.Cast<TabItem>().ToArray());
                break;
        }
    }

    private static MewProperty<object?> ItemPropertyOf(FrameworkElement view) => view switch
    {
        ComboBox => ComboBox.SelectedItemProperty,
        GridView => GridView.SelectedItemProperty,
        TreeView => TreeView.SelectedItemProperty,
        TabControl => TabControl.SelectedItemProperty,
        _ => SelectingItemsControl.SelectedItemProperty,
    };

    private static MewProperty<int> IndexPropertyOf(FrameworkElement view) => view switch
    {
        ComboBox => ComboBox.SelectedIndexProperty,
        GridView => GridView.SelectedIndexProperty,
        TabControl => TabControl.SelectedIndexProperty,
        _ => SelectingItemsControl.SelectedIndexProperty,
    };

    private static Window Show(ListBox list)
    {
        var window = HeadlessWindow.Create(300, 200);
        window.Content = list;
        window.PerformLayout();
        return window;
    }

    private static void ScrollThrough(ListBox list, Window window, Action check)
    {
        check();
        for (int index = 0; index < ROW_COUNT; index++)
        {
            list.ScrollIntoView(index);
            window.PerformLayout();
            check();
        }

        for (int index = ROW_COUNT - 1; index >= 0; index -= 7)
        {
            list.ScrollIntoView(index);
            window.PerformLayout();
            check();
        }
    }

    [TestMethod]
    [DataRow(nameof(ComboBox))]
    [DataRow(nameof(ListBox))]
    [DataRow(nameof(NavigationList))]
    [DataRow(nameof(SegmentedControl))]
    [DataRow(nameof(GridView))]
    [DataRow(nameof(TreeView), false)]
    [DataRow(nameof(TabControl))]
    public void ASelectorGivenOtherItems_KeepsAndShowsTheSelectionOfEachRow(string control, bool hasIndex = true)
    {
        foreach (bool bindsIndex in hasIndex ? new[] { false, true } : [false])
        {
            foreach (bool bindsFirst in new[] { false, true })
            {
                VerifySelector(control, bindsIndex, bindsFirst);
            }
        }
    }

    private static void VerifySelector(string control, bool bindsIndex, bool bindsFirst)
    {
        string scenario = $"{control}, index bound: {bindsIndex}, bound before the items: {bindsFirst}";
        var rows = Enumerable.Range(0, ROW_COUNT).Select(number =>
        {
            var options = Enumerable.Range(0, 2 + (number * 7 % 5))
                .Select(index => CreateOption(control, $"{number}.{index}")).ToArray();
            int selected = number * 3 % options.Length;
            return new Row { Options = options, Index = selected, SelectedItem = new(options[selected]), SelectedIndex = new(selected) };
        }).ToArray();
        var list = new ListBox
        {
            Height = 100,
            ItemsSource = ItemsView.Create(rows),
            ItemTemplate = new DelegateTemplate<Row>(
                build: _ => CreateSelector(control),
                bind: (view, row, _, _) =>
                {
                    if (!bindsFirst)
                    {
                        SetOptions(view, row.Options);
                    }

                    if (bindsIndex)
                    {
                        view.SetBinding(IndexPropertyOf(view), row.SelectedIndex, BindingMode.TwoWay);
                    }
                    else
                    {
                        view.SetBinding(ItemPropertyOf(view), row.SelectedItem);
                    }

                    if (bindsFirst)
                    {
                        SetOptions(view, row.Options);
                    }
                },
                // A tab is an element, which only one row can hold at a time.
                unbind: (view, _, _, _) => (view as TabControl)?.ClearTabs()),
        };
        var window = Show(list);

        ScrollThrough(list, window, () =>
        {
            for (int index = 0; index < rows.Length; index++)
            {
                if (list.TryGetContainer(index, out var container))
                {
                    var view = (FrameworkElement)container!.Content!;
                    Assert.AreEqual(rows[index].Options[rows[index].Index], view.GetValue(ItemPropertyOf(view)), $"{scenario}, shown in row {index}");
                }
            }
        });

        for (int index = 0; index < rows.Length; index++)
        {
            Assert.AreEqual(rows[index].Options[rows[index].Index], rows[index].SelectedItem.Value, $"{scenario}, item of row {index}");
            Assert.AreEqual(rows[index].Index, rows[index].SelectedIndex.Value, $"{scenario}, index of row {index}");
        }

        list.ScrollIntoView(0);
        window.PerformLayout();
        Assert.IsTrue(list.TryGetContainer(0, out var first));
        var shown = (FrameworkElement)first!.Content!;
        int other = (rows[0].Index + 1) % rows[0].Options.Length;
        if (bindsIndex)
        {
            shown.CommitFromAutomation(IndexPropertyOf(shown), other);
            Assert.AreEqual(other, rows[0].SelectedIndex.Value, $"{scenario}, chosen by the user");
        }
        else
        {
            shown.CommitFromAutomation(ItemPropertyOf(shown), rows[0].Options[other]);
            Assert.AreEqual(rows[0].Options[other], rows[0].SelectedItem.Value, $"{scenario}, chosen by the user");
        }

        window.Close();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ARadioButtonGivenAnotherGroup_LeavesTheMarksOfTheGroupsAlone(bool bindsFirst)
    {
        const int GROUP_SIZE = 4;
        static bool IsMarked(int index) => index % GROUP_SIZE == index / GROUP_SIZE % GROUP_SIZE;
        var marks = Enumerable.Range(0, ROW_COUNT).Select(index => new ObservableValue<bool>(IsMarked(index))).ToArray();
        var list = new ListBox
        {
            Height = 100,
            ItemsSource = ItemsView.Create(marks),
            ItemTemplate = new DelegateTemplate<ObservableValue<bool>>(
                build: _ => new RadioButton(),
                bind: (view, mark, index, _) =>
                {
                    var button = (RadioButton)view;
                    if (bindsFirst)
                    {
                        button.BindIsChecked(mark);
                        button.GroupName = "group " + (index / GROUP_SIZE);
                    }
                    else
                    {
                        button.GroupName = "group " + (index / GROUP_SIZE);
                        button.BindIsChecked(mark);
                    }
                }),
        };
        var window = Show(list);

        ScrollThrough(list, window, () => { });

        CollectionAssert.AreEqual(Enumerable.Range(0, ROW_COUNT).Select(IsMarked).ToArray(), marks.Select(mark => mark.Value).ToArray());

        list.ScrollIntoView(0);
        window.PerformLayout();
        Assert.IsTrue(list.TryGetContainer(1, out var container));
        ((RadioButton)container!.Content!).IsChecked = true;
        Assert.AreEqual((false, true), (marks[0].Value, marks[1].Value), "the buttons shown still exclude each other");
        window.Close();
    }

    [TestMethod]
    public void AContainerGivenAnotherItem_LeavesTheBoundSelectionOfThePreviousOne()
    {
        var selected = Enumerable.Range(0, ROW_COUNT).Select(index => new ObservableValue<bool>(index == 1)).ToArray();
        var list = new ListBox { Height = 100, ItemsSource = ItemsView.Create(selected) }
            .PrepareContainer<ObservableValue<bool>>((container, item, _, _) =>
                container.SetBinding(ItemContainer.IsSelectedProperty, item, BindingMode.TwoWay));
        var window = Show(list);

        ScrollThrough(list, window, () => { });

        CollectionAssert.AreEqual(Enumerable.Range(0, ROW_COUNT).Select(index => index == 1).ToArray(), selected.Select(value => value.Value).ToArray());
        Assert.AreEqual(1, list.SelectedIndex);
        window.Close();
    }
}
