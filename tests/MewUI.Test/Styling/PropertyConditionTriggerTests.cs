using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Styling;

/// <summary>
/// <see cref="StateTrigger.Conditions"/> match the styled control's effective property values and re-apply the style
/// when those values change.
/// </summary>
[TestClass]
public sealed class PropertyConditionTriggerTests
{
    private static readonly MewProperty<double> ValueProperty =
        MewProperty<double>.Register<ConditionControl>(nameof(ConditionControl.Value), 0.0);

    private static readonly MewProperty<int> ModeProperty =
        MewProperty<int>.Register<ConditionControl>(nameof(ConditionControl.Mode), 0);

    private static readonly MewProperty<bool> FlagProperty =
        MewProperty<bool>.Register<ConditionControl>(nameof(ConditionControl.Flag), false);

    [TestMethod]
    public void Condition_AppliesWhileThePropertyEqualsTheValue()
    {
        var control = new ConditionControl();
        control.SetStyle(ConditionStyle(PropertyCondition.When(ModeProperty, 2)));
        Assert.AreEqual(0.0, control.Value);

        control.Mode = 2;
        control.ReconcileStyle();
        Assert.AreEqual(20.0, control.Value);

        control.Mode = 1;
        control.ReconcileStyle();
        Assert.AreEqual(0.0, control.Value);
    }

    [TestMethod]
    public void SetStyle_MatchesAValueAlreadyPresent()
    {
        var control = new ConditionControl { Mode = 2 };

        control.SetStyle(ConditionStyle(PropertyCondition.When(ModeProperty, 2)));

        Assert.AreEqual(20.0, control.Value);
    }

    [TestMethod]
    public void EveryCondition_MustHold()
    {
        var control = new ConditionControl { Mode = 2 };
        control.SetStyle(ConditionStyle(
            PropertyCondition.When(ModeProperty, 2),
            PropertyCondition.When(FlagProperty, true)));
        Assert.AreEqual(0.0, control.Value);

        control.Flag = true;
        control.ReconcileStyle();

        Assert.AreEqual(20.0, control.Value);
    }

