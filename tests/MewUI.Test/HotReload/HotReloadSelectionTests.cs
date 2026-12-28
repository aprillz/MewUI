using Aprillz.MewUI;
using Aprillz.MewUI.Automation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.HotReload;

namespace MewUI.Test.HotReload;

[TestClass]
public sealed class HotReloadSelectionTests
{
    private static ListBox List(params string[] items) => new() { ItemsSource = ItemsView.Create(items) };

    private static TabControl Tabs(params string[] labels)
    {
        var tabs = new TabControl();
        foreach (string label in labels)
        {
            tabs.AddTab(new TabItem { Header = new TextBlock { Text = label }, Content = new Border() });
        }
        return tabs;
    }

    private static void Restore(Element live, HotReloadSelection? original, Element rebuilt)
        => HotReloadSelection.Capture(live)!.Restore(rebuilt, original, HotReloadSelection.CaptureBaseline(rebuilt));

    [TestMethod]
    public void ListBox_UsesTheItemAfterReordering_AndSkipsRemovedOrAmbiguousItems()
    {
        var list = List("A", "B", "C");
        var original = HotReloadSelection.CaptureBaseline(list);
        list.SelectedIndex = 1;

        var reordered = List("B", "A", "C");
        Restore(list, original, reordered);
        Assert.AreEqual(0, reordered.SelectedIndex);
        Assert.AreEqual("B", reordered.SelectedItem);

        var removed = List("A", "C");
        Restore(list, original, removed);
        Assert.AreEqual(-1, removed.SelectedIndex);

        var ambiguous = List("A", "B", "B");
        Restore(list, original, ambiguous);
        Assert.AreEqual(-1, ambiguous.SelectedIndex);
    }

    [TestMethod]
    public void ComboBox_UsesTheSuppliedKeyForNewObjects()
    {
        static ComboBox Combo(params (int Id, string Title)[] items) => new()
        {
            ItemsSource = ItemsView.Create(items, item => item.Title, item => item.Id),
        };

        var combo = Combo((1, "One"), (2, "Two"));
        var original = HotReloadSelection.CaptureBaseline(combo);
        combo.SelectedIndex = 1;

        var rebuilt = Combo((2, "Deux"), (1, "Un"));
        Restore(combo, original, rebuilt);
        Assert.AreEqual(0, rebuilt.SelectedIndex);
        Assert.AreEqual("Deux", rebuilt.SelectedText);
    }

    [TestMethod]
    public void ChangedDefaultOrLaterProgrammaticSelectionWins()
    {
        var list = List("A", "B", "C");
        list.SelectedIndex = 0;
        var original = HotReloadSelection.CaptureBaseline(list);
        list.SelectedIndex = 1;

        var rebuilt = List("A", "B", "C");
        rebuilt.SelectedIndex = 2;
        Restore(list, original, rebuilt);
        Assert.AreEqual(2, rebuilt.SelectedIndex);

        rebuilt.SelectedIndex = 0;
        var baseline = HotReloadSelection.CaptureBaseline(rebuilt);
        rebuilt.SelectedIndex = 2;
        HotReloadSelection.Capture(list)!.Restore(rebuilt, original, baseline);
        Assert.AreEqual(2, rebuilt.SelectedIndex);
    }

    [TestMethod]
    public void UserCanClearAnUnchangedDefault()
    {
        var list = List("A", "B");
        list.SelectedIndex = 0;
        var original = HotReloadSelection.CaptureBaseline(list);
        list.ClearSelection();

        var rebuilt = List("A", "B");
        rebuilt.SelectedIndex = 0;
        Restore(list, original, rebuilt);
        Assert.AreEqual(-1, rebuilt.SelectedIndex);
        Assert.IsNull(rebuilt.SelectedItem);
    }

