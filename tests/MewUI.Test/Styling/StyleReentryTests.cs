using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Styling;

/// <summary>
/// A change handler of a value a style writes can ask for another style: the running application goes on and the
/// values are applied again when it is through.
/// </summary>
[TestClass]
public sealed class StyleReentryTests
{
    private const string PART = "Part";

    private sealed class LevelControl : Control
    {
        public static readonly MewProperty<int> LevelProperty =
            MewProperty<int>.Register<LevelControl>(nameof(Level), 0, MewPropertyOptions.None, static (self, _, value) => self.LevelChanged?.Invoke(value));

        public int Level => GetValue(LevelProperty);

        public Action<int>? LevelChanged;
    }

    private static Style LevelStyle(int level, params SetterBase[] setters) => new(typeof(LevelControl))
    {
        Setters = [Setter.Create(LevelControl.LevelProperty, level), Setter.Create(FrameworkElement.MinWidthProperty, level * 10.0), .. setters],
    };

    private static void Show(Element content, StyleSheet sheet)
    {
        var window = HeadlessWindow.Create(300, 200);
        window.StyleSheet = sheet;
        window.Content = content;
        window.PerformLayout();
    }

    private static string Describe(LevelControl control) => $"{control.Level} {control.MinWidth} {control.MinHeight}";

    [TestMethod]
    public void StyleNameSetWhileAStyleIsApplied_EndsInThatStyle()
    {
        var sheet = new StyleSheet();
        sheet.Define<LevelControl>(LevelStyle(1, Setter.Create(FrameworkElement.MinHeightProperty, 5.0)));
        sheet.Define("second", static () => LevelStyle(2));
        var control = new LevelControl();
        control.LevelChanged = level =>
        {
            if (level == 1)
            {
                control.StyleName = "second";
            }
        };

        Show(control, sheet);

        Assert.AreEqual("2 20 0", Describe(control));
    }

    [TestMethod]
    public void StyleNameSetWhileATemplatePartTakesItsValues_EndsInThatStyle()
    {
        LevelControl? part = null;
        var template = new DelegateControlTemplate<LevelControl>((owner, context) =>
        {
            part = new LevelControl
            {
                LevelChanged = level =>
                {
                    if (level is 1 or 3)
                    {
                        owner.StyleName = $"style{level + 1}";
                    }
                },
            };
            context.Register(PART, part);
            return part;
        });
        Style PartStyle(int level) => new(typeof(LevelControl))
        {
            Setters =
            [
                Setter.Create(Control.TemplateProperty, (ControlTemplate?)template),
                Setter.ForTarget(PART, LevelControl.LevelProperty, level),
                Setter.ForTarget(PART, FrameworkElement.MinWidthProperty, level * 10.0),
            ],
        };
        var sheet = new StyleSheet();
        for (int level = 1; level <= 4; level++)
        {
            int value = level;
            sheet.Define($"style{level}", () => PartStyle(value));
        }

        var control = new LevelControl { StyleName = "style1" };
        Show(control, sheet);
        Assert.AreEqual("2 20 0", Describe(part!), "a template that was just built");

        control.StyleName = "style3";
        Assert.AreEqual("4 40 0", Describe(part!), "a later style");
    }

    [TestMethod]
    public void AnElementMovedWhileAStyleIsApplied_TakesTheStyleOfItsNewPlace()
    {
        var other = new StyleSheet();
        other.Define<LevelControl>(LevelStyle(2));
        var first = new StackPanel();
        var second = new StackPanel { StyleSheet = other };
        var control = new LevelControl();
        first.Add(control);
        control.LevelChanged = level =>
        {
            if (level == 1)
            {
                first.Remove(control);
                second.Add(control);
            }
        };
        var sheet = new StyleSheet();
        sheet.Define<LevelControl>(LevelStyle(1, Setter.Create(FrameworkElement.MinHeightProperty, 5.0)));

        Show(new StackPanel().Children(first, second), sheet);

        Assert.AreEqual("2 20 0", Describe(control));
    }

    [TestMethod]
    public void AHandlerThatKeepsRestyling_ComesToAnEnd()
    {
        var sheet = new StyleSheet();
        sheet.Define("first", static () => LevelStyle(1));
        sheet.Define("second", static () => LevelStyle(2));
        var control = new LevelControl { StyleName = "first" };
        int changes = 0;
        control.LevelChanged = level =>
        {
            Assert.IsLessThan(100, ++changes);
            control.StyleName = level == 1 ? "second" : "first";
        };

        Show(control, sheet);
    }
}
