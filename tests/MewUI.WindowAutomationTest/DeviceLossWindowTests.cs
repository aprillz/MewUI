using System.Reflection;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Direct2D;

namespace MewUI.WindowAutomationTest;

/// <summary>
/// Real windows on the running loop after the GPU device is lost. Nothing asks a window to draw except the
/// loss itself, which the test reports to the backend in place of the driver.
/// </summary>
[TestClass]
public sealed class DeviceLossWindowTests
{
    private const int DEVICE_REMOVED = unchecked((int)0x887A0005);
    private const int SETTLE_MS = 600;
    private const int RECOVERY_LIMIT_MS = 3000;
    private const int ROUNDS = 6;

    private static readonly Color BODY = Color.FromRgb(193, 47, 23);

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task StaticWindows_DeviceLoss_ShowTheirContentAgain(bool reportedByWorker)
    {
        if (!OperatingSystem.IsWindows() || !RealAppSession.IsAvailable)
        {
            Assert.Inconclusive("Needs the real Win32 application loop.");
            return;
        }

        await RealAppSession.RunAsync(async () =>
        {
            var windows = new[] { NewWindow(transparent: false, new Body()), NewWindow(transparent: true, new Body()) };
            var frames = new int[windows.Length];
            try
            {
                for (int index = 0; index < windows.Length; index++)
                {
                    int slot = index;
                    windows[index].FrameRendered += () => frames[slot]++;
                    windows[index].Show();
                    windows[index].MoveTo(100 + index * 320, 100);
                }

                await Task.Delay(SETTLE_MS);
                var report = LossReporter(windows[0]);
                for (int round = 0; round < ROUNDS; round++)
                {
                    var idle = (int[])frames.Clone();
                    await Task.Delay(SETTLE_MS / 3);
                    CollectionAssert.AreEqual(idle, frames, $"round {round}: a window that shows nothing new kept drawing");

                    if (reportedByWorker)
                    {
                        await Task.Run(report);
                    }
                    else
                    {
                        report();
                    }

                    for (int waited = 0; waited < RECOVERY_LIMIT_MS && (frames[0] == idle[0] || frames[1] == idle[1]); waited += 20)
                    {
                        await Task.Delay(20);
                    }

                    await Task.Delay(SETTLE_MS / 3);
                    for (int index = 0; index < windows.Length; index++)
                    {
                        Assert.IsGreaterThan(idle[index], frames[index], $"round {round}: window {index} drew no frame by itself");
                        AssertShowsBody(windows[index], $"round {round}: window {index}");
                    }
                }
            }
            finally
            {
                foreach (var window in windows)
                {
                    window.Close();
                }
            }
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task EveryFrameLost_IsRetriedSlowlyAndRecovers(bool byAForeignResource)
    {
        if (!OperatingSystem.IsWindows() || !RealAppSession.IsAvailable)
        {
            Assert.Inconclusive("Needs the real Win32 application loop.");
            return;
        }

        await RealAppSession.RunAsync(async () =>
        {
            var body = new Body();
            var window = NewWindow(transparent: false, body);
            int frames = 0;
            window.FrameRendered += () => frames++;
            try
            {
                window.Show();
                window.MoveTo(100, 100);
                await Task.Delay(SETTLE_MS);

                var report = LossReporter(window);
                Action<IGraphicsContext> loseFrame = _ => report();
                if (byAForeignResource)
                {
                    var stale = MakeImageOfALostDevice(window, report);
                    await Task.Delay(SETTLE_MS);
                    loseFrame = context => context.DrawImage(stale, new Rect(0, 0, 8, 8));
                }

                int idle = frames;
                int attempts = 0;
                void CountAttempt(object? sender, GpuInteropInvalidatedEventArgs args) => attempts++;
                var source = (IGpuInteropInvalidationSource)window.GraphicsFactory;

                // Every lost frame is announced once.
                source.GpuInteropInvalidated += CountAttempt;
                body.OnDraw = loseFrame;
                body.InvalidateVisual();
                await Task.Delay(2500);

                Assert.AreEqual(idle, frames, "a lost frame was reported as shown");
                source.GpuInteropInvalidated -= CountAttempt;
                Assert.IsTrue(attempts is >= 4 and <= 8, $"{attempts} attempts in 2.5 s");

                body.OnDraw = null;
                await Task.Delay(1500);
                Assert.IsGreaterThan(idle, frames, "the window did not recover once its frames stopped failing");
                AssertShowsBody(window, "after recovery");
            }
            finally
            {
                body.OnDraw = null;
                window.Close();
            }
        });
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task ThreadedWindow_DeviceLoss_RecoversOnWorker(bool failWorkerPresent, bool keepUpdating)
    {
        if (!OperatingSystem.IsWindows() || !RealAppSession.IsAvailable)
        {
            Assert.Inconclusive("Needs the real Win32 application loop.");
            return;
        }

        await RealAppSession.RunAsync(async () =>
        {
            var body = new Body();
            var window = NewWindow(transparent: false, body);
            window.UseRenderThread = failWorkerPresent;
            int frames = 0;
            window.FrameRendered += () => frames++;
            try
            {
                window.Show();
                window.MoveTo(100, 100);
                await Task.Delay(SETTLE_MS);
                if (window.GraphicsFactory is not Direct2DGraphicsFactory)
                {
                    Assert.Inconclusive("Needs a Direct2D window.");
                    return;
                }

                if (!failWorkerPresent)
                {
                    // Transfer a window that previously used a retained surface on the UI device.
                    window.UseRenderThread = true;
                    body.InvalidateVisual();
                    Assert.IsTrue(await CaptureScene.WaitUntilAsync(() => window.ThreadFramesPresented > 0));
                    await Task.Delay(SETTLE_MS / 3);
                }

                Assert.IsTrue(window.UsesDirectRenderThread);
                Assert.IsGreaterThan(0, window.ThreadFramesPresented);
                int idle = frames;
                int shown = window.ThreadFramesPresented;
                int thread = window.LastRenderThreadId;
                int generation = window.DeviceGeneration;
                var expected = BODY;
                if (failWorkerPresent)
                {
                    // Inject the driver result after EndDraw on the actual private device.
                    var target = ReadField(window, "_windowThread");
                    var renderer = ReadField(target, "_renderer");
                    var context = ReadField(renderer, "_context");
                    var device = (IRenderDevice)ReadField(renderer, "_factory");
                    var original = device.RenderIdentity;
                    var present = context.GetType().GetField("_onPresentTarget", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var show = (Func<int>)present.GetValue(context)!;
                    int attempts = 0;
                    int blocked = 1;
                    int reportingThread = 0;
                    int InjectLoss()
                    {
                        if (Volatile.Read(ref blocked) == 0)
                        {
                            return show();
                        }

                        reportingThread = Environment.CurrentManagedThreadId;
                        Interlocked.Increment(ref attempts);
                        return DEVICE_REMOVED;
                    }

                    present.SetValue(context, (Func<int>)InjectLoss);
                    expected = Color.FromRgb(47, 193, 23);
                    body.Fill = expected;
                    using var updates = new DispatcherTimer(TimeSpan.FromMilliseconds(10));
                    if (keepUpdating)
                    {
                        updates.Tick += body.InvalidateVisual;
                        updates.Start();
                    }

                    body.InvalidateVisual();
                    await Task.Delay(2500);
                    updates.Stop();
                    Volatile.Write(ref blocked, 0);
                    Assert.AreEqual(idle, frames, "A failed Present raised FrameRendered.");
                    Assert.AreEqual(shown, window.ThreadFramesPresented);
                    Assert.IsTrue(attempts is >= 4 and <= 8, $"{attempts} attempts in 2.5 s");
                    Assert.AreEqual(thread, reportingThread);
                    Assert.AreNotEqual(original, device.RenderIdentity);
                }
                else
                {
                    await Task.Run(LossReporter(window));
                    Assert.IsGreaterThan(generation, window.DeviceGeneration);
                }

                for (int waited = 0; waited < RECOVERY_LIMIT_MS && frames == idle; waited += 20)
                {
                    await Task.Delay(20);
                }

                Assert.IsNull(window.RenderThreadError, window.RenderThreadError?.ToString());
                Assert.IsTrue(window.UsesDirectRenderThread);
                Assert.IsGreaterThan(idle, frames);
                Assert.IsGreaterThan(shown, window.ThreadFramesPresented);
                Assert.AreEqual(failWorkerPresent, thread == window.LastRenderThreadId);
                await Task.Delay(SETTLE_MS / 3);
                AssertShowsBody(window, "after threaded recovery", expected);
            }
            finally
            {
                window.Close();
                await window.RenderThreadStopped.WaitAsync(TimeSpan.FromSeconds(5));
            }
        });

        static object ReadField(object owner, string name)
            => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
    }

    private static Window NewWindow(bool transparent, UIElement content) => new()
    {
        Title = "DeviceLoss",
        StartupLocation = WindowStartupLocation.Manual,
        AllowsTransparency = transparent,
        Background = transparent ? Color.Transparent : Color.FromRgb(255, 255, 255),
        Padding = new Thickness(0),
        WindowSize = WindowSize.Fixed(280, 200),
        Content = content,
    };

    private static Action LossReporter(Window window)
    {
        var factory = window.GraphicsFactory;
        var report = factory.GetType().GetMethod(
            "NotifyGpuDeviceLost", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(int)]);
        if (report == null)
        {
            Assert.Inconclusive($"{factory.Backend} does not report a lost device.");
        }

        return () => _ = report!.Invoke(factory, [DEVICE_REMOVED]);
    }

    private static IImage MakeImageOfALostDevice(Window window, Action reportLoss)
    {
        if (window.GraphicsFactory is not Direct2DGraphicsFactory factory)
        {
            Assert.Inconclusive("Only Direct2D tells the resources of two devices apart.");
            return null!;
        }

        var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(8, 8, 1.0, hasAlpha: true));
        var bitmap = (nint)surface.GetType().GetProperty("Bitmap", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(surface)!;
        var image = factory.CreateImageFromNativeBitmap(bitmap, 8, 8);
        reportLoss();
        return image;
    }

    private static void AssertShowsBody(Window window, string when, Color? color = null)
    {
        var expected = color ?? BODY;
        var shown = ScreenCapture.OfClientArea(window.Handle);
        var (blue, green, red, _) = shown.At(shown.Width / 2, shown.Height / 2);
        Assert.AreEqual((expected.R, expected.G, expected.B), (red, green, blue), $"{when} does not show its content");
    }

    private sealed class Body : Control
    {
        public Color Fill { get; set; } = BODY;
        public Action<IGraphicsContext>? OnDraw { get; set; }

        protected override void OnRender(IGraphicsContext context)
        {
            context.FillRectangle(Bounds, Fill);
            OnDraw?.Invoke(context);
        }
    }
}
