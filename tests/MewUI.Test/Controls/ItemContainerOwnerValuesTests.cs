using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// The padding and the corner radius a list gives its rows lie under the style a row selects: a row style that
/// states one of them wins, and a row style that states neither keeps the list's.
/// </summary>
[TestClass]
public sealed class ItemContainerOwnerValuesTests
{
    private static readonly Thickness LIST_PADDING = new(9, 3, 9, 3);
    private static readonly Thickness STYLE_PADDING = new(6, 4, 8, 4);
    private const double LIST_RADIUS = 8;
    private const double STYLE_RADIUS = 12;

    [TestMethod]
    public void WithoutARowStyle_TheRowTakesTheListValues()
    {
        var row = FirstRow(new StyleSheet(), out _);

        Assert.AreEqual(LIST_PADDING, row.Padding);
        Assert.AreEqual(LIST_RADIUS, row.CornerRadius, 1e-9);
    }

    [TestMethod]
    public void ARowStyleThatStatesThem_Wins()
    {
        var sheet = new StyleSheet();
        sheet.Define<ItemContainer>(new Style(typeof(ItemContainer))
        {
            Setters =
            [
                Setter.Create(Control.PaddingProperty, STYLE_PADDING),
                Setter.Create(Control.CornerRadiusProperty, STYLE_RADIUS),
            ],
        });

        var row = FirstRow(sheet, out _);

        Assert.AreEqual(STYLE_PADDING, row.Padding);
        Assert.AreEqual(STYLE_RADIUS, row.CornerRadius, 1e-9);
    }

    [TestMethod]
    public void ARowStyleThatReplacesTheDefaultLook_KeepsTheListValuesItDoesNotState()
    {
        var sheet = new StyleSheet();
        sheet.Define<ItemContainer>(new Style(typeof(ItemContainer))
        {
            OverridesDefaultStyle = true,
            Setters = [Setter.Create(Control.CornerRadiusProperty, STYLE_RADIUS)],
        });

        var row = FirstRow(sheet, out _);

        Assert.AreEqual(LIST_PADDING, row.Padding);
        Assert.AreEqual(STYLE_RADIUS, row.CornerRadius, 1e-9);
    }

    [TestMethod]
    public void ARowStyleBasedOnTheDefaultLook_KeepsTheListValues()
    {
        var sheet = new StyleSheet();
        sheet.Define<ItemContainer>(new Style(typeof(ItemContainer))
        {
            BasedOn = Style.ForType<ItemContainer>(),
            Setters = [Setter.Create(Control.MinHeightProperty, 30.0)],
        });

        var row = FirstRow(sheet, out _);

        Assert.AreEqual(LIST_PADDING, row.Padding);
        Assert.AreEqual(LIST_RADIUS, row.CornerRadius, 1e-9);
    }

    [TestMethod]
    public void ChangingTheListValues_ReachesTheRealizedRows()
    {
        var row = FirstRow(new StyleSheet(), out var context);

        context.List.ItemPadding = STYLE_PADDING;
        context.List.CornerRadius = 4;
        context.Window.PerformLayout();

        Assert.AreEqual(STYLE_PADDING, row.Padding);
        Assert.AreEqual(4, row.CornerRadius, 1e-9);
    }

    [TestMethod]
    public void ALocalValueOnTheRow_StillWins()
    {
        var row = FirstRow(new StyleSheet(), out var context);

        row.CornerRadius = 1;
        context.Window.PerformLayout();

        Assert.AreEqual(1, row.CornerRadius, 1e-9);
    }

    [TestMethod]
    public void ANewRowStyle_TakesTheListValuesItDoesNotState()
    {
        var first = new StyleSheet();
        first.Define<ItemContainer>(new Style(typeof(ItemContainer)) { Setters = [Setter.Create(Control.CornerRadiusProperty, STYLE_RADIUS)] });
        FirstRow(first, out var context);

        var second = new StyleSheet();
        second.Define<ItemContainer>(new Style(typeof(ItemContainer)) { Setters = [Setter.Create(Control.PaddingProperty, STYLE_PADDING)] });
        Swap(context, second);

        var row = Row(context);
        Assert.AreEqual(STYLE_PADDING, row.Padding);
        Assert.AreEqual(LIST_RADIUS, row.CornerRadius, 1e-9);
    }

