using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A template that has the host part gets the control's own working elements in it, laid out and reachable,
/// and taking the template away gives them back to the control.
/// </summary>
[TestClass]
public sealed class HostPartTemplateTests
{
    [TestMethod]
    public void TreeView_ShowsItsRowsInTheHost()
    {
        var tree = new TreeView { Width = 200, Height = 150 };
        tree.ItemsSource([new TreeViewNode("Fruit", [new TreeViewNode("Apple")]), new TreeViewNode("Stone")]);
        AssertHostRoundTrip(tree, TreeView.PART_ITEMS_HOST);
    }

    [TestMethod]
    public void GridView_ShowsItsHeaderAndRowsInTheHost()
    {
        var grid = new GridView { Width = 240, Height = 150 }
            .Columns(new GridViewColumn<string>().Header("Name").Text(static item => item));
        grid.ItemsSource(ItemsView.Create(new[] { "One", "Two", "Three" }));
        AssertHostRoundTrip(grid, GridView.PART_ITEMS_HOST);
    }

    [TestMethod]
    public void MenuBar_ShowsItsItemsInTheHost()
    {
        var bar = new MenuBar().Item("_File", new Menu().Item("Open")).Item("_Edit", new Menu().Item("Undo"));
        AssertHostRoundTrip(bar, MenuBar.PART_ITEMS_HOST);
    }

    [TestMethod]
    public void MenuBar_RowsDrawTheirTextInTheHost()
    {
        var bar = new MenuBar().Item("_File", new Menu().Item("Open"));
        var host = new Border();
        bar.Template = new DelegateControlTemplate<MenuBar>((_, ctx) =>
        {
            ctx.Register(MenuBar.PART_ITEMS_HOST, host);
            return new Border { Padding = new Thickness(4), Child = host };
        });
        var window = HeadlessWindow.Create();
        window.Content = bar;
        window.PerformLayout();

        var row = VisualTree.Find(host, static element => element is MenuBarRow) as MenuBarRow;
        Assert.IsNotNull(row, "the bar did not put a row in the host");
        var recorder = new TemplateAcceptanceTests.DrawRecordingContext();
        row.Render(recorder);
        Assert.IsGreaterThan(0, recorder.DrawCalls, "a row whose parent is the host area drew nothing");
    }

    [TestMethod]
    public void ToolBar_ShowsItsBandsInTheHost()
    {
        var bar = new ToolBar().Band(new ToolBarGroup().Label("One").Item(new Command("test.hostPart.two")));
        AssertHostRoundTrip(bar, ToolBar.PART_ITEMS_HOST);
    }

    [TestMethod]
    public void Calendar_ShowsItsGridInTheHostAndDrivesTheButtonParts()
    {
        var calendar = new Calendar { DisplayDate = new DateTime(2026, 3, 1) };
        var header = new Button();
        var next = new Button();
        var host = new Border();
        calendar.Template = new DelegateControlTemplate<Calendar>((_, ctx) =>
        {
            ctx.Register(Calendar.PART_VIEW_HOST, host);
            ctx.Register(Calendar.PART_HEADER_BUTTON, header);
            ctx.Register(Calendar.PART_NEXT_BUTTON, next);
            return new StackPanel().Children(new StackPanel().Horizontal().Children(header, next), host);
        });
        var window = HeadlessWindow.Create();
        window.Content = calendar;
        window.PerformLayout();

        Assert.IsNotNull(host.Child, "the grid was not put in the host");
        Assert.IsTrue(host.Child!.DesiredSize.Height > 0, "the grid has no size");
        var label = header.Content as TextBlock;
        Assert.IsNotNull(label, "the header part did not get the calendar's label");
        Assert.AreEqual(new DateTime(2026, 3, 1).ToString("Y", System.Globalization.CultureInfo.CurrentCulture), label!.Text);

        next.RaiseClick();
        Assert.AreEqual(4, calendar.DisplayDate.Month, "the next part did not move the calendar");

        calendar.ClearLocalValue(Control.TemplateProperty);
        window.PerformLayout();
        Assert.IsNull(header.Content, "the label stayed in the removed template");
        Assert.IsTrue(CountVisuals(calendar) > 3, "the calendar did not take its own visuals back");
    }

