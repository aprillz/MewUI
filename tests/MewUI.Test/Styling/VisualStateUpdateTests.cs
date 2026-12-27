using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Styling;

/// <summary>
/// The window's queue of elements whose visual state is out of date: an entry belongs to one window, and an update
/// ends with the queue empty.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class VisualStateUpdateTests
{
    private static (Window Window, StackPanel Panel) ShowPanel()
    {
        var panel = new StackPanel();
        var window = HeadlessWindow.Create(300, 200);
        window.Content = panel;
        window.PerformLayout();
        return (window, panel);
    }

    [TestMethod]
    public void AnElementMovedToAnotherWindow_KeepsFollowingItsState()
    {
        var (first, firstPanel) = ShowPanel();
        var (second, secondPanel) = ShowPanel();
        var button = new Button { Content = new TextBlock { Text = "move" } };
        firstPanel.Add(button);
        first.PerformLayout();

        button.SetMouseOver(true);
        Assert.IsTrue(button.IsVisualStateDirty);
        firstPanel.Remove(button);
        secondPanel.Add(button);
        first.Close();
        second.PerformLayout();
        button.IsEnabled = false;
        second.PerformLayout();

        Assert.IsFalse(button.IsVisualStateDirty);
        Assert.AreEqual(button.ThemeInternal.Palette.DisabledText, button.GetPropertyValueTrace(Control.ForegroundProperty).BaseValue);
    }

    [TestMethod]
    public void AnEntryLeftInTheOldWindow_LeavesTheRequestToTheNewOne()
    {
        var (first, firstPanel) = ShowPanel();
        var (second, secondPanel) = ShowPanel();
        var button = new Button { Content = new TextBlock { Text = "move" } };
        firstPanel.Add(button);
        first.PerformLayout();

        button.SetMouseOver(true);
        firstPanel.Remove(button);
        secondPanel.Add(button);
        button.IsEnabled = false;
        Assert.IsTrue(button.IsVisualStateDirty);

        first.UpdateVisualStates();
        Assert.IsTrue(button.IsVisualStateDirty, "the window the element left must not take its request");
        second.UpdateVisualStates();
        Assert.IsFalse(button.IsVisualStateDirty);
    }

    [TestMethod]
    public void TriggersThatKeepChangingEachOthersConditions_EndTheUpdate()
    {
        var sheet = new StyleSheet();
        sheet.Define("inverted", static () => OutputWhenInputIs(0));
        sheet.Define("same", static () => OutputWhenInputIs(1));

        // One element feeds itself, and two feed each other.
        var alone = new SwitchControl { StyleName = "inverted" };
        alone.SetBinding(SwitchControl.InputProperty, alone, SwitchControl.OutputProperty);
        var first = new SwitchControl { StyleName = "inverted" };
        var second = new SwitchControl { StyleName = "same" };
        first.SetBinding(SwitchControl.InputProperty, second, SwitchControl.OutputProperty);
        second.SetBinding(SwitchControl.InputProperty, first, SwitchControl.OutputProperty);
        var last = new Button { IsEnabled = false };

        var (window, panel) = ShowPanel();
        window.StyleSheet = sheet;
        panel.Children(alone, first, second, last);
        window.PerformLayout();

        Assert.IsFalse(last.IsVisualStateDirty, "the others still get their state");
        int resolves = alone.Resolves + first.Resolves + second.Resolves;
        window.PerformLayout();
        Assert.AreEqual(resolves, alone.Resolves + first.Resolves + second.Resolves, "the next update starts over");
    }

    [TestMethod]
    [DataRow(6)]
    [DataRow(9)]
    [DataRow(30)]
    public void AChainLongerThanTheLimit_LeavesEveryElementInItsLastState(int length)
    {
        var total = new TotalControl { Goal = length };
        var links = Enumerable.Range(0, length).Select(_ => new LinkControl { Total = total }).ToArray();
        for (int index = 1; index < length; index++)
        {
            links[index - 1].Next = links[index];
        }

        var (window, panel) = ShowPanel();
        panel.Add(total);
        panel.Children(links);
        window.PerformLayout();

        // Each link turns the next one on, and the total is out of date again after every step.
        links[0].TurnOn();
        window.PerformLayout();

        Assert.IsTrue(total.IsVisualStateActive);
    }

    private static Style OutputWhenInputIs(int input) => new(typeof(SwitchControl))
    {
        Triggers =
        [
            new StateTrigger
            {
                Conditions = [PropertyCondition.When(SwitchControl.InputProperty, input)],
                Setters = [Setter.Create(SwitchControl.OutputProperty, 1)],
            },
        ],
    };

    private sealed class SwitchControl : Control
    {
        public static readonly MewProperty<int> InputProperty =
            MewProperty<int>.Register<SwitchControl>("Input", 0, MewPropertyOptions.None);

        public static readonly MewProperty<int> OutputProperty =
            MewProperty<int>.Register<SwitchControl>("Output", 0, MewPropertyOptions.None);

        public int Resolves { get; private set; }

        protected override VisualState ComputeVisualState()
        {
            // An update that never ends would hang the run instead of failing the test.
            if (++Resolves > 1000)
            {
                throw new TimeoutException("The visual state update does not end.");
            }

            return base.ComputeVisualState();
        }
    }

    private sealed class LinkControl : Control
    {
        private bool _on;

        public LinkControl? Next { get; set; }

        public required TotalControl Total { get; init; }

        public void TurnOn()
        {
            _on = true;
            InvalidateVisualState();
        }

        protected override VisualState ComputeVisualState()
        {
            var state = base.ComputeVisualState();
            return _on ? state with { Flags = state.Flags | VisualStateFlags.Active } : state;
        }

        protected override void OnVisualStateChanged(VisualState oldState, VisualState newState)
        {
            base.OnVisualStateChanged(oldState, newState);
            if (newState.IsActive)
            {
                Total.Add();
                Next?.TurnOn();
            }
        }
    }

    private sealed class TotalControl : Control
    {
        private int _count;

        public required int Goal { get; init; }

        public bool IsVisualStateActive { get; private set; }

        public void Add()
        {
            _count++;
            InvalidateVisualState();
        }

        protected override VisualState ComputeVisualState()
        {
            var state = base.ComputeVisualState();
            IsVisualStateActive = _count == Goal;
            return state;
        }
    }
}