    [TestMethod]
    public void ListBox_MultiSelectionKeepsSurvivorsAndPrimaryAfterReordering()
    {
        var list = List("A", "B", "C", "D", "E");
        list.SelectionMode = ItemsSelectionMode.Extended;
        var original = HotReloadSelection.CaptureBaseline(list);
        list.SelectRange(1, 3);

        var rebuilt = List("D", "A", "B", "E");
        rebuilt.SelectionMode = ItemsSelectionMode.Extended;
        Restore(list, original, rebuilt);
        CollectionAssert.AreEqual(new[] { 0, 2 }, rebuilt.SelectedIndices.ToArray());
        Assert.AreEqual(0, rebuilt.SelectedIndex);
        Assert.AreEqual("D", rebuilt.SelectedItem);
    }

    [TestMethod]
    public void GridView_MultiSelectionFollowsRowsAndHonorsNewBinding()
    {
        static GridView Grid(params string[] rows) => new()
        {
            ItemsSource = ItemsView.Create(rows),
            SelectionMode = ItemsSelectionMode.Extended,
        };

        var first = Grid("A", "B", "C");
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectRange(1, 2);
        var next = Grid("C", "A", "B");
        Restore(first, original, next);
        CollectionAssert.AreEqual(new[] { 0, 2 }, next.SelectedIndices.ToArray());
        Assert.AreEqual("C", next.SelectedItem);

        var bound = Grid("C", "A", "B");
        var source = new ObservableValue<int>(1);
        bound.SetBinding(GridView.SelectedIndexProperty, source);
        Restore(first, original, bound);
        Assert.AreEqual((1, 1), (source.Value, bound.SelectedIndex));
    }

    [TestMethod]
    public void GridView_UsesDisplayedRowsAcrossSortChanges()
    {
        static GridView Grid(GridViewSortDirection direction)
        {
            var grid = new GridView
            {
                ItemsSource = ItemsView.Create(new[] { "D", "A", "C", "B" }),
                SelectionMode = ItemsSelectionMode.Extended,
            };
            grid.Columns.Add(new GridViewColumn
            {
                Header = "Name",
                CellTemplate = new DelegateTemplate<string>(_ => new TextBlock(), static (_, _, _, _) => { }),
                SortComparer = Comparer<object?>.Create((a, b) => string.CompareOrdinal((string?)a, (string?)b)),
            });
            grid.SortByColumn(0, direction);
            return grid;
        }

        var first = Grid(GridViewSortDirection.Ascending);
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectRange(0, 1);
        Assert.AreEqual("B", first.SelectedItem);

        var next = Grid(GridViewSortDirection.Descending);
        Restore(first, original, next);
        CollectionAssert.AreEqual(new[] { 2, 3 }, next.SelectedIndices.ToArray());
        Assert.AreEqual("B", next.SelectedItem);
    }

    [TestMethod]
    public void BindingsOnEitherPropertyOwnTheSelection()
    {
        var list = List("A", "B");
        var original = HotReloadSelection.CaptureBaseline(list);
        list.SelectedIndex = 1;
        var rebuilt = List("A", "B");
        var baseline = HotReloadSelection.CaptureBaseline(rebuilt);
        var item = new ObservableValue<object?>(null);
        rebuilt.SetBinding(ListBox.SelectedItemProperty, item);
        HotReloadSelection.Capture(list)!.Restore(rebuilt, original, baseline);
        Assert.AreEqual(-1, rebuilt.SelectedIndex);
        Assert.IsNull(item.Value);
        Assert.IsNull(HotReloadSelection.Capture(rebuilt));

        var combo = new ComboBox { ItemsSource = ItemsView.Create(new[] { "A", "B" }) };
        combo.SetBinding(ComboBox.SelectedIndexProperty, new ObservableValue<int>(0));
        Assert.IsNull(HotReloadSelection.Capture(combo));

        var tabs = Tabs("A", "B");
        tabs.SetBinding(TabControl.SelectedItemProperty, new ObservableValue<object?>(tabs.Tabs[1]));
        Assert.IsNull(HotReloadSelection.Capture(tabs));
    }

    [TestMethod]
    public void Tabs_UseUniqueHeaderAndSkipDisabledTabs()
    {
        var tabs = Tabs("A", "B", "C");
        var original = HotReloadSelection.CaptureBaseline(tabs);
        tabs.SelectedIndex = 1;

        var rebuilt = Tabs("A", "C", "B");
        Restore(tabs, original, rebuilt);
        Assert.AreSame(rebuilt.Tabs[2], rebuilt.SelectedTab);

        var disabled = Tabs("A", "C", "B");
        disabled.Tabs[2].IsEnabled = false;
        Restore(tabs, original, disabled);
        Assert.AreEqual(0, disabled.SelectedIndex);
    }

