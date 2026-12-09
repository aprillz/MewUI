using System.Diagnostics;

using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Diagnostics;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Styling;

/// <summary>
/// A style setter that names an element of the control's template writes to that element while the
/// control's state matches, above the element's style and a template binding and below a value set on it.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class TargetNameSetterTests
{
    private const string MARK = "Mark";
    private const string OTHER_MARK = "OtherMark";
    private const string MARK_STYLE = "target-name-mark";
    private const int STYLE_MS = 400;

    private static readonly Color REST = Color.FromRgb(10, 20, 30);
    private static readonly Color DISABLED = Color.FromRgb(200, 10, 30);
    private static readonly Color USER = Color.FromRgb(10, 200, 30);
    private static readonly Color OWNER = Color.FromRgb(90, 90, 200);

    private sealed class Probe : Control
    {
        public Border? Mark { get; private set; }

        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            Mark = GetTemplateChild<Border>(MARK);
        }

        protected override void OnTemplateDetached()
        {
            base.OnTemplateDetached();
            Mark = null;
        }
    }

    private static DelegateControlTemplate<Probe> MarkTemplate(string name = MARK, Action<Border, ControlTemplateContext>? configure = null)
        => new((owner, context) =>
        {
            var mark = new Border();
            context.Register(name, mark);
            configure?.Invoke(mark, context);
            return mark;
        });

    private static Style ProbeStyle(ControlTemplate template, params SetterBase[] setters)
        => new(typeof(Probe))
        {
            Setters =
            [
                Setter.Create(Control.TemplateProperty, (ControlTemplate?)template),
                Setter.ForTarget(MARK, Border.BackgroundProperty, REST),
                .. setters,
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.ForTarget(MARK, Border.BackgroundProperty, DISABLED)],
                },
            ],
        };

    private static Window Show(Element content, StyleSheet sheet)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var window = HeadlessWindow.Create(300, 200);
        window.StyleSheet = sheet;
        window.Content = content;
        window.PerformLayout();
        return window;
    }

    private static StyleSheet Sheet(Style style)
    {
        var sheet = new StyleSheet();
        sheet.Define<Probe>(style);
        return sheet;
    }

    [TestMethod]
    public void TheNamedElementTakesTheValueWhenTheTemplateIsBuilt()
    {
        var probe = new Probe();
        var window = Show(probe, Sheet(ProbeStyle(MarkTemplate())));

        Assert.AreEqual(REST, probe.Mark!.Background);
        window.Close();
    }

    [TestMethod]
    public void TheValueFollowsTheOwnersState()
    {
        var probe = new Probe();
        var window = Show(probe, Sheet(ProbeStyle(MarkTemplate())));

        probe.IsEnabled = false;
        probe.ResolveVisualStateInternal(snap: true);
        Assert.AreEqual(DISABLED, probe.Mark!.Background, "the trigger's setter did not reach the named element");

        probe.IsEnabled = true;
        probe.ResolveVisualStateInternal(snap: true);
        Assert.AreEqual(REST, probe.Mark.Background, "the trigger's setter did not release");
        window.Close();
    }

    [TestMethod]
    public void TheValueOverridesATemplateBindingAndReturnsToIt()
    {
        var template = MarkTemplate(configure: static (mark, context) => context.Bind(mark, Control.BackgroundProperty));
        var style = new Style(typeof(Probe))
        {
            Setters =
            [
                Setter.Create(Control.TemplateProperty, (ControlTemplate?)template),
                Setter.Create(Control.BackgroundProperty, OWNER),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.ForTarget(MARK, Border.BackgroundProperty, DISABLED)],
                },
            ],
        };
        var probe = new Probe();
        var window = Show(probe, Sheet(style));
        Assert.AreEqual(OWNER, probe.Mark!.Background);

        probe.IsEnabled = false;
        probe.ResolveVisualStateInternal(snap: true);
        Assert.AreEqual(DISABLED, probe.Mark.Background, "the setter did not override the template binding");

        probe.IsEnabled = true;
        probe.ResolveVisualStateInternal(snap: true);
        Assert.AreEqual(OWNER, probe.Mark.Background, "the bound value did not come back");
        window.Close();
    }

    [TestMethod]
    public void AValueSetOnTheElementWins()
    {
        var template = MarkTemplate(configure: static (mark, context) => mark.Background = USER);
        var probe = new Probe();
        var window = Show(probe, Sheet(ProbeStyle(template)));

        Assert.AreEqual(USER, probe.Mark!.Background);
        window.Close();
    }

    [TestMethod]
    public void TheValueOverridesTheElementsOwnStyle()
    {
        var template = MarkTemplate(configure: static (mark, context) => mark.StyleName = MARK_STYLE);
        var sheet = Sheet(ProbeStyle(template));
        sheet.Define(MARK_STYLE, static () => new Style(typeof(Border))
        {
            Setters = [Setter.Create(Border.BackgroundProperty, USER)],
        });
        var probe = new Probe();
        var window = Show(probe, sheet);

        Assert.AreEqual(REST, probe.Mark!.Background);
        window.Close();
    }

    [TestMethod]
    public void AStyleOfTheApplicationOverridesTheDefaultOnesSetter()
    {
        var derived = new Style(typeof(Probe))
        {
            BasedOn = ProbeStyle(MarkTemplate()),
            Setters = [Setter.ForTarget(MARK, Border.BackgroundProperty, USER)],
        };
        var probe = new Probe();
        var window = Show(probe, Sheet(derived));

        Assert.AreEqual(USER, probe.Mark!.Background);
        window.Close();
    }

    [TestMethod]
    public void ARebuiltTemplateTakesTheValuesAgain()
    {
        var probe = new Probe();
        var window = Show(probe, Sheet(ProbeStyle(MarkTemplate())));
        var first = probe.Mark!;

        probe.Template = MarkTemplate();
        window.PerformLayout();

        Assert.AreNotSame(first, probe.Mark);
        Assert.AreEqual(REST, probe.Mark!.Background);
        window.Close();
    }

    [TestMethod]
    public void ANameTheTemplateDoesNotRegisterIsSkippedAndReported()
    {
        var probe = new Probe();
        var window = Show(probe, Sheet(ProbeStyle(MarkTemplate(OTHER_MARK))));

        Assert.IsNull(probe.Mark);
        CollectionAssert.AreEqual(new[] { MARK }, probe.GetUnresolvedStyleTargetNames().ToArray());
        StringAssert.Contains(DebugPropertyPanel.DescribeUnresolvedStyleTargets(probe), MARK);
        window.Close();
    }

    [TestMethod]
    public void AResolvedNameIsNotReported()
    {
        var probe = new Probe();
        var window = Show(probe, Sheet(ProbeStyle(MarkTemplate())));

        Assert.IsEmpty(probe.GetUnresolvedStyleTargetNames());
        Assert.AreEqual(string.Empty, DebugPropertyPanel.DescribeUnresolvedStyleTargets(probe));
        window.Close();
    }

    [TestMethod]
    public void APropertyTheElementDoesNotHaveFails()
    {
        var style = ProbeStyle(MarkTemplate(), Setter.ForTarget(MARK, RangeBase.ValueProperty, 3.0));
        var probe = new Probe();

        Assert.ThrowsExactly<InvalidOperationException>(() => Show(probe, Sheet(style)));
    }

    [TestMethod]
    public void TheElementsOwnTransitionAnimatesTheChange()
    {
        var template = MarkTemplate(configure: static (mark, context) => mark.StyleName = MARK_STYLE);
        var style = new Style(typeof(Probe))
        {
            Setters =
            [
                Setter.Create(Control.TemplateProperty, (ControlTemplate?)template),
                Setter.ForTarget(MARK, Border.BackgroundProperty, Color.FromRgb(0, 0, 0)),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.ForTarget(MARK, Border.BackgroundProperty, Color.FromRgb(200, 0, 0))],
                },
            ],
        };
        var sheet = Sheet(style);
        sheet.Define(MARK_STYLE, static () => new Style(typeof(Border))
        {
            Transitions = [Transition.Create(Border.BackgroundProperty, STYLE_MS, Easing.Linear)],
        });
        var probe = new Probe();
        var window = Show(probe, sheet);

        probe.IsEnabled = false;
        probe.ResolveVisualStateInternal(snap: false);
        long start = Stopwatch.GetTimestamp();
        AnimationManager.Instance.UpdateAt(start);
        AnimationManager.Instance.UpdateAt(start + (STYLE_MS / 2 * Stopwatch.Frequency / 1000));

        Assert.AreEqual(100, probe.Mark!.Background.R, 3, "the value did not pass through the middle of the transition");

        AnimationManager.Instance.UpdateAt(start + (STYLE_MS * 2 * Stopwatch.Frequency / 1000));
        window.Close();
    }

    [TestMethod]
    public void AnElementTriggerRejectsATargetName()
    {
        var border = new Border();

        Assert.ThrowsExactly<ArgumentException>(() => border.Triggers =
        [
            ElementTrigger.When(UIElement.IsEnabledProperty, false, Setter.ForTarget(MARK, Border.BackgroundProperty, REST)),
        ]);
    }
}
