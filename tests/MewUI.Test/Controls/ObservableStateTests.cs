using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>State that layout, sorting and the platform decide is observable, and the content slots can be bound.</summary>
[TestClass]
public sealed class ObservableStateTests
{
    [TestMethod]
    public void AScrollViewer_ReportsItsViewportAndExtent()
    {
        var content = new Border { Width = 300, Height = 900 };
        var viewer = new ScrollViewer { Content = content, BorderThickness = 0, Padding = default, HorizontalScroll = ScrollMode.Auto };
        double seen = 0;
        viewer.ObserveProperty(ScrollViewer.ExtentHeightProperty, value => seen = value);
        viewer.Measure(new Size(200, 100));
        viewer.Arrange(new Rect(0, 0, 200, 100));

        Assert.AreEqual((200.0, 100.0, 300.0, 900.0), Metrics(viewer));

        content.Height = 500;
        viewer.Measure(new Size(200, 100));
        viewer.Arrange(new Rect(0, 0, 200, 100));
        Assert.AreEqual(500.0, seen);
        Assert.AreEqual((viewer.ViewportWidth, viewer.ViewportHeight, viewer.ExtentWidth, viewer.ExtentHeight), Metrics(viewer));

        viewer.Content = null;
        viewer.Measure(new Size(200, 100));
        viewer.Arrange(new Rect(0, 0, 200, 100));
        Assert.AreEqual((0.0, 0.0), (viewer.GetValue(ScrollViewer.ExtentWidthProperty), viewer.GetValue(ScrollViewer.ExtentHeightProperty)));
    }

    private static (double, double, double, double) Metrics(ScrollViewer viewer)
        => (viewer.GetValue(ScrollViewer.ViewportWidthProperty), viewer.GetValue(ScrollViewer.ViewportHeightProperty),
            viewer.GetValue(ScrollViewer.ExtentWidthProperty), viewer.GetValue(ScrollViewer.ExtentHeightProperty));

    [TestMethod]
    public void AGrid_ReportsItsSort_AndARowItsIndex()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var grid = new GridView();
        grid.SetColumns(new GridViewColumn<string>().Header("Name").Width(100).Bind(
                static _ => new TextBlock(), static (TextBlock block, string name) => block.Text = name)
            .SortBy(static name => name));
        grid.ItemsSource = ItemsView.Create(new[] { "b", "a", "c" });
        var window = HeadlessWindow.Create(300, 300);
        window.Content = grid;
        window.PerformLayout();
        (int, GridViewSortDirection) atEvent = default;
        grid.SortChanged += _ => atEvent = Sort(grid);

        grid.SortByColumn(0, GridViewSortDirection.Descending);
        Assert.AreEqual((0, GridViewSortDirection.Descending), Sort(grid));
        Assert.AreEqual((0, GridViewSortDirection.Descending), atEvent, "the event came before the state");
        grid.ClearSort();
        Assert.AreEqual((-1, GridViewSortDirection.None), Sort(grid));

        window.PerformLayout();
        var row = (GridViewRow)VisualTree.Find(grid, element => element is GridViewRow { Item: "a" })!;
        Assert.AreEqual((1, 1), (row.Index, row.GetValue(GridViewRow.IndexProperty)));
        grid.ItemsSource = ItemsView.Create(Array.Empty<string>());
        window.PerformLayout();
        Assert.AreEqual(((object?)null, -1), (row.Item, row.Index), "a row that holds nothing kept its index");
    }

    private static (int, GridViewSortDirection) Sort(GridView grid)
        => (grid.GetValue(GridView.SortColumnIndexProperty), grid.GetValue(GridView.SortDirectionProperty));

    [TestMethod]
    public void AWindow_ReportsWhatThePlatformDecides()
    {
        var backend = new HeadlessWindowBackend();
        var window = new Window();
        window.AttachBackend(backend);
        double scaleAtEvent = 0;
        window.DpiChanged += (_, _) => scaleAtEvent = window.GetValue(Window.DpiScaleProperty);
        var insets = new List<double>();
        window.ObserveProperty(Window.NativeChromeButtonInsetProperty, inset => insets.Add(inset.Left));

        window.SetDpi(144);
        window.SetClientSizeDip(640, 480);
        window.SetActualSystemBackdrop(SystemMaterial.Blur);
        Assert.AreEqual((1.5, 1.5), (window.DpiScale, scaleAtEvent));
        Assert.AreEqual(new Size(640, 480), window.GetValue(Window.ClientSizeProperty));
        Assert.AreEqual(SystemMaterial.Blur, window.GetValue(Window.ActualSystemBackdropProperty));

        backend.NativeChromeButtonInset = new Thickness(70, 0, 0, 0);
        window.ExtendClientAreaTitleBarHeight = 32;
        backend.NativeChromeButtonInset = default;
        window.SetWindowStateFromBackend(WindowState.FullScreen);
        backend.NativeChromeButtonInset = new Thickness(70, 0, 0, 0);
        window.SetWindowStateFromBackend(WindowState.Normal);
        CollectionAssert.AreEqual(new double[] { 70, 0, 70 }, insets);
    }

    [TestMethod]
    public void ANavigationView_ReportsItsPlacement()
    {
        var view = new NavigationView();
        var modes = new List<PaneDisplayMode>();
        view.ObserveProperty(NavigationView.EffectivePaneDisplayModeProperty, modes.Add);
        foreach (double width in new double[] { 1400, 600, 1400 })
        {
            view.Measure(new Size(width, 500));
            view.Arrange(new Rect(0, 0, width, 500));
            Assert.AreEqual(view.EffectivePaneDisplayMode, view.GetValue(NavigationView.EffectivePaneDisplayModeProperty));
        }

        CollectionAssert.AreEqual(new[] { PaneDisplayMode.Overlay, PaneDisplayMode.Inline }, modes);
    }

    [TestMethod]
    public void ASplitPanel_BindsItsPanes_AndLetsGoOfOneTakenElsewhere()
    {
        var first = new Border();
        var second = new Border();
        var source = new ObservableValue<UIElement?>(first);
        var panel = new SplitPanel { Second = second };
        panel.SetBinding(SplitPanel.FirstProperty, source);
        Assert.AreSame(panel, first.Parent);

        var replaced = new Border();
        source.Value = replaced;
        Assert.IsNull(first.Parent);
        Assert.AreSame(panel, replaced.Parent);

        panel.First = second;
        Assert.AreEqual((second, (UIElement?)null), (panel.First, panel.Second), "an element is in one pane at a time");

        _ = new Border { Child = second };
        Assert.IsNull(panel.First);
        Assert.IsNull(panel.GetValue(SplitPanel.FirstProperty));
    }

    [TestMethod]
    public void ATransitionContentControl_BindsItsContent_AndRefusesNoTransition()
    {
        var content = new ObservableValue<Element?>(new Border());
        var control = new TransitionContentControl();
        control.SetBinding(TransitionContentControl.ContentProperty, content);
        Assert.AreSame(control, content.Value!.Parent!.Parent);

        content.Value = null;
        Assert.IsNull(control.Content);
        Assert.ThrowsExactly<ArgumentNullException>(() => control.Transition = null!);
    }

    [TestMethod]
    public void ALabel_BindsItsTarget()
    {
        var target = new ObservableValue<UIElement?>(new TextBox());
        var label = new Label();
        label.SetBinding(Label.TargetProperty, target);

        Assert.AreSame(target.Value, label.Target);
    }
}
