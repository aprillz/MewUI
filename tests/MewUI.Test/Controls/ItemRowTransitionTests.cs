using System.Collections.ObjectModel;
using System.Diagnostics;

using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A row takes the look of its item at once when it is first shown or given another item, and animates what
/// changes while it shows the same one.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ItemRowTransitionTests
{
    private sealed record Row(int Id, double Size);

    private static ItemsLayout? LayoutOf(string name) => name switch
    {
        "fixed" => null,
        "variable" => new RowsLayout(),
        "stack" => new StackLayout(),
        "wrap" => new WrapLayout { ItemWidth = 280, ItemHeight = 24 },
        _ => new PanelLayout { Template = new ItemsPanelTemplate(static () => new StackPanel()) },
    };

    private static Window Show(FrameworkElement list, StyleSheet? sheet = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        list.Width = 300;
        list.Height = 200;
        var window = HeadlessWindow.Create(300, 200);
        window.StyleSheet = sheet;
        window.Content = list;
        window.PerformLayout();
        return window;
    }

    private static void FinishAnimations()
    {
        long start = Stopwatch.GetTimestamp();
        AnimationManager.Instance.UpdateAt(start);
        AnimationManager.Instance.UpdateAt(start + Stopwatch.Frequency);
    }

    private static TElement[] Rows<TElement>(ListBox list) where TElement : UIElement
        => list.GetRealizedContainers()
            .Select(static container => (TElement?)container.FindVisualChild<TElement>())
            .OfType<TElement>()
            .ToArray();

    private static int CountAnimated(IEnumerable<UIElement> elements, MewProperty property)
        => elements.Count(element => element.GetPropertyValueTrace(property).IsAnimated);

    [TestMethod]
    [DataRow("fixed")]
    [DataRow("variable")]
    [DataRow("stack")]
    [DataRow("panel")]
    [DataRow("wrap")]
    public void AControlInARow_AnimatesOnlyWhatChangesWhileItIsShown(string layout)
    {
        var list = new ListBox
        {
            ItemsLayout = LayoutOf(layout),
            ItemTemplate = new DelegateTemplate<int>(
                build: static _ => new ToggleSwitch(),
                bind: static (view, item, _, _) => ((ToggleSwitch)view).IsChecked = item % 3 != 0),
            ItemsSource = ItemsView.Create(Enumerable.Range(0, 200).ToArray()),
        };
        var window = Show(list);
        Assert.AreEqual(0, CountAnimated(Rows<ToggleSwitch>(list), Control.BackgroundProperty), "first display");

        window.PerformLayout();
        for (int step = 0; step < 4; step++)
        {
            window.SendMouseWheel(new Point(100, 100), -120);
            window.PerformLayout();
            Assert.AreEqual(0, CountAnimated(Rows<ToggleSwitch>(list), Control.BackgroundProperty), "scrolling");
        }

        var toggle = Rows<ToggleSwitch>(list).First(static row => row.Bounds.Y is > 40 and < 150);
        toggle.IsChecked = !toggle.IsChecked;
        window.PerformLayout();
        Assert.IsTrue(toggle.GetPropertyValueTrace(Control.BackgroundProperty).IsAnimated, "a toggle on screen");
        FinishAnimations();
    }

    [TestMethod]
    [DataRow("fixed")]
    [DataRow("variable")]
    [DataRow("stack")]
    [DataRow("panel")]
    [DataRow("wrap")]
    public void AnElementWithTransitions_TakesTheValuesOfAnotherItemAtOnce(string layout)
    {
        var items = new ObservableCollection<Row>(Enumerable.Range(0, 200).Select(static index => new Row(index, 10 + index)));
        var list = new ListBox
        {
            ItemsLayout = LayoutOf(layout),
            ItemTemplate = new DelegateTemplate<Row>(
                build: static _ => new Border { Transitions = [Transition.Create(FrameworkElement.MinWidthProperty, 200)] },
                bind: static (view, row, _, _) => ((Border)view).MinWidth = row!.Size),
            ItemsSource = ItemsView.Create(items, keySelector: static row => row.Id),
        };
        var window = Show(list);
        AssertRowsShowTheirItems("first display");

        window.PerformLayout();
        list.ScrollIntoView(150);
        window.PerformLayout();
        AssertRowsShowTheirItems("a far scroll");

        list.ScrollIntoView(0);
        window.PerformLayout();
        window.PerformLayout();
        items.Insert(0, new Row(1000, 77));
        window.PerformLayout();
        AssertRowsShowTheirItems("an insert at the top");

        window.PerformLayout();
        items[1] = new Row(2000, 55);
        window.PerformLayout();
        AssertRowsShowTheirItems("another item in the same place");

        window.PerformLayout();
        items[1] = new Row(2000, 95);
        window.PerformLayout();
        Assert.AreEqual(1, CountAnimated(Rows<Border>(list), FrameworkElement.MinWidthProperty), "a new version of the same item");
        FinishAnimations();
        AssertRowsShowTheirItems("the transition is over");

        void AssertRowsShowTheirItems(string when)
        {
            foreach (var container in list.GetRealizedContainers())
            {
                Assert.AreEqual(((Row)container.Item!).Size, ((Border)container.FindVisualChild<Border>()!).MinWidth, when);
            }
        }
    }

    [TestMethod]
    [DataRow("fixed")]
    [DataRow("variable")]
    [DataRow("stack")]
    [DataRow("panel")]
    [DataRow("wrap")]
    public void ARowGivenAnotherItem_DoesNotFadeFromTheSelectionOfTheFirst(string layout)
    {
        var sheet = new StyleSheet();
        sheet.Define<ItemContainer>(new Style(typeof(ItemContainer))
        {
            Transitions = [Transition.Create(Control.BackgroundProperty, 300)],
        });
        var items = new ObservableCollection<string>(Enumerable.Range(0, 50).Select(static index => $"item{index}"));
        var list = new ListBox { ItemsLayout = LayoutOf(layout), ItemsSource = ItemsView.Create(items) };
        var window = Show(list, sheet);
        list.SelectedIndex = 1;
        window.PerformLayout();
        Assert.AreEqual(1, CountAnimated(list.GetRealizedContainers(), Control.BackgroundProperty), "selecting a row on screen");
        FinishAnimations();

        var shown = list.GetRealizedContainers().ToDictionary(static container => container, static container => container.Item);
        items.Insert(0, "new");
        window.PerformLayout();

        var rebound = list.GetRealizedContainers()
            .Where(container => !shown.TryGetValue(container, out object? item) || !Equals(item, container.Item));
        Assert.AreEqual(0, CountAnimated(rebound, Control.BackgroundProperty));
        FinishAnimations();
    }

    [TestMethod]
    [DataRow("fixed")]
    [DataRow("panel")]
    public void ARowGivenAnotherItemWhileItAnimates_IsLeftWithoutAnyTransition(string layout)
    {
        var items = new ObservableCollection<int>(Enumerable.Range(0, 200));
        var list = new ListBox
        {
            ItemsLayout = LayoutOf(layout),
            ItemTemplate = new DelegateTemplate<int>(
                build: static _ => new Border
                {
                    Transitions = [Transition.Create(UIElement.OpacityProperty), Transition.Create(FrameworkElement.MinWidthProperty)],
                    Triggers = [ElementTrigger.When(UIElement.OpacityProperty, 0.4, Setter.Create(FrameworkElement.MinWidthProperty, 60.0))],
                },
                bind: static (_, _, _, _) => { }),
            ItemsSource = ItemsView.Create(items),
        };
        var window = Show(list);
        var rows = Rows<Border>(list);
        foreach (var row in rows)
        {
            row.Opacity = 0.4;
        }

        Assert.AreEqual(rows.Length, CountAnimated(rows, UIElement.OpacityProperty));
        items.Insert(0, 1000);
        window.PerformLayout();

        // Ending the fade sets the trigger off, whose value must not start moving either.
        var first = Rows<Border>(list)[0];
        Assert.IsFalse(first.GetPropertyValueTrace(UIElement.OpacityProperty).IsAnimated);
        Assert.IsFalse(first.GetPropertyValueTrace(FrameworkElement.MinWidthProperty).IsAnimated);
        FinishAnimations();
    }

    [TestMethod]
    public void AGridCell_TakesTheValuesOfAnotherItemAtOnce()
    {
        var items = new ObservableCollection<int>(Enumerable.Range(0, 200));
        var grid = new GridView { ItemsSource = ItemsView.Create(items) };
        grid.SetColumns(
        [
            new GridViewColumn<int>
            {
                Header = "Value",
                Width = 200,
                CellTemplate = new DelegateTemplate<int>(
                    build: static _ => new ToggleSwitch(),
                    bind: static (view, item, _, _) => ((ToggleSwitch)view).IsChecked = item % 3 != 0),
            },
        ]);
        var window = Show(grid);
        Assert.AreEqual(0, CountAnimated(Toggles(), Control.BackgroundProperty), "first display");

        window.PerformLayout();
        window.SendMouseWheel(new Point(100, 100), -120);
        window.PerformLayout();
        Assert.AreEqual(0, CountAnimated(Toggles(), Control.BackgroundProperty), "scrolling");

        window.PerformLayout();
        items.Insert(0, 1);
        window.PerformLayout();
        Assert.AreEqual(0, CountAnimated(Toggles(), Control.BackgroundProperty), "an insert at the top");

        List<ToggleSwitch> Toggles()
        {
            var toggles = new List<ToggleSwitch>();
            grid.VisitRealizedRows((_, row) => toggles.Add((ToggleSwitch)row.FindVisualChild<ToggleSwitch>()!));
            Assert.IsGreaterThan(3, toggles.Count);
            return toggles;
        }
    }
}
