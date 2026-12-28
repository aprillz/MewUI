using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Core;

/// <summary>
/// An application in System mode follows every change of the platform's setting, whatever mode it was in before,
/// and is told only of a setting that differs from the one in effect.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SystemThemeTests
{
    [TestMethod]
    public void AChangeAfterReturningToSystem_IsFollowed()
    {
        Run((app, host) =>
        {
            app.SetTheme(ThemeVariant.System);
            app.SetTheme(ThemeVariant.Light);
            host.Change(ThemeVariant.Dark);
            Assert.IsFalse(app.Theme.IsDark, "a pinned mode moved with the system");

            app.SetTheme(ThemeVariant.System);
            Assert.IsTrue(app.Theme.IsDark);

            host.Change(ThemeVariant.Light);
            Assert.IsFalse(app.Theme.IsDark, "the first change after returning to System was missed");
        });
    }

    [TestMethod]
    public void ANotificationWithoutAChange_BroadcastsNothing()
    {
        Run((app, host) =>
        {
            app.SetTheme(ThemeVariant.System);
            app.SetAccent(Color.FromRgb(200, 40, 40));
            app.SetMetrics(app.Theme.Metrics with { BaseControlHeight = 40 });
            int changes = 0;
            app.ThemeChanged += (_, _) => changes++;

            host.Change(ThemeVariant.Light);
            Assert.AreEqual(0, changes);

            host.Change(ThemeVariant.Dark);
            Assert.AreEqual(1, changes);
        });
    }

    [TestMethod]
    public void RepeatedNotificationsWithoutAChange_DoNotAllocatePerPoll()
    {
        Run((app, host) =>
        {
            app.SetTheme(ThemeVariant.System);
            for (int index = 0; index < 200; index++)
                host.Change(ThemeVariant.Light);

            const int POLLS = 2048;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < POLLS; index++)
                host.Change(ThemeVariant.Light);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.IsLessThan(POLLS, allocated, $"Allocated {allocated} bytes over {POLLS} unchanged theme notifications.");
        });
    }

    private static void Run(Action<Application, SystemHost> body)
    {
        TestPlatformHosts.EnsureRegistered();
        TestPlatformHosts.Queue.Enqueue(new SystemHost(body));
        Application.Run(new Window());
    }

    private sealed class SystemHost(Action<Application, SystemHost> body) : IPlatformHost
    {
        private ThemeVariant _variant = ThemeVariant.Light;

        public void Change(ThemeVariant variant)
        {
            _variant = variant;
            Application.Current.NotifySystemThemeChanged();
        }

        public IMessageBoxService MessageBox => null!;
        public IFileDialogService FileDialog => null!;
        public IClipboardService Clipboard => null!;
        public string DefaultFontFamily => "Arial";
        public IReadOnlyList<string> DefaultFontFallbacks => [];
        public IWindowBackend CreateWindowBackend(Window window) => throw new NotSupportedException();
        public IDispatcher CreateDispatcher(nint windowHandle) => throw new NotSupportedException();
        public uint GetSystemDpi() => 96;
        public ThemeVariant GetSystemThemeVariant() => _variant;
        public uint GetDpiForWindow(nint windowHandle) => 96;
        public bool EnablePerMonitorDpiAwareness() => false;
        public int GetSystemMetricsForDpi(int nIndex, uint dpi) => 0;
        public void Run(Application app, Window? mainWindow) => body(app, this);
        public void Quit(Application app) { }
        public void DoEvents() { }
        public void Dispose() { }
    }
}