    [TestMethod]
    public void Conditions_CombineWithStateFlags()
    {
        var control = new ConditionControl { Mode = 2 };
        control.SetStyle(new Style(typeof(ConditionControl))
        {
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Conditions = [PropertyCondition.When(ModeProperty, 2)],
                    Setters = [Setter.Create(ValueProperty, 20.0)],
                },
            ],
        });
        Assert.AreEqual(0.0, control.Value);

        control.SetPressedState(true);
        control.ReconcileStyle();
        Assert.AreEqual(20.0, control.Value);

        control.Mode = 0;
        control.ReconcileStyle();
        Assert.AreEqual(0.0, control.Value);
    }

    [TestMethod]
    public void InheritedCondition_FollowsTheAncestor()
    {
        var control = new ConditionControl();
        var parent = new Border { Child = control };
        control.SetStyle(ConditionStyle(PropertyCondition.When(TextElement.FontSizeProperty, 20.0)));
        Assert.AreEqual(0.0, control.Value);

        parent.FontSize = 20;
        control.ReconcileStyle();

        Assert.AreEqual(20.0, control.Value);
    }

    [TestMethod]
    public void ReplacingTheStyle_StopsObservingItsConditions()
    {
        var control = new ConditionControl();
        control.SetStyle(ConditionStyle(PropertyCondition.When(ModeProperty, 2)));
        Assert.AreEqual(1, control.ObservedConditionPropertyCount);

        control.SetStyle(new Style(typeof(ConditionControl)) { Setters = [Setter.Create(ValueProperty, 5.0)] });
        Assert.AreEqual(0, control.ObservedConditionPropertyCount);

        control.Mode = 2;
        control.ReconcileStyle();
        Assert.AreEqual(5.0, control.Value);
    }

    [TestMethod]
    public void ASetterOfTheStyle_MaySetAConditionProperty()
    {
        var style = new Style(typeof(ConditionControl))
        {
            Setters = [Setter.Create(ModeProperty, 1)],
            Triggers =
            [
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(ModeProperty, 1)],
                    Setters = [Setter.Create(ValueProperty, 20.0)],
                },
            ],
        };

        var control = new ConditionControl();
        control.SetStyle(style);
        control.ReconcileStyle();

        Assert.AreEqual(1, control.Mode);
        Assert.AreEqual(20.0, control.Value);
    }

    [TestMethod]
    public void ASeparatorStyleBasedOnTheDefault_MaySetTheOrientation()
    {
        var separator = new Separator();
        var window = HeadlessWindow.Create();
        window.StyleSheet = new StyleSheet().With<Separator>(Style.DeriveFromDefault<Separator>(
            setters: [Setter.Create(Separator.OrientationProperty, Orientation.Vertical)]));
        window.Content = separator;
        window.PerformLayout();

        Assert.AreEqual(Orientation.Vertical, separator.Orientation);
        Assert.IsTrue(double.IsNaN(separator.Width));
        Assert.IsFalse(double.IsNaN(separator.Height));
    }

    [TestMethod]
    public void Freeze_RejectsATriggerThatSetsAConditionProperty()
    {
        var style = new Style(typeof(ConditionControl))
        {
            Triggers =
            [
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(ModeProperty, 0)],
                    Setters = [Setter.Create(ModeProperty, 1)],
                },
            ],
        };

        Assert.ThrowsExactly<InvalidOperationException>(() => new ConditionControl().SetStyle(style));
    }

    [TestMethod]
    public void Freeze_RejectsATriggerInTheBasedOnChainThatSetsAConditionProperty()
    {
        var baseStyle = new Style(typeof(ConditionControl))
        {
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters = [Setter.Create(ModeProperty, 2)],
                },
            ],
        };
        var style = new Style(typeof(ConditionControl))
        {
            BasedOn = baseStyle,
            Triggers =
            [
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(ModeProperty, 2)],
                    Setters = [Setter.Create(ValueProperty, 20.0)],
                },
            ],
        };

        Assert.ThrowsExactly<InvalidOperationException>(() => new ConditionControl().SetStyle(style));
    }

    [TestMethod]
    public void Freeze_RejectsAConditionOnAnotherTypesProperty()
    {
        var style = new Style(typeof(ConditionControl))
        {
            Triggers =
            [
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(Slider.ValueProperty, 1.0)],
                    Setters = [Setter.Create(ValueProperty, 20.0)],
                },
            ],
        };

        Assert.ThrowsExactly<InvalidOperationException>(() => new ConditionControl().SetStyle(style));
    }

    [TestMethod]
    public void TemplateSetter_SwapsTheTemplateWithTheCondition()
    {
        var horizontal = new DelegateControlTemplate<ConditionControl>(static (_, _) => new StackPanel());
        var vertical = new DelegateControlTemplate<ConditionControl>(static (_, _) => new DockPanel());
        var control = new ConditionControl();
        control.SetStyle(new Style(typeof(ConditionControl))
        {
            Setters = [Setter.Create(Control.TemplateProperty, (ControlTemplate?)horizontal)],
            Triggers =
            [
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(ModeProperty, 1)],
                    Setters = [Setter.Create(Control.TemplateProperty, (ControlTemplate?)vertical)],
                },
            ],
        });
        Assert.AreSame(horizontal, control.Template);

        control.Mode = 1;
        control.ReconcileStyle();
        Assert.AreSame(vertical, control.Template);

        control.Mode = 0;
        control.ReconcileStyle();
        Assert.AreSame(horizontal, control.Template);
    }

    private static Style ConditionStyle(params PropertyCondition[] conditions)
        => new(typeof(ConditionControl))
        {
            Triggers =
            [
                new StateTrigger
                {
                    Conditions = conditions,
                    Setters = [Setter.Create(ValueProperty, 20.0)],
                },
            ],
        };

    private sealed class ConditionControl : Control
    {
        public double Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public int Mode
        {
            get => GetValue(ModeProperty);
            set => SetValue(ModeProperty, value);
        }

        public bool Flag
        {
            get => GetValue(FlagProperty);
            set => SetValue(FlagProperty, value);
        }

        public void SetPressedState(bool value) => SetPressed(value);

        public void ReconcileStyle() => ResolveVisualStateInternal(snap: true);
    }
}
