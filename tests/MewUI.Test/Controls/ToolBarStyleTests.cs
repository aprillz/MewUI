using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A toolbar lays the style of each kind of entry under the style the entry selects: the entry names no style of
/// the toolbar, an application style states what it wants, and an application's own definition of the name stands
/// in for the toolbar style.
/// </summary>
[TestClass]
public sealed class ToolBarStyleTests
{
    private static readonly Thickness ENTRY_PADDING = new(6, 2, 6, 2);
    private static readonly Thickness STYLE_PADDING = new(16, 8);
    // A width rather than a color: an entry whose command is not registered shows the disabled foreground.
    private const double MIN_WIDTH = 77;

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TheEntries_NameNoStyle_AndWearTheToolBarStyle(bool builtInStylesInTheSheet)
    {
        var (_, bar) = Show(new StyleSheet(), builtInStylesInTheSheet);
        var button = Entry<Button>(bar);
        var toggle = Entry<ToggleButton>(bar);
        var label = Entry<Label>(bar);

        Assert.IsNull(button.StyleName, "the toolbar named a style for its button");
        Assert.IsNull(toggle.StyleName, "the toolbar named a style for its toggle");
        Assert.IsNull(label.StyleName, "the toolbar named a style for its label");
        Assert.AreEqual(ENTRY_PADDING, button.Padding);
        Assert.AreEqual(0, button.BorderThickness, 1e-9);
        Assert.AreEqual(ENTRY_PADDING, toggle.Padding);
        Assert.AreEqual(new Thickness(4, 0, 4, 0), label.Margin);
    }

    [TestMethod]
    public void ATypeRuleThatStatesAWidth_ReachesTheButton_AndKeepsTheToolBarStyle()
    {
        var sheet = new StyleSheet();
        sheet.Define<Button>(new Style(typeof(Button)) { Setters = [Setter.Create(FrameworkElement.MinWidthProperty, MIN_WIDTH)] });
        var (_, bar) = Show(sheet);
        var button = Entry<Button>(bar);

        Assert.AreEqual(MIN_WIDTH, button.MinWidth, 1e-9);
        Assert.AreEqual(ENTRY_PADDING, button.Padding);
        Assert.AreEqual(0, button.BorderThickness, 1e-9);
    }

    [TestMethod]
    public void ATypeRuleThatReplacesTheDefaultStyle_DropsTheToolBarStyle()
    {
        var sheet = new StyleSheet();
        sheet.Define<Button>(new Style(typeof(Button)) { OverridesDefaultStyle = true });
        var (_, bar) = Show(sheet);

        Assert.AreNotEqual(ENTRY_PADDING, Entry<Button>(bar).Padding, "the toolbar style stayed under a style that replaces it");
    }

    [TestMethod]
    public void TheApplicationsDefinitionOfTheName_StandsInForTheToolBarStyle_AheadOfATypeRule()
    {
        var sheet = new StyleSheet();
        sheet.Define<Button>(new Style(typeof(Button)) { Setters = [Setter.Create(Control.PaddingProperty, STYLE_PADDING)] });
        sheet.Define(ToolBar.ButtonStyleName, static () => new Style(typeof(Button)) { Setters = [Setter.Create(FrameworkElement.MinWidthProperty, MIN_WIDTH)] });
        var (_, bar) = Show(sheet);
        var button = Entry<Button>(bar);

        Assert.IsNull(button.StyleName);
        Assert.AreEqual(MIN_WIDTH, button.MinWidth, 1e-9, "the definition of the name was not selected");
        Assert.AreNotEqual(STYLE_PADDING, button.Padding, "the type rule was merged with the definition of the name");
        Assert.AreNotEqual(ENTRY_PADDING, button.Padding, "the toolbar style stayed under the application's");
    }

    [TestMethod]
    public void AControlOfADerivedType_KeepsTheDefaultStyleOfItsType_UnderTheToolBarStyle()
    {
        var split = new SplitButton();
        var plain = new Button();
        var window = HeadlessWindow.Create(600, 120);
        window.Content = new ToolBar().Band(new ToolBarGroup().Items(plain, split));
        window.PerformLayout();

        Assert.AreEqual(ENTRY_PADDING, split.Padding);
        Assert.AreEqual(plain.Background, split.Background);
        Assert.IsNotNull(split.Template, "the parts of a split button come from the default style of its type");
        window.Close();
    }

    [TestMethod]
    public void AControlAddedThroughItems_WearsTheToolBarStyle_AndTakesItsOwnBackWhenItLeaves()
    {
        var button = new Button().Content("New");
        var named = new Button { StyleName = BuiltInStyles.FlatButton }.Content("Open");
        var group = new ToolBarGroup().Items(button, named);
        var window = HeadlessWindow.Create(600, 120);
        var bar = new ToolBar().Band(group);
        window.Content = bar;
        window.PerformLayout();
        window.ForceStyleSnap();

        Assert.IsNull(button.StyleName);
        Assert.AreSame(bar, button.StyleSource);
        Assert.AreEqual(ENTRY_PADDING, button.Padding);
        Assert.IsNull(named.StyleSource, "a control that names a style took the toolbar style");
        Assert.AreEqual(BuiltInStyles.FlatButton, named.StyleName);

        bar.Bands.Clear();
        window.PerformLayout();
        Assert.IsNull(button.StyleSource, "the control still refers to the toolbar it left");
    }

    private static (Window, ToolBar) Show(StyleSheet sheet, bool builtInStylesInTheSheet = false)
    {
        var window = HeadlessWindow.Create(600, 120);
        if (builtInStylesInTheSheet)
        {
            BuiltInStyles.Register(sheet);
        }

        window.StyleSheet = sheet;
        var bar = new ToolBar()
            .ItemPresentation(CommandPresentationMode.Text)
            .Band(new ToolBarGroup()
                .Item(new Command("test.cut", "Cut"))
                .Toggle(new Command("test.wrap", "Wrap"))
                .Label("Zoom"));
        window.Content = bar;
        window.PerformLayout();
        window.ForceStyleSnap();
        return (window, bar);
    }

    private static T Entry<T>(ToolBar bar) where T : Element
        => (T)bar.VisualsInternal[0].Groups[0].Entries.First(static entry => entry.GetType() == typeof(T));
}
