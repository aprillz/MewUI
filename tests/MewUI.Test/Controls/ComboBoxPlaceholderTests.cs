using System.Reflection;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

[TestClass]
[DoNotParallelize]
public sealed class ComboBoxPlaceholderTests
{
    [TestMethod]
    public void FixedWidth_SkipsItemTextUntilTheWidthIsAutomatic()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        int reads = 0;
        var items = ItemsView.Create(new int[1000], _ =>
        {
            reads++;
            return "Wide item";
        });
        using var combo = new ComboBox { Width = 400, ItemsSource = items };
        var widths = typeof(ComboBox).GetField("_itemTextWidths", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var available = new Size(400, 40);
        combo.Measure(available);
        combo.Placeholder = "Choose";
        combo.Measure(available);
        Assert.AreEqual(400.0, combo.DesiredSize.Width);
        Assert.AreEqual(0, reads);
        Assert.IsNull(widths.GetValue(combo));

        // The same available size must not preserve the fixed header's cached measure.
        combo.Width = double.NaN;
        combo.Measure(available);
        Assert.IsGreaterThanOrEqualTo(items.Count, reads);
        Assert.IsLessThan(400.0, combo.DesiredSize.Width);
        Assert.IsNotNull(widths.GetValue(combo));

        reads = 0;
        combo.Width = 400;
        combo.Measure(available);
        items.Invalidate();
        combo.Measure(available);
        Assert.AreEqual(0, reads);
        Assert.IsNull(widths.GetValue(combo));
    }

    [TestMethod]
    public void ChangingPlaceholder_RemeasuresAComboBoxWithoutWiderItems()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var comboBox = new ComboBox { Placeholder = "i", HorizontalAlignment = HorizontalAlignment.Left };
        using var window = HeadlessWindow.Create(400, 40);
        window.Content = comboBox;
        window.PerformLayout();
        double narrow = comboBox.DesiredSize.Width;

        comboBox.Placeholder = "WWWWWWWWWWWW";
        window.PerformLayout();

        Assert.IsGreaterThan(narrow, comboBox.DesiredSize.Width,
            "A ComboBox kept the width measured for its previous placeholder.");
    }
}