    [TestMethod]
    public void Tabs_ContentAutomationIdSurvivesRenaming()
    {
        var tabs = Tabs("A", "B");
        var original = HotReloadSelection.CaptureBaseline(tabs);
        AutomationProperties.SetAutomationId((UIElement)tabs.Tabs[1].Content!, "second");
        tabs.SelectedIndex = 1;

        var rebuilt = Tabs("A", "New");
        AutomationProperties.SetAutomationId((UIElement)rebuilt.Tabs[1].Content!, "second");
        Restore(tabs, original, rebuilt);
        Assert.AreEqual(1, rebuilt.SelectedIndex);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NavigationView_RestoresOnlyTheActivePane(bool footer)
    {
        var view = new NavigationView().Items(["Home", "Files"]).FooterItems(["About", "Settings"]);
        var original = HotReloadSelection.CaptureBaseline(view);
        view.SelectedItem = footer ? "Settings" : "Files";

        var rebuilt = new NavigationView().Items(["Files", "Home"]).FooterItems(["Settings", "About"]);
        Restore(view, original, rebuilt);
        Assert.AreEqual(footer ? -1 : 0, rebuilt.SelectedIndex);
        Assert.AreEqual(footer ? 0 : -1, rebuilt.FooterPane.SelectedIndex);
        Assert.AreEqual(view.SelectedItem, rebuilt.SelectedItem);

        rebuilt.Pane.SetBinding(SelectingItemsControl.SelectedIndexProperty, new ObservableValue<int>(0));
        Assert.IsNull(HotReloadSelection.Capture(rebuilt));
    }

    [TestMethod]
    [DoNotParallelize]
    public void SingleSelection_MatchingRemovedOrDuplicateStringsDoesNotAllocate()
    {
        var list = List("A", "B");
        var original = HotReloadSelection.CaptureBaseline(list);
        list.SelectedIndex = 1;
        var live = HotReloadSelection.Capture(list)!;
        var removed = List("C", "A");
        var ambiguous = List("B", "A", "B");
        var missingDefault = HotReloadSelection.CaptureBaseline(removed);
        var ambiguousDefault = HotReloadSelection.CaptureBaseline(ambiguous);

        // Isolate matching from the control's own change notifications and selection synchronization.
        live.Restore(removed, original, missingDefault);
        live.Restore(ambiguous, original, ambiguousDefault);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            live.Restore(removed, original, missingDefault);
            live.Restore(ambiguous, original, ambiguousDefault);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.AreEqual(0L, allocated);
        Assert.AreEqual(-1, removed.SelectedIndex);
        Assert.AreEqual(-1, ambiguous.SelectedIndex);
    }

    [TestMethod]
    [DoNotParallelize]
    public void SingleSelection_CapturingAStringCostsTheSameAsAnEmptySelection()
    {
        static long Measure(ListBox list)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                GC.KeepAlive(HotReloadSelection.CaptureBaseline(list));
                GC.KeepAlive(HotReloadSelection.Capture(list));
            }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        var empty = List("A", "B");
        var selected = List("A", "B");
        selected.SelectedIndex = 1;
        _ = Measure(empty);
        _ = Measure(selected);
        Assert.AreEqual(Measure(empty), Measure(selected));
    }

    [TestMethod]
    public void Tabs_AutomationIdCannotMatchAnIdenticalHeaderOrAnotherDuplicateId()
    {
        var tabs = Tabs("A", "B");
        AutomationProperties.SetAutomationId((UIElement)tabs.Tabs[1].Content!, "key");
        var original = HotReloadSelection.CaptureBaseline(tabs);
        tabs.SelectedIndex = 1;

        var rebuilt = Tabs("A", "key", "C");
        AutomationProperties.SetAutomationId((UIElement)rebuilt.Tabs[2].Content!, "key");
        Restore(tabs, original, rebuilt);
        Assert.AreEqual(2, rebuilt.SelectedIndex);

        rebuilt.SelectedIndex = 0;
        AutomationProperties.SetAutomationId((UIElement)rebuilt.Tabs[1].Content!, "key");
        Restore(tabs, original, rebuilt);
        Assert.AreEqual(0, rebuilt.SelectedIndex);
    }

