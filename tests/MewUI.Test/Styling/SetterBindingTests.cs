using System.Diagnostics;

using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Styling;

/// <summary>
/// <see cref="Setter.Bind{T}(MewProperty{T}, MewProperty{T})"/> and
/// <see cref="Setter.BindTarget{T}(string, MewProperty{T}, MewProperty{T})"/> keep a property at the value of another
/// property of the styled control, with the rank any other setter has.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SetterBindingTests
{
    private const string PART = "Part";
    private const string PART_STYLE = "setter-binding-part";
    private const int TRANSITION_MS = 400;

    private class Probe : Control
    {
        public static readonly MewProperty<double> FirstProperty =
            MewProperty<double>.Register<Probe>(nameof(First), 1.0, MewPropertyOptions.None, static (self, _, value) => self.Report(nameof(First), value));

        public static readonly MewProperty<double> SecondProperty =
            MewProperty<double>.Register<Probe>(nameof(Second), 2.0, MewPropertyOptions.None, static (self, _, value) => self.Report(nameof(Second), value));

        public static readonly MewProperty<double> ThirdProperty =
            MewProperty<double>.Register<Probe>(nameof(Third), 3.0, MewPropertyOptions.None, static (self, _, value) => self.Report(nameof(Third), value));

        public static readonly MewProperty<string?> TextProperty =
            MewProperty<string?>.Register<Probe>(nameof(Text), "none", MewPropertyOptions.None);

        public double First { get => GetValue(FirstProperty); set => SetValue(FirstProperty, value); }

        public double Second { get => GetValue(SecondProperty); set => SetValue(SecondProperty, value); }

        public double Third { get => GetValue(ThirdProperty); set => SetValue(ThirdProperty, value); }

        public string? Text => GetValue(TextProperty);

        public List<string> Changes { get; } = new();

        public Action<string, double>? Changed;

        public Border? Part { get; private set; }

        public void SetPressedState(bool value, bool snap = true)
        {
            SetPressed(value);
            ResolveVisualStateInternal(snap);
        }

        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            Part = GetTemplateChild<Border>(PART);
        }

        private void Report(string property, double value)
        {
            Changes.Add($"{property}={value}");
            Changed?.Invoke(property, value);
        }
    }

    private sealed class RegisteredProbe : Probe
    {
        private static readonly bool _registered = DefaultStyles.Register<RegisteredProbe>(static () => new Style(typeof(RegisteredProbe))
        {
            Setters = [Setter.Bind(SecondProperty, FirstProperty, static value => value + 1)],
        });

        public static bool Registered => _registered;
    }

    private static Style ProbeStyle(params SetterBase[] setters) => new(typeof(Probe)) { Setters = setters };

    private static StateTrigger WhenPressed(params SetterBase[] setters) => new() { Match = VisualStateFlags.Pressed, Setters = setters };

    private static SetterBase PartTemplate(Action<Border>? configure = null)
        => Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<Probe>((_, context) =>
        {
            var part = new Border();
            configure?.Invoke(part);
            context.Register(PART, part);
            return part;
        }));

    private static Window Show(Element content, StyleSheet? sheet = null)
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

    private static Window Show(Element content, Style style, params (string Name, Func<Style> Build)[] named)
    {
        var sheet = new StyleSheet();
        sheet.Define<Probe>(style);
        foreach (var (name, build) in named)
        {
            sheet.Define(name, build);
        }

        return Show(content, sheet);
    }

    private static long StartAnimations()
    {
        long start = Stopwatch.GetTimestamp();
        AnimationManager.Instance.UpdateAt(start);
        return start;
    }

    private static void AdvanceAnimations(long start, double milliseconds)
        => AnimationManager.Instance.UpdateAt(start + (long)(milliseconds * Stopwatch.Frequency / 1000));

    [TestMethod]
    public void TheValueFollowsTheSource()
    {
        var probe = new Probe();
        probe.SetStyle(ProbeStyle(
            Setter.Bind(Probe.SecondProperty, Probe.FirstProperty),
            Setter.Bind(Probe.TextProperty, Probe.FirstProperty, static value => value > 5 ? null : $"{value:0}")));
        Assert.AreEqual("1 1", $"{probe.Second} {probe.Text}");

        probe.First = 4;
        Assert.AreEqual("4 4", $"{probe.Second} {probe.Text}");

        probe.First = 6;
        Assert.IsNull(probe.Text, "null is a value like any other");
    }

    [TestMethod]
    public void OneStyle_KeepsItsControlsApart()
    {
        var style = ProbeStyle(Setter.Bind(Probe.SecondProperty, Probe.FirstProperty));
        var one = new Probe { First = 10 };
        var other = new Probe { First = 20 };
        one.SetStyle(style);
        other.SetStyle(style);

        one.First = 11;

        Assert.AreEqual("11 20", $"{one.Second} {other.Second}");
    }

    [TestMethod]
    public void AnInheritedSource_FollowsTheAncestor()
    {
        var probe = new Probe();
        var parent = new Border { Child = probe, FontSize = 20 };
        probe.SetStyle(ProbeStyle(Setter.Bind(Probe.FirstProperty, TextElement.FontSizeProperty, static size => size * 2)));
        Assert.AreEqual(40.0, probe.First);

        parent.FontSize = 30;

        Assert.AreEqual(60.0, probe.First);
    }

    [TestMethod]
    public void SettersThatReadEachOtherInARow_ChangeEachPropertyOnce()
    {
        var probe = new Probe();
        probe.SetStyle(new Style(typeof(Probe))
        {
            Setters =
            [
                Setter.Bind(Probe.ThirdProperty, Probe.SecondProperty, static value => value + 1),
                Setter.Bind(Probe.SecondProperty, Probe.FirstProperty, static value => value + 1),
                Setter.Create(Probe.FirstProperty, 10.0),
            ],
            Triggers = [WhenPressed(Setter.Create(Probe.FirstProperty, 50.0))],
        });
        Assert.AreEqual("First=10,Second=11,Third=12", string.Join(',', probe.Changes));

        probe.Changes.Clear();
        probe.SetPressedState(true);
        Assert.AreEqual("First=50,Second=51,Third=52", string.Join(',', probe.Changes));

        probe.Changes.Clear();
        probe.First = 7;
        CollectionAssert.AreEquivalent(new[] { "First=7", "Second=8", "Third=9" }, probe.Changes);
    }

    [TestMethod]
    public void ATriggersSetter_AppliesWhileItMatches()
    {
        var probe = new Probe();
        probe.SetStyle(new Style(typeof(Probe))
        {
            Setters = [Setter.Create(Probe.SecondProperty, 5.0)],
            Triggers = [WhenPressed(Setter.Bind(Probe.SecondProperty, Probe.FirstProperty))],
        });
        probe.First = 30;
        Assert.AreEqual(5.0, probe.Second);

        probe.SetPressedState(true);
        Assert.AreEqual(30.0, probe.Second);
        probe.First = 31;
        Assert.AreEqual(31.0, probe.Second);

        probe.SetPressedState(false);
        probe.First = 32;
        Assert.AreEqual(5.0, probe.Second);
    }

    [TestMethod]
    public void ALocalValueWins_AndTheSettersValueIsCurrentWhenItGoes()
    {
        var probe = new Probe();
        probe.SetStyle(ProbeStyle(Setter.Bind(Probe.SecondProperty, Probe.FirstProperty)));
        probe.Second = 100;

        probe.First = 8;
        Assert.AreEqual(100.0, probe.Second);

        probe.PropertyStore.ClearLocalValue(Probe.SecondProperty);
        Assert.AreEqual(8.0, probe.Second);
    }

    [TestMethod]
    public void ADerivedStyle_ReplacesOrUnsetsTheSetter()
    {
        var baseStyle = ProbeStyle(Setter.Bind(Probe.SecondProperty, Probe.FirstProperty), Setter.Bind(Probe.ThirdProperty, Probe.FirstProperty));
        var probe = new Probe();
        probe.SetStyle(new Style(typeof(Probe))
        {
            BasedOn = baseStyle,
            Setters =
            [
                Setter.Create(Probe.SecondProperty, 5.0),
                Setter.Unset(Probe.ThirdProperty),
                // The base style read the other way round, which its replaced setter no longer does.
                Setter.Bind(Probe.FirstProperty, Probe.SecondProperty),
            ],
        });
        Assert.AreEqual("5 5 3", $"{probe.First} {probe.Second} {probe.Third}");

        probe.First = 9;
        Assert.AreEqual("9 5 3", $"{probe.First} {probe.Second} {probe.Third}");
    }

    [TestMethod]
    public void ReplacingTheStyle_StopsObservingTheSource()
    {
        var probe = new Probe();
        probe.SetStyle(ProbeStyle(Setter.Bind(Probe.SecondProperty, Probe.FirstProperty)));
        Assert.AreEqual(1, probe.ObservedSourcePropertyCount);

        probe.SetStyle(ProbeStyle(Setter.Create(Probe.SecondProperty, 5.0)));
        probe.First = 9;

        Assert.AreEqual("0 5", $"{probe.ObservedSourcePropertyCount} {probe.Second}");
    }

    [TestMethod]
    public void AHandlerThatChangesTheSourceWhileTheStyleIsApplied_IsFollowed()
    {
        var probe = new Probe();
        probe.Changed = (property, value) =>
        {
            if (property == nameof(Probe.Third) && value == 30)
            {
                probe.First = 70;
            }
        };

        probe.SetStyle(ProbeStyle(
            Setter.Bind(Probe.SecondProperty, Probe.FirstProperty),
            Setter.Bind(Probe.ThirdProperty, Probe.SecondProperty, static _ => 30.0)));

        Assert.AreEqual(70.0, probe.Second);
    }

    [TestMethod]
    public void AFailingConversion_ReachesTheCallerAndTheNextChangeIsFollowed()
    {
        var probe = new Probe();
        probe.SetStyle(ProbeStyle(Setter.Bind(
            Probe.SecondProperty,
            Probe.FirstProperty,
            static value => value < 0 ? throw new NotSupportedException() : value)));

        Assert.ThrowsExactly<NotSupportedException>(() => probe.First = -1);
        probe.First = 6;

        Assert.AreEqual(6.0, probe.Second);
    }

    [TestMethod]
    public void Freeze_RejectsSettersThatReadEachOtherInACircle()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Setter.Bind(Probe.FirstProperty, Probe.FirstProperty));

        var styles = new[]
        {
            ProbeStyle(
                Setter.Bind(Probe.FirstProperty, Probe.ThirdProperty),
                Setter.Bind(Probe.SecondProperty, Probe.FirstProperty),
                Setter.Bind(Probe.ThirdProperty, Probe.SecondProperty)),
            new Style(typeof(Probe))
            {
                BasedOn = ProbeStyle(Setter.Bind(Probe.SecondProperty, Probe.FirstProperty)),
                Triggers = [WhenPressed(Setter.Bind(Probe.FirstProperty, Probe.SecondProperty))],
            },
        };

        foreach (var style in styles)
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => new Probe().SetStyle(style));
        }
    }

    [TestMethod]
    public void Freeze_RejectsASourceTheControlDoesNotHave()
    {
        var own = ProbeStyle(Setter.Bind(Probe.FirstProperty, RangeBase.ValueProperty));
        var part = ProbeStyle(Setter.BindTarget(PART, FrameworkElement.MinWidthProperty, RangeBase.ValueProperty));

        Assert.ThrowsExactly<InvalidOperationException>(() => new Probe().SetStyle(own));
        Assert.ThrowsExactly<InvalidOperationException>(() => new Probe().SetStyle(part));
    }

    [TestMethod]
    public void Freeze_RejectsATriggerThatChangesItsConditionThroughASetter()
    {
        var style = new Style(typeof(Probe))
        {
            Setters = [Setter.Bind(Probe.SecondProperty, Probe.FirstProperty)],
            Triggers =
            [
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(Probe.SecondProperty, 1.0)],
                    Setters = [Setter.Create(Probe.FirstProperty, 2.0)],
                },
            ],
        };

        Assert.ThrowsExactly<InvalidOperationException>(() => new Probe().SetStyle(style));
    }

    [TestMethod]
    public void ACircleBetweenTheDefaultAndTheApplicationStyle_ComesToAnEnd()
    {
        Assert.IsTrue(RegisteredProbe.Registered);
        var probe = new RegisteredProbe();
        probe.Changed = (_, _) => Assert.IsLessThan(50, probe.Changes.Count);

        probe.SetStyle(new Style(typeof(RegisteredProbe))
        {
            Setters = [Setter.Bind(Probe.FirstProperty, Probe.SecondProperty, static value => value + 1)],
        });
        probe.Changes.Clear();
        probe.First = 100;

        Assert.AreEqual("100 101", $"{probe.First} {probe.Second}", "a local value opens the circle");
    }

    [TestMethod]
    public void TheApplicationStyle_ReplacesTheDefaultStylesSetter()
    {
        var probe = new RegisteredProbe();
        probe.SetStyle(null);
        probe.First = 10;
        Assert.AreEqual(11.0, probe.Second);

        probe.SetStyle(new Style(typeof(RegisteredProbe)) { Setters = [Setter.Create(Probe.SecondProperty, 5.0)] });
        probe.First = 20;

        Assert.AreEqual(5.0, probe.Second);
    }

    [TestMethod]
    public void AnAnimatedSource_IsFollowedStepByStep()
    {
        var probe = new Probe();
        var window = Show(probe, new Style(typeof(Probe))
        {
            Setters =
            [
                Setter.Create(Probe.FirstProperty, 0.0),
                Setter.Bind(Probe.SecondProperty, Probe.FirstProperty, static value => value * 2),
            ],
            Triggers = [WhenPressed(Setter.Create(Probe.FirstProperty, 100.0))],
            Transitions = [Transition.Create(Probe.FirstProperty, TRANSITION_MS, Easing.Linear)],
        });

        probe.SetPressedState(true, snap: false);
        long start = StartAnimations();
        Assert.AreEqual(0.0, probe.Second);

        AdvanceAnimations(start, TRANSITION_MS / 2);
        Assert.AreEqual(50, probe.First, 3);
        Assert.AreEqual(probe.First * 2, probe.Second);

        AdvanceAnimations(start, TRANSITION_MS * 2);
        Assert.AreEqual("100 200", $"{probe.First} {probe.Second}");
        window.Close();
    }

    [TestMethod]
    public void AnAnimatedSource_StartsTheTargetsOwnTransitionOnce()
    {
        var probe = new Probe();
        var window = Show(probe, new Style(typeof(Probe))
        {
            Setters =
            [
                Setter.Create(Probe.FirstProperty, 0.0),
                Setter.Bind(Probe.SecondProperty, Probe.FirstProperty),
            ],
            Triggers = [WhenPressed(Setter.Create(Probe.FirstProperty, 100.0))],
            Transitions =
            [
                Transition.Create(Probe.FirstProperty, TRANSITION_MS, Easing.Linear),
                Transition.Create(Probe.SecondProperty, TRANSITION_MS / 2, Easing.Linear),
            ],
        });

        probe.SetPressedState(true, snap: false);
        long start = StartAnimations();
        AdvanceAnimations(start, TRANSITION_MS / 4);
        Assert.AreEqual(50, probe.Second, 3, "half of its own transition");

        AdvanceAnimations(start, TRANSITION_MS * 0.6);
        Assert.AreEqual(100.0, probe.Second);
        Assert.AreEqual(60, probe.First, 3, "the source is still on its way");

        AdvanceAnimations(start, TRANSITION_MS * 2);
        window.Close();
    }

    [TestMethod]
    public void AnAncestorsAnimation_StartsTheTargetsOwnTransitionOnce()
    {
        var probe = new Probe();
        var parent = new Border
        {
            Child = probe,
            FontSize = 10,
            Transitions = [Transition.Create(TextElement.FontSizeProperty, TRANSITION_MS, Easing.Linear)],
        };
        var window = Show(parent, new Style(typeof(Probe))
        {
            Setters = [Setter.Bind(Probe.FirstProperty, TextElement.FontSizeProperty)],
            Transitions = [Transition.Create(Probe.FirstProperty, TRANSITION_MS / 2, Easing.Linear)],
        });
        Assert.AreEqual(10.0, probe.First);

        parent.FontSize = 20;
        long start = StartAnimations();
        AdvanceAnimations(start, TRANSITION_MS / 4);
        Assert.AreEqual(15, probe.First, 0.5);

        AdvanceAnimations(start, TRANSITION_MS * 0.6);
        Assert.AreEqual(20.0, probe.First);

        AdvanceAnimations(start, TRANSITION_MS * 2);
        window.Close();
    }

    [TestMethod]
    public void ANamedElement_FollowsTheControl()
    {
        var probe = new Probe();
        var window = Show(probe, new Style(typeof(Probe))
        {
            Setters =
            [
                PartTemplate(),
                Setter.BindTarget(PART, FrameworkElement.MinWidthProperty, Probe.FirstProperty),
                Setter.BindTarget(PART, Control.BackgroundProperty, TextElement.ForegroundProperty, static color => color.WithAlpha(128)),
            ],
            Triggers = [WhenPressed(Setter.BindTarget(PART, FrameworkElement.MinWidthProperty, Probe.SecondProperty))],
        });
        Assert.AreEqual(1.0, probe.Part!.MinWidth);

        probe.First = 40;
        probe.Foreground = Color.FromRgb(10, 20, 30);
        Assert.AreEqual(40.0, probe.Part.MinWidth);
        Assert.AreEqual(Color.FromRgb(10, 20, 30).WithAlpha(128), probe.Part.Background);

        probe.SetPressedState(true);
        Assert.AreEqual(2.0, probe.Part.MinWidth);
        probe.SetPressedState(false);
        Assert.AreEqual(40.0, probe.Part.MinWidth);
        window.Close();
    }

    [TestMethod]
    public void ARebuiltTemplate_TakesTheCurrentValue()
    {
        var probe = new Probe();
        var window = Show(probe, ProbeStyle(
            PartTemplate(),
            Setter.BindTarget(PART, FrameworkElement.MinWidthProperty, Probe.FirstProperty)));
        var first = probe.Part;

        probe.First = 25;
        probe.Template = (ControlTemplate?)PartTemplate().Value;
        window.PerformLayout();
        Assert.AreNotSame(first, probe.Part);
        Assert.AreEqual(25.0, probe.Part!.MinWidth);

        probe.First = 35;
        Assert.AreEqual(35.0, probe.Part.MinWidth);
        window.Close();
    }

    [TestMethod]
    public void ANamedElementWithATransition_AnimatesToWhereTheSourceEnds()
    {
        var probe = new Probe();
        var window = Show(
            probe,
            new Style(typeof(Probe))
            {
                Setters =
                [
                    PartTemplate(static part => part.StyleName = PART_STYLE),
                    Setter.Create(Probe.FirstProperty, 0.0),
                    Setter.BindTarget(PART, FrameworkElement.MinWidthProperty, Probe.FirstProperty),
                ],
                Triggers = [WhenPressed(Setter.Create(Probe.FirstProperty, 100.0))],
                Transitions = [Transition.Create(Probe.FirstProperty, TRANSITION_MS, Easing.Linear)],
            },
            (PART_STYLE, static () => new Style(typeof(Border))
            {
                Transitions = [Transition.Create(FrameworkElement.MinWidthProperty, TRANSITION_MS / 2, Easing.Linear)],
            }));

        probe.SetPressedState(true, snap: false);
        long start = StartAnimations();
        AdvanceAnimations(start, TRANSITION_MS / 4);
        Assert.AreEqual(50, probe.Part!.MinWidth, 3);

        AdvanceAnimations(start, TRANSITION_MS * 0.6);
        Assert.AreEqual(100.0, probe.Part.MinWidth);

        AdvanceAnimations(start, TRANSITION_MS * 2);
        window.Close();
    }

    [TestMethod]
    public void AnElementTriggersSetter_FollowsTheSourceWhileItMatches()
    {
        var border = new Border { MinHeight = 10 };
        border.Triggers =
        [
            ElementTrigger.When(
                UIElement.IsEnabledProperty,
                false,
                Setter.Bind(FrameworkElement.MaxWidthProperty, FrameworkElement.MinWidthProperty, static width => width + 1),
                Setter.Bind(FrameworkElement.MinWidthProperty, FrameworkElement.MinHeightProperty)),
        ];
        Assert.AreEqual(0.0, border.MinWidth);

        border.IsEnabled = false;
        Assert.AreEqual("10 11", $"{border.MinWidth} {border.MaxWidth}");

        border.MinHeight = 20;
        Assert.AreEqual("20 21", $"{border.MinWidth} {border.MaxWidth}");

        border.IsEnabled = true;
        border.MinHeight = 30;
        Assert.AreEqual(0.0, border.MinWidth);
        Assert.IsTrue(double.IsPositiveInfinity(border.MaxWidth));
    }

    [TestMethod]
    public void ElementTriggers_RejectSettersThatReadEachOther()
    {
        var border = new Border();

        Assert.ThrowsExactly<ArgumentException>(() => border.Triggers =
        [
            ElementTrigger.When(UIElement.IsEnabledProperty, false, Setter.Bind(FrameworkElement.MinWidthProperty, FrameworkElement.MinHeightProperty)),
            ElementTrigger.When(UIElement.IsVisibleProperty, false, Setter.Bind(FrameworkElement.MinHeightProperty, FrameworkElement.MinWidthProperty)),
        ]);
    }

    [TestMethod]
    public void TheCascadeTrace_NamesTheSource()
    {
        var probe = new Probe { First = 12 };
        probe.SetStyle(ProbeStyle(Setter.Bind(Probe.SecondProperty, Probe.FirstProperty)));

        var trace = probe.GetStyleCascadeTrace(Probe.SecondProperty);

        Assert.AreSame(Probe.FirstProperty, trace.FinalEntry!.Value.SourceProperty);
        Assert.AreEqual(12.0, trace.FinalEntry.Value.ResolvedValue);
        Assert.AreEqual(12.0, trace.StyleValue);
    }
}