    [TestMethod]
    public void ContextMenu_ShowsItsRowsInTheHost()
    {
        var window = HeadlessWindow.Create();
        var owner = new Border { Width = 300, Height = 200 };
        window.Content = owner;
        window.PerformLayout();
        var menu = new ContextMenu();
        menu.AddItem("First");
        menu.AddItem("Second");
        var host = new Border();
        menu.Template = new DelegateControlTemplate<ContextMenu>((_, ctx) =>
        {
            ctx.Register(ContextMenu.PART_ITEMS_HOST, host);
            return new Border { Padding = new Thickness(3), Child = host };
        });
        menu.Show(owner, new Point(10, 10));
        window.PerformLayout();

        Assert.IsNotNull(host.Child, "the rows were not put in the host");
        Assert.IsTrue(CountVisuals(host.Child!) >= 4, "the area should hold a row for each entry and the scroll bar");
        Assert.IsTrue(menu.DesiredSize.Height > 0);

        var row = VisualTree.Find(host, static element => element is MenuRow) as MenuRow;
        Assert.IsNotNull(row);
        var recorder = new TemplateAcceptanceTests.DrawRecordingContext();
        row.Render(recorder);
        Assert.IsGreaterThan(0, recorder.DrawCalls, "a row whose parent is the host area drew nothing");
    }

    [TestMethod]
    public void ScrollViewer_ShowsItsContentInTheHostAndDrivesTheBarPart()
    {
        var content = new Border { Height = 600 };
        var viewer = new ScrollViewer { Height = 100, Content = content, VerticalScroll = ScrollMode.Auto };
        var host = new Border();
        var bar = new ScrollBar { Orientation = Orientation.Vertical };
        viewer.Template = new DelegateControlTemplate<ScrollViewer>((_, ctx) =>
        {
            ctx.Register(ScrollViewer.PART_CONTENT_HOST, host);
            ctx.Register(ScrollViewer.PART_VERTICAL_SCROLL_BAR, bar);
            return new DockPanel().Children(bar.DockRight(), host);
        });
        var window = HeadlessWindow.Create();
        window.Content = viewer;
        window.PerformLayout();

        Assert.IsNotNull(host.Child, "the content area was not put in the host");
        Assert.AreSame(host.Child, content.Parent, "the content is not in the host's area");
        Assert.IsTrue(bar.IsVisible, "the bar part does not show while the content overflows");
        Assert.IsTrue(bar.Maximum > 0, "the bar part did not get the scroll range");

        viewer.SetScrollOffsets(0, 50);
        window.PerformLayout();
        Assert.AreEqual(50, bar.Value, 0.5, "the bar part did not follow the offset");

        bar.Value = 120;
        Assert.AreEqual(120, viewer.VerticalOffset, 0.5, "the viewer did not follow the bar part");

        viewer.ClearLocalValue(Control.TemplateProperty);
        window.PerformLayout();
        Assert.AreSame(viewer, content.Parent, "the viewer did not take its content back");
    }

    [TestMethod]
    public void ScrollViewer_WithABarPart_KeepsItsContentHeightWhenOfferedMore()
    {
        var viewer = new ScrollViewer { Content = new Border { Height = 60 }, VerticalScroll = ScrollMode.Auto };
        var host = new Border();
        var bar = new ScrollBar { Orientation = Orientation.Vertical };
        viewer.Template = new DelegateControlTemplate<ScrollViewer>((_, ctx) =>
        {
            ctx.Register(ScrollViewer.PART_CONTENT_HOST, host);
            ctx.Register(ScrollViewer.PART_VERTICAL_SCROLL_BAR, bar);
            return new DockPanel().Children(bar.DockRight(), host);
        });
        var window = HeadlessWindow.Create(400, 300);
        window.Content = new StackPanel().Children(viewer);
        window.PerformLayout();

        Assert.AreEqual(60, viewer.DesiredSize.Height, 0.5, "a bar part that is not needed stretched the viewer");
    }

    [TestMethod]
    public void MultiLineTextBox_ShowsItsTextAndBarsInTheHost()
    {
        var box = new MultiLineTextBox { Width = 200, Height = 80, Text = string.Join(Environment.NewLine, Enumerable.Range(0, 40)) };
        AssertHostRoundTrip(box, TextBase.PART_CONTENT_HOST);
    }

    [TestMethod]
    public void SyntaxViewer_ShowsItsTextAndBarsInTheHost()
    {
        var viewer = new SyntaxViewer { Width = 200, Height = 80, Text = string.Join(Environment.NewLine, Enumerable.Range(0, 40)) };
        AssertHostRoundTrip(viewer, SyntaxViewer.PART_CONTENT_HOST);
    }