    [TestMethod]
    public void NavigationView_DoesNotSelectAnItemThatBecameAHeader()
    {
        var first = new NavigationView().Items(["Home", "Files"]);
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 1;
        var next = new NavigationView().Items(["Home", "Files"],
            kind: item => item == "Files" ? NavigationItemKind.Header : NavigationItemKind.Item);
        Restore(first, original, next);
        Assert.AreEqual(-1, next.SelectedIndex);
        Assert.IsNull(next.SelectedItem);
    }

    private static ListBox Extended(params string[] items)
    {
        var list = List(items);
        list.SelectionMode = ItemsSelectionMode.Extended;
        return list;
    }

    [TestMethod]
    public void MultiSelection_AChangedDefaultSetOrPrimaryWins()
    {
        var list = Extended("A", "B", "C", "D");
        list.SelectRange(0, 2);
        var original = HotReloadSelection.CaptureBaseline(list);
        list.SelectedIndex = 3;

        var changedSet = Extended("A", "B", "C", "D");
        changedSet.SelectRange(1, 2);
        Restore(list, original, changedSet);
        CollectionAssert.AreEqual(new[] { 1, 2 }, changedSet.SelectedIndices.ToArray());

        var changedPrimary = Extended("A", "B", "C", "D");
        changedPrimary.SelectRange(2, 0);
        Restore(list, original, changedPrimary);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, changedPrimary.SelectedIndices.ToArray());
        Assert.AreEqual(0, changedPrimary.SelectedIndex);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void MultiSelection_UserCanKeepOnlyTheDefaultPrimaryOrClearEverything(bool keepPrimary)
    {
        var list = Extended("A", "B", "C");
        list.SelectRange(0, 2);
        var original = HotReloadSelection.CaptureBaseline(list);
        if (keepPrimary)
        {
            list.SelectRange(2, 2);
        }
        else
        {
            list.ClearSelection();
        }

        var rebuilt = Extended("A", "B", "C");
        rebuilt.SelectRange(0, 2);
        Restore(list, original, rebuilt);
        Assert.AreEqual(keepPrimary ? 2 : -1, rebuilt.SelectedIndex);
        CollectionAssert.AreEqual(keepPrimary ? new[] { 2 } : Array.Empty<int>(), rebuilt.SelectedIndices.ToArray());
    }

    [TestMethod]
    public void MultiSelection_RemovedPrimaryFallsBackToFirstUniqueSurvivor()
    {
        var first = Extended("A", "B", "C", "D", "E");
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectAll();

        var rebuilt = Extended("B", "C", "B", "A");
        Restore(first, original, rebuilt);
        CollectionAssert.AreEqual(new[] { 1, 3 }, rebuilt.SelectedIndices.ToArray());
        Assert.AreEqual("C", rebuilt.SelectedItem);
    }

    [TestMethod]
    public void MultiSelection_DuplicateSelectedKeysCannotCollapseOntoAnUnrelatedRow()
    {
        var first = Extended("A", "B", "B");
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectAll();
        var rebuilt = Extended("B", "A");
        Restore(first, original, rebuilt);
        CollectionAssert.AreEqual(new[] { 1 }, rebuilt.SelectedIndices.ToArray());
        Assert.AreEqual("A", rebuilt.SelectedItem);
    }