    [TestMethod]
    public void ANewRowStyleThatReplacesTheDefaultLook_KeepsTheListValues()
    {
        FirstRow(new StyleSheet(), out var context);

        var sheet = new StyleSheet();
        sheet.Define<ItemContainer>(new Style(typeof(ItemContainer)) { OverridesDefaultStyle = true, Setters = [Setter.Create(Control.MinHeightProperty, 30.0)] });
        Swap(context, sheet);

        var row = Row(context);
        Assert.AreEqual(LIST_PADDING, row.Padding);
        Assert.AreEqual(LIST_RADIUS, row.CornerRadius, 1e-9);
        Assert.AreEqual(30, row.MinHeight, 1e-9);
    }

    [TestMethod]
    public void NamingARowStyle_LeavesTheCornerToIt_AndKeepsTheListPadding()
    {
        var sheet = new StyleSheet();
        sheet.Define("plain-row", static () => new Style(typeof(ItemContainer)) { Setters = [Setter.Create(Control.MinHeightProperty, 30.0)] });
        FirstRow(sheet, out var context);

        context.List.ItemContainerStyleName = "plain-row";
        Settle(context);

        var row = Row(context);
        Assert.AreEqual("plain-row", row.StyleName);
        Assert.AreEqual(LIST_PADDING, row.Padding);
        Assert.AreEqual(0, row.CornerRadius, 1e-9, "a row with a named style keeps its own corner");

        context.List.ItemContainerStyleName = null;
        Settle(context);

        Assert.AreEqual(LIST_RADIUS, Row(context).CornerRadius, 1e-9);
    }

    [TestMethod]
    public void ClearingTheListPadding_GivesTheRowsTheirOwn()
    {
        FirstRow(new StyleSheet(), out var context);

        context.List.ItemPadding = null;
        Settle(context);

        Assert.AreEqual(context.Window.ThemeInternal.Metrics.ItemPadding, Row(context).Padding);
    }

    [TestMethod]
    public void AThemeChange_KeepsTheListPadding_AndMovesTheRowsThatTakeTheTheme()
    {
        var window = HeadlessWindow.Create();
        var stated = new ListBox { ItemPadding = LIST_PADDING, Width = 200, Height = 80 }.Items("A");
        var themed = new ListBox { Width = 200, Height = 80 }.Items("A");
        window.Content = new StackPanel().Children(stated, themed);
        window.PerformLayout();

        var theme = window.ThemeInternal;
        var wide = new Thickness(20, 9, 20, 9);
        window.BroadcastThemeChanged(theme, theme with { Metrics = theme.Metrics with { ItemPadding = wide } });
        window.PerformLayout();

        Assert.AreEqual(LIST_PADDING, FirstOf(stated).Padding);
        Assert.AreEqual(wide, FirstOf(themed).Padding);
    }

    private static void Swap(Context context, StyleSheet sheet)
    {
        BuiltInStyles.Register(sheet);
        context.Window.StyleSheet = sheet;
        Settle(context);
    }

    private static void Settle(Context context)
    {
        context.Window.PerformLayout();
        context.Window.ForceStyleSnap();
    }

    private static ItemContainer Row(Context context) => FirstOf(context.List);

    private static ItemContainer FirstOf(ListBox list)
        => (ItemContainer)VisualTree.FindAll(list, element => element is ItemContainer)[0];

    private sealed record Context(Window Window, ListBox List);

    private static ItemContainer FirstRow(StyleSheet sheet, out Context context)
    {
        var window = HeadlessWindow.Create();
        BuiltInStyles.Register(sheet);
        window.StyleSheet = sheet;

        var list = new ListBox
        {
            ItemsSource = ItemsView.Create(Enumerable.Range(0, 5).Select(index => "Item " + index).ToList()),
            ItemPadding = LIST_PADDING,
            CornerRadius = LIST_RADIUS,
            BorderThickness = 0,
            Width = 300,
            Height = 200,
        };
        window.Content = list;
        window.PerformLayout();
        window.ForceStyleSnap();

        context = new Context(window, list);
        return (ItemContainer)VisualTree.FindAll(list, element => element is ItemContainer)[0];
    }
}
