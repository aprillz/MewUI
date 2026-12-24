using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering.Gdi;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

[TestClass]
[DoNotParallelize]
public sealed class ItemTextWidthCostTests
{
    [TestMethod]
    public void AddingAnItem_MeasuresOnlyThatText()
    {
        Run((window, list, items, factory) =>
        {
            double before = list.DesiredSize.Width;
            items.Add("A new item that is wider than every other item of the list");
            Relayout(window, list);

            Assert.IsLessThan(20, factory.MeasureTextCalls, $"one new item cost {factory.MeasureTextCalls} measure calls");
            Assert.IsGreaterThan(before, list.DesiredSize.Width);

            items.RemoveAt(items.Count - 1);
            Relayout(window, list);
            Assert.AreEqual(before, list.DesiredSize.Width, 0.001, "the width of a removed item was kept");
        });
    }

    [TestMethod]
    public void ANewFontSize_MeasuresTheTextsAgain()
    {
        Run((window, list, _, _) =>
        {
            double before = list.DesiredSize.Width;
            list.FontSize *= 2;
            Relayout(window, list);

            Assert.IsGreaterThan(before * 1.5, list.DesiredSize.Width);
        });
    }

    private static void Relayout(Window window, ListBox list)
    {
        list.InvalidateMeasure();
        window.PerformLayout();
    }

    private static void Run(Action<Window, ListBox, System.Collections.ObjectModel.ObservableCollection<string>, CountingGraphicsFactory> body)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var previousFactory = Application.DefaultGraphicsFactory;
        using var gdi = new GdiGraphicsFactory();
        using var factory = new CountingGraphicsFactory(gdi);
        Application.DefaultGraphicsFactory = factory;
        try
        {
            var items = new System.Collections.ObjectModel.ObservableCollection<string>(
                Enumerable.Range(0, 1000).Select(index => $"Item number {index}"));
            var list = new ListBox
            {
                ItemsSource = ItemsView.Create(items),
                // Rows as high as their content take the width of the viewport, so the list goes by the item texts.
                ItemsLayout = new RowsLayout(),
                HorizontalAlignment = HorizontalAlignment.Left,
                Height = 100,
            };
            using var window = HeadlessWindow.Create(2000, 300);
            window.Content = list;
            window.PerformLayout();
            factory.Reset();
            body(window, list, items, factory);
        }
        finally
        {
            Application.DefaultGraphicsFactory = previousFactory;
        }
    }
}