    [TestMethod]
    public void MultiSelection_LongReversedRangeKeepsThePrimaryAfterRotation()
    {
        string[] entries = Enumerable.Range(0, 100).Select(index => index.ToString()).ToArray();
        var first = Extended(entries);
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectRange(90, 10);
        var rebuilt = Extended(entries[50..].Concat(entries[..50]).ToArray());

        Restore(first, original, rebuilt);
        Assert.HasCount(81, rebuilt.SelectedIndices);
        Assert.AreEqual(60, rebuilt.SelectedIndex);
        Assert.AreEqual("10", rebuilt.SelectedItem);
        Assert.IsTrue(rebuilt.IsSelected(0));
        Assert.IsTrue(rebuilt.IsSelected(99));
        Assert.IsFalse(rebuilt.IsSelected(50));
    }

    [TestMethod]
    public void SingleSelection_AnOldDuplicateDoesNotIdentifyTheOnlySurvivor()
    {
        var first = List("Home", "Duplicate", "Duplicate");
        first.SelectedIndex = 0;
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 2;
        var live = HotReloadSelection.Capture(first, original);
        first.ItemsSource = ItemsView.EmptySelectable;

        var next = List("Home", "Duplicate");
        next.SelectedIndex = 0;
        live?.Restore(next, original, HotReloadSelection.CaptureBaseline(next));
        Assert.AreEqual("Home", next.SelectedItem);
    }

    [TestMethod]
    public void MultiSelection_DuplicateOnAnUnselectedOldRowInvalidatesOnlyItsKey()
    {
        var first = Extended("A", "B", "C", "B");
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectRange(0, 1);
        var next = Extended("C", "B", "A");
        Restore(first, original, next);
        CollectionAssert.AreEqual(new[] { 2 }, next.SelectedIndices.ToArray());
        Assert.AreEqual("A", next.SelectedItem);
    }

