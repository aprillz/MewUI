using System.Diagnostics;
using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace MewUI.WindowAutomationTest;

[TestClass]
[DoNotParallelize]
public sealed class SnapshotRepaintTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task PartialFramesMatchFullRendering(bool snapshots) => CaptureScene.RunAsync(async scene =>
    {
        var first = new TextBlock { Text = "10", Width = 90, Height = 28 };
        var last = new TextBlock { Text = "20", Width = 90, Height = 28 };
        var meter = new ProgressBar { Width = 140, Height = 10, Value = 5 };
        var rows = new StackPanel();
        for (int i = 0; i < 16; i++)
        {
            rows.Children(new Border
            {
                Height = 32,
                Background = Color.FromRgb((byte)(48 + i * 9), 68, 95),
                Child = new TextBlock { Text = $"Row {i}" },
            });
        }

        var scroll = new ScrollViewer { Height = 100, Width = 200, VerticalScroll = ScrollMode.Visible, Content = rows };
        var button = new Button { Width = 110, Height = 32, Content = new TextBlock { Text = "Apply" } };
        var panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 10, Margin = new Thickness(10) };
        panel.Children(first, button, scroll, meter, last);
        var window = await scene.ShowAsync(panel);
        window.UseRenderThread = false;
        window.UseFrameSnapshots = snapshots;
        await scene.Input.MoveAsync(window, CaptureScene.Away(window));
        await Task.Delay(450);
        var results = new List<object>();
        var factory = window.GraphicsFactory;

        async Task PulseAsync()
        {
            var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Rendered() => frame.TrySetResult();
            window.FrameRendered += Rendered;
            try
            {
                window.Invalidate();
                await frame.Task.WaitAsync(TimeSpan.FromSeconds(4));
            }
            finally
            {
                window.FrameRendered -= Rendered;
            }
        }

        void Check(string step, bool idle = false, bool fallback = false)
        {
            var counts = window.RetainedFrames;
            string detail = $"{factory.Backend} {step} {counts}, {window.LastWholeFrameReason}, snapshot={window.HasFrameSnapshot}";
            results.Add(new { step, counts.Whole, counts.Partial, counts.Untouched, snapshot = window.HasFrameSnapshot });
            Assert.AreEqual(0, counts.Whole, detail);
            Assert.AreEqual(snapshots && !fallback, window.HasFrameSnapshot, detail);
            if (idle)
            {
                Assert.AreEqual(0, counts.Partial, detail);
                Assert.IsGreaterThan(0, counts.Untouched, detail);
            }
            else
            {
                Assert.IsGreaterThan(0, counts.Partial, detail);
            }
        }

        try
        {
            await PulseAsync();
            await PulseAsync();
            window.ResetRetainedFrameCounts();
            await PulseAsync();
            Check("idle", idle: true);

            window.ResetRetainedFrameCounts();
            await scene.Input.MoveAsync(window, CaptureScene.Center(button));
            await Task.Delay(350);
            Assert.IsTrue(button.IsMouseOver, "Native pointer did not enter the button.");
            Check("hover");
            await scene.Input.MoveAsync(window, CaptureScene.Away(window));
            await Task.Delay(350);

            window.ResetRetainedFrameCounts();
            scroll.SetScrollOffsets(0, 38);
            await Task.Delay(400);
            Check("scroll");
            window.ResetRetainedFrameCounts();
            for (int i = 1; i <= 8; i++)
            {
                meter.Value = 10 * i;
                await PulseAsync();
            }
            Check("progress");
            await Task.Delay(450);

            // Reuse one surface for the whole sequence. A fresh target would hide stale pixels.
            double scale = window.GetDpi() / 96.0;
            int width = (int)Math.Round(window.ClientSize.Width * scale);
            int height = (int)Math.Round(window.ClientSize.Height * scale);
            using var scope = factory.AcquireBackgroundRenderScope();
            var descriptor = RenderSurfaceDescriptor.Offscreen(width, height, scale, hasAlpha: false);
            using var retained = factory.CreateSurface(descriptor);
            using var reference = factory.CreateSurface(descriptor);
            byte[] Read(IRenderSurface surface)
            {
                var pixels = new byte[width * height * 4];
                Assert.IsTrue(((IRenderDevice)factory).TryReadPixels(surface, pixels, width * 4));
                return pixels;
            }

            window.RenderFrameToSurface(retained);
            window.RenderFrameToSurface(retained);
            var before = Read(retained);
            void Compare(string step, int minRegions, bool fallback = false)
            {
                window.ResetRetainedFrameCounts();
                window.RenderFrameToSurface(retained);
                Check(step, fallback: fallback);
                int regions = window.LastRetainedDirtyRects.Count;
                Assert.IsGreaterThanOrEqualTo(minRegions, regions, step);
                var actual = Read(retained);
                Assert.IsFalse(before.AsSpan().SequenceEqual(actual), $"{step} did not change any pixels");
                window.RenderReferenceFrameToSurface(reference);
                var expected = Read(reference);
                int mismatches = 0;
                int maxDelta = 0;
                int firstPixel = -1;
                for (int i = 0; i < expected.Length; i += 4)
                {
                    if (!actual.AsSpan(i, 4).SequenceEqual(expected.AsSpan(i, 4)))
                    {
                        if (firstPixel < 0)
                        {
                            firstPixel = i / 4;
                        }

                        for (int channel = 0; channel < 4; channel++)
                        {
                            maxDelta = Math.Max(maxDelta, Math.Abs(expected[i + channel] - actual[i + channel]));
                        }

                        mismatches++;
                    }
                }

                results.Add(new { step, regions, mismatches, maxDelta, width, height });
                // A single faded glyph run can take a different blending path in immediate drawing.
                // Also require exact equality with a full retained draw below, without disturbing
                // the surface between the opacity change and the return to snapshot replay.
                if (fallback)
                {
                    Assert.IsTrue(maxDelta <= 1, $"{step} maximum channel delta {maxDelta}");
                }
                else
                {
                    Assert.AreEqual(0, mismatches, $"{step} first difference at {firstPixel % width},{firstPixel / width}");
                }

                before = actual;
            }

            first.Text = "74";
            last.Text = "51";
            Compare("separateLabels", 2);
            scroll.SetScrollOffsets(0, 93);
            Compare("scrollPixels", 1);
            meter.Value = 20;
            Compare("progressPixels", 1);

            // Opacity groups cannot be clipped by detached replay. Keep damage local through scene replay.
            first.Opacity = 0.5;
            Compare("opacityFallback", 1, fallback: true);
            var faded = before;
            first.Opacity = 1;
            Compare("resumeSnapshot", 1);

            first.Opacity = 0.5;
            window.UseFrameSnapshots = false;
            using var fresh = factory.CreateSurface(descriptor);
            window.ResetRetainedFrameCounts();
            window.RenderFrameToSurface(fresh);
            Assert.AreEqual(1, window.RetainedFrames.Whole);
            bool exact = Read(fresh).AsSpan().SequenceEqual(faded);
            results.Add(new { step = "opacityFullRetained", exact });
            Assert.IsTrue(exact, "The partial opacity change differs from a full retained repaint.");
        }
        finally
        {
            Save(snapshots ? "snapshot.json" : "retained.json", new
            {
                host = Environment.MachineName,
                factory.Backend,
                requested = Environment.GetEnvironmentVariable("MEWUI_AUTOMATION_BACKEND"),
                snapshots,
                results,
            });
        }
    });

    [TestMethod]
    public Task ComparePartialUiUpdates() => CaptureScene.RunAsync(async scene =>
    {
        var label = new TextBlock { Text = "Item 000", Height = 26, Width = 140 };
        var progress = new ProgressBar { Width = 200, Height = 12 };
        var rows = new StackPanel();
        for (int row = 0; row < 18; row++)
        {
            rows.Children(new TextBlock { Text = $"Entry {row:00}", Height = 24 });
        }

        var scroll = new ScrollViewer { Width = 210, Height = 110, VerticalScroll = ScrollMode.Visible, Content = rows };
        var panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 12, Margin = new Thickness(10) };
        panel.Children(label, progress, scroll, new Button { Content = new TextBlock { Text = "Details" }, Width = 120 });
        var window = await scene.ShowAsync(panel);
        window.UseRenderThread = false;
        await scene.Input.MoveAsync(window, CaptureScene.Away(window));
        await Task.Delay(500);

        const int count = 40;
        var runs = new List<object>();
        int invalidPasses = 0;
        using var process = Process.GetCurrentProcess();
        // Warm up both paths, then counterbalance which one runs first.
        bool[] modes = [false, true, true, false, false, true, true, false, true, false, false, true];
        for (int pass = 0; pass < modes.Length; pass++)
        {
            window.UseFrameSnapshots = modes[pass];
            var elapsed = new double[count];
            int detached = 0;
            long start = 0;
            long allocated = 0;
            TimeSpan cpu = default;
            for (int step = -4; step < count; step++)
            {
                if (step == 0)
                {
                    window.ResetRetainedFrameCounts();
                    process.Refresh();
                    cpu = process.TotalProcessorTime;
                    allocated = GC.GetTotalAllocatedBytes(true);
                    start = Stopwatch.GetTimestamp();
                }

                long begin = Stopwatch.GetTimestamp();
                var done = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
                void Rendered() => done.TrySetResult(Stopwatch.GetTimestamp());
                window.FrameRendered += Rendered;
                try
                {
                    label.Text = $"Item {step + 100:000}";
                    progress.Value = step + 10;
                    scroll.SetScrollOffsets(0, (step + 4) * 4);
                    long end = await done.Task.WaitAsync(TimeSpan.FromSeconds(4));
                    if (step >= 0)
                    {
                        elapsed[step] = Stopwatch.GetElapsedTime(begin, end).TotalMilliseconds;
                        if (window.HasFrameSnapshot)
                        {
                            detached++;
                        }
                    }
                }
                finally
                {
                    window.FrameRendered -= Rendered;
                }
            }

            double frameMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds / count;
            long bytes = (GC.GetTotalAllocatedBytes(true) - allocated) / count;
            double cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds / count;
            Array.Sort(elapsed);
            var counts = window.RetainedFrames;
            if (pass >= 4 && (counts.Whole != 0 || counts.Partial < count || detached != (modes[pass] ? count : 0)))
            {
                invalidPasses++;
            }

            runs.Add(new
            {
                pass, warmup = pass < 4, snapshots = modes[pass], count, detached, counts.Whole, counts.Partial,
                counts.Untouched, frameMs, p95Ms = elapsed[37], cpuMs, bytes, window.LargestPartialRepaintArea,
            });
        }

        Save("ui-updates.json", new { host = Environment.MachineName, window.GraphicsFactory.Backend,
            requested = Environment.GetEnvironmentVariable("MEWUI_AUTOMATION_BACKEND"), runs });
        Assert.AreEqual(0, invalidPasses, "Not every update used the requested partial rendering path. See ui-updates.json.");
    });

    private void Save(string name, object report)
    {
        var file = Path.Combine(Environment.GetEnvironmentVariable("MEWUI_BENCH_DIRECTORY")
            ?? TestContext.TestRunResultsDirectory!, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(report));
        TestContext.AddResultFile(file);
    }
}
