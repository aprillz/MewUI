using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>Line height and letter spacing come down the tree like the font size, and text is laid out with them.</summary>
[TestClass]
[DoNotParallelize]
public sealed class TextLineHeightTests
{
    private static Window Show(Element content)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var window = HeadlessWindow.Create(400, 400);
        window.Content = content;
        window.PerformLayout();
        return window;
    }

    [TestMethod]
    public void AbsoluteHeight_IsTheHeightOfEveryLine()
    {
        var text = new TextBlock { Text = "one\ntwo\nthree", LineHeight = TextLineHeight.Absolute(30) };
        Show(new StackPanel().Children(text));

        Assert.AreEqual(90, text.DesiredSize.Height, 0.001);
    }

    [TestMethod]
    public void LineSpacing_AddsToTheLineHeight()
    {
        var text = new TextBlock { Text = "one\ntwo\nthree", LineHeight = TextLineHeight.Absolute(30), LineSpacing = 4 };
        Show(new StackPanel().Children(text));

        Assert.AreEqual(98, text.DesiredSize.Height, 0.001);
    }

    [TestMethod]
    public void InheritedMultiple_UsesTheFontSizeOfTheText()
    {
        var small = new TextBlock { Text = "small", FontSize = 10 };
        var large = new TextBlock { Text = "large", FontSize = 40 };
        var border = new Border { LineHeight = TextLineHeight.Relative(2), Child = new StackPanel().Children(small, large) };
        var window = Show(border);
        Assert.AreEqual(20, small.DesiredSize.Height, 0.001);
        Assert.AreEqual(80, large.DesiredSize.Height, 0.001);

        border.LineHeight = TextLineHeight.Absolute(24);
        window.PerformLayout();

        Assert.AreEqual(24, small.DesiredSize.Height, 0.001);
        Assert.AreEqual(24, large.DesiredSize.Height, 0.001);
    }

    [TestMethod]
    public void InheritedLetterSpacing_WidensText()
    {
        var text = new TextBlock { Text = "letters", HorizontalAlignment = HorizontalAlignment.Left };
        var border = new Border { Child = new StackPanel().Children(text) };
        var window = Show(border);
        double natural = text.DesiredSize.Width;

        border.LetterSpacing = 4;
        window.PerformLayout();

        Assert.IsGreaterThanOrEqualTo(natural + 6 * 4, text.DesiredSize.Width);
    }

    [TestMethod]
    public void TextInputs_FollowAnInheritedChange()
    {
        var single = new TextBox { Text = "single" };
        var multi = new MultiLineTextBox { Text = "one\ntwo", Height = 100 };
        var border = new Border { Child = new StackPanel().Children(single, multi) };
        var window = Show(border);
        double natural = single.DesiredSize.Height;

        border.LineHeight = TextLineHeight.Absolute(60);
        window.PerformLayout();

        Assert.IsGreaterThan(natural, single.DesiredSize.Height);
        Assert.AreEqual(60, multi.DefaultLineHeight, 0.001);
    }

    [TestMethod]
    public void AnAutoSizedList_FitsTheLetterSpacingOfItsItems()
    {
        const string ITEM = "a longer item";
        var list = new ListBox { ItemsSource = ItemsView.Create([ITEM]), HorizontalAlignment = HorizontalAlignment.Left };
        var border = new Border { Child = new StackPanel().Children(list) };
        var window = Show(border);
        double natural = list.DesiredSize.Width;

        border.LetterSpacing = 5;
        window.PerformLayout();

        Assert.IsGreaterThanOrEqualTo(natural + (ITEM.Length - 1) * 5, list.DesiredSize.Width);
    }

    [TestMethod]
    public void InvalidHeights_AreRejected()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TextLineHeight.Absolute(0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TextLineHeight.Relative(double.NaN));
        Assert.AreEqual(TextLineHeight.Auto, default);
        Assert.AreNotEqual(TextLineHeight.Absolute(2), TextLineHeight.Relative(2));
    }
}
