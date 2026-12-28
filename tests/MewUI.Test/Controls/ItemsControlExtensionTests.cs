using System.Collections.ObjectModel;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>A derived items control makes its own containers and prepares and clears them around the application's hooks.</summary>
[TestClass]
[DoNotParallelize]
public sealed class ItemsControlExtensionTests
{
    [TestMethod]
    public void RealizedLookupAndTraversal_DoNotAllocateDuringRepeatedVisits()
    {
        var list = new ListBox { ItemsSource = ItemsView.Create(["first", "second", "third"]) };
        Show(list);
        Assert.IsTrue(list.TryGetContainer(1, out var expected));
        Assert.IsFalse(list.TryGetContainer(-1, out _));
        Assert.IsFalse(list.TryGetContainer(100, out _));
        int visited = 0;
        void Count(int index, FrameworkElement element) => visited++;
        Action<int, FrameworkElement> visitor = Count;
        list.VisitRealizedContainers(visitor);
        Assert.AreEqual(3, visited);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 2000; index++)
        {
            if (!list.TryGetContainer(1, out var item) || !ReferenceEquals(expected, item))
                Assert.Fail("The realized row changed.");
            list.VisitRealizedContainers(visitor);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.AreEqual(6003, visited);
        Assert.IsLessThan(2000L, allocated);
    }

    private sealed class MessageContainer : ItemContainer
    {
        public bool StartsGroup { get; set; }
    }

    private sealed class MessageList : ItemsControl
    {
        public List<string> Log { get; } = [];

        protected override ItemContainer CreateContainerForItem() => new MessageContainer();

        protected override void PrepareContainerForItem(ItemContainer container, object? item, int index)
        {
            base.PrepareContainerForItem(container, item, index);
            ((MessageContainer)container).StartsGroup = index % 2 == 0;
            Log.Add($"prepare {item}");
        }

        protected override void ClearContainerForItem(ItemContainer container, object? item)
        {
            ((MessageContainer)container).StartsGroup = false;
            Log.Add($"clear {item}");
            base.ClearContainerForItem(container, item);
        }

        public void Rebind() => InvalidateContainers();
    }

    private sealed class PinnedListBox : ListBox
    {
        public int Pinned { get; set; } = -1;

        protected override bool IsItemSelected(int index) => index == Pinned || base.IsItemSelected(index);

        public void Refresh() => RefreshContainers();
    }

    private sealed class FileRow : TreeRowContainer;

    private sealed class FileTree : TreeView
    {
        protected override TreeRowContainer CreateContainerForItem() => new FileRow();
    }

    private sealed class OrderRow(GridView owner) : GridViewRow(owner);

    private sealed class OrderGrid : GridView
    {
        public List<int> Prepared { get; } = [];

        protected override GridViewRow CreateRowForItem() => new OrderRow(this);

        protected override void PrepareRowForItem(GridViewRow row, object? item, int index) => Prepared.Add(index);
    }

    private sealed class DerivedComboBox : ComboBox;

    private sealed class DerivedTabControl : TabControl;

    private sealed class DerivedSegmentedControl : SegmentedControl;

    private static Window Show(Element content)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var window = HeadlessWindow.Create(300, 200);
        window.Content = content;
        window.PerformLayout();
        return window;
    }

    [TestMethod]
    public void DerivedList_MakesItsContainers_AndItsHooksRunBeforeTheApplications()
    {
        var list = new MessageList { ItemsSource = ItemsView.Create(["a", "b"]) };
        list.PrepareContainer<string>((container, item, _, _) => list.Log.Add($"hook {item}"));
        list.ClearContainer<string>((container, item, _, _) => list.Log.Add($"hook clear {item}"));
        list.Log.Clear();
        var window = Show(list);

        CollectionAssert.AreEqual(new[] { "prepare a", "hook a", "prepare b", "hook b" }, list.Log);
        Assert.IsTrue(list.TryGetContainer(0, out var first));
        Assert.IsInstanceOfType<MessageContainer>(first);
        Assert.IsTrue(((MessageContainer)first).StartsGroup);

        list.Log.Clear();
        list.ItemsSource = ItemsView.Create(Array.Empty<string>());
        window.PerformLayout();
        CollectionAssert.AreEquivalent(new[] { "hook clear a", "clear a", "hook clear b", "clear b" }, list.Log);
        Assert.IsLessThan(list.Log.IndexOf("clear a"), list.Log.IndexOf("hook clear a"));
    }

    [TestMethod]
    public void Containers_AreFoundByIndexAndOwner()
    {
        var list = new ListBox { ItemsSource = ItemsView.Create(["a", "b", "c"]) };
        var other = new ListBox { ItemsSource = ItemsView.Create(["x"]) };
        Show(new StackPanel().Children(list, other));

        Assert.IsTrue(list.TryGetContainer(1, out var container));
        Assert.AreEqual(1, list.IndexFromContainer(container));
        Assert.AreEqual(-1, other.IndexFromContainer(container));
        Assert.AreSame(list, ScrollableItemsBase.ItemsControlFromContainer(container));
        CollectionAssert.AreEquivalent(new[] { 0, 1, 2 }, list.GetRealizedContainers().Select(static realized => realized.Index).ToArray());
    }

    [TestMethod]
    public void DerivedListBox_DecidesWhatLooksSelected()
    {
        var list = new PinnedListBox { ItemsSource = ItemsView.Create(["a", "b"]) };
        Show(list);
        Assert.IsTrue(list.TryGetContainer(1, out var container));
        Assert.IsFalse(container.IsSelected);

        list.Pinned = 1;
        list.Refresh();

        Assert.IsTrue(container.IsSelected);
    }

    [TestMethod]
    public void DerivedTreeAndGrid_MakeTheirRows()
    {
        var tree = new FileTree { ItemsSource = TreeItemsView.Create(new[] { "root" }, static _ => Array.Empty<string>(), static text => text) };
        var grid = new OrderGrid { Height = 100 };
        grid.ItemsSource = ItemsView.Create(["first", "second"]);
        grid.SetColumns(
        [
            new GridViewColumn<string>
            {
                Header = "Name",
                CellTemplate = new DelegateTemplate<string>(
                    build: _ => new TextBlock(),
                    bind: (view, item, _, _) => ((TextBlock)view).Text = item),
            },
        ]);
        Show(new StackPanel().Children(tree, grid));

        Assert.IsTrue(tree.TryGetContainer(0, out var row));
        Assert.IsInstanceOfType<FileRow>(row);
        Assert.AreEqual(0, ((FileRow)row).Depth);
        Assert.AreEqual(0, tree.IndexFromContainer(row));

        Assert.IsTrue(grid.TryGetContainer(1, out var gridRow));
        Assert.IsInstanceOfType<OrderRow>(gridRow);
        CollectionAssert.Contains(grid.Prepared, 1);
    }

    [TestMethod]
    public void DerivedControls_KeepTheFrameworkStyle()
    {
        var combo = new DerivedComboBox();
        var tabs = new DerivedTabControl();
        var segments = new DerivedSegmentedControl();
        var plain = new ComboBox();
        Show(new StackPanel().Children(combo, tabs, segments, plain));

        Assert.AreEqual(plain.CornerRadius, combo.CornerRadius);
        Assert.AreEqual(plain.Background, combo.Background);
        Assert.IsGreaterThan(0, combo.DesiredSize.Height);
    }
}
