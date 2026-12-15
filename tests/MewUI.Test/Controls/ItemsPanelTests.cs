using System.Collections.ObjectModel;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// The control owns the scrolling items whether or not a template shows them, the items panel lays them out, and a
/// selecting items control is made of a panel and a container.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ItemsPanelTests
{
    private sealed class Chip : ItemContainer;

    private sealed class ChipGroup : SelectingItemsControl
    {
        public ChipGroup()
        {
            ItemsLayout = new PanelLayout { Template = new ItemsPanelTemplate(static () => new StackPanel { Orientation = Orientation.Horizontal }) };
            Template = HostTemplate();
        }

        protected override ItemContainer CreateContainerForItem() => new Chip();
    }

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

    private static ItemContainer ContainerOf(ItemsControl list, int index)
    {
        Assert.IsTrue(list.TryGetContainer(index, out var container), $"item {index} is not realized");
        return container;
    }

    private static IEnumerable<string> Numbers(int count) => Enumerable.Range(0, count).Select(static index => $"item {index}");

    private static ControlTemplate HostTemplate() => new DelegateControlTemplate<ItemsControl>(static (_, context) =>
    {
        var host = new Border();
        context.BindChrome(host);
        context.Register(ItemsControl.PART_ITEMS_HOST, host);
        return host;
    });

    [TestMethod]
    public void PanelUnderATemplate_LaysTheItemsOut()
    {
        var chips = new ChipGroup { ItemsSource = ItemsView.Create(["Day", "Week", "Month"]), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        Show(chips);

        Assert.IsInstanceOfType<Chip>(ContainerOf(chips, 0));
        Assert.AreEqual(ContainerOf(chips, 0).Bounds.Y, ContainerOf(chips, 2).Bounds.Y, 0.001, "the items are not in one row");
        Assert.IsGreaterThan(ContainerOf(chips, 0).Bounds.Right - 0.001, ContainerOf(chips, 1).Bounds.X);
        Assert.IsLessThan(60, chips.DesiredSize.Height, "the control is as tall as its row");
        Assert.IsLessThan(300, chips.DesiredSize.Width, "the control is as wide as its items");
    }

    [TestMethod]
    public void ItemsThatStay_KeepTheirContainers()
    {
        var items = new ObservableCollection<string>(["a", "b", "c"]);
        var chips = new ChipGroup { ItemsSource = new ItemsView<string>(items) };
        var window = Show(chips);
        var containerOfC = ContainerOf(chips, 2);

        items.Insert(0, "new");
        window.PerformLayout();
        Assert.AreSame(containerOfC, ContainerOf(chips, 3));
        Assert.AreEqual(3, containerOfC.Index);
        Assert.AreEqual("c", containerOfC.Item);

        items.RemoveAt(1);
        window.PerformLayout();
        Assert.AreSame(containerOfC, ContainerOf(chips, 2));
        Assert.IsFalse(chips.TryGetContainer(3, out _));
    }

    [TestMethod]
    public void Click_SelectsAndReportsTheItem()
    {
        var chips = new ChipGroup { ItemsSource = ItemsView.Create(["Day", "Week", "Month"]), SelectedIndex = 0 };
        var window = Show(chips);
        object? reported = null;
        chips.SelectionChanged += item => reported = item;

        window.SendClick(ContainerOf(chips, 2).CenterOf());

        Assert.AreEqual(2, chips.SelectedIndex);
        Assert.AreEqual("Month", reported);
        Assert.IsTrue(ContainerOf(chips, 2).IsSelected);
        Assert.IsFalse(ContainerOf(chips, 0).IsSelected);
    }

    [TestMethod]
    public void ContainerIsSelected_ChangesTheSelectionOfTheOwner()
    {
        var chips = new ChipGroup { ItemsSource = ItemsView.Create(["Day", "Week", "Month"]), SelectedIndex = 0 };
        Show(chips);

        ContainerOf(chips, 1).IsSelected = true;
        Assert.AreEqual(1, chips.SelectedIndex);
        Assert.IsFalse(ContainerOf(chips, 0).IsSelected);

        ContainerOf(chips, 1).IsSelected = false;
        Assert.AreEqual(-1, chips.SelectedIndex);

        var plain = new ItemsControl { ItemsSource = ItemsView.Create(["a"]) };
        Show(plain);
        ContainerOf(plain, 0).IsSelected = true;
        Assert.IsFalse(ContainerOf(plain, 0).IsSelected, "a control without a selection cannot take it");
    }

    [TestMethod]
    public void RecycledContainers_LeaveTheSelectionAlone()
    {
        var list = new ListBox { ItemsSource = ItemsView.Create(Numbers(200).ToArray()), Height = 100, SelectedIndex = 0 };
        var window = Show(list);

        list.ScrollIntoView(150);
        window.PerformLayout();
        list.ScrollIntoView(0);
        window.PerformLayout();

        Assert.AreEqual(0, list.SelectedIndex);
        Assert.IsTrue(ContainerOf(list, 0).IsSelected);
    }

    [TestMethod]
    public void ItemsUnderATemplate_LieWhereTheyDoWithoutOne()
    {
        var differences = new List<string>();
        foreach (var (name, configure) in new (string, Action<ListBox>)[]
        {
            ("default", static _ => { }),
            ("ItemHeight", static list => list.ItemsLayout = new RowsLayout { ItemHeight = 40 }),
            ("ItemPadding", static list => list.ItemPadding = new Thickness(9, 5)),
            ("Padding", static list => list.Padding = new Thickness(7, 11)),
            ("HorizontalScroll", static list => list.HorizontalScroll = ScrollMode.Disabled),
            ("CornerRadius", static list => list.CornerRadius = 12),
            ("variable", static list => list.ItemsLayout = new RowsLayout()),
            ("stack", static list => list.ItemsLayout = new StackLayout()),
            ("wrap", static list => list.ItemsLayout = new WrapLayout { ItemWidth = 70, ItemHeight = 30 }),
            ("panel", static list => list.ItemsLayout = new PanelLayout { Template = new ItemsPanelTemplate(static () => new WrapPanel()) }),
        })
        {
            foreach (bool free in new[] { false, true })
            {
                var expected = Layout(configure, templated: false, free);
                var actual = Layout(configure, templated: true, free);
                if (!expected.SequenceEqual(actual))
                {
                    differences.Add($"[{name}, free size {free}]");
                    differences.AddRange(expected.Zip(actual).Where(static pair => pair.First != pair.Second)
                        .Select(static pair => $"  {pair.First} -> {pair.Second}").Take(3));
                    differences.Add($"  {expected.Count} lines -> {actual.Count} lines");
                }
            }
        }

        Assert.IsEmpty(differences, string.Join(Environment.NewLine, differences));
    }

    private static List<string> Layout(Action<ListBox> configure, bool templated, bool free)
    {
        // A whole pixel of border: the control rounds a thinner one up and a Border does not.
        var list = new ListBox { BorderThickness = 1, ItemsSource = ItemsView.Create(Numbers(100).ToArray()) };
        if (templated)
        {
            list.Template = HostTemplate();
        }

        if (free)
        {
            list.HorizontalAlignment = HorizontalAlignment.Left;
            list.VerticalAlignment = VerticalAlignment.Top;
        }

        configure(list);
        var window = Show(list);
        list.SetScrollOffsets(0, 60);
        window.PerformLayout();
        var lines = new List<string> { $"{list.Bounds} extent {list.ScrollHost.ExtentWidth:0.##}x{list.ScrollHost.ExtentHeight:0.##} corner {list.ScrollHost.CornerRadius}" };
        lines.AddRange(list.GetRealizedContainers().OrderBy(static container => container.Index)
            .Select(static container => $"{container.Index} {container.Bounds} corner {container.CornerRadius}"));
        Assert.IsGreaterThan(2, lines.Count);
        return lines;
    }

    [TestMethod]
    public void ChangingTheTemplate_KeepsTheScrollPositionAndTheContainers()
    {
        var list = new ListBox { ItemsSource = ItemsView.Create(Numbers(500).ToArray()), SelectedIndex = 3 };
        var window = Show(list);
        list.SetScrollOffsets(0, 400);
        window.PerformLayout();
        double offset = list.VerticalOffset;
        var containers = list.GetRealizedContainers().ToArray();
        Assert.IsGreaterThan(0, offset);

        foreach (var template in new[] { HostTemplate(), HostTemplate(), null })
        {
            list.Template = template;
            window.PerformLayout();
            window.PerformLayout();
            Assert.AreEqual(offset, list.VerticalOffset, 0.001);
            Assert.AreEqual(3, list.SelectedIndex);
            CollectionAssert.AreEquivalent(containers, list.GetRealizedContainers().ToArray());
            Assert.IsGreaterThan(0, containers[0].Bounds.Height);
        }

        Assert.AreSame(list, list.ScrollHost.Parent);
    }

    [TestMethod]
    public void ChangesUnderATemplate_ReachTheItems()
    {
        var items = new ObservableCollection<string>(Numbers(5));
        var list = new ListBox { Template = HostTemplate(), ItemsSource = new ItemsView<string>(items), VerticalAlignment = VerticalAlignment.Top };
        var window = Show(list);
        double height = list.Bounds.Height;

        list.ItemsLayout = new RowsLayout { ItemHeight = 50 };
        window.PerformLayout();
        Assert.IsGreaterThan(height, list.Bounds.Height, "ItemHeight");

        double beforeRemove = list.Bounds.Height;
        items.RemoveAt(0);
        items.RemoveAt(0);
        items.RemoveAt(0);
        window.PerformLayout();
        Assert.IsLessThan(beforeRemove, list.Bounds.Height, "items removed");

        list.ScrollIntoView(1);
        list.CornerRadius = 20;
        window.PerformLayout();
        Assert.IsGreaterThan(10, list.GetRealizedContainers().First().CornerRadius, "CornerRadius");
    }

    [TestMethod]
    public void TemplateWithoutAnItemsHost_IsRejected()
    {
        var list = new ItemsControl { Template = new DelegateControlTemplate<ItemsControl>(static (_, _) => new Border()) };
        Assert.ThrowsExactly<InvalidOperationException>(() => list.Measure(new Size(100, 100)));
    }

    [TestMethod]
    public void AnotherLayout_ReplacesThePanel()
    {
        var list = new ItemsControl { ItemsLayout = new PanelLayout { Template = new ItemsPanelTemplate(static () => new StackPanel()) }, ItemsSource = ItemsView.Create(Numbers(500).ToArray()) };
        var window = Show(list);
        Assert.AreEqual(500, list.GetRealizedContainers().Count());

        list.ItemsLayout = new RowsLayout();
        window.PerformLayout();
        Assert.IsLessThan(100, list.GetRealizedContainers().Count());

        list.ItemsLayout = new PanelLayout { Template = new ItemsPanelTemplate(static () => new WrapPanel()) };
        window.PerformLayout();
        Assert.AreEqual(500, list.GetRealizedContainers().Count());

        list.ItemsLayout = null;
        window.PerformLayout();
        Assert.IsLessThan(100, list.GetRealizedContainers().Count());
    }

    [TestMethod]
    public void RowsLayout_GivesTheItemsThatHeight()
    {
        var items = new ItemsControl { ItemsSource = ItemsView.Create(Numbers(20).ToArray()) };
        items.ItemsLayout = new RowsLayout { ItemHeight = 56 };
        Show(items);
        Assert.AreEqual(56, ContainerOf(items, 1).Bounds.Y - ContainerOf(items, 0).Bounds.Y, 0.001);

        var list = new ListBox { ItemsSource = ItemsView.Create(Numbers(20).ToArray()) };
        list.ItemsLayout = new RowsLayout { ItemHeight = 56 };
        Show(list);
        Assert.AreEqual(56, ContainerOf(list, 1).Bounds.Y - ContainerOf(list, 0).Bounds.Y, 0.001);
    }

    [TestMethod]
    public void Reset_KeepsTheContainersOfTheItemsThatStay()
    {
        var items = new List<string> { "a", "b", "c" };
        var view = new ItemsView<string>(items);
        var chips = new ChipGroup { ItemsSource = view };
        var window = Show(chips);
        var containerOfA = ContainerOf(chips, 0);
        var containerOfC = ContainerOf(chips, 2);

        items.Clear();
        items.AddRange(["c", "new", "a"]);
        view.Invalidate();
        window.PerformLayout();

        Assert.AreSame(containerOfC, ContainerOf(chips, 0));
        Assert.AreSame(containerOfA, ContainerOf(chips, 2));
        Assert.AreEqual("new", ContainerOf(chips, 1).Item);
        Assert.AreEqual(3, chips.GetRealizedContainers().Count());
        Assert.IsLessThan(ContainerOf(chips, 1).Bounds.X, ContainerOf(chips, 0).Bounds.X);

        items.Clear();
        view.Invalidate();
        window.PerformLayout();
        Assert.AreEqual(0, chips.GetRealizedContainers().Count());
    }

    [TestMethod]
    public void Arrows_FollowThePanel()
    {
        var chips = new ChipGroup { ItemsSource = ItemsView.Create(Numbers(3).ToArray()) };
        var window = Show(chips);
        chips.Focus();
        Press(window, Key.Right, chips, 0);
        Press(window, Key.Right, chips, 1);
        Press(window, Key.Down, chips, 1);
        Press(window, Key.End, chips, 2);
        Press(window, Key.Right, chips, 2);
        Press(window, Key.Left, chips, 1);
        Press(window, Key.Home, chips, 0);

        // Four fixed cells fit a line of the panel.
        chips.ItemsSource = ItemsView.Create(Numbers(10).ToArray());
        chips.ItemsLayout = new PanelLayout { Template = new ItemsPanelTemplate(static () => new WrapPanel { ItemWidth = 60, ItemHeight = 30 }) };
        chips.Width = 260;
        chips.SelectedIndex = 1;
        window.PerformLayout();
        Press(window, Key.Down, chips, 5);
        Press(window, Key.Down, chips, 9);
        Press(window, Key.Down, chips, 9);
        Press(window, Key.Up, chips, 5);
        Press(window, Key.Left, chips, 4);
        Press(window, Key.Left, chips, 3);
    }

    private static void Press(Window window, Key key, SelectingItemsControl list, int expected)
    {
        window.SendKeyPress(key);
        window.PerformLayout();
        Assert.AreEqual(expected, list.SelectedIndex, key.ToString());
    }

    [TestMethod]
    public void LeftAndRight_AreLeftAloneByAListWithoutAPanel()
    {
        var list = new ListBox { ItemsSource = ItemsView.Create(Numbers(3).ToArray()), SelectedIndex = 1 };
        var window = Show(list);
        list.Focus();
        Press(window, Key.Right, list, 1);
        Press(window, Key.Left, list, 1);
        Press(window, Key.Down, list, 2);
    }

    private sealed class SkippingList : SelectingItemsControl
    {
        protected override bool CanSelect(int index) => index % 2 == 0;
    }

    [TestMethod]
    public void Navigation_PassesOverItemsThatCannotBeSelected()
    {
        foreach (var layout in new ItemsLayout?[] { null, new PanelLayout { Template = new ItemsPanelTemplate(static () => new StackPanel()) } })
        {
            var list = new SkippingList { ItemsLayout = layout, ItemsSource = ItemsView.Create(Numbers(4).ToArray()) };
            var window = Show(list);
            list.Focus();
            Press(window, Key.Down, list, 0);
            Press(window, Key.Down, list, 2);
            Press(window, Key.Down, list, 2);
            Press(window, Key.End, list, 2);
            Press(window, Key.Up, list, 0);
        }
    }

    private static (SkippingList List, IMultiSelectableItemsView View, List<string> Seen) MultiSelectSkippingList(int count)
    {
        var view = ItemsView.Create(Numbers(count).ToArray());
        var list = new SkippingList { ItemsSource = view, SelectionMode = ItemsSelectionMode.Extended };
        var seen = new List<string>();
        list.SelectedIndicesChanged += () => seen.Add(string.Join(",", list.SelectedIndices));
        return (list, (IMultiSelectableItemsView)view, seen);
    }

    [TestMethod]
    public void RangeSelection_LeavesOutItemsThatCannotBeSelected()
    {
        var (list, view, seen) = MultiSelectSkippingList(6);
        bool sawUnselectable = false;
        view.SelectedIndicesChanged += () => sawUnselectable |= view.SelectedIndices.Any(static index => index % 2 != 0);

        list.SelectAll();
        Assert.AreEqual(4, list.SelectedIndex);
        list.SelectRange(5, 1);
        Assert.AreEqual(2, list.SelectedIndex);
        list.SelectRange(3, 3);

        CollectionAssert.AreEqual(new[] { "0,2,4", "2,4", "" }, seen);
        Assert.IsEmpty(list.SelectedItems);
        Assert.IsFalse(sawUnselectable);
    }

    [TestMethod]
    public void RangeInput_LeavesOutItemsThatCannotBeSelected()
    {
        var (list, _, _) = MultiSelectSkippingList(6);
        var window = Show(list);
        list.Focus();
        Press(window, Key.Down, list, 0);

        list.RaiseKeyDown(new KeyEventArgs(Key.Down, 0, ModifierKeys.Shift));
        CollectionAssert.AreEqual(new[] { 0, 2 }, list.SelectedIndices.ToArray());
        list.RaiseKeyDown(new KeyEventArgs(Key.Down, 0, ModifierKeys.Shift));
        CollectionAssert.AreEqual(new[] { 0, 2, 4 }, list.SelectedIndices.ToArray());

        list.ClearSelection();
        list.SelectedIndex = 0;
        list.RaiseKeyDown(new KeyEventArgs(Key.A, 0, ModifierKeys.Control));
        CollectionAssert.AreEqual(new[] { 0, 2, 4 }, list.SelectedIndices.ToArray());
    }

    [TestMethod]
    public void AnItemThatCannotBeSelected_IsNotSelectedByItsContainerItemOrSource()
    {
        var (list, _, _) = MultiSelectSkippingList(4);
        Show(list);
        ContainerOf(list, 1).IsSelected = true;
        Assert.IsEmpty(list.SelectedIndices);
        Assert.IsFalse(ContainerOf(list, 1).IsSelected);
        list.SelectedItem = list.ItemsSource.GetItem(1);
        Assert.IsNull(list.SelectedItem);
        list.SelectedIndex = 99;
        Assert.AreEqual(-1, list.SelectedIndex);

        list.SelectedIndex = 2;
        list.ItemsSource = ItemsView.Create(Numbers(2).ToArray());
        Assert.AreEqual(-1, list.SelectedIndex);
    }

    [TestMethod]
    public void ADerivedContainer_KeepsItsOwnLook()
    {
        var chips = new ChipGroup { ItemsSource = ItemsView.Create(["a"]), CornerRadius = 20 };
        Show(chips);
        Assert.AreEqual(0, ContainerOf(chips, 0).CornerRadius);
        Assert.IsNull(ContainerOf(chips, 0).StyleName);

        var list = new ListBox { ItemsSource = ItemsView.Create(["a"]), CornerRadius = 20 };
        Show(list);
        Assert.IsGreaterThan(10, ContainerOf(list, 0).CornerRadius);
    }

    [TestMethod]
    public void PlainPanelInTheControlsOwnScrollViewer_Scrolls()
    {
        var list = new ItemsControl { ItemsLayout = new PanelLayout { Template = new ItemsPanelTemplate(static () => new StackPanel()) }, ItemsSource = ItemsView.Create(Numbers(50).ToArray()) };
        var window = Show(list);
        Assert.AreEqual(50, list.GetRealizedContainers().Count());

        list.SetScrollOffsets(0, 200);
        window.PerformLayout();

        Assert.AreEqual(200, list.VerticalOffset, 0.001);
        Assert.IsLessThan(list.Bounds.Y, ContainerOf(list, 0).Bounds.Y);
    }

    [TestMethod]
    public void ASourceWithoutASelection_IsRejected()
    {
        ItemsControl chips = new ChipGroup();
        Assert.ThrowsExactly<ArgumentException>(() => chips.ItemsSource = new PlainView());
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
}