    [TestMethod]
    public void SameIndex_ChangedLiveKeyFollowsTheSelection()
    {
        var first = List("A", "B");
        first.SelectedIndex = 0;
        var original = HotReloadSelection.CaptureBaseline(first);
        first.ItemsSource = ItemsView.Create(new[] { "B", "A" });
        Assert.AreEqual(0, first.SelectedIndex);
        var live = HotReloadSelection.Capture(first, original);
        Assert.IsNotNull(live);

        var rebuilt = List("A", "B");
        rebuilt.SelectedIndex = 0;
        live.Restore(rebuilt, original, HotReloadSelection.CaptureBaseline(rebuilt));
        Assert.AreEqual("B", rebuilt.SelectedItem);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SameIndex_ChangedDefaultOrLaterReplacementWins(bool afterBaseline)
    {
        var first = List("A", "B", "C");
        first.SelectedIndex = 0;
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 1;

        var rebuilt = List("A", "B", "C");
        rebuilt.SelectedIndex = 0;
        var before = HotReloadSelection.CaptureBaseline(rebuilt);
        rebuilt.ItemsSource = ItemsView.Create(new[] { "C", "B", "A" });
        var baseline = afterBaseline ? before : HotReloadSelection.CaptureBaseline(rebuilt);
        HotReloadSelection.Capture(first, original)!.Restore(rebuilt, original, baseline);
        Assert.AreEqual("C", rebuilt.SelectedItem);
    }

    [TestMethod]
    public void MultiSelection_AChangedNonPrimaryDefaultKeyAlsoWins()
    {
        var first = Extended("A", "B", "C");
        first.SelectRange(0, 1);
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 2;

        var rebuilt = Extended("X", "B", "C");
        rebuilt.SelectRange(0, 1);
        Restore(first, original, rebuilt);
        CollectionAssert.AreEqual(new[] { 0, 1 }, rebuilt.SelectedIndices.ToArray());
        Assert.AreEqual("B", rebuilt.SelectedItem);
    }

    [TestMethod]
    public void Tabs_FirstPageMovedOrExplicitDefaultChanged()
    {
        var first = Tabs("Home", "Search", "Files");
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 2;

        var reordered = Tabs("Search", "Files", "Home");
        Restore(first, original, reordered);
        Assert.AreEqual(1, reordered.SelectedIndex);

        var explicitDefault = Tabs("Search", "Files", "Home");
        explicitDefault.SelectedIndex = 2;
        Restore(first, original, explicitDefault);
        Assert.AreEqual(2, explicitDefault.SelectedIndex);

        var replaced = Tabs("New", "Search", "Files");
        Restore(first, original, replaced);
        Assert.AreEqual(0, replaced.SelectedIndex);
    }

    [TestMethod]
    public void Navigation_FirstPageMovedOrExplicitDefaultChanged()
    {
        var first = new NavigationView().Items(["Home", "Search", "Files"]);
        first.SelectedIndex = 0;
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 2;

        var reordered = new NavigationView().Items(["Search", "Files", "Home"]);
        reordered.SelectedIndex = 0;
        Restore(first, original, reordered);
        Assert.AreEqual("Files", reordered.SelectedItem);

        var explicitDefault = new NavigationView().Items(["Search", "Files", "Home"]);
        explicitDefault.SelectedIndex = 2;
        Restore(first, original, explicitDefault);
        Assert.AreEqual("Home", explicitDefault.SelectedItem);

        var replaced = new NavigationView().Items(["New", "Search", "Files"]);
        replaced.SelectedIndex = 0;
        Restore(first, original, replaced);
        Assert.AreEqual("New", replaced.SelectedItem);
    }

    [TestMethod]
    public void Capture_SkipsLargeUnchangedSelectionsAndDoesNotScanAfterClearing()
    {
        int calls = 0;
        var list = new ListBox
        {
            ItemsSource = ItemsView.Create(Enumerable.Range(0, 4096).ToArray(), keySelector: value =>
            {
                calls++;
                return value;
            }),
        };
        var empty = HotReloadSelection.CaptureBaseline(list);
        Assert.IsNull(HotReloadSelection.Capture(list, empty));
        Assert.AreEqual(0, calls);

        list.SelectedIndex = 3000;
        var original = HotReloadSelection.CaptureBaseline(list);
        calls = 0;
        Assert.IsNull(HotReloadSelection.Capture(list, original));
        Assert.AreEqual(1, calls, "Only the currently selected key is needed to verify the default.");

        list.SelectedIndex = 10;
        calls = 0;
        Assert.IsNotNull(HotReloadSelection.Capture(list, original));
        Assert.AreEqual(4096, calls, "Each old key is read once to rule out a duplicate.");

        list.ClearSelection();
        calls = 0;
        Assert.IsNotNull(HotReloadSelection.Capture(list, original));
        Assert.AreEqual(0, calls);
    }

    [TestMethod]
    [DoNotParallelize]
    public void Capture_UnchangedOrEmptyStringSelectionAllocatesNothing()
    {
        var empty = List("Home", "Search");
        var active = List("Home", "Search");
        active.SelectedIndex = 1;
        var emptyDefault = HotReloadSelection.CaptureBaseline(empty);
        var activeDefault = HotReloadSelection.CaptureBaseline(active);
        Assert.IsNull(HotReloadSelection.Capture(empty, emptyDefault));
        Assert.IsNull(HotReloadSelection.Capture(active, activeDefault));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            GC.KeepAlive(HotReloadSelection.Capture(empty, emptyDefault));
            GC.KeepAlive(HotReloadSelection.Capture(active, activeDefault));
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.AreEqual(0L, allocated);
    }

    [TestMethod]
    public void DeferredSelection_RequiresSafeKeysOnEverySelectedRow()
    {
        object[] rows = ["Home", Guid.NewGuid(), new Border(), (42, new object())];
        var list = new ListBox
        {
            ItemsSource = ItemsView.Create(rows),
            SelectionMode = ItemsSelectionMode.Extended,
        };
        Assert.IsTrue(HotReloadSelection.Capture(list)!.CanDefer);
        list.SelectRange(0, 1);
        Assert.IsTrue(HotReloadSelection.Capture(list)!.CanDefer);
        list.SelectRange(1, 2);
        Assert.IsFalse(HotReloadSelection.Capture(list)!.CanDefer);
        list.SelectedIndex = 3;
        Assert.IsFalse(HotReloadSelection.Capture(list)!.CanDefer);

        list.ItemsSource = ItemsView.Create(rows, keySelector: row => Array.IndexOf(rows, row));
        list.SelectedIndex = 2;
        Assert.IsTrue(HotReloadSelection.Capture(list)!.CanDefer);
    }
}
