using System.Reflection;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A menu opened at a point stays where it opened while its window moves, and a submenu opens against the menu
/// it belongs to, not against where the window has gone.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ContextMenuScreenPinTests
{
    private static readonly Point START = new(100, 100);
    private static readonly Point MOVED = new(340, 260);

    [TestMethod]
    public void ASubmenuOpenedAfterTheWindowMoved_OpensWhereItWouldHaveWithoutTheMove()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Inconclusive("GDI backend is Windows-only."); return; }

        var still = OpenMenus(MenuPlacement.Pointer, START);
        var moved = OpenMenus(MenuPlacement.Pointer, MOVED);

        Assert.HasCount(3, still);
        Assert.HasCount(3, moved);
        for (int level = 0; level < still.Count; level++)
        {
            Assert.IsNotNull(still[level].Position, $"menu level {level} was not placed");
            Assert.AreEqual(still[level].Position, moved[level].Position, $"menu level {level} went with the window");
            Assert.AreEqual(START, moved[level].PinnedOrigin, $"menu level {level} is placed against another origin than the first menu");
        }
    }

    [TestMethod]
    public void ASubmenuOfAMenuThatFollowsItsTarget_IsNotPinnedEither()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Inconclusive("GDI backend is Windows-only."); return; }

        var menus = OpenMenus(MenuPlacement.Below, START);

        Assert.HasCount(3, menus);
        for (int level = 0; level < menus.Count; level++)
        {
            Assert.IsNull(menus[level].PinnedOrigin, $"menu level {level} is pinned to the screen");
        }
    }

    private sealed record OpenMenu((int X, int Y)? Position, Point? PinnedOrigin);

    // Opens a menu with the window at START, moves the window to windowOrigin, then opens two nested submenus.
    private static List<OpenMenu> OpenMenus(MenuPlacement placement, Point windowOrigin)
    {
        TestPlatformHosts.EnsureRegistered();

        var backend = new HeadlessWindowBackend { ClientOrigin = START };
        var target = new Border { Width = 300, Height = 100, VerticalAlignment = VerticalAlignment.Top };
        var window = new Window { Content = target };
        window.AttachBackend(backend);
        window.SetClientSizeDip(800, 600);

        var result = new List<OpenMenu>();
        TestPlatformHosts.Queue.Enqueue(new RunHost((_, mainWindow) =>
        {
            mainWindow.PerformLayout();
            var menu = new ContextMenu(new Menu().SubMenu("More", new Menu().SubMenu("Deeper", new Menu().Item("One"))))
            {
                Placement = placement,
            };
            menu.Show(target);
            mainWindow.PerformLayout();

            backend.ClientOrigin = windowOrigin;
            mainWindow.SendKeyDown(Key.Down);
            mainWindow.SendKeyDown(Key.Right);
            mainWindow.PerformLayout();
            mainWindow.SendKeyDown(Key.Right);
            mainWindow.PerformLayout();

            foreach (var entry in Entries(mainWindow))
            {
                var surface = (HeadlessWindowBackend)entry.NativeWindow!.Backend!;
                result.Add(new OpenMenu(surface.PositionPx, entry.PinnedClientOrigin));
            }

            mainWindow.CloseAllPopups();
        }));

        bool preferredNative = PopupManager.PreferNativePopups;
        PopupManager.PreferNativePopups = true;
        try
        {
            Application.Run(window);
        }
        finally
        {
            PopupManager.PreferNativePopups = preferredNative;
        }

        return result;
    }

    private static List<PopupEntry> Entries(Window window)
    {
        var manager = typeof(Window).GetField("_popupManager", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        return (List<PopupEntry>)typeof(PopupManager).GetField("_popups", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(manager)!;
    }

    private sealed class RunHost(Action<Application, Window> onRun) : IPlatformHost
    {
        public IMessageBoxService MessageBox => null!;
        public IFileDialogService FileDialog => null!;
        public IClipboardService Clipboard => null!;
        public string DefaultFontFamily => "Arial";
        public IReadOnlyList<string> DefaultFontFallbacks => [];
        public IWindowBackend CreateWindowBackend(Window window) => new HeadlessWindowBackend();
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
