using System.Diagnostics;

using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Styling;

/// <summary>
/// An element that is not a control takes a named style, a type rule, state triggers, transitions, a theme
/// change and a replaced style sheet by the rules a control follows.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class NonControlStyleTests
{
    private const int STYLE_MS = 400;

    private static readonly Color MARK = Color.FromRgb(10, 200, 30);
    private static readonly Color OTHER = Color.FromRgb(200, 10, 30);

    private static Window Show(Element content, StyleSheet sheet)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var window = HeadlessWindow.Create(200, 200);
        window.StyleSheet = sheet;
        window.Content = content;
        window.PerformLayout();
        return window;
    }

    private static void Advance(int milliseconds)
    {
        long start = Stopwatch.GetTimestamp();
        AnimationManager.Instance.UpdateAt(start);
        AnimationManager.Instance.UpdateAt(start + milliseconds * Stopwatch.Frequency / 1000);
    }

    [TestMethod]
    public void ANamedStyleReachesATextBlock()
    {
        var text = new TextBlock { Text = "Hit", StyleName = "caption" };
        var sheet = new StyleSheet();
        sheet.Define("caption", static () => new Style(typeof(TextBlock))
        {
            Setters = [Setter.Create(TextElement.ForegroundProperty, MARK)],
        });

        var window = Show(text, sheet);

        Assert.AreEqual(MARK, text.Foreground);
        window.Close();
    }

    [TestMethod]
    public void ATypeRuleReachesEachKindOfElement()
    {
        var text = new TextBlock { Text = "Hit" };
        var image = new Image();
        var rectangle = new Rectangle();
        var glyph = new GlyphElement();
        var panel = new StackPanel().Children(text, image, rectangle, glyph);

        var sheet = new StyleSheet();
        sheet.Define<TextBlock>(new Style(typeof(TextBlock))
        {
            Setters = [Setter.Create(TextElement.ForegroundProperty, MARK)],
        });
        sheet.Define<Image>(new Style(typeof(Image))
        {
            Setters = [Setter.Create(Image.StretchModeProperty, Stretch.Fill)],
        });
        sheet.Define<Shape>(new Style(typeof(Shape))
        {
            Setters = [Setter.Create(Shape.FillProperty, (Brush?)new SolidColorBrush(MARK))],
        });
        sheet.Define<StackPanel>(new Style(typeof(StackPanel))
        {
            Setters = [Setter.Create(FrameworkElement.WidthProperty, 123.0)],
        });

        // An inherited property is accepted on a type that does not own it.
        sheet.Define<GlyphElement>(new Style(typeof(GlyphElement))
        {
            Setters = [Setter.Create(TextElement.ForegroundProperty, OTHER)],
        });

        var window = Show(panel, sheet);

        Assert.AreEqual(MARK, text.Foreground, "TextBlock");
        Assert.AreEqual(Stretch.Fill, image.StretchMode, "Image");
        Assert.AreEqual(MARK, (rectangle.Fill as SolidColorBrush)?.Color, "Shape rule on a Rectangle");
        Assert.AreEqual(123.0, panel.Width, "StackPanel");
        Assert.AreEqual(OTHER, glyph.Foreground, "GlyphElement");
        window.Close();
    }

    [TestMethod]
    public void AStateTriggerFollowsTheElementState()
    {
        var text = new TextBlock { Text = "Hit" };
        var sheet = new StyleSheet();
        sheet.Define<TextBlock>(new Style(typeof(TextBlock))
        {
            Setters = [Setter.Create(TextElement.ForegroundProperty, MARK)],
            Triggers =
            [
                new StateTrigger
                {
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.Create(TextElement.ForegroundProperty, OTHER)],
                },
            ],
        });

        var window = Show(text, sheet);
        Assert.AreEqual(MARK, text.Foreground);

        text.IsEnabled = false;
        text.ResolveVisualStateInternal(snap: true);
        Assert.AreEqual(OTHER, text.Foreground, "the disabled trigger did not apply");

        text.IsEnabled = true;
        text.ResolveVisualStateInternal(snap: true);
        Assert.AreEqual(MARK, text.Foreground, "the disabled trigger did not release");
        window.Close();
    }

    [TestMethod]
    public void ATriggerUsingControlOnlyStateNeverMatches()
    {
        var text = new TextBlock { Text = "Hit" };
        var sheet = new StyleSheet();
        sheet.Define<TextBlock>(new Style(typeof(TextBlock))
        {
            Setters = [Setter.Create(TextElement.ForegroundProperty, MARK)],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters = [Setter.Create(TextElement.ForegroundProperty, OTHER)],
                },
                new StateTrigger
                {
                    MatchCustom = 1,
                    Setters = [Setter.Create(TextElement.ForegroundProperty, OTHER)],
                },
            ],
        });

        var window = Show(text, sheet);

        Assert.AreEqual(MARK, text.Foreground);
        window.Close();
    }

    [TestMethod]
    public void ATransitionAnimatesTheStateChange()
    {
        var text = new TextBlock { Text = "Hit" };
        var sheet = new StyleSheet();
        sheet.Define<TextBlock>(new Style(typeof(TextBlock))
        {
            Setters = [Setter.Create(TextElement.ForegroundProperty, Color.FromRgb(0, 0, 0))],
            Triggers =
            [
                new StateTrigger
                {
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.Create(TextElement.ForegroundProperty, Color.FromRgb(200, 0, 0))],
                },
            ],
            Transitions = [Transition.Create(TextElement.ForegroundProperty, STYLE_MS, Easing.Linear)],
        });

        var window = Show(text, sheet);

        text.IsEnabled = false;
        text.ResolveVisualStateInternal(snap: false);
        Advance(STYLE_MS / 2);
        Assert.AreEqual(100, text.Foreground.R, 3, "the value did not pass through the middle of the transition");

        Advance(STYLE_MS);
        window.Close();
    }

    [TestMethod]
    public void AThemeChangeResolvesTheThemeValuesAgain()
    {
        var text = new TextBlock { Text = "Hit" };
        var sheet = new StyleSheet();
        sheet.Define<TextBlock>(new Style(typeof(TextBlock))
        {
            Setters = [Setter.Create(TextElement.ForegroundProperty, static theme => theme.Palette.WindowText)],
        });

        var window = Show(text, sheet);
        var light = ThemeManager.GetDefaultTheme(ThemeVariant.Light);
        var dark = ThemeManager.GetDefaultTheme(ThemeVariant.Dark);
        Assert.AreNotEqual(light.Palette.WindowText, dark.Palette.WindowText);

        text.NotifyThemeChanged(light, dark);

        Assert.AreEqual(dark.Palette.WindowText, text.Foreground);
        window.Close();
    }

    [TestMethod]
    public void ReplacingTheStyleSheetRestyles()
    {
        var text = new TextBlock { Text = "Hit" };
        var first = new StyleSheet();
        first.Define<TextBlock>(new Style(typeof(TextBlock))
        {
            Setters = [Setter.Create(TextElement.ForegroundProperty, MARK)],
        });

        var window = Show(text, first);
        Assert.AreEqual(MARK, text.Foreground);

        var second = new StyleSheet();
        second.Define<TextBlock>(new Style(typeof(TextBlock))
        {
            Setters = [Setter.Create(TextElement.ForegroundProperty, OTHER)],
        });
        window.StyleSheet = second;
        window.PerformLayout();
        window.ForceStyleSnap();
        Assert.AreEqual(OTHER, text.Foreground, "the new sheet's rule did not apply");

        window.StyleSheet = new StyleSheet();
        window.PerformLayout();
        Assert.AreNotEqual(OTHER, text.Foreground, "the removed rule's value stayed");
        window.Close();
    }

    [TestMethod]
    public void AnElementAStyleNeverReachedKeepsNoStyleState()
    {
        var text = new TextBlock { Text = "Hit" };
        var window = Show(text, new StyleSheet());

        Assert.AreEqual(0, text.ObservedConditionPropertyCount);
        Assert.IsNull(text.StyleName);
        window.Close();
    }
}
