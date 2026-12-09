using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// Metrics set while the application runs reach the controls already shown, the ones made later, and the themes
/// a later mode or accent change builds.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ThemeMetricsChangeTests
{
    [TestMethod]
    public void SetMetrics_ResizesControlsAndOutlivesModeAndAccentChanges()
    {
        TestPlatformHosts.EnsureRegistered();

        var button = new Button().Content("Button");
        var list = new ListBox { Height = 120 }.Items("Red", "Green");
        var panel = new StackPanel().Vertical().Children(button, list);
        var window = new Window { Content = panel };
        window.AttachBackend(new HeadlessWindowBackend());
        window.SetClientSizeDip(400, 400);

        double startHeight = 0;
        double tallHeight = 0;
        double afterModeHeight = 0;
        double afterAccentHeight = 0;
        double listRow = 0;
        double laterRow = 0;

        TestPlatformHosts.Queue.Enqueue(new RunHost((app, mainWindow) =>
        {
            mainWindow.PerformLayout();
            startHeight = button.Bounds.Height;

            app.SetMetrics(app.Theme.Metrics with { BaseControlHeight = 40 });
            mainWindow.PerformLayout();
            tallHeight = button.Bounds.Height;
            listRow = RowHeight(list, "Red");

            app.SetTheme(ThemeVariant.Dark);
            mainWindow.PerformLayout();
            afterModeHeight = button.Bounds.Height;

            app.SetAccent(Accent.Green);
            mainWindow.PerformLayout();
            afterAccentHeight = button.Bounds.Height;

            var later = new ListBox { Height = 120 }.Items("Blue");
            panel.Add(later);
            mainWindow.PerformLayout();
            laterRow = RowHeight(later, "Blue");
        }));

        Application.Run(window);

        Assert.AreEqual(28, startHeight);
        Assert.AreEqual(40, tallHeight, "a shown control did not follow the new metrics");
        Assert.AreEqual(38, listRow, "a shown list kept its old row height");
        Assert.AreEqual(40, afterModeHeight, "a mode change dropped the metrics");
        Assert.AreEqual(40, afterAccentHeight, "an accent change dropped the metrics");
        Assert.AreEqual(38, laterRow, "a list made after the change did not take the metrics");
    }

    private static double RowHeight(Element root, string text)
    {
        var block = (TextBlock)VisualTree.Find(root, element => element is TextBlock found && found.Text == text)!;
        return ((UIElement)block.Parent!).Bounds.Height;
    }

    private sealed class RunHost(Action<Application, Window> onRun) : IPlatformHost
    {
        public IMessageBoxService MessageBox => null!;
        public IFileDialogService FileDialog => null!;
        public IClipboardService Clipboard => null!;
        public string DefaultFontFamily => "Arial";
        public IReadOnlyList<string> DefaultFontFallbacks => [];
        public IWindowBackend CreateWindowBackend(Window window) => throw new NotSupportedException();
        public IDispatcher CreateDispatcher(nint windowHandle) => throw new NotSupportedException();
        public uint GetSystemDpi() => 96;
        public ThemeVariant GetSystemThemeVariant() => ThemeVariant.Light;
        public uint GetDpiForWindow(nint windowHandle) => 96;
        public bool EnablePerMonitorDpiAwareness() => false;
        public int GetSystemMetricsForDpi(int nIndex, uint dpi) => 0;
        public void Run(Application app, Window? mainWindow) => onRun(app, mainWindow!);
        public void Quit(Application app) { }
        public void DoEvents() { }
        public void Dispose() { }
    }
}
