using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Binding;

[TestClass]
public sealed class BindingValueSourceCharacterizationTests
{
    [TestMethod]
    public void BindingModes_MapToIndependentCapabilities()
    {
        Assert.AreEqual(
            new BindingCapabilities(true, true, false),
            BindingCapabilities.FromMode(BindingMode.OneWay));
        Assert.AreEqual(
            new BindingCapabilities(true, true, true),
            BindingCapabilities.FromMode(BindingMode.TwoWay));
    }

    [TestMethod]
    public void RegisteredBindingAndBindingValueSlot_AreIndependent()
    {
        var source = new ObservableValue<string>("not a number");
        var target = new Target();

        target.SetBinding(Target.ValueProperty, source, static (string text) => int.Parse(text));

        Assert.IsTrue(target.HasPropertyBinding(Target.ValueProperty.Id));
        Assert.IsFalse(target.HasBindingTargetValue(Target.ValueProperty.Id));

        source.Value = "0";

        Assert.IsTrue(target.HasBindingTargetValue(Target.ValueProperty.Id));
        Assert.AreEqual(ValueSource.Binding, target.PropertyStore.GetSource(Target.ValueProperty.Id));
    }

    [TestMethod]
    [DataRow("observable")]
    [DataRow("two-way")]
    [DataRow("converted")]
    [DataRow("property")]
    [DataRow("path fallback")]
    [DataRow("multi")]
    public void FirstValueEqualToTheDefault_FillsTheBindingSlotWithoutANotification(string kind)
    {
        var target = new Target();
        int changes = 0;
        target.AddPropertyBindingCallback(Target.ValueProperty.Id, () => changes++);
        switch (kind)
        {
            case "observable":
                target.SetBinding(Target.ValueProperty, new ObservableValue<int>(0));
                break;
            case "two-way":
                var source = new ObservableValue<int>(0);
                source.Changed += () => changes++;
                target.SetBinding(Target.ValueProperty, source, BindingMode.TwoWay);
                break;
            case "converted":
                target.SetBinding(Target.ValueProperty, new ObservableValue<string>(""), static text => text.Length);
                break;
            case "property":
                target.SetBinding(Target.ValueProperty, new Target(), Target.ValueProperty);
                break;
            case "path fallback":
                target.SetBinding(
                    Target.ValueProperty,
                    new ObservableValue<string?>(null),
                    BindingPath.From<ObservableValue<string?>>().Then(static value => value.Value).Then(static text => text!.Length),
                    fallbackValue: 0);
                break;
            default:
                target.SetBinding(
                    Target.ValueProperty,
                    BindingInput.From(new ObservableValue<int>(1)),
                    BindingInput.From(new ObservableValue<int>(-1)),
                    static (left, right) => left + right);
                break;
        }

        Assert.AreEqual(ValueSource.Binding, target.PropertyStore.GetSource(Target.ValueProperty.Id));
        Assert.AreEqual(0, changes);
    }

    [TestMethod]
    public void FirstValueEqualToTheDefault_BeatsStyleAndInheritedValues()
    {
        var box = new TextBox();
        box.SetBinding(Control.BorderThicknessProperty, new ObservableValue<double>(0));
        box.SetStyle(new Style(typeof(TextBox)) { Setters = [Setter.Create(Control.BorderThicknessProperty, 3.0)] });
        Assert.AreEqual(0.0, box.BorderThickness);

        box.ClearBinding(Control.BorderThicknessProperty);
        Assert.AreEqual(3.0, box.BorderThickness);

        var text = new TextBlock();
        text.SetBinding(TextElement.FontWeightProperty, new ObservableValue<FontWeight>(FontWeight.Normal));
        var parent = new StackPanel();
        parent.Add(text);
        parent.SetValue(TextElement.FontWeightProperty, FontWeight.Bold);
        Assert.AreEqual(FontWeight.Normal, text.GetValue(TextElement.FontWeightProperty));
    }

