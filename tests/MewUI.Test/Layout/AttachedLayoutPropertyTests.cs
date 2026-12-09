using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Layout;

/// <summary>
/// The values a panel reads from its children are properties: a setter, a trigger and a binding give them,
/// and the panel lays the child out again when one changes.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class AttachedLayoutPropertyTests
{
    private static Window Show(Element content, StyleSheet? sheet = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var window = HeadlessWindow.Create(200, 200);
        window.Padding = new Thickness(0);
        if (sheet != null)
        {
            window.StyleSheet = sheet;
        }

        window.Content = content;
        window.PerformLayout();
        return window;
    }

    private static Grid TwoByTwo(params Element[] children)
    {
        var grid = new Grid { AutoIndexing = false };
        grid.Rows("100,100");
        grid.Columns("100,100");
        foreach (var child in children)
        {
            grid.Add(child);
        }

        return grid;
    }

    [TestMethod]
    public void TheAccessorsReadAndWriteTheProperties()
    {
        var element = new Border();

        Assert.AreEqual(0, Grid.GetRow(element));
        Assert.AreEqual(1, Grid.GetRowSpan(element));
        Assert.IsFalse(Grid.HasRow(element));
        Assert.AreEqual(Dock.Left, DockPanel.GetDock(element));
        Assert.IsTrue(double.IsNaN(Canvas.GetLeft(element)));

        Grid.SetRow(element, 0);
        Assert.IsTrue(Grid.HasRow(element), "stating the default row still counts as a stated row");

        Grid.SetColumn(element, 2);
        Grid.SetRowSpan(element, 3);
        Grid.SetColumnSpan(element, 4);
        DockPanel.SetDock(element, Dock.Bottom);
        Canvas.SetLeft(element, 12);

        Assert.AreEqual(2, element.GetValue(Grid.ColumnProperty));
        Assert.AreEqual(3, element.GetValue(Grid.RowSpanProperty));
        Assert.AreEqual(4, element.GetValue(Grid.ColumnSpanProperty));
        Assert.AreEqual(Dock.Bottom, element.GetValue(DockPanel.DockProperty));
        Assert.AreEqual(12, element.GetValue(Canvas.LeftProperty));
    }

    [TestMethod]
    public void ASetterPlacesTheChild()
    {
        var child = new Button();
        var sheet = new StyleSheet();
        sheet.Define<Button>(Style.DeriveFromDefault<Button>(setters:
        [
            Setter.Create(Grid.RowProperty, 1),
            Setter.Create(Grid.ColumnProperty, 1),
        ]));

        var window = Show(TwoByTwo(child), sheet);

        Assert.AreEqual(100, child.Bounds.X, 0.5);
        Assert.AreEqual(100, child.Bounds.Y, 0.5);
        window.Close();
    }

    [TestMethod]
    public void ATriggerMovesTheChild()
    {
        var child = new Button();
        var sheet = new StyleSheet();
        sheet.Define<Button>(Style.DeriveFromDefault<Button>(
            setters: [Setter.Create(Grid.RowProperty, 0), Setter.Create(Grid.ColumnProperty, 0)],
            triggers:
            [
                new StateTrigger
                {
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.Create(Grid.RowProperty, 1)],
                },
            ]));

        var window = Show(TwoByTwo(child), sheet);
        Assert.AreEqual(0, child.Bounds.Y, 0.5);

        child.IsEnabled = false;
        window.PerformLayout();

        Assert.AreEqual(100, child.Bounds.Y, 0.5, "the trigger's row did not move the child");
        window.Close();
    }

    [TestMethod]
    public void ABindingMovesTheChild()
    {
        var source = new Border();
        var child = new Button();
        Grid.SetColumn(child, 0);
        child.Bind(Grid.RowProperty, source, Panel.ZIndexProperty, (int value) => value);

        var window = Show(TwoByTwo(child));
        Assert.AreEqual(0, child.Bounds.Y, 0.5);

        source.SetValue(Panel.ZIndexProperty, 1);
        window.PerformLayout();

        Assert.AreEqual(100, child.Bounds.Y, 0.5, "the bound row did not move the child");
        window.Close();
    }

    [TestMethod]
    public void ADockSetterDocksTheChild()
    {
        var docked = new Button { Height = 20 };
        var fill = new Border();
        var panel = new DockPanel();
        panel.Add(docked);
        panel.Add(fill);

        var sheet = new StyleSheet();
        sheet.Define<Button>(Style.DeriveFromDefault<Button>(setters:
        [
            Setter.Create(DockPanel.DockProperty, Dock.Bottom),
        ]));

        var window = Show(panel, sheet);

        Assert.AreEqual(200, docked.Bounds.Bottom, 0.5);
        window.Close();
    }

    [TestMethod]
    public void ACanvasPositionChangeArrangesTheChildAgain()
    {
        var child = new Border { Width = 10, Height = 10 };
        var canvas = new Canvas();
        canvas.Add(child);
        Canvas.SetLeft(child, 5);
        Canvas.SetTop(child, 5);

        var window = Show(canvas);
        Assert.AreEqual(5, child.Bounds.X, 0.5);

        child.SetValue(Canvas.LeftProperty, 40);
        window.PerformLayout();

        Assert.AreEqual(40, child.Bounds.X, 0.5);
        window.Close();
    }
}
