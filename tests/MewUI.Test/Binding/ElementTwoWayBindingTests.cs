using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Test.Binding;

[TestClass]
public sealed class ElementTwoWayBindingTests
{
    private const string DIRECT = "direct";
    private const string CONVERTED = "converted";
    private const string PATH = "path";

    // The three ways to bind to a property of another object; all of them write back the same way.
    private static void BindTwoWay(string kind, Probe target, Probe source)
    {
        switch (kind)
        {
            case DIRECT:
                target.SetBinding(Probe.InputProperty, source, Probe.InputProperty);
                break;
            case CONVERTED:
                target.SetBinding(
                    Probe.InputProperty,
                    source,
                    Probe.InputProperty,
                    static value => value,
                    static value => value);
                break;
            default:
                target.SetBinding(
                    Probe.InputProperty,
                    source,
                    BindingPath.From<Probe>().Then(Probe.InputProperty));
                break;
        }
    }

    [TestMethod]
    public void ATargetThatTakesInput_IsTwoWayByDefault()
    {
        var source = new Probe { Input = 1 };
        var target = new Probe();
        target.Bind(Probe.InputProperty, source, Probe.InputProperty);
        Assert.AreEqual(1, target.Input, "the source supplies the first value");

        target.Commit(Probe.InputProperty, 2);
        Assert.AreEqual(2, source.Input);

        source.Input = 3;
        Assert.AreEqual(3, target.Input);
        Assert.IsTrue(target.HasPropertyBinding(Probe.InputProperty.Id));
    }

    [TestMethod]
    public void TheMode_OverridesWhatTheTargetDecides()
    {
        var source = new Probe { Input = 1, Display = 1 };
        var target = new Probe();
        target.Bind(Probe.InputProperty, source, Probe.InputProperty, BindingMode.OneWay);
        target.Bind(Probe.DisplayProperty, source, Probe.DisplayProperty, BindingMode.TwoWay);

        target.Commit(Probe.InputProperty, 2);
        target.Commit(Probe.DisplayProperty, 2);

        Assert.AreEqual(1, source.Input);
        Assert.AreEqual(2, source.Display);

        target.Bind(Probe.DisplayProperty, source, Probe.DisplayProperty);
        target.Commit(Probe.DisplayProperty, 3);
        Assert.AreEqual(2, source.Display, "a display property is one-way by default");
    }

    [TestMethod]
    [DataRow(DIRECT)]
    [DataRow(CONVERTED)]
    [DataRow(PATH)]
    public void TheTarget_ShowsWhatTheSourceKept(string kind)
    {
        var source = new Probe { Input = 1 };
        var target = new Probe { CoercesInput = false };
        BindTwoWay(kind, target, source);

        target.Commit(Probe.InputProperty, 500);

        Assert.AreEqual(Probe.MAX_INPUT, source.Input);
        Assert.AreEqual(Probe.MAX_INPUT, target.Input);
    }

    [TestMethod]
    public void AValueTheSourceRejects_IsReportedOnTheTarget()
    {
        var source = new Probe { Input = 1 };
        var target = new Probe();
        target.SetBinding(Probe.DisplayProperty, source, Probe.InputProperty, BindingMode.TwoWay);

        target.Commit(Probe.DisplayProperty, Probe.REJECTED);

        Assert.AreEqual(1, source.Input);
        Assert.AreEqual(Probe.REJECTED, target.Display, "what the user entered stays visible");
        var error = target.GetBindingState(Probe.DisplayProperty.Id)?.Error;
        Assert.AreEqual(BindingStatus.ValidationError, error?.Status);
        Assert.AreEqual(BindingErrorStage.SourceValidation, error?.Stage);

        source.Input = 4;
        Assert.AreEqual(4, target.Display);
        Assert.IsNull(target.GetBindingState(Probe.DisplayProperty.Id)?.Error);
    }

    [TestMethod]
    [DataRow(DIRECT)]
    [DataRow(CONVERTED)]
    [DataRow(PATH)]
    public void AWriteBack_PassesThroughTheSourcesOwnBinding(string kind)
    {
        var model = new ObservableValue<int>(1);
        var source = new Probe();
        source.SetBinding(Probe.InputProperty, model);
        var target = new Probe();
        BindTwoWay(kind, target, source);

        target.Commit(Probe.InputProperty, 2);
        Assert.AreEqual(2, source.Input);
        Assert.AreEqual(2, model.Value, "the value stopped at the source");

        model.Value = 3;
        Assert.AreEqual(3, source.Input, "the write-back hid the source's binding");
        Assert.AreEqual(3, target.Input);
    }

    [TestMethod]
    [DataRow(DIRECT)]
    [DataRow(CONVERTED)]
    [DataRow(PATH)]
    public void AWriteBack_KeepsAOneWayBindingOfTheSource(string kind)
    {
        var model = new ObservableValue<int>(1);
        var source = new Probe();
        source.SetBinding(Probe.InputProperty, model, BindingMode.OneWay);
        var target = new Probe();
        BindTwoWay(kind, target, source);

        target.Commit(Probe.InputProperty, 2);
        Assert.AreEqual(2, source.Input);
        Assert.AreEqual(1, model.Value);

        model.Value = 3;
        Assert.AreEqual(3, source.Input, "the write-back hid the source's binding");
        Assert.AreEqual(3, target.Input);
    }

