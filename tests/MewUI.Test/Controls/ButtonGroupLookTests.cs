using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A button group lays the look of a group button, and over it the padding of its items, under the style a
/// button selects: the button names no style of the group, an application style states what it wants, and an
/// application's own definition of the look stands in for it.
/// </summary>
[TestClass]
public sealed class ButtonGroupLookTests
{
    private static readonly Thickness GROUP_LOOK_PADDING = new(12, 6);
    private static readonly Thickness ITEM_PADDING = new(4, 2);
    private static readonly Thickness STYLE_PADDING = new(16, 8);
    private static readonly Color TINT = Color.FromRgb(10, 120, 200);

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ItemPadding_GoesOverTheLook_AndLeavesWithIt(bool builtInStylesInTheSheet)
    {
        var (window, group) = Show(new StyleSheet(), builtInStylesInTheSheet);
        var button = FirstButton(group);
        Assert.IsNull(button.StyleName, "the group names no style for its button");
        Assert.AreEqual(GROUP_LOOK_PADDING, button.Padding);
        Assert.AreEqual(0, button.BorderThickness, 1e-9);
        Assert.AreEqual(0, button.MinHeight, 1e-9);

        group.ItemPadding = ITEM_PADDING;
        window.PerformLayout();
        Assert.AreEqual(ITEM_PADDING, button.Padding);
        Assert.IsFalse(button.PropertyStore.HasValue(Control.PaddingProperty.Id, ValueSource.Local), "the group wrote a local padding");

        group.ItemPadding = null;
        window.PerformLayout();
        Assert.AreEqual(GROUP_LOOK_PADDING, button.Padding);

        group.ItemPadding = Thickness.Zero;
        window.PerformLayout();
        Assert.AreEqual(Thickness.Zero, button.Padding);
    }

    [TestMethod]
    public void AToggleButtonOfTheGroup_TakesItsLookAndThePadding()
    {
        var window = HeadlessWindow.Create(400, 120);
        var group = new ButtonGroup().Items("Bold", "Italic")
            .ItemTemplate<string, ToggleButton>(build: _ => new ToggleButton(), bind: (view, item) => view.Content = new TextBlock { Text = item });
        window.Content = group;
        window.PerformLayout();

        var toggle = (ToggleButton)VisualTree.FindAll(group, static element => element is ToggleButton)[0];
        Assert.IsNull(toggle.StyleName);
        Assert.AreEqual(GROUP_LOOK_PADDING, toggle.Padding);
        Assert.AreEqual(0, toggle.BorderThickness, 1e-9);

        group.ItemPadding = ITEM_PADDING;
        window.PerformLayout();
        Assert.AreEqual(ITEM_PADDING, toggle.Padding);
    }

