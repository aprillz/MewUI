using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Input;

/// <summary>The window sees a press or a release before the element it is for, even one that handles it.</summary>
[TestClass]
[DoNotParallelize]
public sealed class PreviewMouseTests
{
    private static (Window Window, Border Target, List<string> Log) Create(bool targetHandles)
    {
        var log = new List<string>();
        var target = new Border { Background = Color.White };
        target.MouseDown += args =>
        {
            log.Add("down");
            args.Handled = targetHandles;
        };
        target.MouseUp += _ => log.Add("up");

        var window = HeadlessWindow.Create(200, 100);
        window.Content = target;
        window.PerformLayout();
        return (window, target, log);
    }

    private static void RequireWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }
    }

    [TestMethod]
    public void RaisedBeforeTheElement_WithTheHitElementAsSource()
    {
        RequireWindows();
        var (window, target, log) = Create(targetHandles: true);
        object? source = null;
        window.PreviewMouseDown += args =>
        {
            source = args.OriginalSource;
            log.Add("preview down");
        };
        window.PreviewMouseUp += _ => log.Add("preview up");

        window.SendMouseDown(new Point(50, 50));
        window.SendMouseUp(new Point(50, 50));

        CollectionAssert.AreEqual(new[] { "preview down", "down", "preview up", "up" }, log);
        Assert.AreSame(target, source);
    }

    [TestMethod]
    public void HandledPress_ReachesNoElementAndMovesNoFocus()
    {
        RequireWindows();
        var button = new Button { Content = new TextBlock { Text = "Button" } };
        var window = HeadlessWindow.Create(200, 100);
        window.Content = button;
        window.PerformLayout();
        int presses = 0;
        button.MouseDown += _ => presses++;
        button.MouseDoubleClick += _ => presses++;
        window.PreviewMouseDown += args => args.Handled = true;

        window.SendDoubleClick(new Point(100, 50));

        Assert.AreEqual(0, presses);
        Assert.IsFalse(button.IsFocused);
    }

    [TestMethod]
    public void HandledRelease_ReachesNoElement()
    {
        RequireWindows();
        var (window, _, log) = Create(targetHandles: false);
        window.PreviewMouseUp += args => args.Handled = true;

        window.SendMouseDown(new Point(50, 50));
        window.SendMouseUp(new Point(50, 50));

        CollectionAssert.AreEqual(new[] { "down" }, log);
    }

    [TestMethod]
    public void HandledRelease_StillEndsThePressCapture()
    {
        RequireWindows();
        var (window, target, _) = Create(targetHandles: false);
        target.MouseDown += _ => window.CaptureMouse(target);
        window.PreviewMouseUp += args => args.Handled = true;

        window.SendMouseDown(new Point(50, 50));
        Assert.IsTrue(target.IsMouseCaptured);
        window.SendMouseUp(new Point(50, 50));

        Assert.IsFalse(target.IsMouseCaptured);
    }
}
