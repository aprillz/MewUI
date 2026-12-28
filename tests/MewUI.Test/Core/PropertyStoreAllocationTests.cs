using System.Diagnostics;

using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace MewUI.Test.Core;

/// <summary>
/// Deterministic allocation gate for the multi-slot value store's hot paths. Reads and single-source
/// sets of a reference-typed property must allocate nothing per op. A regression that computes the
/// effective value on every read or allocates a slot set for a single-source write fails here.
/// Uses <see cref="GC.GetAllocatedBytesForCurrentThread"/>, which is per-thread and so unaffected by
/// other tests running in parallel.
/// </summary>
[TestClass]
public sealed class PropertyStoreAllocationTests
{
    private sealed class AllocOwner : Control
    {
        public static readonly MewProperty<Brush?> A =
            MewProperty<Brush?>.Register<AllocOwner>("A", null, MewPropertyOptions.None);
        public static readonly MewProperty<Brush?> B =
            MewProperty<Brush?>.Register<AllocOwner>("B", null, MewPropertyOptions.None);
    }

    private static readonly Brush BrushA = new SolidColorBrush(Color.FromArgb(255, 1, 2, 3));
    private static readonly Brush BrushB = new SolidColorBrush(Color.FromArgb(255, 4, 5, 6));
    private static Brush? _sink;

    private const int Iterations = 20_000;

    [TestMethod]
    public void GetValue_Read_DoesNotAllocate()
    {
        var owner = new AllocOwner();
        owner.PropertyStore.SetStyle(AllocOwner.A, BrushA);

        AssertNoPerOpAllocation(() => _sink = owner.PropertyStore.GetValue(AllocOwner.A));
    }

    [TestMethod]
    public void SetLocal_NoChange_DoesNotAllocate()
    {
        var owner = new AllocOwner();
        owner.PropertyStore.SetLocal(AllocOwner.A, BrushA);

        AssertNoPerOpAllocation(() => owner.PropertyStore.SetLocal(AllocOwner.A, BrushA));
    }

    [TestMethod]
    public void SetLocal_Changing_ReferenceValue_DoesNotAllocate()
    {
        var owner = new AllocOwner();
        bool toggle = false;

        AssertNoPerOpAllocation(() =>
        {
            toggle = !toggle;
            owner.PropertyStore.SetLocal(AllocOwner.B, toggle ? BrushA : BrushB);
        });
    }

    [TestMethod]
    public void SetInherited_UnderHigherSource_DoesNotAllocate()
    {
        var owner = new AllocOwner();
        owner.PropertyStore.SetLocal(AllocOwner.A, BrushA);

        // Inherited is a re-resolvable cache: while a higher source wins, caching it must be skipped
        // rather than allocating a shadow slot set to preserve a value that would be re-resolved.
        AssertNoPerOpAllocation(() => owner.PropertyStore.SetInherited(AllocOwner.A, BrushB));
    }

    [TestMethod]
    public void RepeatedValueWrites_KeepRawAndEffectiveValuesIndependent()
    {
        var target = new ProgressBar { Maximum = 50 };
        var store = target.PropertyStore;
        var property = RangeBase.ValueProperty;
        store.SetStyle(property, 9d);
        target.Value = 60;
        target.Value = 75;
        var old = target.GetPropertyValueTrace(property);
        target.Value = 95;
        Assert.AreEqual(75d, old.GetCandidate(ValueSource.Local).RawValue);
        Assert.AreEqual(50d, old.VisualValue);
        Assert.AreEqual(50d, target.Value);
        target.Maximum = 120;
        Assert.AreEqual(95d, target.Value);
        target.Value = 13;
        target.Value = 18;
        store.SetAnimatedValue(property.Id, 23d);
        store.UpdateAnimation(property, 28d);
        var animated = target.GetPropertyValueTrace(property);
        store.UpdateAnimation(property, 36d);
        Assert.AreEqual(28d, animated.VisualValue);
        Assert.AreEqual(18d, animated.BaseValue);
        Assert.AreEqual(36d, target.Value);
        store.ClearAnimatedValue(property.Id);
        Assert.AreEqual(18d, target.Value);
        store.ClearLocalValue(property);
        Assert.AreEqual(9d, target.Value);
    }

