using System.Runtime.CompilerServices;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Test.Core;

/// <summary>An observer hears every change of the effective value, whatever its source, until it is disposed.</summary>
[TestClass]
public sealed class ObservePropertyTests
{
    [TestMethod]
    public void ReportsChangesOnly_AndStopsWhenDisposed()
    {
        var border = new Border { Width = 10 };
        var values = new List<double>();
        var observation = border.ObserveProperty(FrameworkElement.WidthProperty, values.Add);
        Assert.IsEmpty(values, "registering is not a change");

        border.Width = 20;
        border.Width = 20;
        border.Width = 30;
        CollectionAssert.AreEqual(new double[] { 20, 30 }, values);

        observation.Dispose();
        observation.Dispose();
        border.Width = 40;
        Assert.HasCount(2, values);
    }

    [TestMethod]
    public void SeveralObservers_AreIndependent()
    {
        var border = new Border();
        int first = 0;
        int second = 0;
        var observation = border.ObserveProperty(FrameworkElement.WidthProperty, _ => first++);
        border.ObserveProperty(FrameworkElement.WidthProperty, _ => second++);

        border.Width = 1;
        observation.Dispose();
        border.Width = 2;

        Assert.AreEqual(1, first);
        Assert.AreEqual(2, second);
    }

    [TestMethod]
    public void ReportsInheritedAndReadOnlyValues()
    {
        var text = new TextBlock();
        var border = new Border { Child = text };
        var sizes = new List<double>();
        text.ObserveProperty(TextElement.FontSizeProperty, sizes.Add);

        border.FontSize = 31;
        CollectionAssert.AreEqual(new double[] { 31 }, sizes);

        var slider = new ItemContainer();
        object? item = null;
        slider.ObserveProperty(ItemContainer.ItemProperty, value => item = value);
        slider.SetItem("held");
        Assert.AreEqual("held", item);
    }

    [TestMethod]
    public void ReportsABindingsValue()
    {
        var source = new ObservableValue<double>(5);
        var border = new Border();
        border.SetBinding(FrameworkElement.WidthProperty, source);
        double reported = 0;
        border.ObserveProperty(FrameworkElement.WidthProperty, value => reported = value);

        source.Value = 12;

        Assert.AreEqual(12, reported);
    }

    [TestMethod]
    public void TheRegistration_DoesNotKeepTheObjectAlive()
    {
        var (reference, observation) = Observe();
        for (int attempt = 0; attempt < 5 && reference.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.IsFalse(reference.IsAlive);
        observation.Dispose();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Reference, IDisposable Observation) Observe()
    {
        var border = new Border();
        return (new WeakReference(border), border.ObserveProperty(FrameworkElement.WidthProperty, static _ => { }));
    }

    [TestMethod]
    public void TemplateContext_StopsOnReset()
    {
        var border = new Border();
        var context = new TemplateContext();
        int changes = 0;
        context.Subscribe(border, FrameworkElement.WidthProperty, _ => changes++);

        border.Width = 1;
        context.Reset();
        border.Width = 2;

        Assert.AreEqual(1, changes);
    }
}
