using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Test.Controls;

[TestClass]
public sealed class ItemsPresenterLifetimeTests
{
    [TestMethod]
    public void Presenters_UnsubscribeFromItemsView_WhenDisposed()
    {
        IItemsPresenter[] presenters =
        [
            new FixedHeightItemsPresenter(),
            new VariableHeightItemsPresenter(),
            new StackItemsPresenter(),
            new WrapItemsPresenter(),
        ];

        foreach (var presenter in presenters)
        {
            var source = new TrackingItemsView();
            presenter.ItemsSource = source;
            Assert.AreEqual(1, source.SubscriberCount, presenter.GetType().Name);

            ((FrameworkElement)presenter).Dispose();
            Assert.AreEqual(0, source.SubscriberCount, presenter.GetType().Name);
        }
    }

    [TestMethod]
    public void ItemsControl_UnsubscribesItselfAndPresenter_WhenDisposed()
    {
        var source = new TrackingItemsView();
        var control = new ItemsControl { ItemsSource = source };

        Assert.AreEqual(2, source.SubscriberCount);

        control.Dispose();

        Assert.AreEqual(0, source.SubscriberCount);
    }

    [TestMethod]
    public void TreeView_MeasuresOnlyExistingItemsInASmallSource()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var source = new TrackingSelectionView { Count = 1 };
        using var tree = new TreeView { ItemsSource = source };
        tree.Measure(new Size(400, 200));
        Assert.IsGreaterThan(0, source.TextReads);
    }

    [TestMethod]
    public void TreeView_ReleasesTheSourceOnReplacementAndDisposal()
    {
        var previous = new TrackingSelectionView();
        var current = new TrackingSelectionView();
        var tree = new TreeView { ItemsSource = previous };

        tree.ItemsSource = current;
        previous.AssertReleased();
        current.AssertObserved();

        tree.Dispose();
        tree.Dispose();
        current.AssertReleased();
    }

    [TestMethod]
    public void GridView_ReleasesTheSortedViewOnReplacementAndDisposal()
    {
        var previous = new TrackingSelectionView();
        var current = new TrackingSelectionView();
        var grid = new GridView { ItemsSource = previous };

        grid.ItemsSource = current;
        previous.AssertReleased();
        current.AssertObserved();

        grid.Dispose();
        grid.Dispose();
        current.AssertReleased();
    }

    [TestMethod]
    public void FixedHeightPresenter_RecyclesRealizedItems_WhenSourceIsReplaced()
    {
        var presenter = new FixedHeightItemsPresenter
        {
            ItemsSource = ItemsView.Create(new[] { "1", "2", "3" }),
        };

        presenter.SetViewport(new Size(300, 100));
        presenter.Measure(new Size(300, 100));
        presenter.Arrange(new Rect(0, 0, 300, 100));

        var realizedCount = 0;
        presenter.VisitRealized(_ => realizedCount++);
        Assert.AreEqual(3, realizedCount);

        presenter.ItemsSource = ItemsView.Create(Array.Empty<string>());

        realizedCount = 0;
        presenter.VisitRealized(_ => realizedCount++);
        Assert.AreEqual(0, realizedCount);
    }

    private sealed class TrackingSelectionView : TrackingItemsView, ITreeItemsView, IMultiSelectableItemsView, IDisposable
    {
        private bool _disposed;

        public event Action<int>? SelectionChanged;
        public event Action? SelectedIndicesChanged;

        public void AssertObserved()
        {
            Assert.IsGreaterThan(0, SubscriberCount);
            Assert.IsNotNull(SelectionChanged);
            Assert.IsNotNull(SelectedIndicesChanged);
        }

        public void AssertReleased()
        {
            Assert.AreEqual(0, SubscriberCount);
            Assert.IsNull(SelectionChanged);
            Assert.IsNull(SelectedIndicesChanged);
            Assert.IsFalse(_disposed, "The application owns the source.");
        }

        public void Dispose() => _disposed = true;
        public int SelectedIndex { get; set; } = -1;
        public object? SelectedItem { get; set; }
        public ItemsSelectionMode SelectionMode { get; set; }
        public IReadOnlyList<int> SelectedIndices => Array.Empty<int>();
        public int AnchorIndex => -1;
        public bool IsSelected(int index) => false;
        public void SelectSingle(int index) { }
        public void ToggleSelected(int index) { }
        public void SetSelected(int index, bool selected) { }
        public void SelectRange(int anchorIndex, int targetIndex, bool clearExisting) { }
        public void ClearSelection() { }
        public int GetDepth(int index) => 0;
        public bool GetHasChildren(int index) => false;
        public bool GetIsExpanded(int index) => false;
        public void SetIsExpanded(int index, bool value) { }
    }

    private class TrackingItemsView : IItemsView
    {
        private Action<ItemsChange>? _changed;

        public int SubscriberCount { get; private set; }
        public int Count { get; init; }
        public int TextReads { get; private set; }
        public Func<object?, object?>? KeySelector => null;

        public event Action<ItemsChange>? Changed
        {
            add
            {
                _changed += value;
                SubscriberCount++;
            }
            remove
            {
                _changed -= value;
                SubscriberCount--;
            }
        }

        public object? GetItem(int index) => null;
        public string GetText(int index)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            TextReads++;
            return "Item";
        }

        public void Invalidate() => _changed?.Invoke(new ItemsChange(ItemsChangeKind.Reset, 0, 0));
    }
}