    [TestMethod]
    public void RepeatedBindingAndCoercion_PreserveSnapshotsWithoutPerWriteBoxes()
    {
        var source = new ProgressBar();
        var target = new ProgressBar { Maximum = 220 };
        target.SetBinding(RangeBase.SmallChangeProperty, source, RangeBase.SmallChangeProperty);
        target.SetBinding(RangeBase.ValueProperty, source, RangeBase.SmallChangeProperty, static value => value * 2);
        var sibling = new ProgressBar();
        sibling.SetBinding(RangeBase.SmallChangeProperty, source, RangeBase.SmallChangeProperty);
        source.SmallChange = 37;
        source.SmallChange = 57;
        var trace = target.GetPropertyValueTrace(RangeBase.SmallChangeProperty);
        double next = 0;
        AssertNoPerOpAllocation(() =>
        {
            next = next == 41 ? 68 : 41;
            source.SmallChange = next;
        });

        Assert.AreEqual(next, target.SmallChange);
        Assert.AreEqual(next, sibling.SmallChange);
        Assert.AreEqual(next * 2, target.Value);
        Assert.AreEqual(57d, trace.VisualValue);
        Assert.AreEqual(57d, trace.BindingState?.CurrentCandidate);
        Assert.AreEqual(57d, trace.BindingState?.LastSuccessfulTargetValue);
    }

    [TestMethod]
    public void LaterBindingTarget_UsesTheValueChangedByAnEarlierTarget()
    {
        var source = new ProgressBar();
        var first = new ProgressBar();
        var second = new ProgressBar();
        var property = RangeBase.SmallChangeProperty;
        first.SetBinding(property, source, property);
        second.SetBinding(property, source, property);
        source.SmallChange = 10;
        using var observer = first.ObserveProperty(property, value =>
        {
            if (value == 71)
                source.SmallChange = 72;
        });

        source.SmallChange = 71;

        Assert.AreEqual(72d, source.SmallChange);
        Assert.AreEqual(72d, second.SmallChange);
    }

    [TestMethod]
    public void ReentrantChange_SeesValuesByCopyAndRejectsInvalidWrites()
    {
        var target = new AllocOwner();
        var history = new List<(double Previous, double Current)>();
        var property = MewProperty<double>.Register<AllocOwner>("Checked", 0,
            changed: (owner, previous, current) => history.Add((previous, current)),
            validate: static (_, value) => ArgumentOutOfRangeException.ThrowIfNegative(value));
        target.SetValue(property, 11);
        target.SetValue(property, 22);
        using var subscription = target.ObserveProperty(property, value =>
        {
            if (value == 33)
                target.SetValue(property, 44);
        });
        target.SetValue(property, 33);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => target.SetValue(property, -1));
        Assert.AreEqual(44d, target.GetValue(property));
        Assert.AreEqual((33d, 44d), history[^2]);
        Assert.AreEqual((22d, 33d), history[^1]);
    }

    private readonly record struct Distance(double Value);

    [TestMethod]
    [DoNotParallelize]
    public void RegisteredStructs_AnimateWithoutBoxingEachTick()
    {
        TypeLerp.Register<Distance>(static (from, to, progress) =>
            new Distance(Lerp.Double(from.Value, to.Value, progress)));
        var owner = new AllocOwner();
        var distance = MewProperty<Distance>.Register<AllocOwner>("Distance", default);
        var bounds = MewProperty<Rect>.Register<AllocOwner>("AnimatedBounds", default);
        var animator = new PropertyAnimator(owner, owner.PropertyStore);
        var duration = TimeSpan.FromSeconds(120);
        AnimationManager.Reset();
        try
        {
            animator.AnimateFromTo(distance, new Distance(1), new Distance(121), new Transition(distance, duration));
            animator.AnimateFromTo(bounds, new Rect(0, 0, 5, 5), new Rect(0, 0, 125, 125), new Transition(bounds, duration));
            long time = Stopwatch.GetTimestamp();
            long step = Stopwatch.Frequency / 1000;
            AnimationManager.Instance.UpdateAt(time);
            AssertNoPerOpAllocation(() => AnimationManager.Instance.UpdateAt(time += step));
            Assert.IsTrue(owner.GetValue(distance).Value is > 1 and < 121);
            Assert.IsTrue(owner.GetValue(bounds).Width is > 5 and < 125);
            Assert.AreEqual(new Distance(6), TypeLerp.Interpolate(typeof(Distance), new Distance(2), new Distance(10), 0.5));
        }
        finally
        {
            animator.StopAll();
            AnimationManager.Reset();
        }
    }

    // Averages under one byte per op: a one-time re-JIT allocation amortizes away over the run, while
    // any genuine per-op allocation (tens of bytes) fails.
    private static void AssertNoPerOpAllocation(Action op)
    {
        for (int i = 0; i < 200; i++)
        {
            op();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Iterations; i++)
        {
            op();
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.IsLessThan(Iterations, allocated, $"Expected no per-op allocation, saw {allocated} bytes over {Iterations} ops.");
    }
}
