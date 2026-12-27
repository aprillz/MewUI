using System.Reflection;
using System.Runtime.InteropServices;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.WindowAutomationTest;

/// <summary>
/// Hiding the application takes its windows off the screen without closing them: they return with it, and only a close
/// releases a window.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class MacWindowOffScreenTests
{
    private const string OBJC = "/usr/lib/libobjc.A.dylib";
    private const int SETTLE_MS = 600;

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public Task HidingTheApplication_KeepsItsWindowsOpen_AndTheyReturnWithWhatChanged() => RunOnMacAsync(async () =>
    {
        var window = NewWindow("HiddenApplication");
        int closed = 0;
        int frames = 0;
        window.Closed += () => closed++;
        window.FrameRendered += () => frames++;
        try
        {
            window.Show();
            await Task.Delay(SETTLE_MS);

            SendVoidArg(Application, Sel("hide:"), 0);
            await Task.Delay(SETTLE_MS);
            Assert.IsTrue(SendBool(Application, Sel("isHidden")), "this check needs the application hidden");
            Assert.AreEqual(0, closed, "hiding the application closed its window");

            int framesWhenHidden = frames;
            window.Background = Color.FromRgb(200, 40, 40);
            await Task.Delay(SETTLE_MS);
            Assert.AreEqual(framesWhenHidden, frames, "a hidden application drew its window");

            // Without activation, whose events would wake the loop anyway.
            Send(Application, Sel("unhideWithoutActivation"));
            await Task.Delay(SETTLE_MS);
            Assert.IsTrue(IsOnScreen(window), "the window did not return with the application");
            Assert.IsGreaterThan(framesWhenHidden, frames, "the window returned without what changed while it was hidden");
        }
        finally
        {
            SendVoidArg(Application, Sel("unhide:"), 0);
            window.Close();
        }
    });

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public Task ClosingAWindow_ReleasesIt_HoweverItLeftTheScreen() => RunOnMacAsync(async () =>
    {
        foreach (string state in new[] { "shown", "minimized", "hidden", "application hidden" })
        {
            var window = NewWindow("Closed" + state);
            int closed = 0;
            window.Closed += () => closed++;
            window.Show();
            await Task.Delay(SETTLE_MS);
            if (state == "minimized")
            {
                window.Minimize();
            }
            else if (state == "hidden")
            {
                window.Hide();
            }
            else if (state == "application hidden")
            {
                SendVoidArg(Application, Sel("hide:"), 0);
            }

            try
            {
                await Task.Delay(SETTLE_MS * 2);
                var backend = Backend(window);
                Assert.AreNotEqual((nint)0, NsWindow(backend), $"{state}: the window was released before it closed");

                window.Close();
                await Task.Delay(SETTLE_MS);
                Assert.AreEqual(1, closed, $"{state}: Closed must be raised once");
                Assert.AreEqual((nint)0, NsWindow(backend), $"{state}: the closed window was not released");
            }
            finally
            {
                SendVoidArg(Application, Sel("unhide:"), 0);
            }
        }
    });

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public Task AClosedHandlerThatOpensADialog_KeepsTheClosingWindowUntilItReturns() => RunOnMacAsync(async () =>
    {
        var window = NewWindow("OpensADialogOnClose");
        nint duringDialog = 0;
        object? backend = null;
        window.Closed += () =>
        {
            var dialog = NewWindow("OpenedOnClose");
            dialog.Loaded += () => _ = CloseSoonAsync(dialog);
            dialog.ShowDialog();
            duringDialog = NsWindow(backend!);
        };
        window.Show();
        backend = Backend(window);
        await Task.Delay(SETTLE_MS);

        window.Minimize();
        await Task.Delay(SETTLE_MS * 2);
        window.Close();
        Assert.AreNotEqual((nint)0, duringDialog, "the window was released while AppKit was still closing it");
        await Task.Delay(SETTLE_MS);
        Assert.AreEqual((nint)0, NsWindow(backend), "the closed window was not released");
    });

    private static async Task CloseSoonAsync(Window dialog)
    {
        await Task.Delay(SETTLE_MS);
        dialog.Close();
    }

    private static Window NewWindow(string title) => new()
    {
        Title = title,
        StartupLocation = WindowStartupLocation.Manual,
        WindowSize = WindowSize.Fixed(300, 180),
    };

    private static Task RunOnMacAsync(Func<Task> body)
    {
        if (!RealAppSession.IsAvailable)
        {
            Assert.Inconclusive("Needs the real macOS application loop.");
        }

        return RealAppSession.RunAsync(body);
    }

    private static object Backend(Window window)
        => typeof(Window).GetProperty("Backend", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;

    private static nint NsWindow(object backend)
        => (nint)backend.GetType().GetField("_nsWindow", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(backend)!;

    private static bool IsOnScreen(Window window) => SendBool(NsWindow(Backend(window)), Sel("isVisible"));

    private static nint Application => Send(objc_getClass("NSApplication"), Sel("sharedApplication"));

    private static nint Sel(string name) => sel_registerName(name);

    [DllImport(OBJC)] private static extern nint objc_getClass(string name);
    [DllImport(OBJC)] private static extern nint sel_registerName(string name);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")] private static extern nint Send(nint receiver, nint selector);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")] private static extern void SendVoidArg(nint receiver, nint selector, nint argument);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SendBool(nint receiver, nint selector);
}
