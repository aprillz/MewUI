using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Platform;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// What a selection made by the user, or by code, does to the selection shared between applications.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PrimarySelectionTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => TestPlatformHosts.EnsureRegistered();

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DoubleClickPublishesTheWord_EvenWhenReadOnly(bool readOnly)
        => Run(new TextBox { Text = "word", IsReadOnly = readOnly }, (window, box, primary, _) =>
        {
            window.SendDoubleClick(box.CenterOf());

            Assert.AreEqual("word", primary.Text);
            Assert.AreEqual(1, primary.WriteCount);
        });

    [TestMethod]
    public void DragPublishesOnceOnRelease()
        => Run(new MultiLineTextBox { Text = "first line" }, (window, box, primary, _) =>
        {
            window.SendMouseDown(new Point(box.Bounds.Right - 20, box.Bounds.Y + 10));
            window.SendMouseDrag(new Point(box.Bounds.X + 1, box.Bounds.Y + 10));
            Assert.AreEqual(0, primary.WriteCount);
            window.SendMouseUp(new Point(box.Bounds.X + 1, box.Bounds.Y + 10));

            Assert.AreEqual("first line", primary.Text);
            Assert.AreEqual(1, primary.WriteCount);
        });

    [TestMethod]
    public void KeyboardSelectionPublishesWhenTheKeyComesUp()
        => Run(new TextBox { Text = "abc" }, (window, box, primary, _) =>
        {
            box.Focus();
            window.SendKeyDown(Key.Right, ModifierKeys.Shift);
            window.SendKeyDown(Key.Right, ModifierKeys.Shift);
            Assert.AreEqual(0, primary.WriteCount);
            window.SendKeyUp(Key.Right, ModifierKeys.Shift);
            Assert.AreEqual("ab", primary.Text);

            window.SendKeyPress(Key.A, ModifierKeys.Control);
            Assert.AreEqual("abc", primary.Text);
        });

    [TestMethod]
    public void SelectingFromCodeAndDeselectingPublishNothing()
        => Run(new TextBox { Text = "abc" }, (window, box, primary, _) =>
        {
            primary.Text = "kept";
            box.Focus();
            box.KeyDown += _ => box.SelectAll();
            window.SendKeyPress(Key.F5);
            Assert.AreEqual(3, box.SelectionLength);

            window.SendClick(box.CenterOf());

            Assert.AreEqual(0, box.SelectionLength);
            Assert.AreEqual("kept", primary.Text);
            Assert.AreEqual(0, primary.WriteCount);
        });

    [TestMethod]
    public void PasswordIsNeverPublished()
        => Run(new PasswordBox { Password = "secret" }, (window, box, primary, _) =>
        {
            window.SendDoubleClick(box.CenterOf());
            window.SendKeyPress(Key.A, ModifierKeys.Control);

            Assert.AreEqual(0, primary.WriteCount);
        });

    [TestMethod]
    public void MiddleClickPastesWhereItWasPressed()
        => Run(new TextBox { Text = "abc" }, (window, box, primary, host) =>
        {
            primary.Text = "X";
            box.Select(0, 2);
            var end = new Point(box.Bounds.Right - 10, box.CenterOf().Y);

            window.SendClick(end, MouseButton.Middle);
            Assert.AreEqual("abcX", box.Text);

            box.IsReadOnly = true;
            window.SendClick(end, MouseButton.Middle);
            Assert.AreEqual("abcX", box.Text);

            box.IsReadOnly = false;
            host.IsPrimaryPasteEnabled = false;
            window.SendClick(end, MouseButton.Middle);
            Assert.AreEqual("abcX", box.Text);

            window.SendDoubleClick(box.CenterOf());
            Assert.AreEqual("abcX", primary.Text);
        });

    [TestMethod]
    public void SyntaxViewerPublishesADragAndSelectAll()
        => Run(new SyntaxViewer { Text = "code" }, (window, viewer, primary, _) =>
        {
            window.SendMouseDown(new Point(viewer.Bounds.Right - 30, viewer.Bounds.Y + 10));
            window.SendMouseDrag(new Point(viewer.Bounds.X + 1, viewer.Bounds.Y + 10));
            window.SendMouseUp(new Point(viewer.Bounds.X + 1, viewer.Bounds.Y + 10));
            Assert.AreEqual("code", primary.Text);

            viewer.SelectAll();
            Assert.AreEqual(1, primary.WriteCount);
        });

    [TestMethod]
    public void ApplicationsReachTheSelectionThroughThePlatformServices()
        => Run(new TextBox { Text = "word" }, (window, box, primary, host) =>
        {
            window.SendDoubleClick(box.CenterOf());
            host.IsPrimaryPasteEnabled = false;

            var services = Application.Current.PlatformServices;
            Assert.IsTrue(services.PrimarySelection!.TryGetText(out string text));
            Assert.AreEqual("word", text);

            host.HasSelection = false;
            Assert.IsNull(services.PrimarySelection);
        });

    private static void Run<TControl>(TControl control, Action<Window, TControl, FakeSelection, PrimaryHost> body)
        where TControl : FrameworkElement
    {
        control.Width = 200;
        control.Height = 60;
        var window = new Window { Content = control };
        window.AttachBackend(new HeadlessWindowBackend());
        window.SetClientSizeDip(400, 200);

        Exception? failure = null;
        PrimaryHost? host = null;
        host = new PrimaryHost(() =>
        {
            try
            {
                window.PerformLayout();
                body(window, control, host!.Selection, host);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        TestPlatformHosts.Queue.Enqueue(host);
        Application.Run(window);
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }
    }

    private sealed class FakeSelection : IClipboardService
    {
        public string Text { get; set; } = string.Empty;

        public int WriteCount { get; private set; }

        public bool TrySetText(string text)
        {
            Text = text;
            WriteCount++;
            return true;
        }

        public bool TryGetText(out string text)
        {
            text = Text;
            return Text.Length > 0;
        }
    }

    private sealed class PrimaryHost(Action onRun) : IPlatformHost
    {
        public FakeSelection Selection { get; } = new();
        public bool HasSelection { get; set; } = true;
        public IClipboardService? PrimarySelection => HasSelection ? Selection : null;
        public bool IsPrimaryPasteEnabled { get; set; } = true;
        public IMessageBoxService MessageBox => null!;
        public IFileDialogService FileDialog => null!;
        public IClipboardService Clipboard { get; } = new FakeSelection();
        public string DefaultFontFamily => "Arial";
        public IReadOnlyList<string> DefaultFontFallbacks => [];
        public IWindowBackend CreateWindowBackend(Window window) => new HeadlessWindowBackend();
        public IDispatcher CreateDispatcher(nint windowHandle) => throw new NotSupportedException();
        public uint GetSystemDpi() => 96;
        public ThemeVariant GetSystemThemeVariant() => ThemeVariant.Light;
        public uint GetDpiForWindow(nint windowHandle) => 96;
        public bool EnablePerMonitorDpiAwareness() => false;
        public int GetSystemMetricsForDpi(int nIndex, uint dpi) => 0;
        public void Run(Application app, Window? mainWindow) => onRun();
        public void Quit(Application app) { }
        public void DoEvents() { }
        public void Dispose() { }
    }
}
