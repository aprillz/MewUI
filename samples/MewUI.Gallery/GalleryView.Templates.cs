using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Gallery;

partial class GalleryView
{
    // Every templated control under one style sheet that replaces its style and template with a rounded
    // look on a fixed palette; the rest of the gallery keeps the theme.
    private FrameworkElement TemplatesPage()
    {
        var look = new Border()
            .StyleSheet(CustomLook.CreateSheet())
            .Background(CustomLook.Backdrop)
            .CornerRadius(16)
            .Padding(16);

        return new StackPanel()
            .Vertical()
            .Spacing(12)
            .Children(
                new TextBlock()
                    .Text("Each control below takes its style and template from CustomLook.CreateSheet(), set on this page only. The colors do not follow the theme.")
                    .TextWrapping(TextWrapping.Wrap),
                new CheckBox()
                    .Content("Enabled (clear it to see the disabled look of every control)")
                    .IsChecked(true)
                    .OnCheckedChanged(isChecked => look.IsEnabled = isChecked == true),
                look
                    .Child(CardGrid(
                        Card("Buttons", TemplateButtonsDemo()),
                        Card("Toggles", TemplateTogglesDemo()),
                        Card("Ranges", TemplateRangesDemo()),
                        Card("Text", TemplateTextDemo()),
                        Card("Drop-downs", TemplateDropDownsDemo()),
                        Card("Lists", TemplateListsDemo()),
                        Card("Tabs and segments", TemplateTabsDemo()),
                        Card("Menus and tool bar", TemplateMenusDemo()),
                        Card("Containers", TemplateContainersDemo()),
                        Card("Calendar", new Calendar { SelectedDate = DateTime.Today.AddDays(-1) }.HorizontalAlignment(HorizontalAlignment.Left)),
                        Card("NavigationView", TemplateNavigationDemo())
                    )));
    }

    private static FrameworkElement TemplateButtonsDemo()
        => new StackPanel()
            .Vertical()
            .Spacing(10)
            .Children(
                new WrapPanel().Orientation(Orientation.Horizontal).Spacing(8).Children(
                    new Button().Content("Button"),
                    new Button().Content("Disabled").IsEnabled(false),
                    new RepeatButton().Content("Repeat")),
                new WrapPanel().Orientation(Orientation.Horizontal).Spacing(8).Children(
                    new ToggleButton().Content("Toggle on").IsChecked(true),
                    new ToggleButton().Content("Toggle off"),
                    new ToggleButton().Content("Disabled on").IsChecked(true).IsEnabled(false)),
                new WrapPanel().Orientation(Orientation.Horizontal).Spacing(8).Children(
                    new DropDownButton().Content("More").DropDownMenu(new Menu().Item("Export").Item("Print")),
                    new SplitButton().Content("Save").DropDownMenu(new Menu().Item("Save as").Item("Save all"))));

    private static FrameworkElement TemplateTogglesDemo()
        => new StackPanel()
            .Vertical()
            .Spacing(6)
            .Children(
                new CheckBox().Content("Checked").IsChecked(true),
                new CheckBox().Content("Unchecked"),
                new CheckBox().Content("Indeterminate").IsThreeState(true).IsChecked(null),
                new RadioButton().Content("Option A").GroupName("look").IsChecked(true),
                new RadioButton().Content("Option B").GroupName("look"),
                new ToggleSwitch().Content("Switch on").IsChecked(true),
                new ToggleSwitch().Content("Switch off"),
                new CheckBox().Content("Disabled").IsChecked(true).IsEnabled(false),
                new CheckBox().Content("Disabled, unchecked").IsEnabled(false),
                new RadioButton().Content("Disabled option").GroupName("look-disabled").IsChecked(true).IsEnabled(false),
                new ToggleSwitch().Content("Disabled switch").IsChecked(true).IsEnabled(false));

    private static FrameworkElement TemplateRangesDemo()
        => new StackPanel()
            .Vertical()
            .Spacing(12)
            .Width(260)
            .Children(
                new Slider().Range(0, 100).Value(40),
                new ProgressBar().Value(65),
                new ProgressBar().IsIndeterminate(),
                new StackPanel().Horizontal().Spacing(16).Children(
                    new ProgressRing().Value(72).Width(56).Height(56),
                    new NumericUpDown().Value(12).Width(150).CenterVertical()),
                new ScrollBar { Orientation = Orientation.Horizontal, Height = 10, Maximum = 100, ViewportSize = 30, Value = 20 });

    private static FrameworkElement TemplateTextDemo()
    {
        static int ParseWholeNumber(string text) =>
            int.TryParse(text, out var value) ? value : throw new FormatException("Enter a whole number.");

        // An edit that does not convert leaves the box with a validation error until it holds a whole number.
        var invalid = new TextBox().BindText(new ObservableValue<int>(42), static value => value.ToString(), ParseWholeNumber);
        invalid.SelectAll();
        invalid.ReplaceSelection("Not a number");

        return new StackPanel()
            .Vertical()
            .Spacing(8)
            .Width(280)
            .Children(
                new TextBox().Placeholder("Search"),
                new TextBox().Text("Mew"),
                invalid,
                new TextBox().Text("Disabled").IsEnabled(false),
                new PasswordBox().Placeholder("Password"),
                new MultiLineTextBox().Text("Several lines\nof text\nin a rounded panel.").Height(80),
                new SyntaxViewer { Height = 80, Text = "var look = CustomLook.CreateSheet();\npage.StyleSheet = look;" });
    }