    [TestMethod]
    public void TextBox_ShowsItsTextInTheHostAndDrivesThePlaceholderPart()
    {
        var box = new TextBox { Width = 160, Placeholder = "Search" };
        var host = new Border();
        var placeholder = new TextBlock { Text = "Search" };
        box.Template = new DelegateControlTemplate<TextBox>((_, ctx) =>
        {
            ctx.Register(TextBase.PART_CONTENT_HOST, host);
            ctx.Register(TextBase.PART_PLACEHOLDER, placeholder);
            ctx.Bind(placeholder, UIElement.IsVisibleProperty, TextBase.IsPlaceholderVisibleProperty);
            return new Grid().Children(placeholder, host);
        });
        var window = HeadlessWindow.Create();
        window.Content = box;
        window.PerformLayout();

        var area = host.Child;
        Assert.IsNotNull(area, "the text area was not put in the host");
        Assert.IsTrue(area!.Bounds.Width > 0 && area.Bounds.Height > 0, "the text area was not laid out");
        var center = new Point(area.Bounds.X + area.Bounds.Width / 2, area.Bounds.Y + area.Bounds.Height / 2);
        Assert.AreSame(box, window.HitTest(center), "a hit in the text area does not reach the text box");
        Assert.IsTrue(placeholder.IsVisible, "the placeholder part is hidden while the text is empty");

        box.Text = "mew";
        Assert.IsFalse(placeholder.IsVisible, "the placeholder part stays shown over text");

        box.ClearLocalValue(Control.TemplateProperty);
        window.PerformLayout();
        Assert.IsNull(host.Child, "the text area stayed in the removed template");
    }

    [TestMethod]
    public void TextBox_ReportsThePlaceholderAndLeavesThePartVisibilityToTheTemplate()
    {
        var box = new TextBox { Width = 160 };
        var placeholder = new TextBlock { IsVisible = false };
        box.Template = new DelegateControlTemplate<TextBox>((_, ctx) =>
        {
            var host = new Border();
            ctx.Register(TextBase.PART_CONTENT_HOST, host);
            ctx.Register(TextBase.PART_PLACEHOLDER, placeholder);
            return new Grid().Children(placeholder, host);
        });
        var window = HeadlessWindow.Create();
        window.Content = box;
        window.PerformLayout();
        Assert.IsFalse(box.IsPlaceholderVisible, "there is no placeholder to show");

        box.Placeholder = "Search";
        Assert.IsTrue(box.IsPlaceholderVisible);
        Assert.IsFalse(placeholder.IsVisible, "the control overwrote what the template set");

        box.Text = "mew";
        Assert.IsFalse(box.IsPlaceholderVisible);
        box.Text = string.Empty;
        Assert.IsTrue(box.IsPlaceholderVisible);
    }

