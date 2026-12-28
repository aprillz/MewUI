using System.Diagnostics;
using System.Text.Json;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace MewUI.WindowAutomationTest;

[TestClass]
[DoNotParallelize]
public sealed class RegionRepaintTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow("near")]
    [DataRow("medium")]
    [DataRow("wide")]
    [DataRow("dense")]
    [DataRow("corners")]
    [DataRow("three")]
    [DataRow("scattered")]
    [DataRow("cluster")]
    [DataRow("smallThenLarge")]
    [DataRow("largeThenSmall")]
    [DataRow("twoLarge")]
    [DataRow("twoTall")]
    public Task RepaintRegions(string scenario) => CaptureScene.RunAsync(async scene =>
    {
        var root = new Canvas();
        var edits = new List<Border>();
        void Add(int x, int y, int width, int height)
        {
            var tile = new Border { Width = width, Height = height, Background = Color.Black };
            Canvas.SetLeft(tile, x);
            Canvas.SetTop(tile, y);
            root.Children(tile);
            edits.Add(tile);
        }

        switch (scenario)
        {
            case "near":
            case "medium":
            case "wide":
            case "dense":
                Add(10, 16, 96, 152);
                int x = scenario switch { "near" => 128, "wide" => 404, _ => 244 };
                Add(x, 54, 12, 64);
                if (scenario == "dense")
                {
                    for (int i = 0; i < 18; i++)
                    {
                        var label = new TextBlock { Text = $"ID {i:00}", Width = 54, Height = 16, FontSize = 11 };
                        Canvas.SetLeft(label, 116 + 60 * (i % 2));
                        Canvas.SetTop(label, 18 + 16 * (i / 2));
                        root.Children(label);
                    }
                }
                break;
            case "twoLarge":
                Add(10, 12, 125, 160);
                Add(298, 12, 125, 160);
                break;
            case "twoTall":
                Add(8, 8, 166, 265);
                Add(268, 8, 166, 265);
                break;
            case "smallThenLarge":
                Add(390, 248, 12, 24);
                Add(8, 8, 160, 120);
                break;
            case "largeThenSmall":
                Add(8, 8, 160, 120);
                Add(390, 248, 12, 24);
                break;
            case "corners":
                Add(8, 8, 20, 18);
                Add(390, 248, 20, 18);
                break;
            case "three":
                Add(12, 12, 72, 104);
                Add(162, 18, 48, 74);
                Add(280, 30, 40, 48);
                break;
            case "scattered":
            case "cluster":
                int gap = scenario == "cluster" ? 24 : 110;
                for (int i = 0; i < 8; i++)
                {
                    Add(16 + i % 4 * gap, 16 + i / 4 * gap, 18, 18);
                }
                break;
        }

        var window = await scene.ShowAsync(root);
        window.UseRenderThread = false;
        await scene.Input.MoveAsync(window, CaptureScene.Away(window));
        await Task.Delay(300);

        void Paint(int phase)
        {
            for (int i = 0; i < edits.Count; i++)
            {
                // Translucent tiles expose stale pixels if an erase is skipped or reordered.
                byte alpha = scenario is "smallThenLarge" or "largeThenSmall" or "twoLarge" or "twoTall" ? (byte)128 : (byte)255;
                edits[i].Background = Color.FromArgb(alpha, (byte)(phase % 2 == 0 ? 210 : 40), (byte)(40 + i * 20), 90);
            }
        }

        var runs = new List<object>();
        bool[] modes = [false, true, true, false];
        const int count = 16;
        for (int pass = 0; pass < modes.Length; pass++)
        {
            window.UseFrameSnapshots = modes[pass];
            long start = 0;
            int clips = 0;
            double area = 0;
            int snapshots = 0;
            for (int step = -4; step < count; step++)
            {
                if (step == 0)
                {
                    window.ResetRetainedFrameCounts();
                    start = Stopwatch.GetTimestamp();
                }

                var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Rendered() => done.TrySetResult();
                window.FrameRendered += Rendered;
                try
                {
                    Paint(step);
                    await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
                }
                finally
                {
                    window.FrameRendered -= Rendered;
                }

                if (step >= 0)
                {
                    clips += window.LastRetainedDirtyRects.Count;
                    for (int index = 0; index < window.LastRetainedDirtyRects.Count; index++)
                    {
                        var r = window.LastRetainedDirtyRects[index];
                        area += r.Width * r.Height;
                    }

                    if (window.HasFrameSnapshot)
                    {
                        snapshots++;
                    }
                }
            }

            double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds / count;
            var frames = window.RetainedFrames;
            runs.Add(new { pass, mode = modes[pass], count, snapshots, clips, area, us, frames.Partial, frames.Whole });
            Assert.AreEqual(0, frames.Whole, scenario);
            Assert.IsTrue(frames.Partial >= count, scenario);
            Assert.AreEqual(modes[pass] ? count : 0, snapshots, scenario);
        }

        // Reuse the surface to detect stale pixels in the gap, including static text.
        var factory = window.GraphicsFactory;
        double scale = window.GetDpi() / 96.0;
        int width = (int)Math.Round(window.ClientSize.Width * scale);
        int height = (int)Math.Round(window.ClientSize.Height * scale);
        using var scope = factory.AcquireBackgroundRenderScope();
        var desc = RenderSurfaceDescriptor.Offscreen(width, height, scale, hasAlpha: false);
        using var retained = factory.CreateSurface(desc);
        using var reference = factory.CreateSurface(desc);
        byte[] Read(IRenderSurface surface)
        {
            var pixels = new byte[width * height * 4];
            Assert.IsTrue(((IRenderDevice)factory).TryReadPixels(surface, pixels, width * 4));
            return pixels;
        }

        var checks = new List<object>();
        foreach (bool mode in new[] { false, true })
        {
            window.UseFrameSnapshots = mode;
            window.RenderFrameToSurface(retained);
            window.RenderFrameToSurface(retained);
            var before = Read(retained);
            window.ResetRetainedFrameCounts();
            Paint(mode ? 1 : 0);
            window.RenderFrameToSurface(retained);
            var actual = Read(retained);
            int regions = window.LastRetainedDirtyRects.Count;
            Assert.AreEqual(0, window.RetainedFrames.Whole);
            Assert.AreEqual(mode, window.HasFrameSnapshot);
            Assert.IsFalse(actual.AsSpan().SequenceEqual(before));
            Assert.IsTrue(regions > 0);
            if (scenario is "corners" or "dense" or "smallThenLarge" or "largeThenSmall" || (scenario == "wide" && scale >= 1))
            {
                Assert.AreEqual(2, regions);
            }

            window.RenderReferenceFrameToSurface(reference);
            var expected = Read(reference);
            Assert.IsTrue(actual.AsSpan().SequenceEqual(expected), $"{scenario} snapshot={mode}");
            checks.Add(new { mode, regions, exact = true });
        }

        var file = Path.Combine(Environment.GetEnvironmentVariable("MEWUI_BENCH_DIRECTORY")
            ?? TestContext.TestRunResultsDirectory!, $"region-{scenario}.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var settings = Application.Current.RenderLoopSettings;
        File.WriteAllText(file, JsonSerializer.Serialize(new
        {
            host = Environment.MachineName, factory.Backend, scenario, scale, settings.VSyncEnabled, settings.TargetFps,
            requested = Environment.GetEnvironmentVariable("MEWUI_AUTOMATION_BACKEND"), runs, checks,
        }));
        TestContext.AddResultFile(file);
    });
}