    [TestMethod]
    [DataRow(typeof(Slider))]
    [DataRow(typeof(NumericUpDown))]
    [DataRow(typeof(ProgressBar))]
    public void FirstValueEqualToTheDefault_IsRaisedToTheMinimumOfARangeControl(Type type)
    {
        var range = (RangeBase)Activator.CreateInstance(type)!;
        range.Minimum = 10;
        range.Maximum = 100;
        var changes = new List<double>();
        range.ValueChanged += changes.Add;

        range.SetBinding(RangeBase.ValueProperty, new ObservableValue<double>(0), BindingMode.OneWay);

        Assert.AreEqual(10.0, range.Value);
        Assert.IsLessThanOrEqualTo(1, changes.Count, "at most the one change");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ABindingMadeBeforeOrAfterTheElementIsShown_GivesTheSameValue(bool before)
    {
        var sheet = new StyleSheet();
        sheet.Define<TextBox>(new Style(typeof(TextBox)) { Setters = [Setter.Create(Control.BorderThicknessProperty, 3.0)] });
        var box = new TextBox();
        if (before)
        {
            box.SetBinding(Control.BorderThicknessProperty, new ObservableValue<double>(0));
        }

        var window = HeadlessWindow.Create();
        window.StyleSheet = sheet;
        window.Content = box;
        window.PerformLayout();
        if (!before)
        {
            box.SetBinding(Control.BorderThicknessProperty, new ObservableValue<double>(0));
        }

        Assert.AreEqual(0.0, box.BorderThickness);
    }

    [TestMethod]
    public void BindingPushAndDirectWrite_UseDifferentSources()
    {
        var source = new ObservableValue<int>(1);
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.OneWay);

        Assert.AreEqual(ValueSource.Binding, target.PropertyStore.GetSource(Target.ValueProperty.Id));

        target.Value = 2;

        Assert.AreEqual(ValueSource.Local, target.PropertyStore.GetSource(Target.ValueProperty.Id));
        Assert.IsFalse(target.HasPropertyBinding(Target.ValueProperty.Id));
        Assert.IsFalse(target.HasBindingTargetValue(Target.ValueProperty.Id));
    }

    [TestMethod]
    public void ClearLocalValue_RemovesOnlyLocalAndPreservesBinding()
    {
        var source = new ObservableValue<int>(1);
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.OneWay);

        target.PropertyStore.SetLocal(Target.ValueProperty, 2);
        Assert.AreEqual(2, target.Value);

        source.Value = 3;
        Assert.AreEqual(2, target.Value, "Local remains the effective source");