    [TestMethod]
    public void ATypeRuleThatStatesAColor_ReachesTheButton_AndKeepsTheLook()
    {
        var sheet = new StyleSheet();
        sheet.Define<Button>(new Style(typeof(Button)) { Setters = [Setter.Create(TextElement.ForegroundProperty, TINT)] });
        var (_, group) = Show(sheet);
        var button = FirstButton(group);

        Assert.AreEqual(TINT, button.Foreground);
        Assert.AreEqual(GROUP_LOOK_PADDING, button.Padding);
        Assert.AreEqual(0, button.BorderThickness, 1e-9);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ATypeRuleThatStatesThePadding_Wins(bool throughBasedOn)
    {
        var stated = new Style(typeof(Button)) { Setters = [Setter.Create(Control.PaddingProperty, STYLE_PADDING)] };
        var sheet = new StyleSheet();
        sheet.Define<Button>(throughBasedOn ? new Style(typeof(Button)) { BasedOn = stated } : stated);
        var (_, group) = Show(sheet, itemPadding: ITEM_PADDING);

        Assert.AreEqual(STYLE_PADDING, FirstButton(group).Padding);
    }

    [TestMethod]
    public void ALocalPadding_Stays_AndGivesWayToTheLatestStyleValue()
    {
        var (window, group) = Show(new StyleSheet());
        var button = FirstButton(group);
        button.Padding = STYLE_PADDING;

        group.ItemPadding = ITEM_PADDING;
        window.PerformLayout();
        Assert.AreEqual(STYLE_PADDING, button.Padding);

        button.ClearLocalValue(Control.PaddingProperty);
        Assert.AreEqual(ITEM_PADDING, button.Padding);
    }

    [TestMethod]
    public void ATypeRuleThatReplacesTheDefaultLook_KeepsThePaddingOfTheItems_AndDropsTheLook()
    {
        var sheet = new StyleSheet();
        sheet.Define<Button>(new Style(typeof(Button)) { OverridesDefaultStyle = true });
        var (window, group) = Show(sheet);
        var button = FirstButton(group);
        Assert.AreNotEqual(GROUP_LOOK_PADDING, button.Padding, "the look of the group stayed under a style that replaces it");

        group.ItemPadding = ITEM_PADDING;
        window.PerformLayout();
        Assert.AreEqual(ITEM_PADDING, button.Padding);
    }

    [TestMethod]
    public void TheApplicationsDefinitionOfTheLook_StandsInForIt_AheadOfATypeRule()
    {
        var sheet = new StyleSheet();
        sheet.Define<Button>(new Style(typeof(Button)) { Setters = [Setter.Create(Control.PaddingProperty, STYLE_PADDING)] });
        sheet.Define(ButtonGroup.ButtonStyleName, static () => new Style(typeof(Button)) { Setters = [Setter.Create(TextElement.ForegroundProperty, TINT)] });
        var (window, group) = Show(sheet);
        var button = FirstButton(group);

        Assert.IsNull(button.StyleName);
        Assert.AreEqual(TINT, button.Foreground, "the definition of the look was not selected");
        Assert.AreNotEqual(STYLE_PADDING, button.Padding, "the type rule was merged with the definition of the look");
        Assert.AreNotEqual(GROUP_LOOK_PADDING, button.Padding, "the look of the framework stayed under the application's");
        Assert.AreNotEqual(0, button.BorderThickness, "the look of the framework stayed under the application's");

        group.ItemPadding = ITEM_PADDING;
        window.PerformLayout();
        Assert.AreEqual(ITEM_PADDING, button.Padding, "the padding of the items left with the look");
    }

    [TestMethod]
    public void RemovingTheApplicationsDefinition_BringsTheLookBack()
    {
        var sheet = new StyleSheet();
        // A width rather than a color: a color goes back over a transition.
        sheet.Define(ButtonGroup.ButtonStyleName, static () => new Style(typeof(Button)) { Setters = [Setter.Create(FrameworkElement.MinWidthProperty, 77.0)] });
        var (window, group) = Show(sheet);
        var button = FirstButton(group);
        Assert.AreEqual(77.0, button.MinWidth, 1e-9);
        Assert.AreNotEqual(GROUP_LOOK_PADDING, button.Padding);

        window.StyleSheet = new StyleSheet();
        window.PerformLayout();
        window.ForceStyleSnap();
        Assert.AreEqual(GROUP_LOOK_PADDING, button.Padding);
        Assert.AreEqual(0, button.BorderThickness, 1e-9);
        Assert.AreNotEqual(77.0, button.MinWidth);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AButtonThatNamesTheLook_WearsItOnce(bool definedByTheApplication)
    {
        var sheet = new StyleSheet();
        if (definedByTheApplication)
        {
            sheet.Define(ButtonGroup.ButtonStyleName, static () => new Style(typeof(Button)) { Setters = [Setter.Create(Control.PaddingProperty, STYLE_PADDING)] });
        }

        var window = HeadlessWindow.Create(400, 120);
        window.StyleSheet = sheet;
        var group = new ButtonGroup { ItemPadding = ITEM_PADDING }.Items("Cut", "Copy")
            .ItemTemplate<string, Button>(build: _ => new Button { StyleName = ButtonGroup.ButtonStyleName }, bind: (view, item) => view.Content = new TextBlock { Text = item });
        window.Content = group;
        window.PerformLayout();
        var button = FirstButton(group);

        Assert.AreEqual(ButtonGroup.ButtonStyleName, button.StyleName, "the name the button stated was not kept");
        Assert.AreEqual(definedByTheApplication ? STYLE_PADDING : GROUP_LOOK_PADDING, button.Padding, "a button that names the look takes what the named style states");
    }

    [TestMethod]
    public void AButtonThatLeavesTheGroup_TakesItsOwnLookBack_AndKeepsItsName()
    {
        var window = HeadlessWindow.Create(400, 120);
        var group = new ButtonGroup().Items("Cut", "Copy")
            .ItemTemplate<string, Button>(build: _ => new Button { StyleName = BuiltInStyles.FlatButton }, bind: (view, item) => view.Content = new TextBlock { Text = item });
        window.Content = group;
        window.PerformLayout();
        var button = FirstButton(group);
        Assert.AreSame(group, button.StyleSource);

        group.Items();
        window.PerformLayout();
        Assert.IsNull(button.StyleSource, "the button still refers to the group it left");
        Assert.AreEqual(BuiltInStyles.FlatButton, button.StyleName);
    }

    [TestMethod]
    public void TheButtonsOfAnotherGroup_KeepTheirOwn()
    {
        var window = HeadlessWindow.Create(600, 200);
        var first = new ButtonGroup().Items("Cut", "Copy");
        var second = new ButtonGroup { ItemPadding = STYLE_PADDING }.Items("Bold", "Italic");
        var host = new StackPanel();
        host.Add(first);
        host.Add(second);
        window.Content = host;
        window.PerformLayout();

        first.ItemPadding = ITEM_PADDING;
        window.PerformLayout();
        Assert.AreEqual(ITEM_PADDING, FirstButton(first).Padding);
        Assert.AreEqual(STYLE_PADDING, FirstButton(second).Padding);
    }

    private static (Window, ButtonGroup) Show(StyleSheet sheet, bool builtInStylesInTheSheet = false, Thickness? itemPadding = null)
    {
        var window = HeadlessWindow.Create(400, 200);
        if (builtInStylesInTheSheet)
        {
            BuiltInStyles.Register(sheet);
        }

        window.StyleSheet = sheet;
        var group = new ButtonGroup { ItemPadding = itemPadding }.Items("Cut", "Copy", "Paste");
        window.Content = group;
        window.PerformLayout();
        window.ForceStyleSnap();
        return (window, group);
    }

    private static Button FirstButton(ButtonGroup group)
        => (Button)VisualTree.FindAll(group, static element => element is Button)[0];
}
