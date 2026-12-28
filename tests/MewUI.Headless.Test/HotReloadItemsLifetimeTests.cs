using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.HotReload;

namespace MewUI.Headless.Test;

[TestClass]
[DoNotParallelize]
public sealed class HotReloadItemsLifetimeTests
{
    [TestMethod]
    [DataRow(nameof(NavigationView))]
    [DataRow(nameof(ItemsControl))]
    [DataRow(nameof(ListBox))]
    [DataRow(nameof(ComboBox))]
    [DataRow(nameof(GridView))]
    [DataRow(nameof(TreeView))]
    public void SharedEmptySource_DoesNotRootReplacedControls(string kind)
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            var root = new Border();
            var removed = ReplaceControls(root, kind);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            for (int i = 0; i < removed.Length; i++)
            {
                Assert.IsFalse(removed[i].TryGetTarget(out _), $"{kind} #{i} survived (source reset: {i % 2 != 0}).");
            }
            GC.KeepAlive(root);
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<Element>[] ReplaceControls(Border root, string kind)
    {
        // Alternate untouched placeholders with real sources switched back to a placeholder.
        root.Child = Create(kind, reset: false);
        HotReloadState.RecordDefaults(root);
        var removed = new WeakReference<Element>[6];
        for (int i = 0; i < removed.Length; i++)
        {
            removed[i] = new(root.Child!);
            HotReloadState.Rebuild(root, () => root.Child = Create(kind, reset: i % 2 == 0));
        }
        return removed;
    }

    private static Control Create(string kind, bool reset)
    {
        Control control = kind switch
        {
            nameof(NavigationView) => new NavigationView().Items(new[] { "Home" }),
            nameof(ItemsControl) => new ItemsControl(),
            nameof(ListBox) => new ListBox(),
            nameof(ComboBox) => new ComboBox(),
            nameof(GridView) => new GridView(),
            nameof(TreeView) => new TreeView(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        if (!reset) return control;

        // A populated navigation pane still has an empty footer that can retain the whole view.
        var rows = new[] { "first" };
        switch (control is NavigationView nav ? nav.FooterPane : control)
        {
            case ItemsControl items:
                items.ItemsSource = ItemsView.Create(rows);
                items.ItemsSource = ItemsView.Empty;
                break;
            case ComboBox combo:
                combo.ItemsSource = ItemsView.Create(rows);
                combo.ItemsSource = ItemsView.EmptySelectable;
                break;
            case GridView grid:
                grid.ItemsSource = ItemsView.Create(rows);
                grid.ItemsSource = ItemsView.EmptySelectable;
                break;
            case TreeView tree:
                tree.ItemsSource = TreeItemsView.Create(rows, static _ => Array.Empty<string>());
                tree.ItemsSource = TreeItemsView.Empty;
                break;
        }
        return control;
    }

    [TestMethod]
    public void InitiallyEmptyMutableViews_ReceiveCollectionAndSelectionChangesAfterRefill()
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            var rows = new ObservableCollection<string>();
            var items = new ObservableItemsControl { ItemsSource = ItemsView.Create(rows) };
            var list = new ListBox { ItemsSource = ItemsView.Create(rows) };
            var combo = new ComboBox { ItemsSource = ItemsView.Create(rows) };
            var grid = new GridView { ItemsSource = ItemsView.Create(rows) };
            var tree = new TreeView { ItemsSource = TreeItemsView.Create(rows, static _ => Array.Empty<string>()) };

            uint initial = items.Generation;
            foreach (string name in new[] { "first", "second" })
            {
                // Pending selections need the collection event before the model can select the row.
                list.SelectedIndex = combo.SelectedIndex = grid.SelectedIndex = 0;
                tree.SelectedItem = name;
                rows.Add(name);
                Assert.AreEqual(name, list.SelectedItem);
                Assert.AreEqual(name, combo.SelectedItem);
                Assert.AreEqual(name, grid.SelectedItem);
                Assert.AreEqual(0, tree.ItemsSource.SelectedIndex);

                list.ItemsSource.SelectedIndex = combo.ItemsSource.SelectedIndex = grid.ItemsSource.SelectedIndex = -1;
                tree.ItemsSource.SelectedIndex = -1;
                Assert.IsNull(list.SelectedItem);
                Assert.IsNull(combo.SelectedItem);
                Assert.IsNull(grid.SelectedItem);
                Assert.IsNull(tree.SelectedItem);
                rows.Clear();
            }
            Assert.AreEqual(initial + 4u, items.Generation);
        });
    }

    private sealed class ObservableItemsControl : ItemsControl
    {
        internal uint Generation => ItemBindingGeneration;
    }
}
