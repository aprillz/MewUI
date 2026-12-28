using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace MewUI.WindowAutomationTest;

[TestClass]
[DoNotParallelize]
public sealed class FrameDeliveryTests
{
    [TestMethod]
    public Task Editor_ExplicitRepaintPresentsIdenticalContent() => CaptureScene.RunAsync(async scene =>
    {
        var editor = new MultiLineTextBox
        {
            Text = string.Concat(Enumerable.Repeat("abc\n", 512)),
            Width = 340,
            Height = 290,
        };
        var window = await scene.ShowAsync(editor);
        window.FocusManager.ClearFocus();
        window.UseRenderThread = true;

        for (int iteration = 0; iteration < 8; iteration++)
        {
            int submitted = window.ThreadFramesSubmitted;
            int presented = window.ThreadFramesPresented;
            int delivered = 0;
            void OnFrame() => delivered++;

            window.FrameRendered += OnFrame;
            try
            {
                editor.InvalidateVisual();
                Assert.IsTrue(await CaptureScene.WaitUntilAsync(() =>
                    window.ThreadFramesSubmitted > submitted &&
                    window.ThreadFramesPresented > presented &&
                    window.LastPresentedThreadFrame > submitted && delivered > 0),
                    $"Repaint {iteration} was not presented.");
                Assert.IsNull(window.RenderThreadError);
            }
            finally
            {
                window.FrameRendered -= OnFrame;
            }
        }
    });

    [TestMethod]
    public Task Timer_RearmsOnceAfterIntervalChangeAndRestart() => CaptureScene.RunAsync(async scene =>
    {
        await scene.ShowAsync(new Border());
        using var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(12));
        int ticks = 0;
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        timer.Tick += () =>
        {
            switch (++ticks)
            {
                case 1:
                    timer.Interval = TimeSpan.FromMilliseconds(23);
                    break;
                case 2:
                    timer.Stop();
                    timer.Start();
                    timer.Start();
                    break;
                case 4:
                    timer.Stop();
                    stopped.SetResult();
                    break;
            }
        };

        timer.Start();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(4));
        await Task.Delay(120);
        Assert.IsFalse(timer.IsEnabled);
        Assert.AreEqual(4, ticks);
    });

    [TestMethod]
    public Task CaretBlink_WaitsForTheLastMoveAndStopsOnFocusLoss() => CaptureScene.RunAsync(async scene =>
    {
        var editor = new MultiLineTextBox { Text = "one\ntwo\nthree" };
        var window = await scene.ShowAsync(editor);
        editor.Focus();
        Assert.IsTrue(editor.IsFocused);
        Assert.IsTrue(await CaptureScene.WaitUntilAsync(() => !editor.CaretVisible));
        editor.CaretPosition = 1;
        Assert.IsTrue(editor.CaretVisible);
        await Task.Delay(280);
        var lastMove = System.Diagnostics.Stopwatch.StartNew();
        editor.CaretPosition = 5;
        Assert.IsTrue(await CaptureScene.WaitUntilAsync(() => !editor.CaretVisible));
        Assert.IsGreaterThanOrEqualTo(480L, lastMove.ElapsedMilliseconds);

        window.FocusManager.ClearFocus();
        Assert.IsTrue(editor.CaretVisible);
        await Task.Delay(600);
        Assert.IsTrue(editor.CaretVisible);
        editor.Focus();
        Assert.IsTrue(await CaptureScene.WaitUntilAsync(() => !editor.CaretVisible));
    });

    [TestMethod]
    public Task PresenterOwnsFrameNotificationUntilDelivery() => CaptureScene.RunAsync(async scene =>
    {
        var window = await scene.ShowAsync(new Border { Background = Color.Black });
        var factory = window.GraphicsFactory;
        double scale = window.GetDpi() / 96.0;
        var descriptor = RenderSurfaceDescriptor.Offscreen(
            (int)Math.Round(window.ClientSize.Width * scale),
            (int)Math.Round(window.ClientSize.Height * scale), scale, hasAlpha: false);
        using var scope = factory.AcquireBackgroundRenderScope();
        using var surface = factory.CreateSurface(descriptor);
        int frames = 0;
        void Delivered() => frames++;
        window.FrameRendered += Delivered;
        try
        {
            window.RenderFrameToPresentSurface(surface);
            Assert.AreEqual(0, frames, "The presenter still owns the frame.");
            window.RaiseFrameEvents();
            window.RaiseFrameEvents();
            Assert.AreEqual(1, frames, "A presented frame must be reported exactly once.");
            window.ReleasePresentSurfaceContext();
            window.RenderFrameToSurface(surface);
            Assert.AreEqual(2, frames, "Offscreen drawing finishes without a presenter.");
        }
        finally
        {
            window.FrameRendered -= Delivered;
            window.ReleasePresentSurfaceContext();
        }
    });

    [TestMethod]
    public Task Win32LoopPacesOnlyContinuousFrames() => CaptureScene.RunAsync(async scene =>
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Requires the Win32 message loop.");
            return;
        }

        var window = await scene.ShowAsync(new Border { Background = Color.Black });
        var loop = Application.Current.RenderLoopSettings;
        bool originalContinuous = loop.Continuous;
        bool originalVSync = loop.VSyncEnabled;
        int originalCap = loop.TargetFps;
        var paced = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requested = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Delivered()
        {
            if (!loop.IsContinuous)
            {
                requested.TrySetResult(loop.PresentWaitsForDisplay);
            }
            else if (loop.LoopPacesFrames)
            {
                paced.TrySetResult(loop.PresentWaitsForDisplay);
            }
        }

        try
        {
            loop.VSyncEnabled = true;
            loop.TargetFps = 30;
            loop.SetContinuous(true);
            window.FrameRendered += Delivered;
            window.Invalidate();
            Assert.IsFalse(await paced.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            loop.SetContinuous(false);
            window.Invalidate();
            Assert.IsTrue(await requested.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            window.FrameRendered -= Delivered;
            loop.SetContinuous(originalContinuous);
            loop.TargetFps = originalCap;
            loop.VSyncEnabled = originalVSync;
        }
    });
}
