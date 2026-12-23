using System.Collections.ObjectModel;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// Rows whose heights are known only once measured: how many are made to fill the viewport, and that the
/// rows on screen move by what was asked, whatever measuring does to the estimated extent.
/// </summary>
[TestClass]
public sealed class VariableHeightScrollTests
{
    private const double WIDTH = 300;
    private const double HEIGHT = 800;
    private const int ROW_COUNT = 500;

    [TestMethod]
    public void FirstLayout_BindsOnlyTheRowsMeasuredToFillTheViewport()
    {
        RequireWindows();
        var list = new ListWindow(index => index == 0 ? 400 : 60);

        // 400 plus seven rows of 60 cover the viewport; the overscan takes one or two more.
        Assert.IsTrue(list.BindCount <= 10, $"{list.BindCount} rows were bound");
        list.AssertViewportIsCovered();
    }

    [TestMethod]
    public void JumpIntoTallRows_BindsOnlyTheRowsMeasuredToFillTheViewport()
    {
        RequireWindows();
        var list = new ListWindow(index => index < 100 ? 20 : 300);
        list.BindCount = 0;

        list.ScrollTo(5000);

        Assert.IsTrue(list.BindCount <= 6, $"{list.BindCount} rows were bound");
        list.AssertViewportIsCovered();
    }

    [TestMethod]
    [DataRow(48d)]
    [DataRow(150d)]
    public void ScrollingUpFromTheEnd_MovesTheRowsByTheRequestedStep(double step)
    {
        RequireWindows();
        var list = new ListWindow(MixedHeight, ItemsAnchor.Bottom);
        Assert.IsNotNull(list.BoundsOf(ROW_COUNT - 1), "the list does not start at its end");

        for (int index = 0; index < 60; index++)
        {
            var before = list.RowTops();
            list.ScrollTo(list.Viewer.VerticalOffset - step);

            var after = list.RowTops();
            int shared = before.Keys.First(after.ContainsKey);
            Assert.AreEqual(step, after[shared] - before[shared], 1.001, $"step {index}, row {shared}");
        }
    }

    [TestMethod]
    public void ScrollIntoViewFromTheEnd_ShowsTheRowWhenTheExtentShrinks()
    {
        RequireWindows();
        // The tall first row weighs less on the average with every row measured, so the extent keeps shrinking.
        var list = new ListWindow(index => index == 0 ? 400 : 60);
        list.ScrollIntoView(ROW_COUNT - 1);

        list.ScrollIntoView(200);

        list.AssertRowIsInView(200);
    }

    [TestMethod]
    public void ScrollIntoViewOfShortRowsPastTallOnes_ShowsTheRowInOneLayout()
    {
        RequireWindows();
        var list = new ListWindow(index => index < 100 ? 300 : 20);

        list.ScrollIntoView(ROW_COUNT - 1);

        list.AssertRowIsInView(ROW_COUNT - 1);
        list.AssertViewportIsCovered();
    }

    [TestMethod]
    public void ScrollingToTheEstimatedEnd_ShowsTheLastRow()
    {
        RequireWindows();
        var list = new ListWindow(index => index < 100 ? 20 : 300);

        list.ScrollTo(double.MaxValue);

        list.AssertRowIsInView(ROW_COUNT - 1);
    }

    [TestMethod]
    public void LastRowGrowingPastTheViewport_StaysAtItsEndWhileFollowing()
    {
        RequireWindows();
        var list = new ListWindow(_ => 60, ItemsAnchor.Bottom);

        foreach (double height in new[] { 500d, 900d, 1300d })
        {
            list.Items[ROW_COUNT - 1] = height;
            list.Layout();

            Assert.AreEqual(list.Bottom, list.BoundsOf(ROW_COUNT - 1)?.Bottom ?? double.NaN, 1.001, $"last row {height} high");
        }
    }

    [TestMethod]
    [DataRow(120u)]
    [DataRow(144u)]
    [DataRow(168u)]
    public void LayoutWithNothingChanged_KeepsTheRowsAtTheEdgeOfTheOverscan(uint dpi)
    {
        RequireWindows();
        // Whole pixels that are no exact binary fraction, so sums taken from different rows differ in the last digit.
        var list = new ListWindow(index => (31 + index * 7 % 23) * 96d / dpi, dpi: dpi);

        for (int step = 0; step < 400; step++)
        {
            list.ScrollTo(step * 37 * 96d / dpi);
            list.BindCount = 0;
            list.Viewer.InvalidateMeasure();
            list.Layout();

            Assert.AreEqual(0, list.BindCount, $"step {step}: rows on screen were made again");
        }
    }

