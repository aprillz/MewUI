using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Filters;
using Aprillz.MewUI.Rendering.Retained;

namespace MewUI.WindowAutomationTest;

[TestClass]
[DoNotParallelize]
public sealed class RenderThreadTests
{
    public TestContext TestContext { get; set; } = null!;

    private static void CheckDevice(Window window)
    {
        if (!OperatingSystem.IsWindows() || window.GraphicsFactory is not IFrameDevice)
        {
            Assert.Inconclusive("Set MEWUI_AUTOMATION_BACKEND=Gdi on Windows.");
        }
    }

    private static async Task Present(Window window)
    {
        int start = window.ThreadFramesPresented;
        window.Invalidate();
        bool finished = await CaptureScene.WaitUntilAsync(() => window.ThreadFramesPresented > start || window.RenderThreadError != null);
        Assert.IsNull(window.RenderThreadError, window.RenderThreadError?.ToString());
        Assert.IsTrue(finished, $"Submitted {window.ThreadFramesSubmitted}, presented {window.ThreadFramesPresented}, detached {window.HasFrameSnapshot}");
        Assert.AreNotEqual(Environment.CurrentManagedThreadId, window.LastRenderThreadId);
    }

    private static void RequireWindowRenderer(Window window)
    {
        if (window.GraphicsFactory is not IWindowFrameDevice)
        {
            Assert.Inconclusive("Requires direct window presentation on a worker.");
        }
    }

