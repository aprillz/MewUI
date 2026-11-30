using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Test.Styling;

/// <summary>
/// Control-defined state bits reported through <c>VisualState.CustomFlags</c> drive
/// <see cref="StateTrigger.MatchCustom"/> and <see cref="StateTrigger.ExcludeCustom"/>.
/// </summary>
[TestClass]
public sealed class CustomStateTriggerTests
{
    private static readonly MewProperty<double> ValueProperty =
        MewProperty<double>.Register<BaseStateControl>(nameof(BaseStateControl.Value), 0.0);

    [TestMethod]
    public void MatchCustom_AppliesWhileTheBitIsReported()
    {
        var control = new DerivedStateControl();
        control.SetStyle(CustomStyle(matchCustom: DerivedStateControl.GHOST, excludeCustom: 0, value: 20.0));
        Assert.AreEqual(0.0, control.Value);

        control.IsGhost = true;
        control.ReconcileStyle();
        Assert.AreEqual(20.0, control.Value);

        control.IsGhost = false;
        control.ReconcileStyle();
        Assert.AreEqual(0.0, control.Value);
    }

    [TestMethod]
    public void ExcludeCustom_AppliesWhileTheBitIsAbsent()
    {
        var control = new DerivedStateControl();
        control.SetStyle(CustomStyle(matchCustom: 0, excludeCustom: DerivedStateControl.GHOST, value: 20.0));
        Assert.AreEqual(20.0, control.Value);

        control.IsGhost = true;
        control.ReconcileStyle();
        Assert.AreEqual(0.0, control.Value);
    }

    [TestMethod]
    public void SetStyle_KeepsTheCustomStateAlreadyReported()
    {
        var control = new DerivedStateControl { IsGhost = true };

        control.SetStyle(CustomStyle(matchCustom: DerivedStateControl.GHOST, excludeCustom: 0, value: 20.0));

        Assert.AreEqual(20.0, control.Value);
    }

    [TestMethod]
    public void CustomBits_CombineWithFrameworkFlags()
    {
        var control = new DerivedStateControl { IsGhost = true };
        control.SetStyle(new Style(typeof(BaseStateControl))
        {
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    MatchCustom = DerivedStateControl.GHOST,
                    Setters = [Setter.Create(ValueProperty, 20.0)],
                },
            ],
        });
        Assert.AreEqual(0.0, control.Value);

        control.SetPressedState(true);
        control.ReconcileStyle();

        Assert.AreEqual(20.0, control.Value);
    }

    [TestMethod]
    public void BaseAndDerivedBits_AreBothReported()
    {
        var control = new DerivedStateControl { IsLoading = true, IsGhost = true };

        control.SetStyle(CustomStyle(
            matchCustom: BaseStateControl.LOADING | DerivedStateControl.GHOST,
            excludeCustom: 0,
            value: 20.0));

        Assert.AreEqual(20.0, control.Value);
    }

    [TestMethod]
    public void Freeze_RejectsTheSameCustomBitOnBothSides()
    {
        var sheet = new StyleSheet();
        sheet.Define<BaseStateControl>(CustomStyle(
            matchCustom: DerivedStateControl.GHOST,
            excludeCustom: DerivedStateControl.GHOST,
            value: 20.0));

        Assert.ThrowsExactly<InvalidOperationException>(sheet.Freeze);
    }

#if DEBUG
    [TestMethod]
    public void CascadeTrace_ReportsACustomTriggerAsActiveOnlyWhileItMatches()
    {
        var control = new DerivedStateControl();
        control.SetStyle(CustomStyle(matchCustom: DerivedStateControl.GHOST, excludeCustom: 0, value: 20.0));
        Assert.IsFalse(control.TraceStyle(ValueProperty).HasStyleCandidate);

        control.IsGhost = true;
        control.ReconcileStyle();

        Assert.IsTrue(control.TraceStyle(ValueProperty).HasStyleCandidate);
        Assert.IsTrue(control.TraceStyle(ValueProperty).FinalEntry!.Value.IsWinner);
    }
#endif

    private static Style CustomStyle(uint matchCustom, uint excludeCustom, double value)
        => new(typeof(BaseStateControl))
        {
            Triggers =
            [
                new StateTrigger
                {
                    MatchCustom = matchCustom,
                    ExcludeCustom = excludeCustom,
                    Setters = [Setter.Create(ValueProperty, value)],
                },
            ],
        };

    private class BaseStateControl : Control
    {
        public const uint LOADING = 1 << 0;

        public bool IsLoading { get; set; }

        public double Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public void SetPressedState(bool value) => SetPressed(value);

        public void ReconcileStyle() => ResolveVisualStateInternal(snap: true);

#if DEBUG
        public StyleCascadeTrace TraceStyle(MewProperty property) => GetStyleCascadeTrace(property);
#endif

        protected override VisualState ComputeVisualState()
        {
            var state = base.ComputeVisualState();
            return state with { CustomFlags = state.CustomFlags | (IsLoading ? LOADING : 0) };
        }
    }

    private sealed class DerivedStateControl : BaseStateControl
    {
        public const uint GHOST = 1 << 1;

        public bool IsGhost { get; set; }

        protected override VisualState ComputeVisualState()
        {
            var state = base.ComputeVisualState();
            return state with { CustomFlags = state.CustomFlags | (IsGhost ? GHOST : 0) };
        }
    }
}
