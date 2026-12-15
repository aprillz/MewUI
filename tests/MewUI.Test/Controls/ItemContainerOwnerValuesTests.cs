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