    [TestMethod]
    [DataRow(DIRECT)]
    [DataRow(CONVERTED)]
    [DataRow(PATH)]
    public void ObjectsBoundToEachOther_SettleOnTheCommittedValue(string kind)
    {
        var first = new Probe();
        var second = new Probe();
        BindTwoWay(kind, first, second);
        BindTwoWay(kind, second, first);

        first.Commit(Probe.InputProperty, 2);
        Assert.AreEqual((2, 2), (first.Input, second.Input));

        second.Commit(Probe.InputProperty, 3);
        Assert.AreEqual((3, 3), (first.Input, second.Input));

        var alone = new Probe();
        BindTwoWay(kind, alone, alone);
        alone.Commit(Probe.InputProperty, 4);
        Assert.AreEqual(4, alone.Input);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AReadOnlySource_IsReadUnlessTwoWayIsAskedFor(bool converted)
    {
        var source = new Probe();
        source.Count(1);
        var target = new Probe();
        var existing = new ObservableValue<int>(7);
        target.SetBinding(Probe.InputProperty, existing);

        Assert.ThrowsExactly<ArgumentException>(() => Bind(BindingMode.TwoWay));
        existing.Value = 8;
        Assert.AreEqual(8, target.Input, "the refused binding removed the existing one");

        Bind(null);
        target.Commit(Probe.InputProperty, 5);
        Assert.AreEqual(1, source.GetValue(Probe.CounterProperty));

        source.Count(2);
        Assert.AreEqual(2, target.Input);

        void Bind(BindingMode? mode)
        {
            if (converted)
            {
                target.SetBinding(
                    Probe.InputProperty, source, Probe.CounterProperty, static value => value, static value => value, mode);
            }
            else
            {
                target.SetBinding(Probe.InputProperty, source, Probe.CounterProperty, mode);
            }
        }
    }

    [TestMethod]
    public void AnAssignmentToTheTarget_ReachesTheSourceAndKeepsTheBinding()
    {
        var source = new Probe { Input = 1 };
        var target = new Probe();
        target.SetBinding(Probe.InputProperty, source, Probe.InputProperty);

        target.Input = 2;
        Assert.AreEqual(2, source.Input);

        source.Input = 3;
        Assert.AreEqual(3, target.Input);

        target.SetCurrentValue(Probe.InputProperty, 4);
        Assert.AreEqual((3, 4), (source.Input, target.Input), "a current value is for the target only");
    }

    [TestMethod]
    public void TwoInputControls_ShareOneValue()
    {
        var slider = new Slider { Minimum = 0, Maximum = 10, Value = 4 };
        var numeric = new NumericUpDown { Minimum = 0, Maximum = 100 }
            .Bind(RangeBase.ValueProperty, slider, RangeBase.ValueProperty);
        Assert.AreEqual(4.0, numeric.Value);

        numeric.CommitFromAutomation(RangeBase.ValueProperty, 7.0);
        Assert.AreEqual(7.0, slider.Value);

        numeric.CommitFromAutomation(RangeBase.ValueProperty, 50.0);
        Assert.AreEqual((10.0, 10.0), (slider.Value, numeric.Value));

        slider.CommitFromAutomation(RangeBase.ValueProperty, 2.0);
        Assert.AreEqual(2.0, numeric.Value);
    }

    private sealed class Probe : FrameworkElement
    {
        public const int MAX_INPUT = 100;
        public const int REJECTED = -1;

        public static readonly MewProperty<int> InputProperty =
            MewProperty<int>.Register<Probe>(
                nameof(Input),
                0,
                MewPropertyOptions.BindsTwoWayByDefault,
                coerce: static (owner, value) => owner.CoercesInput ? Math.Min(value, MAX_INPUT) : value,
                validate: static (_, value) =>
                {
                    if (value == REJECTED)
                    {
                        throw new ArgumentOutOfRangeException(nameof(value));
                    }
                });

        public static readonly MewProperty<int> DisplayProperty =
            MewProperty<int>.Register<Probe>(nameof(Display), 0);

        private static readonly MewPropertyKey<int> _counterKey =
            MewProperty<int>.RegisterReadOnly<Probe>("Counter", 0);

        public static readonly MewProperty<int> CounterProperty = _counterKey.Property;

        public bool CoercesInput { get; init; } = true;

        public int Input
        {
            get => GetValue(InputProperty);
            set => SetValue(InputProperty, value);
        }

        public int Display
        {
            get => GetValue(DisplayProperty);
            set => SetValue(DisplayProperty, value);
        }

        public void Commit(MewProperty<int> property, int value) => CommitTargetValue(property, value);

        public void Count(int value) => SetValue(_counterKey, value);
    }
}
