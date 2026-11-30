using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Input;

/// <summary>Input events say which element and which device they come from, and the focus mark follows the device.</summary>
[TestClass]
[DoNotParallelize]
public sealed class InputSourceTests
{
    private static Window Show(Element content)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var window = HeadlessWindow.Create(300, 200);
        window.Content = content;
        window.PerformLayout();
        window.SetIsActive(true);
        return window;
    }

    [TestMethod]
    public void KeyEvents_CarryTheFocusedElementWhileTheyBubble()
    {
        var textBox = new TextBox();
        var panel = new StackPanel().Children(textBox);
        var window = Show(panel);
        textBox.Focus();
        var sources = new List<UIElement?>();
        window.PreviewKeyDown += args => sources.Add(args.OriginalSource);
        panel.KeyDown += args => sources.Add(args.OriginalSource);

        var args = new KeyEventArgs(Key.F5, platformKey: 0);
        window.RaisePreviewKeyDown(args);
        WindowInputRouter.KeyDown(window, args);

        CollectionAssert.AreEqual(new UIElement?[] { textBox, textBox }, sources);
    }

    [TestMethod]
    public void MouseEnterAndLeave_CarryThePositionAndTheDevice()
    {
        var target = new Border { Width = 100, Height = 50, Background = Color.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var window = Show(target);
        MouseEventArgs? entered = null;
        MouseEventArgs? left = null;
        target.MouseEnter += args => entered = args;
        target.MouseLeave += args => left = args;
        var inside = new Point(target.Bounds.X + 30, target.Bounds.Y + 20);

        window.SendMouseMove(inside);
        window.SendMouseMove(new Point(290, 190));

        Assert.AreEqual(new Point(30, 20), entered!.GetPosition(target));
        Assert.AreSame(target, entered.OriginalSource);
        Assert.AreEqual(PointerType.Mouse, left!.PointerType);
    }

    private sealed class ProbeButton : Button
    {
        public bool ShowsFocus => ComputeVisualState().IsFocusVisible;

        public bool HasFocusState => ComputeVisualState().IsFocused;
    }

    [TestMethod]
    public void FocusVisible_FollowsTheLastInputDevice()
    {
        var button = new ProbeButton { Content = new TextBlock { Text = "Button" } };
        var window = Show(button);

        window.SendClick(new Point(150, 100));
        Assert.IsTrue(button.HasFocusState);
        Assert.IsFalse(button.ShowsFocus, "a mouse press marked the focus");

        window.SendKeyDown(Key.None);
        Assert.IsFalse(button.ShowsFocus, "a modifier on its own marked the focus");

        window.SendKeyDown(Key.F5);
        Assert.IsTrue(button.ShowsFocus, "a key left the focus unmarked");

        window.SendMouseDown(new Point(150, 100));
        Assert.IsFalse(button.ShowsFocus);
        window.SendMouseUp(new Point(150, 100));
    }

    [TestMethod]
    public void FocusVisible_FollowsTheLastInputForFocusMovedByCode()
    {
        var first = new ProbeButton { Content = new TextBlock { Text = "First" } };
        var second = new ProbeButton { Content = new TextBlock { Text = "Second" } };
        var window = Show(new StackPanel().Children(first, second));

        second.Focus();
        Assert.IsTrue(second.ShowsFocus, "without input the focus is marked");

        window.SendClick(first.CenterOf());
        second.Focus();
        Assert.IsFalse(second.ShowsFocus);
    }

    [TestMethod]
    public void DoubleClick_CarriesTheDevice()
    {
        var target = new Border { Background = Color.White };
        var window = Show(target);
        PointerType? device = null;
        target.MouseDoubleClick += args => device = args.PointerType;

        WindowInputRouter.MouseButton(window, new Point(50, 50), new Point(50, 50), MouseButton.Left, isDown: true,
            leftDown: true, rightDown: false, middleDown: false, clickCount: 2, ModifierKeys.None, PointerType.Pen);

        Assert.AreEqual(PointerType.Pen, device);
    }
}
