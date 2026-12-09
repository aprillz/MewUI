using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A <see cref="ListBox"/>, a <see cref="GridView"/> and a <see cref="ComboBox"/> drop-down take their alternating-item shading from
/// <see cref="ThemeMetrics.ZebraStriping"/> unless they set it themselves.
/// </summary>
[TestClass]
public sealed class ZebraStripingMetricTests
{
    [TestMethod]
    public void ListsFollowTheMetric_UnlessSetLocally()
    {
        var list = new ListBox();
        var grid = new GridView();
        var combo = new ComboBox();
        var pinned = new ListBox { ZebraStriping = true };
        var panel = new StackPanel();
        panel.Children(list, grid, combo, pinned);
        var window = HeadlessWindow.Create(300, 300);
        window.Content = panel;
        window.PerformLayout();

        Assert.IsTrue(list.ZebraStriping);
        Assert.IsTrue(grid.ZebraStriping);
        Assert.IsTrue(combo.ZebraStriping);

        var theme = window.ThemeInternal;
        window.BroadcastThemeChanged(theme, theme with { Metrics = theme.Metrics with { ZebraStriping = false } });

        Assert.IsFalse(list.ZebraStriping, "the list kept its stripes");
        Assert.IsFalse(grid.ZebraStriping, "the grid kept its stripes");
        Assert.IsFalse(combo.ZebraStriping, "the drop-down kept its stripes");
        Assert.IsTrue(pinned.ZebraStriping, "the metric overrode a local value");
    }
}
