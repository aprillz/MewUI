using System.Reflection;
using System.Runtime.InteropServices;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.WindowAutomationTest;

/// <summary>
/// On macOS a window that cannot be resized keeps that through every change of its style mask (issue #327),
/// and closing the key window hands key status to a window that remains (issue #328).
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class MacWindowChromeTests
{
    private const int SETTLE_MS = 600;
    private const ulong RESIZABLE = 8;

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public Task OnMacOS_AFixedWindowIsNotResizable() => RunAsync(async () =>
    {
        var window = CreateWindow("ChromeFixed", WindowSize.Fixed(320, 200));
        try
        {
            window.Show();
            await Task.Delay(SETTLE_MS);
            Assert.IsFalse(IsResizable(window), "a fixed window was resizable");
        }
        finally
        {
            window.Close();
        }
    });

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public Task OnMacOS_AWindowFittingItsContentIsNotResizable() => RunAsync(async () =>
    {
        var window = CreateWindow("ChromeFit", WindowSize.FitContentSize(320, 200));
        try
        {
            window.Show();
            await Task.Delay(SETTLE_MS);
            Assert.IsFalse(IsResizable(window), "a window fitting its content was resizable");
        }
        finally
        {
            window.Close();
        }
    });

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public Task OnMacOS_ChangingTheSizeModeChangesWhetherTheWindowIsResizable() => RunAsync(async () =>
    {
        var window = CreateWindow("ChromeToggle", WindowSize.Fixed(320, 200));
        try
        {
            window.Show();
            await Task.Delay(SETTLE_MS);

            window.WindowSize = WindowSize.Resizable(320, 200);
            await Task.Delay(SETTLE_MS);
            Assert.IsTrue(IsResizable(window), "a resizable window was not resizable");

            window.WindowSize = WindowSize.Fixed(320, 200);
            await Task.Delay(SETTLE_MS);
            Assert.IsFalse(IsResizable(window), "a window made fixed again stayed resizable");
        }
        finally
        {
            window.Close();
        }
    });

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public Task OnMacOS_AFixedWindowExtendedIntoTheTitleBarIsNotResizable() => RunAsync(async () =>
    {
        var window = CreateWindow("ChromeExtended", WindowSize.Fixed(320, 200));
        window.ExtendClientAreaTitleBarHeight = 32;
        try
        {
            window.Show();
            await Task.Delay(SETTLE_MS);
            Assert.IsFalse(IsResizable(window), "a fixed window extended into the title bar was resizable");

            window.ExtendClientAreaTitleBarHeight = 40;
            await Task.Delay(SETTLE_MS);
            Assert.IsFalse(IsResizable(window), "changing the title bar height made a fixed window resizable");

            window.ExtendClientAreaTitleBarHeight = 0;
            await Task.Delay(SETTLE_MS);
            Assert.IsFalse(IsResizable(window), "leaving the title bar made a fixed window resizable");
        }
        finally
        {
            window.Close();
        }
    });

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public Task OnMacOS_AFixedWindowGivenBackItsBorderIsNotResizable() => RunAsync(async () =>
    {
        var window = CreateWindow("ChromeBorder", WindowSize.Fixed(320, 200));
        try
        {
            window.Show();
            await Task.Delay(SETTLE_MS);

            window.Borderless = true;
            await Task.Delay(SETTLE_MS);
            window.Borderless = false;
            await Task.Delay(SETTLE_MS);
            Assert.IsFalse(IsResizable(window), "a fixed window given back its border was resizable");
        }
        finally
        {
            window.Close();
        }
    });

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public Task OnMacOS_ClosingTheKeyWindowMakesTheRemainingWindowKey() => RunAsync(async () =>
    {
        var first = CreateWindow("ChromeCloseFirst", WindowSize.Fixed(320, 200));
        var second = CreateWindow("ChromeCloseSecond", WindowSize.Fixed(320, 200));
        try
        {
            first.Show();
            first.MoveTo(200, 200);
            await Task.Delay(SETTLE_MS);
            second.Show();
            second.MoveTo(400, 300);
            second.Activate();
            await Task.Delay(SETTLE_MS);
            Assert.IsTrue(MacOS.IsKeyWindow(MacOS.NsWindow(second)), $"the activated window was not key ({MacOS.Describe(MacOS.NsWindow(second))})");

            nint firstWindow = MacOS.NsWindow(first);
            second.Close();
            await Task.Delay(SETTLE_MS);

            Assert.IsTrue(MacOS.IsKeyWindow(firstWindow), $"the remaining window was not made key ({MacOS.Describe(firstWindow)})");
            Assert.IsTrue(first.IsActive, "the remaining window did not report itself active");
        }
        finally
        {
            second.Close();
            first.Close();
        }
    });

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public Task OnMacOS_ClosingTheKeyWindowWithItsCloseButtonMakesTheFrontmostRemainingWindowKey() => RunAsync(async () =>
    {
        var back = CreateWindow("ChromeButtonBack", WindowSize.Fixed(320, 200));
        var front = CreateWindow("ChromeButtonFront", WindowSize.Fixed(320, 200));
        var closing = CreateWindow("ChromeButtonClosing", WindowSize.Fixed(320, 200));
        try
        {
            back.Show();
            back.MoveTo(150, 150);
            await Task.Delay(SETTLE_MS);
            front.Show();
            front.MoveTo(300, 250);
            await Task.Delay(SETTLE_MS);
            closing.Show();
            closing.MoveTo(450, 350);
            closing.Activate();
            await Task.Delay(SETTLE_MS);
            Assert.IsTrue(MacOS.IsKeyWindow(MacOS.NsWindow(closing)), $"the activated window was not key ({MacOS.Describe(MacOS.NsWindow(closing))})");

            nint frontWindow = MacOS.NsWindow(front);
            MacOS.PerformClose(MacOS.NsWindow(closing));
            await Task.Delay(SETTLE_MS);

            Assert.AreEqual((nint)0, MacOS.NsWindow(closing), "the close button did not close the window");
            Assert.IsTrue(MacOS.IsKeyWindow(frontWindow), $"the frontmost remaining window was not made key ({MacOS.Describe(frontWindow)})");
        }
        finally
        {
            closing.Close();
            front.Close();
            back.Close();
        }
    });

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public Task OnMacOS_ClosingAnOwnedKeyWindowMakesTheOwnerKey() => RunAsync(async () =>
    {
        var owner = CreateWindow("ChromeOwner", WindowSize.Fixed(320, 200));
        var other = CreateWindow("ChromeOther", WindowSize.Fixed(320, 200));
        var owned = CreateWindow("ChromeOwned", WindowSize.Fixed(260, 160));
        try
        {
            owner.Show();
            owner.MoveTo(150, 150);
            await Task.Delay(SETTLE_MS);
            other.Show();
            other.MoveTo(500, 150);
            await Task.Delay(SETTLE_MS);
            owned.Show(owner);
            owned.MoveTo(250, 250);
            owned.Activate();
            await Task.Delay(SETTLE_MS);
            Assert.IsTrue(MacOS.IsKeyWindow(MacOS.NsWindow(owned)), $"the activated owned window was not key ({MacOS.Describe(MacOS.NsWindow(owned))})");

            nint ownerWindow = MacOS.NsWindow(owner);
            owned.Close();
            await Task.Delay(SETTLE_MS);

            Assert.IsTrue(MacOS.IsKeyWindow(ownerWindow), $"the owner was not made key ({MacOS.Describe(ownerWindow)})");
        }
        finally
        {
            owned.Close();
            other.Close();
            owner.Close();
        }
    });

    private static async Task RunAsync(Func<Task> body)
    {
        if (!RealAppSession.IsAvailable)
        {
            Assert.Inconclusive("Needs the real macOS application loop.");
        }

        await RealAppSession.RunAsync(body);
    }

    private static Window CreateWindow(string title, WindowSize size) => new()
    {
        Title = title,
        StartupLocation = WindowStartupLocation.Manual,
        WindowSize = size,
        Content = new TextBlock { Text = title },
    };

    private static bool IsResizable(Window window) => (MacOS.StyleMask(MacOS.NsWindow(window)) & RESIZABLE) != 0;

    private static class MacOS
    {
        private const string OBJC = "/usr/lib/libobjc.A.dylib";

        public static nint NsWindow(Window window)
        {
            var backend = typeof(Window).GetProperty("Backend", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window);
            if (backend == null)
            {
                return 0;
            }
            else
            {
                return (nint)backend.GetType().GetField("_nsWindow", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(backend)!;
            }
        }

        public static ulong StyleMask(nint nsWindow) => SendULong(nsWindow, sel_registerName("styleMask"));

        public static bool IsKeyWindow(nint nsWindow) => nsWindow != 0 && SendBool(nsWindow, sel_registerName("isKeyWindow"));

        public static void PerformClose(nint nsWindow) => SendVoid(nsWindow, sel_registerName("performClose:"), 0);

        public static string Describe(nint expected)
        {
            nint app = Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
            nint key = Send(app, sel_registerName("keyWindow"));
            nint main = Send(app, sel_registerName("mainWindow"));
            bool active = SendBool(app, sel_registerName("isActive"));
            return $"expected {Title(expected)}, key {Title(key)}, main {Title(main)}, app active {active}";
        }

        private static string Title(nint nsWindow)
        {
            if (nsWindow == 0)
            {
                return "none";
            }
            else
            {
                nint title = Send(nsWindow, sel_registerName("title"));
                return title == 0 ? "untitled" : Marshal.PtrToStringUTF8(Send(title, sel_registerName("UTF8String"))) ?? "untitled";
            }
        }

        [DllImport(OBJC)] private static extern nint sel_registerName(string name);
        [DllImport(OBJC)] private static extern nint objc_getClass(string name);
        [DllImport(OBJC, EntryPoint = "objc_msgSend")] private static extern nint Send(nint receiver, nint selector);
        [DllImport(OBJC, EntryPoint = "objc_msgSend")] private static extern ulong SendULong(nint receiver, nint selector);
        [DllImport(OBJC, EntryPoint = "objc_msgSend")] private static extern void SendVoid(nint receiver, nint selector, nint argument);
        [DllImport(OBJC, EntryPoint = "objc_msgSend")] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SendBool(nint receiver, nint selector);
    }
}
