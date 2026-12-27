using System.Runtime.InteropServices;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.WindowAutomationTest;

/// <summary>A window opens in the state it was given before it was shown.</summary>
[TestClass]
[DoNotParallelize]
public sealed class WindowStartStateTests
{
    private const int SETTLE_MS = 1000;

    [TestMethod]
    [DataRow(WindowState.Minimized, true, false)]
    [DataRow(WindowState.Minimized, false, false)]
    [DataRow(WindowState.Maximized, true, false)]
    [DataRow(WindowState.Maximized, false, false)]
    [DataRow(WindowState.Maximized, true, true)]
    public async Task AWindowOpensInTheStateItWasGiven(WindowState state, bool centered, bool customTitleBar)
    {
        Assert.IsTrue(RealAppSession.IsAvailable, "the application loop did not start on this platform");

        await RealAppSession.RunAsync(async () =>
        {
            var window = new Window
            {
                Title = "StartState",
                StartupLocation = centered ? WindowStartupLocation.CenterScreen : WindowStartupLocation.Manual,
                WindowSize = WindowSize.Resizable(420, 260),
                WindowState = state,
                ExtendClientAreaTitleBarHeight = customTitleBar ? 32 : 0,
            };

            try
            {
                window.Show();
                await Task.Delay(SETTLE_MS);
                Assert.AreEqual(state, window.WindowState, "the window lost the state it was given");
                if (OperatingSystem.IsWindows())
                {
                    Assert.AreEqual(state == WindowState.Minimized, IsIconic(window.Handle), "the native window is not in that state");
                    Assert.AreEqual(state == WindowState.Maximized, IsZoomed(window.Handle), "the native window is not in that state");
                }

                window.WindowState = WindowState.Normal;
                await Task.Delay(SETTLE_MS);
                Assert.AreEqual(WindowState.Normal, window.WindowState, "the window did not return to its normal state");
                Assert.AreEqual(420, window.ClientSize.Width, 1, "the window did not return to the size it was given");
                Assert.AreEqual(260, window.ClientSize.Height, 1, "the window did not return to the size it was given");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsZoomed(nint window);
}
