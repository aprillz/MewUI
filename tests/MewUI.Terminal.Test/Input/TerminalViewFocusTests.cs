using System.Reflection;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Terminal;

namespace MewUI.Terminal.Test.Input;

[TestClass]
public sealed class TerminalViewFocusTests
{
    [TestMethod]
    public void UnfocusedOutputAndDisposalDoNotCreateACursorTimer()
    {
        using var view = new TerminalView();
        view.Write("a");
        view.Flush();

        Assert.AreEqual("a", view.GetRowText(0));
        Assert.IsNull(CursorTimer(view));
        view.Dispose();
        Assert.IsNull(CursorTimer(view));
    }

    [TestMethod]
    public void CursorTimerFollowsFocusAndPendingOutputCannotRestartItAfterDisposal()
    {
        using var view = new TerminalView();
        using var window = new Window { Content = view };
        Assert.IsTrue(window.FocusManager.SetFocus(view));
        var timer = CursorTimer(view);
        Assert.IsNotNull(timer);
        Assert.IsTrue(timer.IsEnabled);

        window.FocusManager.ClearFocus();
        Assert.IsFalse(timer.IsEnabled);
        view.Write("a");
        view.Flush();
        Assert.IsFalse(timer.IsEnabled);

        Assert.IsTrue(window.FocusManager.SetFocus(view));
        Assert.AreSame(timer, CursorTimer(view));
        Assert.IsTrue(timer.IsEnabled);

        view.Write("b");
        view.Dispose();
        view.Flush();
        Assert.IsFalse(timer.IsEnabled);
        Assert.IsNull(CursorTimer(view));
    }

    private static DispatcherTimer? CursorTimer(TerminalView view)
        => (DispatcherTimer?)typeof(TerminalView)
            .GetField("_cursorTimer", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(view);
}
