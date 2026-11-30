using System.Diagnostics;

using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Styling;

/// <summary>
/// The state a control enters chooses the transition: the winning trigger's own one, or the style's when the
/// trigger declares none.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class StateTransitionTests
{
    private const int STYLE_MS = 400;
    private const int TRIGGER_MS = 100;

    private sealed class PressControl : Control
    {
        private bool _pressed;

        public bool IsHeld
        {
            get => _pressed;
            set
            {
                _pressed = value;
                SetPressed(value);
            }
        }

        public void Reconcile() => ResolveVisualStateInternal(snap: false);

        public void Use(Style style) => StyleSheet = Sheet(style);

        private static StyleSheet Sheet(Style style)
        {
            var sheet = new StyleSheet();
            sheet.Define<PressControl>(style);
            return sheet;
        }
    }

    private static readonly Color REST = Color.FromRgb(0, 0, 0);
    private static readonly Color HELD = Color.FromRgb(200, 0, 0);

    private static Style CreateStyle(Transition? pressed) => new(typeof(PressControl))
    {
        Setters = [Setter.Create(Control.BackgroundProperty, REST)],
        Triggers =
        [
            new StateTrigger
            {
                Match = VisualStateFlags.Pressed,
                Setters = [Setter.Create(Control.BackgroundProperty, HELD)],
                Transitions = pressed == null ? [] : [pressed],
            },
        ],
        Transitions = [Transition.Create(Control.BackgroundProperty, STYLE_MS, Easing.Linear)],
    };

    private static PressControl Show(Style style)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var control = new PressControl();
        control.Use(style);
        var window = HeadlessWindow.Create(100, 100);
        window.Content = control;
        window.PerformLayout();
        control.Reconcile();
        return control;
    }

    /// <summary>Lets the clocks start, then moves them by the given time.</summary>
    private static void Advance(int milliseconds)
    {
        long start = Stopwatch.GetTimestamp();
        AnimationManager.Instance.UpdateAt(start);
        AnimationManager.Instance.UpdateAt(start + milliseconds * Stopwatch.Frequency / 1000);
    }

    [TestMethod]
    public void EnteringAState_UsesItsTransitionAndLeavingUsesTheStyles()
    {
        var control = Show(CreateStyle(Transition.Create(Control.BackgroundProperty, TRIGGER_MS, Easing.Linear)));

        control.IsHeld = true;
        control.Reconcile();
        Advance(TRIGGER_MS + 10);
        Assert.AreEqual(HELD, control.Background);

        control.IsHeld = false;
        control.Reconcile();
        Advance(STYLE_MS / 2);
        Assert.AreEqual(100, control.Background.R, 3);
        Advance(STYLE_MS);
        Assert.AreEqual(REST, control.Background);
    }

    [TestMethod]
    public void ATriggerWithoutTransitions_UsesTheStyles()
    {
        var control = Show(CreateStyle(pressed: null));

        control.IsHeld = true;
        control.Reconcile();
        Advance(STYLE_MS / 2);

        Assert.AreEqual(100, control.Background.R, 3);
        Advance(STYLE_MS);
    }

    [TestMethod]
    public void Delay_HoldsTheOldValueFirst()
    {
        var delayed = new Transition(Control.BackgroundProperty, TimeSpan.FromMilliseconds(100), Easing.Linear)
        {
            Delay = TimeSpan.FromMilliseconds(100),
        };
        var control = Show(CreateStyle(delayed));

        control.IsHeld = true;
        control.Reconcile();
        long start = Stopwatch.GetTimestamp();
        AnimationManager.Instance.UpdateAt(start);
        AnimationManager.Instance.UpdateAt(start + 90 * Stopwatch.Frequency / 1000);
        Assert.AreEqual(REST, control.Background);

        AnimationManager.Instance.UpdateAt(start + 150 * Stopwatch.Frequency / 1000);
        Assert.AreEqual(100, control.Background.R, 3);

        AnimationManager.Instance.UpdateAt(start + 210 * Stopwatch.Frequency / 1000);
        Assert.AreEqual(HELD, control.Background);
    }

    [TestMethod]
    public void NegativeDelay_IsRejected()
        => Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new Transition(Control.BackgroundProperty, TimeSpan.FromMilliseconds(1)) { Delay = TimeSpan.FromMilliseconds(-1) });
}