    [TestMethod]
    public Task GpuWindow_RetiresOnResizeAndRestart() => CaptureScene.RunAsync(async scene =>
    {
        var tiles = new Tiles();
        var window = await scene.ShowAsync(tiles, activate: false);
        RequireWindowRenderer(window);
        window.UseRenderThread = true;
        await Present(window);
        int first = window.LastPresentedThreadFrame;
        int thread = window.LastRenderThreadId;
        tiles.Step++;
        tiles.InvalidateVisual();
        await Present(window);
        Assert.AreEqual(thread, window.LastRenderThreadId);
        Assert.IsGreaterThan(first, window.LastPresentedThreadFrame);

        var previous = window.RenderThreadStopped;
        // AppKit can already present the resized window before the stop continuation runs.
        // Observe the replacement worker from the resize itself. An idle pulse may be skipped.
        int beforeResize = window.ThreadFramesPresented;
        window.WindowSize = WindowSize.Fixed(510, 360);
        Assert.IsTrue(await CaptureScene.WaitUntilAsync(() => previous != window.RenderThreadStopped));
        await window.RenderThreadStopped.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsTrue(await CaptureScene.WaitUntilAsync(() =>
            window.ThreadFramesPresented > beforeResize && window.LastRenderThreadId != thread),
            $"Resize did not present on a replacement worker. Presented {window.ThreadFramesPresented}, thread {window.LastRenderThreadId}");
        Assert.IsNull(window.RenderThreadError, window.RenderThreadError?.ToString());
        Assert.AreNotEqual(Environment.CurrentManagedThreadId, window.LastRenderThreadId);
        previous = window.RenderThreadStopped;
        window.UseRenderThread = false;
        window.Invalidate();
        Assert.IsTrue(await CaptureScene.WaitUntilAsync(() => previous != window.RenderThreadStopped));
        await window.RenderThreadStopped.WaitAsync(TimeSpan.FromSeconds(5));
        window.UseRenderThread = true;
        await Present(window);
        window.InvalidateRenderDevice();
        await window.RenderThreadStopped.WaitAsync(TimeSpan.FromSeconds(5));
        await Present(window);
        Assert.IsTrue(await window.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.IsTrue(window.RenderThreadStopped.IsCompletedSuccessfully, "The worker must stop before native window destruction.");
        Assert.IsNull(window.LastFrameSnapshot);
        Assert.IsNull(window.RenderThreadError);
    });

    [TestMethod]
    public Task GpuWindow_DrawsFirstFrameWithTopLeftOrigin() => CaptureScene.RunAsync(async scene =>
    {
        string renderSwitch = $"Aprillz.MewUI.{Application.Current.GraphicsFactory.Backend}.UseRenderThread";
        bool original = AppContext.TryGetSwitch(renderSwitch, out bool enabled) && enabled;
        AppContext.SetSwitch(renderSwitch, true);
        try
        {
            var window = await scene.ShowAsync(new OrientationPattern(), activate: false);
            RequireWindowRenderer(window);
            Assert.IsTrue(await CaptureScene.WaitUntilAsync(() =>
                window.ThreadFramesPresented != 0 || window.RenderThreadError != null));
            Assert.IsNull(window.RenderThreadError, window.RenderThreadError?.ToString());
            Assert.IsTrue(window.UsesDirectRenderThread);
            Assert.IsTrue(await CaptureScene.WaitUntilAsync(() =>
            {
                var top = WindowPixel.Sample(window, new Point(50, 40));
                var bottom = WindowPixel.Sample(window, new Point(50, 245));
                return top.R > 180 && top.B < 80 && bottom.B > 180 && bottom.R < 80;
            }), "The first frame must show red above blue.");
        }
        finally
        {
            AppContext.SetSwitch(renderSwitch, original);
        }
    });

    [TestMethod]
    public Task GpuWindow_UncappedLoopWaitsForChangesAndWakesForDamage() => CaptureScene.RunAsync(async scene =>
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Requires the Win32 message loop.");
        }

        var fill = new Border { Background = Color.Black };
        var window = await scene.ShowAsync(fill, activate: false);
        RequireWindowRenderer(window);
        window.UseRenderThread = true;
        await Present(window);

        var loop = Application.Current.RenderLoopSettings;
        bool sync = loop.VSyncEnabled;
        int cap = loop.TargetFps;
        bool continuous = loop.Continuous;
        try
        {
            loop.VSyncEnabled = false;
            loop.TargetFps = 0;
            loop.Continuous = false;
            await Task.Delay(100);
            int skipped = window.PresentCounts.Skipped;
            int presented = window.ThreadFramesPresented;
            await Task.Delay(100);
            Assert.AreEqual(skipped, window.PresentCounts.Skipped, "An idle pulse must not recapture a clean scene.");

            fill.Background = Color.White;
            Assert.IsTrue(await CaptureScene.WaitUntilAsync(() => window.ThreadFramesPresented > presented));
            Assert.IsNull(window.RenderThreadError);

            loop.Continuous = true;
            Assert.IsTrue(await CaptureScene.WaitUntilAsync(() => window.PresentCounts.Skipped > skipped));
        }
        finally
        {
            loop.Continuous = continuous;
            loop.TargetFps = cap;
            loop.VSyncEnabled = sync;
        }
    });

    [TestMethod]
    public Task GpuWindow_IdlePulsesDoNotResubmitAndExposurePresentsAgain() => CaptureScene.RunAsync(async scene =>
    {
        var window = await scene.ShowAsync(new Border { Background = Color.Black }, activate: false);
        RequireWindowRenderer(window);
        window.UseRenderThread = true;
        await Present(window);
        int submitted = window.ThreadFramesSubmitted;
        int skipped = window.PresentCounts.Skipped;
        window.Invalidate();
        Assert.IsTrue(await CaptureScene.WaitUntilAsync(() => window.PresentCounts.Skipped > skipped));
        Assert.AreEqual(submitted, window.ThreadFramesSubmitted);
        window.NotePresentedFrameLost();
        await Present(window);
        Assert.IsGreaterThan(submitted, window.ThreadFramesSubmitted);
    });

    private sealed class OrientationPattern : Control
    {
        protected override void OnRender(IGraphicsContext context)
        {
            context.FillRectangle(Bounds, Color.FromRgb(32, 48, 220));
            context.FillRectangle(new Rect(Bounds.X, Bounds.Y, Bounds.Width, 100), Color.FromRgb(220, 48, 32));
        }
    }

    [TestMethod]
    public Task GpuWindow_ChangesVisibleClientPixels() => CaptureScene.RunAsync(async scene =>
    {
        var fill = new Border { Background = Color.FromArgb(255, 48, 144, 96) };
        var window = await scene.ShowAsync(fill, activate: false);
        RequireWindowRenderer(window);
        (byte B, byte G, byte R, byte A) Sample() => WindowPixel.Sample(window, new Point(160, 140));
        var initial = Sample();
        void ReportPixel(string step)
        {
            if (OperatingSystem.IsWindows())
            {
                var screen = window.ClientToScreen(new Point(160, 140));
                var desktop = ScreenCapture.OfScreen((int)screen.X, (int)screen.Y, 1, 1).At(0, 0);
                string? directory = Environment.GetEnvironmentVariable("MEWUI_BENCH_DIRECTORY");
                if (!string.IsNullOrEmpty(directory))
                {
                    File.AppendAllText(Path.Combine(directory, "pixels.log"),
                        $"{step}: window {Sample()} desktop {desktop} at {screen}{Environment.NewLine}");
                }
            }
        }
        ReportPixel("Before");
        window.UseRenderThread = true;
        await Present(window);
        Assert.IsTrue(window.UsesDirectRenderThread);
        bool green = await CaptureScene.WaitUntilAsync(() =>
        {
            var pixel = Sample();
            return pixel.G > 110 && pixel.R < 90 && pixel.B < 130;
        });
        ReportPixel("Worker");
        Assert.IsTrue(green, $"Before {initial}, worker {Sample()}");
        var first = Sample();
        fill.Background = Color.FromArgb(255, 198, 74, 60);
        await Present(window);
        bool changed = await CaptureScene.WaitUntilAsync(() =>
        {
            var pixel = Sample();
            return pixel.R > 165 && pixel.G < 110 && pixel.B < 100;
        });
        ReportPixel("Updated");
        Assert.IsTrue(first.G > 110 && first.R < 90 && changed,
            $"Screen samples: initial {initial}, first {first}, last {Sample()}");
    });

    [TestMethod]
    public Task ThreadedWindow_ReplaysAndRetiresTargets() => CaptureScene.RunAsync(async scene =>
    {
        var label = new TextBlock { Text = "MewUI 렌더링 123", Margin = new Thickness(18) };
        var fill = new Border { Background = Color.FromArgb(255, 48, 144, 96), Child = label };
        var window = await scene.ShowAsync(fill, activate: false);
        CheckDevice(window);
        var baseline = ScreenCapture.OfClientArea(window.Handle);
        window.UseRenderThread = true;
        await Present(window);
        await Task.Delay(90);
        var threaded = ScreenCapture.OfClientArea(window.Handle);
        Assert.AreEqual(baseline.Width, threaded.Width);
        Assert.AreEqual(baseline.Height, threaded.Height);
        Assert.IsTrue(baseline.Bgra.AsSpan().SequenceEqual(threaded.Bgra), "The window changed on switching to thread replay.");
        fill.Background = Color.FromArgb(255, 198, 74, 60);
        label.Text = "Updated";
        await Present(window);
        await Task.Delay(100);
        var updated = ScreenCapture.OfClientArea(window.Handle);
        Assert.AreNotEqual(baseline.At(baseline.Width / 2, baseline.Height / 2), updated.At(updated.Width / 2, updated.Height / 2));
        var beforeResize = window.RenderThreadStopped;
        window.WindowSize = WindowSize.Fixed(504, 348);
        await Task.Delay(180);
        await Present(window);
        Assert.AreNotSame(beforeResize, window.RenderThreadStopped);
        await window.RenderThreadStopped.WaitAsync(TimeSpan.FromSeconds(5));
        uint dpi = window.Dpi;
        window.SetDpi(dpi + 24);
        window.SetDpi(dpi);
        await window.RenderThreadStopped.WaitAsync(TimeSpan.FromSeconds(5));
        await Present(window);
        int generation = window.DeviceGeneration;
        window.InvalidateRenderDevice();
        await window.RenderThreadStopped.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(generation + 1, window.DeviceGeneration);
        await Present(window);
        Assert.IsTrue(await window.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5)));
        await window.RenderThreadStopped.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsTrue(window.IsClosed);
        Assert.IsNull(window.LastFrameSnapshot);
        Assert.IsNull(window.RetainedStatistics);
    });

    [TestMethod]
    public Task ThreadedWindow_RestartUsesLatestTreeAfterChildRemoval() => CaptureScene.RunAsync(async scene =>
    {
        var child = new Border { Background = Color.FromArgb(255, 190, 42, 61), Width = 100, Height = 60 };
        var root = new Border { Background = Color.FromArgb(255, 36, 42, 47), Child = child };
        var window = await scene.ShowAsync(root, activate: false);
        CheckDevice(window);

        async Task RenderSynchronously()
        {
            var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Complete() => rendered.TrySetResult();
            window.FrameRendered += Complete;
            try
            {
                window.Invalidate();
                await rendered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                window.FrameRendered -= Complete;
            }
        }

        window.UseRenderThread = true;
        await Present(window);
        var beforeStop = window.RenderThreadStopped;
        window.UseRenderThread = false;
        await RenderSynchronously();
        // A restarted worker can reuse the previous managed thread ID.
        Assert.AreNotSame(beforeStop, window.RenderThreadStopped);
        await window.RenderThreadStopped.WaitAsync(TimeSpan.FromSeconds(5));
        int stoppedCount = window.ThreadFramesPresented;
        // FrameRendered completes the present. DWM may still expose the preceding image to PrintWindow.
        double scale = window.GetDpi() / 96.0;
        int x = (int)((child.Bounds.X + child.Bounds.Width / 2) * scale);
        int y = (int)((child.Bounds.Y + child.Bounds.Height / 2) * scale);
        async Task<ScreenCapture> CaptureWhenVisible(byte red, byte green, byte blue)
        {
            ScreenCapture capture = null!;
            bool visible = await CaptureScene.WaitUntilAsync(() =>
            {
                capture = ScreenCapture.OfClientArea(window.Handle);
                var pixel = capture.At(x, y);
                return pixel.R == red && pixel.G == green && pixel.B == blue;
            });
            Assert.IsTrue(visible, $"Expected RGB ({red}, {green}, {blue}) at ({x}, {y}), got BGRA {capture.At(x, y)}.");
            return capture;
        }

        var before = await CaptureWhenVisible(190, 42, 61);
        root.Child = null;
        await RenderSynchronously();
        var expected = await CaptureWhenVisible(36, 42, 47);
        Assert.IsFalse(before.Bgra.AsSpan().SequenceEqual(expected.Bgra));
        child.Background = Color.FromArgb(255, 15, 166, 33);
        child.InvalidateVisual();
        await RenderSynchronously();
        Assert.AreEqual(stoppedCount, window.ThreadFramesPresented);
        Assert.IsNull(window.LastFrameSnapshot);

        window.UseRenderThread = true;
        await Present(window);
        var restarted = await CaptureWhenVisible(36, 42, 47);
        Assert.IsGreaterThan(stoppedCount, window.ThreadFramesPresented);
        Assert.IsTrue(expected.Bgra.AsSpan().SequenceEqual(restarted.Bgra), "A removed visual reappeared on restart.");
    });

    private sealed class Tiles : Control
    {
        internal int Step { get; set; }
        internal Action? Recorded { get; set; }

        protected override void OnRender(IGraphicsContext context)
        {
            for (int index = 0; index < 1200; index++)
            {
                var box = new Rect(Bounds.X + index % 40 * 10, Bounds.Y + index / 40 * 9, 8, 7);
                context.FillRectangle(box, Color.FromArgb(255, (byte)(index + Step), 88, 132));
            }

            Recorded?.Invoke();
        }
    }

    [TestMethod]
    public Task ThreadedWindow_MatchesPartialUpdatesOverDenseContent() => CaptureScene.RunAsync(async scene =>
    {
        var tiles = new Tiles();
        var label = new TextBlock { Text = "MewUI 0", Margin = new Thickness(16),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var root = new Grid();
        root.Children(tiles, label);
        var window = await scene.ShowAsync(root, activate: false);
        CheckDevice(window);
        var baseline = ScreenCapture.OfClientArea(window.Handle);
        window.UseFrameSnapshots = true;
        window.Invalidate();
        await Task.Delay(150);
        var synchronous = ScreenCapture.OfClientArea(window.Handle);
        Assert.IsNotNull(window.LastFrameSnapshot);
        Assert.IsTrue(synchronous.Bgra.AsSpan().SequenceEqual(baseline.Bgra), "Synchronous replay changed dense content.");
        window.UseFrameSnapshots = false;
        window.UseRenderThread = true;
        await Present(window);
        for (int index = 1; index <= 8; index++)
        {
            label.Text = $"MewUI {index * 111}";
            await Present(window);
        }

        Assert.IsGreaterThan(0, window.ThreadPartialPresents);
        await Task.Delay(90);
        var updated = ScreenCapture.OfClientArea(window.Handle);
        Assert.IsFalse(baseline.Bgra.AsSpan().SequenceEqual(updated.Bgra));
        window.UseRenderThread = false;
        window.Invalidate();
        await Task.Delay(160);
        await window.RenderThreadStopped.WaitAsync(TimeSpan.FromSeconds(5));
        var reference = ScreenCapture.OfClientArea(window.Handle);
        Assert.IsTrue(reference.Bgra.AsSpan().SequenceEqual(updated.Bgra), "Partial replay diverged from a complete repaint.");
    });

    [TestMethod]
    public Task HostPacedWindow_CoalescesUpdatesAndPumpsInput() => CaptureScene.RunAsync(async scene =>
    {
        var panel = new Border { Width = 320, Height = 220, Background = Color.FromRgb(240, 48, 32) };
        var window = await scene.ShowAsync(panel);
        if (!OperatingSystem.IsWindows() || window.GraphicsFactory is not IHostPacedGraphicsFactory factory)
        {
            Assert.Inconclusive("Requires a Windows backend with host frame pacing.");
            return;
        }

        const string SWITCH = "Aprillz.MewUI.MewVG.Win32.UseHostFramePacing";
        AppContext.TryGetSwitch(SWITCH, out bool previous);
        var settings = Application.Current.RenderLoopSettings;
        int target = settings.TargetFps;
        int frames = 0;
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Presented()
        {
            if (++frames == 1)
            {
                first.TrySetResult();
            }
            else
            {
                second.TrySetResult();
            }
        }

        try
        {
            AppContext.SetSwitch(SWITCH, true);
            Assert.IsTrue(factory.UseHostFramePacing);
            Assert.IsFalse(settings.IsContinuous);
            window.NotePresentedFrameLost();
            window.Invalidate();
            await Task.Delay(300);
            settings.TargetFps = 5;
            window.FrameRendered += Presented;
            window.Invalidate();
            await first.Task.WaitAsync(TimeSpan.FromSeconds(3));

            for (int index = 0; index < 12; index++)
            {
                panel.Background = Color.FromRgb(32, (byte)(208 + index), 64);
                window.Invalidate();
            }

            var input = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var dispatcher = window.ApplicationDispatcher!;
            await Task.Run(async () =>
            {
                await Task.Delay(30);
                dispatcher.BeginInvoke(DispatcherPriority.Input, () => input.TrySetResult(frames));
            });

            Assert.AreEqual(1, await input.Task.WaitAsync(TimeSpan.FromSeconds(3)), "Input waited for the next frame.");
            await second.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(350);
            Assert.AreEqual(2, frames, "An idle window kept rendering.");
        }
        finally
        {
            window.FrameRendered -= Presented;
            settings.TargetFps = target;
            AppContext.SetSwitch(SWITCH, previous);
        }
    });

    [TestMethod]
    [Timeout(150000)]
    public Task CompareFramePipelines() => CaptureScene.RunAsync(async scene =>
    {
        var loop = Application.Current.RenderLoopSettings;
        bool originalSync = loop.VSyncEnabled;
        int originalCap = loop.TargetFps;
        try
        {
            if (Environment.GetEnvironmentVariable("MEWUI_VSYNC_AB") == "off")
            {
                loop.TargetFps = 0;
                loop.VSyncEnabled = false;
            }
            await MeasurePipelines(scene);
        }
        finally
        {
            loop.VSyncEnabled = originalSync;
            loop.TargetFps = originalCap;
        }
    });

    private async Task MeasurePipelines(CaptureScene scene)
    {
        var tiles = new Tiles();
        var label = new TextBlock { Text = "MewUI", Margin = new Thickness(16) };
        var root = new Grid();
        root.Children(tiles, label);
        var window = await scene.ShowAsync(root, activate: false);
        string backend = window.GraphicsFactory.Backend;
        string? requestedBackend = Environment.GetEnvironmentVariable("MEWUI_AUTOMATION_BACKEND");
        bool supportsWorker = window.GraphicsFactory is IFrameDevice or IWindowFrameDevice;
        var probe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void ProbeRendered() => probe.TrySetResult();
        window.FrameRendered += ProbeRendered;
        try
        {
            window.UseRenderThread = true;
            tiles.InvalidateVisual();
            await probe.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            window.FrameRendered -= ProbeRendered;
            window.UseRenderThread = false;
        }

        Assert.IsNull(window.RenderThreadError, window.RenderThreadError?.ToString());
        bool workerPresented = window.ThreadFramesPresented > 0;
        Assert.AreEqual(supportsWorker, workerPresented);
        string[] modes = workerPresented
            ? ["original", "snapshot", "worker", "worker", "snapshot", "original"]
            : ["original", "snapshot", "snapshot", "original"];
        var results = new List<object>();
        using var process = Process.GetCurrentProcess();
        foreach (var mode in modes)
        {
            Console.WriteLine($"Pipeline {mode}, pass {results.Count + 1}");
            window.UseFrameSnapshots = mode == "snapshot";
            window.UseRenderThread = mode == "worker";
            window.Invalidate();
            await Task.Delay(140);
            var delays = new List<double>();
            var queue = new List<double>();
            var timer = new Stopwatch();
            long allocated = 0;
            long memory = 0;
            TimeSpan cpu = default;
            int presented = 0;
            int submissions = 0;
            int serialSnapshots = 0;
            int loadSnapshots = 0;
            const int COUNT = 100;
            for (int step = -12; step < COUNT; step++)
            {
                if (step == 0)
                {
                    process.Refresh();
                    memory = process.PrivateMemorySize64;
                    allocated = GC.GetTotalAllocatedBytes(true);
                    cpu = process.TotalProcessorTime;
                    presented = window.ThreadFramesPresented;
                    submissions = window.ThreadFramesSubmitted;
                    timer.Start();
                }

                var done = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
                long begin = Stopwatch.GetTimestamp();
                long dispatched = 0;
                int prior = window.ThreadFramesSubmitted;
                void Rendered()
                {
                    if (mode != "worker" || window.LastPresentedThreadFrame > prior)
                    {
                        done.TrySetResult(Stopwatch.GetTimestamp());
                    }
                }
                window.ApplicationDispatcher!.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    prior = window.ThreadFramesSubmitted;
                    dispatched = Stopwatch.GetTimestamp();
                    var point = new Point(16 + (step + 12) % 80, 30);
                    WindowInputRouter.MouseMove(window, point, point, false, false, false);
                    window.FrameRendered += Rendered;
                    tiles.Step = step;
                    tiles.InvalidateVisual();
                    label.Text = $"MewUI {step}";
                });
                long end = await done.Task.WaitAsync(TimeSpan.FromSeconds(3));
                window.FrameRendered -= Rendered;
                if (step >= 0)
                {
                    if (window.HasFrameSnapshot)
                    {
                        serialSnapshots++;
                    }

                    delays.Add(Stopwatch.GetElapsedTime(begin, end).TotalMilliseconds);
                    queue.Add(Stopwatch.GetElapsedTime(begin, dispatched).TotalMilliseconds);
                }
            }

            timer.Stop();
            long bytes = GC.GetTotalAllocatedBytes(true) - allocated;
            process.Refresh();
            double cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
            long privateBytes = process.PrivateMemorySize64;
            delays.Sort();
            queue.Sort();
            Assert.IsNull(window.RenderThreadError, window.RenderThreadError?.ToString());
            if (mode == "worker")
            {
                Assert.IsGreaterThanOrEqualTo(COUNT, window.ThreadFramesPresented - presented);
                Assert.AreNotEqual(Environment.CurrentManagedThreadId, window.LastRenderThreadId);
                Assert.AreEqual(window.GraphicsFactory is IWindowFrameDevice, window.UsesDirectRenderThread);
            }

            var dispatcher = window.ApplicationDispatcher!;
            int completed = 0;
            int ahead = 0;
            bool requested = false;
            bool measuring = true;
            void Produce()
            {
                if (!measuring || requested)
                {
                    return;
                }

                if (window.UseRenderThread)
                {
                    int outstanding = window.ThreadFramesSubmitted - window.LastPresentedThreadFrame;
                    if (outstanding >= 2)
                    {
                        return;
                    }

                    if (outstanding == 1)
                    {
                        ahead++;
                    }
                }

                requested = true;
                tiles.Step++;
                tiles.InvalidateVisual();
            }

            void Animate()
            {
                completed++;
                if (window.HasFrameSnapshot)
                {
                    loadSnapshots++;
                }

                Produce();
            }

            tiles.Recorded = () =>
            {
                requested = false;
                dispatcher.BeginInvoke(DispatcherPriority.Render, Produce);
            };
            window.FrameRendered += Animate;
            var underLoad = new List<double>();
            var loadTimer = Stopwatch.StartNew();
            int submitted = window.ThreadFramesSubmitted;
            int priorPresents = window.ThreadFramesPresented;
            int partial = window.ThreadPartialPresents;
            var loadCpu = process.TotalProcessorTime;
            long loadAllocation = GC.GetTotalAllocatedBytes(true);
            try
            {
                Produce();
                await Task.Run(async () =>
                {
                    for (int sample = 0; sample < COUNT; sample++)
                    {
                        await Task.Delay(5);
                        var done = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
                        long started = Stopwatch.GetTimestamp();
                        dispatcher.BeginInvoke(DispatcherPriority.Input, () => done.SetResult(Stopwatch.GetTimestamp()));
                        long dispatched = await done.Task.WaitAsync(TimeSpan.FromSeconds(3));
                        underLoad.Add(Stopwatch.GetElapsedTime(started, dispatched).TotalMilliseconds);
                    }
                });
            }
            finally
            {
                measuring = false;
                tiles.Recorded = null;
                window.FrameRendered -= Animate;
            }

            loadTimer.Stop();
            Assert.IsGreaterThan(0, completed);
            if (mode == "worker")
            {
                Assert.IsNull(window.RenderThreadError, window.RenderThreadError?.ToString());
                Assert.AreEqual(completed, window.ThreadFramesPresented - priorPresents);
                Assert.IsGreaterThan(0, ahead);
            }

            underLoad.Sort();
            process.Refresh();
            results.Add(new
            {
                mode,
                backend,
                requestedBackend,
                workerPresented,
                Application.Current.RenderLoopSettings.VSyncEnabled,
                Application.Current.RenderLoopSettings.TargetFps,
                directWorker = window.UsesDirectRenderThread,
                workerThreadId = mode == "worker" ? window.LastRenderThreadId : 0,
                uiThreadId = Environment.CurrentManagedThreadId,
                serialSnapshots,
                loadSnapshots,
                host = Environment.MachineName,
                runtime = Environment.Version.ToString(),
                architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
                dpi = window.Dpi,
                frames = COUNT,
                serialSubmissions = submitted - submissions,
                serialPresentations = mode == "worker" ? window.ThreadFramesPresented - presented - completed : 0,
                fps = COUNT / timer.Elapsed.TotalSeconds,
                cpuMsPerFrame = cpuMs / COUNT,
                allocBytesPerFrame = bytes / COUNT,
                privateMiB = privateBytes / 1048576.0,
                deltaMiB = (privateBytes - memory) / 1048576.0,
                inputP50 = delays[49],
                inputP95 = delays[94],
                inputP99 = delays[98],
                queueP95 = queue[94],
                loadFrames = completed,
                framesRequestedAhead = ahead,
                loadPartial = window.ThreadPartialPresents - partial,
                loadSubmitted = window.ThreadFramesSubmitted - submitted,
                loadFps = completed / loadTimer.Elapsed.TotalSeconds,
                loadCpuMsPerFrame = (process.TotalProcessorTime - loadCpu).TotalMilliseconds / completed,
                loadAllocBytesPerFrame = (GC.GetTotalAllocatedBytes(true) - loadAllocation) / completed,
                loadQueueP50 = underLoad[49],
                loadQueueP95 = underLoad[94],
                loadQueueP99 = underLoad[98],
            });
        }

        string file = Path.Combine(Environment.GetEnvironmentVariable("MEWUI_BENCH_DIRECTORY")
            ?? TestContext.TestRunResultsDirectory!, "render-pipelines.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(results,
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        TestContext.AddResultFile(file);
    }
}