    private static FrameworkElement TemplateDropDownsDemo()
        => new StackPanel()
            .Vertical()
            .Spacing(8)
            .Width(220)
            .Children(
                new ComboBox().Items("Small", "Medium", "Large").SelectedIndex(1),
                new DatePicker().SelectedDate(new DateTime(2026, 12, 5)),
                new ColorPicker().SelectedColor(Color.FromRgb(0x4C, 0x9A, 0xFF)),
                new ComboBox().Items("Disabled").SelectedIndex(0).IsEnabled(false));

    private static FrameworkElement TemplateListsDemo()
    {
        var grid = new GridView()
            .Height(130)
            .Width(250)
            .Columns(
                new GridViewColumn<string>().Header("Fruit").Width(120).Text(static item => item),
                new GridViewColumn<string>().Header("Letters").Width(80).Text(static item => item.Length.ToString()));
        grid.ItemsSource(ItemsView.Create(new[] { "Apple", "Banana", "Cherry", "Grape" }));
        grid.SelectedIndex = 1;

        return new WrapPanel()
            .Orientation(Orientation.Horizontal)
            .Spacing(10)
            .Children(
                new ListBox().Items("Apple", "Banana", "Cherry", "Grape", "Lemon", "Mango").SelectedIndex(1).Width(160).Height(130),
                new TreeView()
                    .ItemsSource([new TreeViewNode("Fruit", [new TreeViewNode("Apple"), new TreeViewNode("Pear")]), new TreeViewNode("Stone")])
                    .Width(160)
                    .Height(130),
                grid);
    }

    private static FrameworkElement TemplateTabsDemo()
        => new StackPanel()
            .Vertical()
            .Spacing(10)
            .Width(300)
            .Children(
                new TabControl()
                    .Height(130)
                    .TabItems(
                        new TabItem().Header("Home").Content(new TextBlock().Text("The selected tab is an orange pill.")),
                        new TabItem().Header("Files").Content(new TextBlock().Text("Files")),
                        new TabItem().Header("Settings").Content(new TextBlock().Text("Settings")),
                        new TabItem { IsEnabled = false }.Header("Disabled").Content(new TextBlock().Text("Disabled"))),
                new SegmentedControl().Items("Day", "Week", "Month").SelectedIndex(1),
                new ButtonGroup().Items("Left", "Center", "Right").HorizontalAlignment(HorizontalAlignment.Left));

    private static FrameworkElement TemplateMenusDemo()
    {
        var menu = new ContextMenu().Item("Copy").Item("Paste", isEnabled: false).Separator().Item("Select all");
        var bold = new Command("gallery.look.bold", "Bold");
        var italic = new Command("gallery.look.italic", "Italic");
        var cut = new Command("gallery.look.cut", "Cut");
        var copy = new Command("gallery.look.copy", "Copy");
        var paste = new Command("gallery.look.paste", "Paste");
        var bar = new ToolBar().Band(
            new ToolBarGroup().Label("Format").Toggle(bold, isChecked: true).Item(italic),
            new ToolBarGroup().Item(cut).Item(copy).Item(paste));

        // A command with no handler is disabled; these only need to look enabled.
        foreach (var command in new[] { bold, italic, cut, copy, paste })
        {
            bar.Commands.Register(command, static () => { });
        }

        return new StackPanel()
            .Vertical()
            .Spacing(10)
            .Width(300)
            .Children(
                new MenuBar().Items(
                    new MenuItem("_File").SubMenu(new Menu().Item("Open").Item("Save")),
                    new MenuItem("_Edit").SubMenu(new Menu().Item("Undo").Item("Redo", isEnabled: false)),
                    new MenuItem("_View").SubMenu(new Menu().Item("Zoom in"))),
                bar,
                new Button().Content("Right-click for a menu").ContextMenu(menu).HorizontalAlignment(HorizontalAlignment.Left));
    }

    private static FrameworkElement TemplateContainersDemo()
        => new StackPanel()
            .Vertical()
            .Spacing(10)
            .Width(300)
            .Children(
                new Expander().Header("Expanded").Content(new TextBlock().Text("The chevron sits on an orange badge.")),
                new Expander().Header("Collapsed").IsExpanded(false).Content(new TextBlock().Text("Hidden")),
                new GroupBox().Header("Group").Content(new TextBlock().Text("The header is a pill above the content.")),
                new ScrollViewer { Height = 80, VerticalScroll = ScrollMode.Auto }
                    .Content(new TextBlock().Text(string.Join(Environment.NewLine, Enumerable.Range(1, 12).Select(static line => $"Line {line}")))),
                new StackPanel().Horizontal().Spacing(10).Children(
                    new Label().Text("Label").CenterVertical(),
                    new Button().Content("Hover for a tooltip").ToolTip("A rounded orange tooltip")));

    private static FrameworkElement TemplateNavigationDemo()
    {
        var navigation = new NavigationView
        {
            Width = 420,
            Height = 220,
            PaneWidth = 150,
            PaneDisplayMode = PaneDisplayMode.Inline,
        };
        navigation.Items(
            new[] { "Home", "Library", "Settings" },
            static title => title,
            content: static title => new Border().Padding(20).Child(new TextBlock().Text(title)));
        navigation.SelectedIndex = 0;
        return navigation;
    }
}