    [TestMethod]
    public void NavigationView_PlacesThePaneAndContentPartsAndDrivesTheToggle()
    {
        var view = new NavigationView { Width = 1200, Height = 400, PaneDisplayMode = PaneDisplayMode.Inline };
        var paneHost = new Border { HorizontalAlignment = HorizontalAlignment.Left };
        var contentHost = new Border();
        var toggle = new Button { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        view.Template = new DelegateControlTemplate<NavigationView>((_, ctx) =>
        {
            ctx.Register(NavigationView.PART_PANE_HOST, paneHost);
            ctx.Register(NavigationView.PART_CONTENT_HOST, contentHost);
            ctx.Register(NavigationView.PART_PANE_TOGGLE, toggle);
            ctx.Bind(paneHost, FrameworkElement.WidthProperty, NavigationView.PaneHostWidthProperty);
            ctx.Bind(paneHost, FrameworkElement.MarginProperty, NavigationView.PaneHostMarginProperty);
            ctx.Bind(contentHost, FrameworkElement.MarginProperty, NavigationView.ContentHostMarginProperty);
            ctx.Bind(toggle, UIElement.IsVisibleProperty, NavigationView.IsPaneToggleButtonVisibleProperty);
            return new Grid().Children(contentHost, paneHost, toggle);
        });
        var window = HeadlessWindow.Create();
        window.Content = view;
        window.PerformLayout();

        Assert.IsNotNull(paneHost.Child, "the pane lists were not put in the pane host");
        Assert.IsNotNull(contentHost.Child, "the content was not put in the content host");
        Assert.AreEqual(view.PaneWidth, paneHost.Bounds.Width, 0.5, "the pane host does not take the open pane width");
        Assert.AreEqual(paneHost.Bounds.Right, contentHost.Bounds.X, 0.5, "the content host does not start right of the pane");

        view.IsPaneToggleButtonVisible = false;
        Assert.IsFalse(toggle.IsVisible, "the toggle part does not follow the bound visibility");
        view.IsPaneToggleButtonVisible = true;

        view.PaneDisplayMode = PaneDisplayMode.Overlay;
        window.PerformLayout();
        Assert.AreEqual(view.Bounds.X, paneHost.Bounds.Right, 0.5, "the closed overlay pane does not wait off the left edge");
        Assert.AreEqual(view.Bounds.X, contentHost.Bounds.X, 0.5, "the overlaid content does not take the full width");
        Assert.IsTrue(contentHost.Bounds.Y > view.Bounds.Y, "the overlaid content does not sit below the toggle bar");
        view.PaneDisplayMode = PaneDisplayMode.Inline;
        window.PerformLayout();

        toggle.RaiseClick();
        Assert.IsFalse(view.IsPaneOpen, "the toggle part did not close the pane");

        view.ClearLocalValue(Control.TemplateProperty);
        window.PerformLayout();
        Assert.IsNull(paneHost.Child, "the pane lists stayed in the removed template");
        Assert.IsNull(contentHost.Child, "the content stayed in the removed template");
        Assert.IsTrue(CountVisuals(view) > 3, "the navigation view did not take its own visuals back");
    }

    [TestMethod]
    public void NavigationView_LeavesWhatTheTemplateSetsOnItsParts()
    {
        var view = new NavigationView { Width = 1200, Height = 400, PaneDisplayMode = PaneDisplayMode.Inline };
        var paneHost = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = 300 };
        var contentHost = new Border();
        var toggle = new Button { IsVisible = false };
        view.Template = new DelegateControlTemplate<NavigationView>((_, ctx) =>
        {
            ctx.Register(NavigationView.PART_PANE_HOST, paneHost);
            ctx.Register(NavigationView.PART_CONTENT_HOST, contentHost);
            ctx.Register(NavigationView.PART_PANE_TOGGLE, toggle);
            ctx.Bind(contentHost, FrameworkElement.MarginProperty, NavigationView.ContentHostMarginProperty,
                static margin => new Thickness(margin.Left + 10, margin.Top, 0, 0));
            return new Grid().Children(contentHost, paneHost, toggle);
        });
        var window = HeadlessWindow.Create();
        window.Content = view;
        window.PerformLayout();

        Assert.AreEqual(300, paneHost.Bounds.Width, 0.5, "the control overwrote the pane host width the template set");
        Assert.IsFalse(toggle.IsVisible, "the control overwrote the toggle visibility the template set");
        Assert.AreEqual(view.PaneWidth + 10, contentHost.Bounds.X - paneHost.Bounds.X, 0.5, "the template's margin binding did not survive measure");

        view.PaneWidth = 260;
        window.PerformLayout();
        Assert.AreEqual(270, contentHost.Bounds.X - paneHost.Bounds.X, 0.5, "the template's margin binding stopped following the pane");
    }

    private static void AssertHostRoundTrip(Control control, string partName)
    {
        var host = new Border();
        control.Template = new DelegateControlTemplate<Control>((_, ctx) =>
        {
            ctx.Register(partName, host);
            return new Border { Padding = new Thickness(2), Child = host };
        });
        var window = HeadlessWindow.Create();
        window.Content = control;
        window.PerformLayout();

        var area = host.Child;
        Assert.IsNotNull(area, "the working elements were not put in the host");
        Assert.IsTrue(area!.Bounds.Width > 0 && area.Bounds.Height > 0, "the host's area was not laid out");
        int inTemplate = CountVisuals(area);
        Assert.IsTrue(inTemplate > 1, "the host's area holds nothing");
        var center = new Point(area.Bounds.X + area.Bounds.Width / 2, area.Bounds.Y + Math.Min(10, area.Bounds.Height / 2));
        Assert.IsNotNull(window.HitTest(center), "hit testing does not reach the host's area");

        control.ClearLocalValue(Control.TemplateProperty);
        window.PerformLayout();
        Assert.IsNull(host.Child, "the area stayed in the removed template");
        Assert.IsTrue(CountVisuals(control) > 1, "the control did not take its working elements back");
    }

    private static int CountVisuals(Element root)
    {
        int count = 0;
        VisualTree.Visit(root, _ => count++);
        return count;
    }
}
