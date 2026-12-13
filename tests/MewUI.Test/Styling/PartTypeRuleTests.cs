using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Styling;

/// <summary>
/// The types a control builds its rows, cells and headers from are public, so a type rule in an
/// application's sheet reaches them and changes their color.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PartTypeRuleTests
{
    private static readonly Color MARK = Color.FromRgb(0x12, 0xA0, 0x5C);

    private static StyleSheet MarkingSheet<TPart>() where TPart : Control
    {
        var sheet = new StyleSheet();
        // A trigger with no condition, so the mark also holds where the part's default style paints a state.
        sheet.Define<TPart>(Style.DeriveFromDefault<TPart>(triggers:
        [
            new StateTrigger { Setters = [Setter.Create(Control.BackgroundProperty, MARK)] },
        ]));
        return sheet;
    }

    private static Window Show<TPart>(Element content) where TPart : Control
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var window = HeadlessWindow.Create(400, 300);
        window.StyleSheet = MarkingSheet<TPart>();
        window.Content = content;
        window.PerformLayout();
        return window;
    }

    private static List<TPart> Parts<TPart>(Element root) where TPart : Control
        => VisualTree.FindAll(root, static element => element is TPart).Cast<TPart>().ToList();

    private static void AssertMarked<TPart>(Element root, int atLeast) where TPart : Control
    {
        var parts = Parts<TPart>(root);
        Assert.IsGreaterThanOrEqualTo(atLeast, parts.Count, $"{typeof(TPart).Name}: too few parts were built");
        foreach (var part in parts)
        {
            Assert.AreEqual(MARK, part.Background, $"{typeof(TPart).Name}: the type rule did not reach the part");
        }
    }

    [TestMethod]
    public void ARuleReachesTabHeaders()
    {
        var tabs = new TabControl();
        tabs.AddTab(new TabItem { Content = new TextBlock { Text = "One" } }.Header("One"));
        tabs.AddTab(new TabItem { Content = new TextBlock { Text = "Two" } }.Header("Two"));
        var window = Show<TabHeaderButton>(tabs);

        AssertMarked<TabHeaderButton>(tabs, 2);
        var headers = Parts<TabHeaderButton>(tabs);
        Assert.IsTrue(headers[0].IsSelected);
        Assert.AreEqual(1, headers[1].Index);
        Assert.AreEqual(TabPlacement.Top, headers[0].Placement);
        window.Close();
    }

    [TestMethod]
    public void ARuleReachesGridViewColumnHeaders()
    {
        var grid = new GridView { Width = 300, Height = 200 };
        grid.SetColumns(
        [
            new GridViewColumn<string> { Header = "Name", Width = GridLength.Pixels(120) },
            new GridViewColumn<string> { Header = "Kind", Width = GridLength.Pixels(120) },
        ]);
        var window = Show<GridViewColumnHeader>(grid);

        AssertMarked<GridViewColumnHeader>(grid, 3);
        var headers = Parts<GridViewColumnHeader>(grid).Where(static header => header.Column != null).ToList();
        Assert.HasCount(2, headers);
        Assert.AreEqual("Kind", headers[1].Column!.Header);
        Assert.AreEqual(GridViewSortDirection.None, headers[0].SortDirection);
        window.Close();
    }

    [TestMethod]
    public void AHeaderTemplateBuildsTheHeaderContent()
    {
        var grid = new GridView { Width = 300, Height = 200 };
        grid.SetColumns([new GridViewColumn<string>
        {
            Header = "Name",
            Width = GridLength.Pixels(120),
            HeaderTemplate = new DelegateTemplate<string>(
                build: static _ => new TextBlock(),
                bind: static (view, item, _, _) => ((TextBlock)view).Text = "[" + item + "]"),
        }]);
        var window = Show<GridViewColumnHeader>(grid);

        var header = Parts<GridViewColumnHeader>(grid).Single(static candidate => candidate.Column != null);
        var texts = VisualTree.FindAll(header, static element => element is TextBlock).Cast<TextBlock>().ToList();
        Assert.HasCount(1, texts);
        Assert.AreEqual("[Name]", texts[0].Text);

        grid.Columns[0].HeaderTemplate = null;
        window.PerformLayout();
        texts = VisualTree.FindAll(header, static element => element is TextBlock).Cast<TextBlock>().ToList();
        Assert.AreEqual("Name", texts.Single().Text, "without a template the header shows its text");
        window.Close();
    }

    [TestMethod]
    public void ARuleReachesMenuBarRows()
    {
        var bar = new MenuBar().Items(new MenuItem("_File"), new MenuItem("_Edit"));
        var window = Show<MenuBarRow>(new DockPanel().Children(bar));

        AssertMarked<MenuBarRow>(bar, 2);
        Assert.AreEqual("_Edit", Parts<MenuBarRow>(bar)[1].Item!.Text);
        window.Close();
    }

    [TestMethod]
    public void ARuleReachesMenuRows()
    {
        var owner = new Button { Content = new TextBlock { Text = "Owner" } };
        var window = Show<MenuRow>(owner);
        var menu = new ContextMenu();
        menu.Menu.Items.Add(new MenuItem("One"));
        menu.Menu.Items.Add(new MenuItem("Two"));
        menu.Show(owner, new Point(20, 20));
        window.PerformLayout();

        AssertMarked<MenuRow>(menu, 2);
        Assert.IsNotNull(Parts<MenuRow>(menu)[0].Entry);
        window.Close();
    }

    [TestMethod]
    public void ARuleReachesToolBarGroupPlates()
    {
        var bar = new ToolBar()
            .Band(new ToolBarGroup().Item(new Command("test.partType.one")))
            .Band(new ToolBarGroup().Item(new Command("test.partType.two")));
        var window = Show<ToolBarGroupPlate>(new DockPanel().Children(bar));

        AssertMarked<ToolBarGroupPlate>(bar, 2);
        window.Close();
    }

    [TestMethod]
    public void ARuleReachesTheToolBarDropIndicator()
    {
        var bar = new ToolBar().Band(new ToolBarGroup().Item(new Command("test.partType.drop")));
        var window = Show<ToolBarDropIndicator>(new DockPanel().Children(bar));

        AssertMarked<ToolBarDropIndicator>(bar, 1);
        window.Close();
    }

    [TestMethod]
    public void ARuleReachesCalendarCells()
    {
        var calendar = new Calendar { DisplayDate = new DateTime(2026, 3, 1) };
        var window = Show<CalendarCell>(calendar);

        AssertMarked<CalendarCell>(calendar, 49);
        window.Close();
    }
}
