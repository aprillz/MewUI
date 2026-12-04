using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Headless.Test;

/// <summary>
/// An application defines an attached property with the public API alone, and the property inherits and takes style
/// setters like a framework one.
/// </summary>
[TestClass]
public sealed class AttachedPropertyTests
{
    [TestMethod]
    public void AppDefinedAttachedProperty_InheritsAndTakesStyleSetters()
    {
        var button = new Button();
        var label = new TextBlock { Text = "label" };
        var host = new StackPanel();
        host.Add(button);
        host.Add(label);
        Elevation.SetLevel(host, 2);

        var window = HeadlessTestHost.ShowWindow(host);
        try
        {
            Assert.AreEqual(2, HeadlessTestHost.Shared.Run(() => Elevation.GetLevel(label)), "inherited from the panel");
            Assert.AreEqual(2, HeadlessTestHost.Shared.Run(() => Elevation.GetLevel(button)), "inherited from the panel");

            HeadlessTestHost.Shared.Run(() =>
            {
                var sheet = new StyleSheet();
                sheet.Define<Button>(new Style(typeof(Button)) { Setters = [Setter.Create(Elevation.LevelProperty, 3)] });
                host.StyleSheet = sheet;
            });

            Assert.AreEqual(3, HeadlessTestHost.Shared.Run(() => Elevation.GetLevel(button)), "set by the type rule");
            Assert.AreEqual(2, HeadlessTestHost.Shared.Run(() => Elevation.GetLevel(label)), "still inherited");

            HeadlessTestHost.Shared.Run(() => Elevation.SetLevel(button, 5));
            Assert.AreEqual(5, HeadlessTestHost.Shared.Run(() => Elevation.GetLevel(button)), "a local value wins over the style");
        }
        finally
        {
            HeadlessTestHost.Close(window);
        }
    }

    private static class Elevation
    {
        public static readonly MewProperty<int> LevelProperty =
            MewProperty<int>.Register<Element>("HeadlessTestElevationLevel", 0, MewPropertyOptions.Inherits);

        public static int GetLevel(Element element) => element.GetValue(LevelProperty);

        public static void SetLevel(Element element, int value) => element.SetValue(LevelProperty, value);
    }
}
