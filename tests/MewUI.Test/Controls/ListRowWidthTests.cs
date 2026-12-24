using System.Collections.ObjectModel;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>A list of fixed-height rows is as wide as the widest row it has shown.</summary>
[TestClass]
public sealed class ListRowWidthTests
{
    private const int WIDE_INDEX = 500;
    private const double WIDE_WIDTH = 400;
    private const double NARROW_WIDTH = 60;

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AWiderRowComingIntoView_WidensTheList_AndLeavingItKeepsTheWidth(bool isListBox)
    {
        var items = CreateItems();
        var list = CreateList(isListBox, items);
        using var window = Show(list);
        double before = list.DesiredSize.Width;
        Assert.IsLessThan(WIDE_WIDTH, before);
        Assert.IsGreaterThanOrEqualTo(NARROW_WIDTH, before);

        list.ScrollIntoView(WIDE_INDEX);
        window.PerformLayout();
        double widened = list.DesiredSize.Width;
        Assert.IsGreaterThanOrEqualTo(WIDE_WIDTH, widened, "the row in view was not counted in the same layout");
        Assert.AreEqual(widened, list.Bounds.Width, 1);

        list.ScrollIntoView(0);
        window.PerformLayout();
        Assert.AreEqual(widened, list.DesiredSize.Width, 0.001);

        items.Add(NARROW_WIDTH);
        window.PerformLayout();
        Assert.AreEqual(widened, list.DesiredSize.Width, 0.001, "an added item made the list narrower");

        items.RemoveAt(WIDE_INDEX);
        window.PerformLayout();
        Assert.AreEqual(before, list.DesiredSize.Width, 0.001, "the width of a removed row was kept");
    }

    [TestMethod]
    public void AWiderRowComingIntoView_CanBeScrolledToSideways()
    {
        var list = (ListBox)CreateList(isListBox: true, CreateItems());
        list.Width = 150;
        using var window = Show(list);
        Assert.IsLessThanOrEqualTo(list.ScrollHost.ViewportWidth, list.ScrollHost.ExtentWidth);

        list.ScrollIntoView(WIDE_INDEX);
        window.PerformLayout();

        Assert.IsGreaterThanOrEqualTo(WIDE_WIDTH, list.ScrollHost.ExtentWidth);
        Assert.IsTrue(list.TryGetContainer(WIDE_INDEX, out var container));
        Assert.AreEqual(list.ScrollHost.ExtentWidth, container.Bounds.Width, 1);
    }

    [TestMethod]
    public void MeasuringALongList_BuildsOnlyTheRowsItShows()
    {
        int built = 0;
        var list = new ListBox
        {
            ItemsSource = ItemsView.Create(Enumerable.Range(0, 100_000).ToArray()),
            ItemTemplate = new DelegateTemplate<int>(
                build: _ =>
                {
                    built++;
                    return new Border { Width = NARROW_WIDTH };
                },
                bind: static (_, _, _, _) => { }),
        };

        list.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        Assert.IsGreaterThanOrEqualTo(NARROW_WIDTH, list.DesiredSize.Width);
        Assert.IsLessThan(20, built);
    }

    [TestMethod]
    public void ScrollingToWiderRows_AddsNoContainers()
    {
        int built = 0;
        var list = CreateList(isListBox: true, CreateItems(), () => built++);
        using var window = Show(list);
        list.ScrollIntoView(100);
        window.PerformLayout();
        int before = built;

        for (int index = 120; index < 900; index += 40)
        {
            list.ScrollIntoView(index);
            window.PerformLayout();
        }

        Assert.IsLessThanOrEqualTo(1, built - before, $"{built - before} more containers were built");
    }

    private static ObservableCollection<double> CreateItems()
        => new(Enumerable.Range(0, 1000).Select(static index => index == WIDE_INDEX ? WIDE_WIDTH : NARROW_WIDTH));

    private static ItemsControl CreateList(bool isListBox, ObservableCollection<double> items, Action? onBuild = null)
    {
        var list = isListBox ? new ListBox() : new ItemsControl();
        list.HorizontalAlignment = HorizontalAlignment.Left;
        list.Height = 200;
        list.ItemTemplate = new DelegateTemplate<double>(
            build: _ =>
            {
                onBuild?.Invoke();
                return new Border { HorizontalAlignment = HorizontalAlignment.Left };
            },
            bind: static (view, width, _, _) => ((Border)view).Width = width);
        list.ItemsSource = ItemsView.Create(items);
        return list;
    }

    private static Window Show(ItemsControl list)
    {
        var window = HeadlessWindow.Create(1000, 300);
        window.Content = list;
        window.PerformLayout();
        return window;
    }
}
