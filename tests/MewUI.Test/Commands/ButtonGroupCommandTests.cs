using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Commands;

[TestClass]
[DoNotParallelize]
public sealed class ButtonGroupCommandTests
{
    [TestMethod]
    public void ButtonGroupButton_ExecutesCommandAndTracksCanExecute()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Inconclusive("GDI backend is Windows-only."); return; }

        bool canExecute = false;
        int executions = 0;
        var command = new Command("alignment.left", "Left");
        Button button = null!;
        var group = new ButtonGroup()
            .Items(new[] { command }, static item => item.Text ?? item.Id)
            .ItemTemplate<Command, Button>(
                static _ => new Button(),
                (built, item) =>
                {
                    button = built;
                    built.Command(item);
                });
        var window = HeadlessWindow.Create();
        window.Commands.Register(command, () => executions++, () => canExecute);
        window.Content = group;
        window.PerformLayout();
        window.FocusManager.SetFocus(button);

        Assert.IsFalse(button.IsEffectivelyEnabled);
        window.SendKeyPress(Key.Space);
        Assert.AreEqual(0, executions);

        canExecute = true;
        window.EvaluateCommandStates();
        Assert.IsTrue(button.IsEffectivelyEnabled);

        window.FocusManager.SetFocus(button);
        window.SendKeyPress(Key.Space);
        Assert.AreEqual(1, executions);
    }
}
