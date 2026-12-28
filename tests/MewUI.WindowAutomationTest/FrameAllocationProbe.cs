using System.Diagnostics;
using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace MewUI.WindowAutomationTest;

/// <summary>Runs steady-state allocations in a dedicated application process.</summary>
internal static class FrameAllocationProbe
{
    private static bool _allocated;
    private static int _importCount;

    private static void ObserveNativeImports()
    {
        // The probe owns this process. Leave library selection to the runtime.
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            string? name = assembly.GetName().Name;
            if (name != null && (name.StartsWith("Aprillz.MewUI.Platform.", StringComparison.Ordinal) ||
                name.StartsWith("Aprillz.MewUI.Backend.", StringComparison.Ordinal) ||
                name.StartsWith("Aprillz.MewVG.", StringComparison.Ordinal)))
            {
                NativeLibrary.SetDllImportResolver(assembly, static (_, _, _) =>
                {
                    Interlocked.Increment(ref _importCount);
                    return 0;
                });
            }
        }
    }

    public static int Main()
    {
        RealAppSession.HostsLoopOnMainThread = OperatingSystem.IsMacOS();
        var run = Task.Run(async () =>
        {
            RealAppSession.StartApplication(null!);
            try
            {
                await MeasureAsync();
                return _allocated ? 1 : 0;
            }
            finally
            {
                RealAppSession.StopApplication();
            }
        });

        if (OperatingSystem.IsMacOS())
        {
            _ = run.ContinueWith(_ => RealAppSession.EndMainThreadLoop(), TaskScheduler.Default);
            RealAppSession.RunLoop();
        }

        return run.GetAwaiter().GetResult();
    }

    private static Task MeasureAsync() => CaptureScene.RunAsync(async scene =>
    {
        var settings = Application.Current.RenderLoopSettings;
        int previousCap = settings.TargetFps;
        bool wasEnabled = settings.VSyncEnabled;
        var tiles = new AllocationTiles();
        var label = new TextBlock { Text = "MewUI", Margin = new Thickness(16) };
        var root = new Grid();
        root.Children(tiles, label);
        var window = await scene.ShowAsync(root, activate: false);
        var results = new List<object>();
        bool vsync = Environment.GetEnvironmentVariable("MEWUI_STEADY_VSYNC") == "1";
        bool watchImports = Environment.GetEnvironmentVariable("MEWUI_STEADY_IMPORTS") == "1";
        if (watchImports)
            ObserveNativeImports();
        string? requested = Environment.GetEnvironmentVariable("MEWUI_AUTOMATION_BACKEND");
        string folder = Environment.GetEnvironmentVariable("MEWUI_BENCH_DIRECTORY") ?? Environment.CurrentDirectory;
        int count = int.TryParse(Environment.GetEnvironmentVariable("MEWUI_STEADY_COUNT"), out int custom) && custom > 0 ? custom : 1000;
        try
        {
            settings.TargetFps = 0;
            settings.VSyncEnabled = vsync;
            foreach (string mode in new[] { "original", "snapshot", "worker" })
            {
                foreach (bool partial in new[] { false, true })
                {
                    int importsBeforeSwitch = Volatile.Read(ref _importCount);
                    tiles.Moving = partial;
                    tiles.Width = partial ? 152 : window.ClientSize.Width;
                    tiles.Height = partial ? 45 : window.ClientSize.Height;
                    tiles.InvalidateVisual();
                    bool worker = mode == "worker";
                    window.UseRenderThread = worker;
                    window.UseFrameSnapshots = mode == "snapshot";
                    window.Invalidate();
                    await Task.Delay(320);
                    int importsAfterSwitch = Volatile.Read(ref _importCount);
                    int importsAtStart = 0;
                    int measuredImports = 0;
                    int frames = 0;
                    int renders = 0;
                    int presented = 0;
                    int captures = 0;
                    long ui = 0;
                    long all = 0;
                    long started = 0;
                    int gen0 = 0;
                    int gen1 = 0;
                    int gen2 = 0;
                    long pause = 0;
                    var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    // Use identical warmup and measurement boundaries for every mode, including the worker callback.
                    // At display cadence, warm up by elapsed time instead of waiting for thousands of refreshes.
                    int minimumWarmupFrames = vsync ? 16 : 2048;
                    int warmupFrames = 0;
                    long warmupStarted = Stopwatch.GetTimestamp();
                    long warmupBytes = GC.GetTotalAllocatedBytes(true);
                    long lastUi = 0;
                    int uiAllocationFrames = 0;
                    int firstUiAllocation = 0;
                    int delivered = 0;
                    int measuredRenders = 0;
                    int fullFrames = 0;
                    int partialFrames = 0;

                    // In the pipelined run, queue at most one more update while a present is in flight.
                    bool pipeline = worker && Environment.GetEnvironmentVariable("MEWUI_STEADY_AHEAD") == "1";
                    var dispatcher = (IDispatcherCore)window.ApplicationDispatcher!;
                    bool pending = false;
                    bool stopped = false;
                    int ahead = 0;
                    int outstandingAtStart = 0;
                    void NextFrame()
                    {
                        if (pending || stopped)
                        {
                            return;
                        }

                        if (pipeline)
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

                        pending = true;
                        tiles.Step++;
                        tiles.InvalidateVisual();
                    }

                    void Completed()
                    {
                        frames++;
                        if (warmupFrames == 0)
                        {
                            if (frames < minimumWarmupFrames || Stopwatch.GetElapsedTime(warmupStarted) < TimeSpan.FromSeconds(2))
                            {
                                NextFrame();
                                return;
                            }

                            warmupFrames = frames;
                            importsAtStart = Volatile.Read(ref _importCount);
                            warmupBytes = GC.GetTotalAllocatedBytes(true) - warmupBytes;
                            renders = 0;
                            ahead = 0;
                            outstandingAtStart = worker ? window.ThreadFramesSubmitted - window.LastPresentedThreadFrame : 0;
                            window.ResetRetainedFrameCounts();
                            presented = window.ThreadFramesPresented;
                            gen0 = GC.CollectionCount(0);
                            gen1 = GC.CollectionCount(1);
                            gen2 = GC.CollectionCount(2);
                            pause = GC.GetTotalPauseDuration().Ticks;
                            started = Stopwatch.GetTimestamp();
                            all = GC.GetTotalAllocatedBytes(true);
                            ui = lastUi = GC.GetAllocatedBytesForCurrentThread();
                        }
                        else if (frames <= warmupFrames + count)
                        {
                            if (window.HasFrameSnapshot)
                            {
                                captures++;
                            }

                            long currentUi = GC.GetAllocatedBytesForCurrentThread();
                            if (currentUi != lastUi)
                            {
                                if (uiAllocationFrames++ == 0)
                                {
                                    firstUiAllocation = frames - warmupFrames;
                                }

                                lastUi = currentUi;
                            }
                        }

                        if (frames == warmupFrames + count)
                        {
                            measuredImports = Volatile.Read(ref _importCount) - importsAtStart;
                            ui = GC.GetAllocatedBytesForCurrentThread() - ui;
                            all = GC.GetTotalAllocatedBytes(true) - all;
                            started = Stopwatch.GetTimestamp() - started;
                            gen0 = GC.CollectionCount(0) - gen0;
                            gen1 = GC.CollectionCount(1) - gen1;
                            gen2 = GC.CollectionCount(2) - gen2;
                            pause = GC.GetTotalPauseDuration().Ticks - pause;
                            delivered = window.ThreadFramesPresented - presented;
                            measuredRenders = renders;
                            fullFrames = window.RetainedFrames.Whole;
                            partialFrames = window.RetainedFrames.Partial;
                            stopped = true;
                            done.TrySetResult();
                        }
                        else if (frames < warmupFrames + count)
                        {
                            NextFrame();
                        }
                    }

                    Action<int> afterSubmission = _ => NextFrame();
                    tiles.Recorded = () =>
                    {
                        pending = false;
                        renders++;
                        if (pipeline)
                        {
                            dispatcher.Post(DispatcherPriority.Render, afterSubmission, 0);
                        }
                    };
                    window.FrameRendered += Completed;
                    try
                    {
                        NextFrame();
                        await done.Task.WaitAsync(TimeSpan.FromSeconds(vsync ? 36 + count / 20.0 : 36));
                    }
                    finally
                    {
                        stopped = true;
                        window.FrameRendered -= Completed;
                        tiles.Recorded = null;
                    }

                    var result = new
                    {
                        host = Environment.MachineName, requested, backend = window.GraphicsFactory.Backend, mode,
                        moving = partial, warmupFrames, warmupBytes, count, renders = measuredRenders, delivered, captures,
                        vsync, watchImports, switchImports = importsAfterSwitch - importsBeforeSwitch,
                        warmupImports = importsAtStart - importsAfterSwitch, measuredImports,
                        pipeline, ahead, outstandingAtStart, ui, all, uiAllocationFrames, firstUiAllocation, gen0, gen1, gen2, pause,
                        Partial = partialFrames, Whole = fullFrames,
                        thread = Environment.CurrentManagedThreadId, render = window.LastRenderThreadId,
                        direct = window.UsesDirectRenderThread, fps = count * (double)Stopwatch.Frequency / started
                    };
                    results.Add(result);
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, (requested ?? "default") + "-alloc.json"), System.Text.Json.JsonSerializer.Serialize(results));
                    _allocated |= ui != 0 || all != 0;
                    Assert.AreEqual(0, measuredImports, "Unexpected native import during steady rendering.");
                    Console.WriteLine($"{requested} {mode} moving={partial} frames={count} UI={ui} B process={all} B");
                    Assert.AreEqual(mode == "original" ? 0 : count, captures);
                    Assert.IsNull(window.RenderThreadError, window.RenderThreadError?.ToString());
                    Assert.IsGreaterThanOrEqualTo(count, measuredRenders + outstandingAtStart);
                    if (pipeline)
                    {
                        Assert.IsGreaterThan(0, ahead);
                    }

                    if (worker)
                    {
                        Assert.IsGreaterThanOrEqualTo(count, delivered);
                        Assert.AreNotEqual(Environment.CurrentManagedThreadId, window.LastRenderThreadId);
                    }
                }
            }
        }
        finally
        {
            settings.VSyncEnabled = wasEnabled;
            settings.TargetFps = previousCap;
        }
    });

    private sealed class AllocationTiles : Control
    {
        internal int Step { get; set; }
        internal bool Moving { get; set; }
        internal Action? Recorded { get; set; }

        protected override void OnRender(IGraphicsContext context)
        {
            int length = Moving ? 8 : 1200;
            int offset = Moving ? Step % 56 : 0;
            for (int index = 0; index < length; index++)
            {
                var box = new Rect(Bounds.X + offset + index % 40 * 10, Bounds.Y + index / 40 * 9, 8, 7);
                context.FillRectangle(box, Color.FromArgb(255, (byte)(index + Step), 88, 132));
            }

            Recorded?.Invoke();
        }
    }
}