    // Repeats without a short period, so that the average moves with every few rows measured.
    private static double MixedHeight(int index) => 40 + index * 97 % 360;

    private static void RequireWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Headless windows measure with GDI, which is Windows-only.");
        }
    }

    private sealed class ListWindow
    {
        private readonly Window _window;
        private readonly ItemsControl _list;
        private readonly VariableHeightItemsPresenter _presenter;

        internal ListWindow(Func<int, double> height, ItemsAnchor anchor = ItemsAnchor.Top, uint dpi = 96)
        {
            Items = new ObservableCollection<double>(Enumerable.Range(0, ROW_COUNT).Select(height));
            _list = new ItemsControl
            {
                ItemsLayout = new RowsLayout { Anchor = anchor },
                BorderThickness = 0,
                Padding = Thickness.Zero,
                ItemPadding = Thickness.Zero,
                ItemsSource = new ItemsView<double>(Items),
                ItemTemplate = new DelegateTemplate<double>(
                    build: _ => new Row(),
                    bind: (view, rowHeight, _, _) =>
                    {
                        BindCount++;
                        ((Row)view).RowHeight = rowHeight;
                    }),
            };
            _window = HeadlessWindow.Create(WIDTH, HEIGHT);
            _window.Padding = Thickness.Zero;
            _window.SetDpi(dpi);
            _window.Content = _list;
            Layout();

            ScrollViewer? viewer = null;
            VariableHeightItemsPresenter? presenter = null;
            VisualTree.Visit(_list, element =>
            {
                viewer ??= element as ScrollViewer;
                presenter ??= element as VariableHeightItemsPresenter;
            });
            Viewer = viewer!;
            _presenter = presenter!;
        }

        internal ObservableCollection<double> Items { get; }

        internal ScrollViewer Viewer { get; }

        internal int BindCount { get; set; }

        internal double Bottom => _presenter.Bounds.Bottom;

        internal void Layout() => _window.PerformLayout();

        internal void ScrollTo(double offset)
        {
            _list.SetScrollOffsets(0, offset);
            Layout();
        }

        internal void ScrollIntoView(int index)
        {
            _list.ScrollIntoView(index);
            Layout();
        }

        internal Dictionary<int, double> RowTops()
        {
            var tops = new Dictionary<int, double>();
            _presenter.VisitRealized((int index, FrameworkElement element) => tops[index] = element.Bounds.Y);
            return tops;
        }

        internal Rect? BoundsOf(int row)
        {
            Rect? bounds = null;
            _presenter.VisitRealized((int index, FrameworkElement element) =>
            {
                if (index == row)
                {
                    bounds = element.Bounds;
                }
            });
            return bounds;
        }

        internal void AssertRowIsInView(int row)
        {
            var bounds = BoundsOf(row);
            Assert.IsNotNull(bounds, $"row {row} is not realized");
            Assert.IsTrue(bounds.Value.Y >= _presenter.Bounds.Y - 1 && bounds.Value.Bottom <= Bottom + 1,
                $"row {row} sits at {bounds.Value.Y} to {bounds.Value.Bottom}, outside {_presenter.Bounds}");
        }

        internal void AssertViewportIsCovered()
        {
            double top = double.PositiveInfinity;
            double bottom = double.NegativeInfinity;
            _presenter.VisitRealized((int _, FrameworkElement element) =>
            {
                top = Math.Min(top, element.Bounds.Y);
                bottom = Math.Max(bottom, element.Bounds.Bottom);
            });
            Assert.IsTrue(top <= _presenter.Bounds.Y + 1 && bottom >= Bottom - 1, $"rows cover {top} to {bottom} of {_presenter.Bounds}");
        }
    }

    private sealed class Row : FrameworkElement
    {
        private double _rowHeight;

        internal double RowHeight
        {
            get => _rowHeight;
            set
            {
                _rowHeight = value;
                InvalidateMeasure();
            }
        }

        protected override Size MeasureContent(Size availableSize) => new(10, RowHeight);
    }
}
