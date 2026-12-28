using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.HotReload;

namespace MewUI.Test.HotReload;

[TestClass]
public sealed class HotReloadSelectionPropertyTests
{
    private static TabItem Page(string label) => new() { Header = new TextBlock { Text = label }, Content = new Border() };

    private static TabControl Tabs()
    {
        var control = new TabControl();
        control.AddTabs(Page("A"), Page("B"), Page("C"));
        return control;
    }

    private static void SupplyIndex(TabControl tabs, int value, ValueSource source)
    {
        tabs.PropertyStore.SetValue(TabControl.SelectedIndexProperty, value, source);
        tabs.ClearLocalValue(TabControl.SelectedIndexProperty);
        Assert.AreEqual(value, tabs.SelectedIndex);
        Assert.AreEqual(source, tabs.PropertyStore.GetSource(TabControl.SelectedIndexProperty.Id));
    }

    private static void Transfer(Element first, HotReloadSelection? original, Element next)
        => HotReloadSelection.Capture(first, original)?.Restore(next, original, HotReloadSelection.CaptureBaseline(next));

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void IntermediateStyleOrTriggerIsNotAUserSelection(bool trigger)
    {
        var tabs = Tabs();
        var original = HotReloadSelection.CaptureBaseline(tabs);
        SupplyIndex(tabs, 1, trigger ? ValueSource.ElementTrigger : ValueSource.Style);

        Assert.IsNull(HotReloadSelection.Capture(tabs, original));
        var next = Tabs();
        SupplyIndex(next, 2, ValueSource.Style);
        Transfer(tabs, original, next);
        Assert.AreEqual(2, next.SelectedIndex);
        Assert.AreEqual(ValueSource.Style, next.PropertyStore.GetSource(TabControl.SelectedIndexProperty.Id));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LocalSelectionOutranksAChangedStyleAndFollowsTheMovedTab(bool trigger)
    {
        var first = Tabs();
        SupplyIndex(first, 0, ValueSource.Style);
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 1;

        var next = new TabControl();
        next.AddTabs(Page("C"), Page("A"), Page("B"));
        var source = trigger ? ValueSource.TemplateTrigger : ValueSource.Style;
        SupplyIndex(next, 1, source);
        Transfer(first, original, next);

        Assert.AreEqual(2, next.SelectedIndex);
        Assert.AreEqual(ValueSource.Local, next.PropertyStore.GetSource(TabControl.SelectedIndexProperty.Id));
        next.ClearLocalValue(TabControl.SelectedIndexProperty);
        Assert.AreEqual(1, next.SelectedIndex);
        Assert.AreEqual(source, next.PropertyStore.GetSource(TabControl.SelectedIndexProperty.Id));
    }

    [TestMethod]
    public void LocalSelectionEqualToTheNewStyleStillOwnsFutureChanges()
    {
        var first = Tabs();
        SupplyIndex(first, 0, ValueSource.Style);
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 1;
        var next = Tabs();
        SupplyIndex(next, 1, ValueSource.Style);
        Transfer(first, original, next);

        next.PropertyStore.SetStyle(TabControl.SelectedIndexProperty, 2);
        Assert.AreEqual(1, next.SelectedIndex);
        next.ClearLocalValue(TabControl.SelectedIndexProperty);
        Assert.AreEqual(2, next.SelectedIndex);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NewLocalInitializerWinsEvenWhenItLooksLikeTheOldStyle(bool afterBaseline)
    {
        var first = Tabs();
        SupplyIndex(first, 0, ValueSource.Style);
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 2;
        var next = Tabs();
        SupplyIndex(next, 0, ValueSource.Style);
        var before = HotReloadSelection.CaptureBaseline(next);
        next.SelectedIndex = 0;
        var baseline = afterBaseline ? before : HotReloadSelection.CaptureBaseline(next);
        HotReloadSelection.Capture(first, original)!.Restore(next, original, baseline);
        Assert.AreEqual(0, next.SelectedIndex);
        Assert.AreEqual(ValueSource.Local, next.PropertyStore.GetSource(TabControl.SelectedIndexProperty.Id));
    }

    [TestMethod]
    public void RemovingAnExplicitNonzeroDefaultRevealsTheNewStyle()
    {
        var first = Tabs();
        first.SelectedIndex = 1;
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 2;
        var next = Tabs();
        SupplyIndex(next, 1, ValueSource.Style);
        Transfer(first, original, next);
        Assert.AreEqual(1, next.SelectedIndex);
        Assert.AreEqual(ValueSource.Style, next.PropertyStore.GetSource(TabControl.SelectedIndexProperty.Id));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AnimatedIndexDoesNotBecomeAnEditOrGetReplacedDuringRestore(bool animationOnTarget)
    {
        var first = Tabs();
        var original = HotReloadSelection.CaptureBaseline(first);
        var next = Tabs();
        var rebuilt = HotReloadSelection.CaptureBaseline(next);
        first.SelectedIndex = 1;
        var animated = animationOnTarget ? next : first;
        animated.PropertyStore.SetAnimatedValue(TabControl.SelectedIndexProperty.Id, 2);
        Assert.AreEqual(2, animated.SelectedIndex);

        var live = HotReloadSelection.Capture(first, original);
        if (!animationOnTarget) Assert.IsNull(live);
        live?.Restore(next, original, rebuilt);
        Assert.AreEqual(animationOnTarget ? 2 : 0, next.SelectedIndex);
        animated.PropertyStore.ClearAnimatedValue(TabControl.SelectedIndexProperty.Id);
        Assert.AreEqual(animationOnTarget ? 0 : 1, animated.SelectedIndex);
    }

    private static void SupplyItem(TabControl tabs, int index, ValueSource source)
    {
        tabs.PropertyStore.SetValue(TabControl.SelectedItemProperty, tabs.Tabs[index], source);
        tabs.ClearLocalValue(TabControl.SelectedItemProperty);
        Assert.AreSame(tabs.Tabs[index], tabs.SelectedItem);
        Assert.AreEqual(index, tabs.SelectedIndex);
        Assert.AreEqual(source, tabs.PropertyStore.GetSource(TabControl.SelectedItemProperty.Id));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void StyledTabItemDoesNotBecomeLocalWhenItsIndexIsSynchronized(bool trigger)
    {
        var first = Tabs();
        var original = HotReloadSelection.CaptureBaseline(first);
        var source = trigger ? ValueSource.ElementTrigger : ValueSource.Style;
        SupplyItem(first, 1, source);
        Assert.IsNull(HotReloadSelection.Capture(first, original));

        first.PropertyStore.SetValue(TabControl.SelectedItemProperty, first.Tabs[2], source);
        Assert.AreSame(first.Tabs[2], first.SelectedTab);
        Assert.AreEqual(source, first.PropertyStore.GetSource(TabControl.SelectedItemProperty.Id));
        Assert.IsNull(HotReloadSelection.Capture(first, original));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LocalTabItemFollowsReorderingOverANewTriggerEvenWhenItsIndexAlreadyMatches(bool same)
    {
        var first = Tabs();
        SupplyItem(first, 1, ValueSource.Style);
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedItem = first.Tabs[2];
        var next = new TabControl();
        next.AddTabs(Page("C"), Page("A"), Page("B"));
        int triggered = same ? 0 : 1;
        SupplyItem(next, triggered, ValueSource.ElementTrigger);
        Transfer(first, original, next);

        Assert.AreSame(next.Tabs[0], next.SelectedTab);
        Assert.AreSame(next.Tabs[0], next.SelectedItem);
        Assert.AreEqual(ValueSource.Local, next.PropertyStore.GetSource(TabControl.SelectedItemProperty.Id));
        next.PropertyStore.SetElementTrigger(TabControl.SelectedItemProperty, next.Tabs[2]);
        Assert.AreEqual(0, next.SelectedIndex);
        next.ClearLocalValue(TabControl.SelectedItemProperty);
        Assert.AreSame(next.Tabs[2], next.SelectedTab);
        Assert.AreEqual(ValueSource.ElementTrigger, next.PropertyStore.GetSource(TabControl.SelectedItemProperty.Id));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TemporarilyShowingTheFirstTabDoesNotCancelAPendingRequest(bool byItem)
    {
        var first = Tabs();
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 1;
        var next = new TabControl();
        var awaited = Page("D");
        if (byItem) next.SelectedItem = awaited;
        else next.SelectedIndex = 3;
        next.AddTabs(Page("A"), Page("B"), Page("C"));
        Assert.AreEqual(0, next.SelectedIndex);

        Transfer(first, original, next);
        Assert.AreEqual(0, next.SelectedIndex);
        next.AddTab(awaited);
        Assert.AreSame(awaited, next.SelectedTab);
        Assert.AreEqual(3, next.SelectedIndex);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ListSelectionFromASetterIsNotReplayed(bool byItem)
    {
        var first = new ListBox { ItemsSource = ItemsView.Create(new[] { "A", "B" }) };
        var original = HotReloadSelection.CaptureBaseline(first);
        if (byItem)
        {
            first.PropertyStore.SetStyle(ListBox.SelectedItemProperty, "B");
            first.ClearLocalValue(ListBox.SelectedItemProperty);
        }
        else
        {
            first.PropertyStore.SetElementTrigger(ListBox.SelectedIndexProperty, 1);
            first.ClearLocalValue(ListBox.SelectedIndexProperty);
        }

        Assert.AreEqual("B", first.SelectedItem);
        Assert.AreEqual(byItem ? ValueSource.Style : ValueSource.ElementTrigger,
            first.PropertyStore.GetSource(byItem ? ListBox.SelectedItemProperty.Id : ListBox.SelectedIndexProperty.Id));
        Assert.IsNull(HotReloadSelection.Capture(first, original));
        first.SelectedIndex = 0;
        Assert.IsNotNull(HotReloadSelection.Capture(first, original));
    }

    [TestMethod]
    public void LocalSelectionWinsWhenATriggerChangesAfterTheNewBaseline()
    {
        var first = Tabs();
        SupplyIndex(first, 0, ValueSource.Style);
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 1;
        var next = Tabs();
        SupplyIndex(next, 0, ValueSource.Style);
        var baseline = HotReloadSelection.CaptureBaseline(next);
        next.PropertyStore.SetElementTrigger(TabControl.SelectedIndexProperty, 2);
        Assert.AreEqual(2, next.SelectedIndex);

        HotReloadSelection.Capture(first, original)!.Restore(next, original, baseline);
        Assert.AreEqual(1, next.SelectedIndex);
        next.ClearLocalValue(TabControl.SelectedIndexProperty);
        Assert.AreEqual(2, next.SelectedIndex);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LocalChoiceMatchingAHiddenSetterIsStillAnEdit(bool byItem)
    {
        static ListBox List() => new() { ItemsSource = ItemsView.Create(new[] { "A", "B", "C" }), SelectedIndex = 0 };
        var first = List();
        if (byItem) first.PropertyStore.SetStyle(ListBox.SelectedItemProperty, "B");
        else first.PropertyStore.SetElementTrigger(ListBox.SelectedIndexProperty, 1);
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 1;
        Assert.AreEqual("B", first.SelectedItem);
        var next = List();
        next.PropertyStore.SetStyle(ListBox.SelectedIndexProperty, 2);
        Transfer(first, original, next);
        Assert.AreEqual("B", next.SelectedItem);
    }

    [TestMethod]
    public void MultiSelectionKeepsExtraRowsWhenTheLocalPrimaryIsUnchangedAndStylesChange()
    {
        static ListBox List(string[] names, int style)
        {
            var list = new ListBox
            {
                ItemsSource = ItemsView.Create(names),
                SelectionMode = ItemsSelectionMode.Extended,
                SelectedIndex = 2,
            };
            list.PropertyStore.SetStyle(ListBox.SelectedIndexProperty, style);
            return list;
        }

        var first = List(["A", "B", "C", "D"], 2);
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectRange(0, 2);
        Assert.AreEqual(2, first.SelectedIndex);
        var next = List(["D", "A", "C", "B"], 1);
        Transfer(first, original, next);
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, next.SelectedIndices.ToArray());
        Assert.AreEqual("C", next.SelectedItem);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ABindingHiddenByATriggerStillOwnsTheSelection(bool byItem)
    {
        var first = Tabs();
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedIndex = 1;
        var next = Tabs();
        var before = HotReloadSelection.CaptureBaseline(next);
        if (byItem)
        {
            next.SetBinding(TabControl.SelectedItemProperty, new ObservableValue<object?>(next.Tabs[0]));
            next.PropertyStore.SetElementTrigger(TabControl.SelectedItemProperty, next.Tabs[0]);
        }
        else
        {
            next.SetBinding(TabControl.SelectedIndexProperty, new ObservableValue<int>(0));
            next.PropertyStore.SetElementTrigger(TabControl.SelectedIndexProperty, 0);
        }
        Assert.IsNull(HotReloadSelection.CaptureBaseline(next));
        HotReloadSelection.Capture(first, original)!.Restore(next, original, before);
        Assert.AreEqual(0, next.SelectedIndex);
    }

    [TestMethod]
    public void ExplicitFooterDefaultWinsEvenThoughTheMainIndexIsAlwaysMinusOne()
    {
        static NavigationView View() => new NavigationView().Items(["Home"]).FooterItems(["A", "B", "C"]);
        var first = View();
        first.SelectedItem = "A";
        var original = HotReloadSelection.CaptureBaseline(first);
        first.SelectedItem = "B";
        var next = View();
        next.SelectedItem = "C";
        Transfer(first, original, next);
        Assert.AreEqual(-1, next.SelectedIndex);
        Assert.AreEqual("C", next.SelectedItem);
        Assert.AreEqual(2, next.FooterPane.SelectedIndex);
    }
}