        target.ClearLocalValue(Target.ValueProperty);
        Assert.AreEqual(3, target.Value, "clearing Local reveals the latest Binding candidate");
        Assert.IsTrue(target.HasPropertyBinding(Target.ValueProperty.Id));
    }

    [TestMethod]
    public void DirectWriteThenClearLocalValue_DoesNotRestoreBinding()
    {
        var source = new ObservableValue<int>(1);
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.OneWay);

        target.Value = 2;
        source.Value = 3;
        target.ClearLocalValue(Target.ValueProperty);

        Assert.AreEqual(0, target.Value);
        Assert.IsFalse(target.HasPropertyBinding(Target.ValueProperty.Id));
    }

    [TestMethod]
    public void ObservableBinding_ClearBindingRemovesItsValueSlot()
    {
        var source = new ObservableValue<int>(4);
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.OneWay);

        target.ClearBinding(Target.ValueProperty);
        source.Value = 5;

        Assert.AreEqual(0, target.Value);
    }

    [TestMethod]
    public void ObservableBinding_ReplacementDetachesThePreviousSource()
    {
        var first = new ObservableValue<int>(1);
        var second = new ObservableValue<int>(2);
        var target = new Target();
        target.SetBinding(Target.ValueProperty, first, BindingMode.OneWay);

        target.SetBinding(Target.ValueProperty, second, BindingMode.OneWay);
        first.Value = 3;
        Assert.AreEqual(2, target.Value);

        second.Value = 4;
        Assert.AreEqual(4, target.Value);
    }

    [TestMethod]
    public void SetCurrentValue_WithBindingUpdatesTargetWithoutWritingSource()
    {
        var source = new ObservableValue<int>(1);
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.TwoWay);

        target.SetCurrentValue(Target.ValueProperty, 2);

        Assert.AreEqual(2, target.Value);
        Assert.AreEqual(1, source.Value);
        Assert.IsTrue(target.HasPropertyBinding(Target.ValueProperty.Id));
        Assert.AreEqual(ValueSource.Binding, target.PropertyStore.GetSource(Target.ValueProperty.Id));

        source.Value = 3;

        Assert.AreEqual(3, target.Value);
    }

    [TestMethod]
    public void SetCurrentValue_WithoutBindingSetsLocalValue()
    {
        var target = new Target();

        target.SetCurrentValue(Target.ValueProperty, 2);

        Assert.AreEqual(2, target.Value);
        Assert.AreEqual(ValueSource.Local, target.PropertyStore.GetSource(Target.ValueProperty.Id));
    }

    [TestMethod]
    public void ObservableTwoWayBinding_AssignmentUpdatesTheSourceAndKeepsTheBinding()
    {
        var source = new ObservableValue<int>(1);
        var sourceChangeCount = 0;
        source.Changed += () => sourceChangeCount++;
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.TwoWay);

        target.Value = 2;

        Assert.AreEqual(2, source.Value);
        Assert.AreEqual(1, sourceChangeCount);
        Assert.AreEqual(2, target.Value);
        Assert.IsTrue(target.HasPropertyBinding(Target.ValueProperty.Id));
    }

    [TestMethod]
    public void ObservableTwoWayBinding_EqualAssignmentLeavesTheSourceAndTheBinding()
    {
        var source = new ObservableValue<int>(1);
        var sourceChangeCount = 0;
        source.Changed += () => sourceChangeCount++;
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.TwoWay);

        target.Value = 1;

        Assert.AreEqual(0, sourceChangeCount);
        Assert.IsTrue(target.HasPropertyBinding(Target.ValueProperty.Id));
    }

    [TestMethod]
    public void RejectedDirectWrite_DoesNotRemoveTheBinding()
    {
        var source = new ObservableValue<int>(1);
        var target = new ValidatedTarget();
        target.SetBinding(ValidatedTarget.ValueProperty, source, BindingMode.OneWay);

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => target.Value = -1);

        Assert.IsTrue(target.HasPropertyBinding(ValidatedTarget.ValueProperty.Id));
        Assert.AreEqual(1, target.Value);

        source.Value = 2;
        Assert.AreEqual(2, target.Value);
    }

    [TestMethod]
    public void ObservableTwoWayBinding_TargetCommitReadsBackNormalizedSource()
    {
        var source = new ObservableValue<int>(1, static value => Math.Clamp(value, 0, 10));
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.TwoWay);

        target.Commit(99);

        Assert.AreEqual(10, source.Value, "the source coerces the submitted target value");
        Assert.AreEqual(10, target.Value);
        Assert.IsTrue(target.HasPropertyBinding(Target.ValueProperty.Id));
    }

    [TestMethod]
    public void TargetCommit_SubmitsCoercedTargetValueExactlyOnce()
    {
        var source = new ObservableValue<int>(1);
        var sourceChangeCount = 0;
        source.Changed += () => sourceChangeCount++;
        var target = new CoercedTarget();
        target.SetBinding(CoercedTarget.ValueProperty, source, BindingMode.TwoWay);

        target.Commit(99);

        Assert.AreEqual(10, source.Value);
        Assert.AreEqual(10, target.Value);
        Assert.AreEqual(1, sourceChangeCount);
    }

    [TestMethod]
    public void ConvertedObservableTwoWayBinding_TargetCommitReadsBackNormalizedSource()
    {
        var source = new ObservableValue<int>(1, static value => Math.Clamp(value, 0, 10));
        var target = new TextTarget();
        target.SetBinding(
            TextTarget.TextProperty,
            source,
            static value => value.ToString(),
            static value => int.Parse(value),
            BindingMode.TwoWay);

        target.Commit("99");

        Assert.AreEqual(10, source.Value);
        Assert.AreEqual("10", target.Text);
    }

    [TestMethod]
    public void OneWayBinding_TargetCommitDoesNotUpdateSource()
    {
        var source = new ObservableValue<int>(1);
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.OneWay);

        target.Commit(2);

        Assert.AreEqual(1, source.Value);
        Assert.AreEqual(2, target.Value);
        Assert.IsTrue(target.HasPropertyBinding(Target.ValueProperty.Id));

        source.Value = 3;

        Assert.AreEqual(3, target.Value);
    }

    [TestMethod]
    public void TriggerChanges_DoNotWriteTwoWaySource()
    {
        var source = new ObservableValue<int>(1);
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.TwoWay);

        target.PropertyStore.SetElementTrigger(Target.ValueProperty, 9);
        target.PropertyStore.ClearSource(Target.ValueProperty.Id, ValueSource.ElementTrigger);

        Assert.AreEqual(1, source.Value);
    }

    [TestMethod]
    public void ShadowedTargetCommit_SubmitsBindingCandidate()
    {
        var source = new ObservableValue<int>(1);
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.TwoWay);
        target.PropertyStore.SetElementTrigger(Target.ValueProperty, 9);

        target.Commit(2);

        Assert.AreEqual(2, source.Value);
        Assert.AreEqual(9, target.Value);

        target.PropertyStore.ClearSource(Target.ValueProperty.Id, ValueSource.ElementTrigger);

        Assert.AreEqual(2, target.Value);
    }

    [TestMethod]
    public void ShadowedSourcePush_RefreshesBindingCandidateEvenWhenEffectiveValueMatches()
    {
        var source = new ObservableValue<int>(0);
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.OneWay);
        target.PropertyStore.SetElementTrigger(Target.ValueProperty, 2);

        source.Value = 2;
        target.PropertyStore.ClearSource(Target.ValueProperty.Id, ValueSource.ElementTrigger);

        Assert.AreEqual(2, target.Value);
        Assert.IsTrue(target.HasBindingTargetValue(Target.ValueProperty.Id));
    }

    [TestMethod]
    public void ClearObservableTwoWayBinding_RemovesWriteBackCallback()
    {
        var source = new ObservableValue<int>(1);
        var target = new Target();
        target.SetBinding(Target.ValueProperty, source, BindingMode.TwoWay);

        target.ClearBinding(Target.ValueProperty);
        target.Value = 2;

        Assert.AreEqual(1, source.Value);
        Assert.AreEqual(2, target.Value);
    }

    private sealed class Target : MewObject
    {
        public static readonly MewProperty<int> ValueProperty =
            MewProperty<int>.Register<Target>(nameof(Value), 0);

        public int Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public void Commit(int value) => CommitTargetValue(ValueProperty, value);
    }

    private sealed class TextTarget : MewObject
    {
        public static readonly MewProperty<string> TextProperty =
            MewProperty<string>.Register<TextTarget>(nameof(Text), string.Empty);

        public string Text
        {
            get => GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }

        public void Commit(string value) => CommitTargetValue(TextProperty, value);
    }

    private sealed class CoercedTarget : MewObject
    {
        public static readonly MewProperty<int> ValueProperty =
            MewProperty<int>.Register<CoercedTarget>(
                nameof(Value),
                0,
                coerce: static (_, value) => Math.Clamp(value, 0, 10));

        public int Value => GetValue(ValueProperty);

        public void Commit(int value) => CommitTargetValue(ValueProperty, value);
    }

    private sealed class ValidatedTarget : MewObject
    {
        public static readonly MewProperty<int> ValueProperty =
            MewProperty<int>.Register<ValidatedTarget>(
                nameof(Value),
                0,
                validate: static (_, value) =>
                {
                    if (value < 0)
                    {
                        throw new ArgumentOutOfRangeException(nameof(value));
                    }
                });

        public int Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }
    }
}
