using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;
using Aprillz.MewUI.Rendering.Retained;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Rendering;

public sealed partial class RetainedSceneTests
{
    private sealed class DamageTiles : Control
    {
        internal List<Rect> Areas { get; } = [];

        protected override void OnRender(IGraphicsContext context)
        {
            foreach (var area in Areas)
            {
                context.FillRectangle(area, Color.FromArgb(255, 40, 96, 180));
            }
        }
    }

    private sealed class TargetProbe : IDisposable
    {
        private readonly GdiGraphicsFactory _factory;
        private readonly DefaultGraphicsFactoryScope _scope;
        private readonly AutoResetEvent _published = new(false);
        private readonly ManualResetEventSlim _resume = new(true);
        private readonly DamageTiles _tiles = new();
        private readonly TimeSpan _timeout = TimeSpan.FromSeconds(5);
        private int _submitted;

        internal Window.ThreadTarget Target { get; }

        internal TargetProbe()
        {
            if (!OperatingSystem.IsWindows())
            {
                Assert.Inconclusive("GDI backend is Windows-only.");
            }

            _factory = new GdiGraphicsFactory();
            _scope = new DefaultGraphicsFactoryScope(_factory);
            Layout(_tiles);
            var size = new Size(SURFACE_WIDTH, SURFACE_HEIGHT);
            var key = new Window.ThreadTargetKey(SURFACE_WIDTH, SURFACE_HEIGHT, 1, size, 0, Color.White);
            Target = new Window.ThreadTarget(key, ((IFrameDevice)_factory).CreateWorkerFactory(), _ =>
            {
                _published.Set();
                if (!_resume.Wait(_timeout))
                {
                    throw new TimeoutException("Publish did not resume.");
                }
            });
        }

        internal void PauseAfterPublish() => _resume.Reset();
        internal void Resume() => _resume.Set();

        internal void Submit(Rect area, bool remove = false)
        {
            if (remove)
            {
                Assert.IsTrue(_tiles.Areas.Remove(area));
            }
            else
            {
                _tiles.Areas.Add(area);
            }

            using var scene = new RenderScene();
            RenderSurface(_factory, context => new SceneCapture().Capture(scene, _tiles, context));
            var snapshot = FrameSnapshot.TryCreate(scene);
            Assert.IsNotNull(snapshot);
            Assert.IsTrue(snapshot.CanClip);
            Assert.IsTrue(Target.Submit(snapshot, ++_submitted, area));
        }

        internal void WaitForPublish()
        {
            Assert.IsTrue(_published.WaitOne(_timeout), $"No result for frame {_submitted}.");
            Assert.IsNull(Target.Failure, Target.Failure?.ToString());
        }

        internal Window.ThreadTarget.Buffer Take()
        {
            WaitForPublish();
            var buffer = Target.TakeReady();
            Assert.IsNotNull(buffer);
            Assert.AreEqual(_submitted, buffer.Id);
            return buffer;
        }

        internal void Check(bool partial)
        {
            var buffer = Take();
            try
            {
                Assert.AreEqual(partial, buffer.Partial, $"Frame {_submitted}");
                var expected = RenderSurface(_factory, context => _tiles.Render(context));
                AssertPixelsEqual(expected, Pixels(buffer), $"Frame {_submitted}");
            }
            finally
            {
                Target.ReturnReady();
            }
        }

        internal static byte[] Pixels(Window.ThreadTarget.Buffer buffer)
            => ((ICpuPixelSurface)buffer.Surface).GetReadOnlyPixelSpan().ToArray();

        public void Dispose()
        {
            Resume();
            Target.ReturnReady();
            Target.Stop().WaitAsync(_timeout).GetAwaiter().GetResult();
            _published.Dispose();
            _resume.Dispose();
            _scope.Dispose();
            _factory.Dispose();
        }
    }

    [TestMethod]
    public void ThreadTarget_PartialWritesAtEdgesAndCenterPreserveOtherPixels()
    {
        using var probe = new TargetProbe();
        Rect[] areas =
        [
            new(141, 139, 32, 22),
            new(-3, -4, 13, 24),
            new(SURFACE_WIDTH - 17, 0, 25, 12),
            new(0, SURFACE_HEIGHT - 21, 20, 30),
            new(SURFACE_WIDTH - 22, SURFACE_HEIGHT - 11, 22, 11),
        ];
        foreach (var area in areas)
        {
            probe.Submit(area);
            probe.Check(partial: area != areas[0]);
        }

        foreach (var area in areas)
        {
            probe.Submit(area, remove: true);
            probe.Check(partial: true);
        }
    }

    [TestMethod]
    public void ThreadTarget_IgnoresDamageOutsideViewport()
    {
        using var probe = new TargetProbe();
        probe.Submit(new Rect(50, 50, 22, 21));
        probe.Check(partial: false);
        probe.Submit(new Rect(SURFACE_WIDTH + 10, SURFACE_HEIGHT + 10, 11, 12));
        probe.Check(partial: false);
    }

    [TestMethod]
    public void ThreadTarget_OffscreenChangeCannotForceFullRepaintOfNextFrame()
    {
        using var probe = new TargetProbe();
        probe.PauseAfterPublish();
        probe.Submit(new Rect(11, 30, 20, 21));
        probe.Check(partial: false);
        probe.Submit(new Rect(SURFACE_WIDTH + 10, SURFACE_HEIGHT + 10, 11, 12));
        probe.Submit(new Rect(33, 12, 31, 27));
        probe.Resume();
        probe.Check(partial: true);
    }

    [TestMethod]
    public void ThreadTarget_MergesRemovalAndInsertionAcrossSkippedFrame()
    {
        using var probe = new TargetProbe();
        var removed = new Rect(30, 36, 13, 17);
        probe.PauseAfterPublish();
        probe.Submit(removed);
        probe.Check(partial: false);
        probe.Submit(removed, remove: true);
        probe.Submit(new Rect(112, 85, 26, 29));
        probe.Resume();
        probe.Check(partial: true);
    }

    [TestMethod]
    public void ThreadTarget_ReusedBufferIncludesChangesDrawnIntoOtherBuffer()
    {
        using var probe = new TargetProbe();
        probe.Submit(new Rect(13, 21, 18, 12));
        var first = probe.Take();
        var original = TargetProbe.Pixels(first);
        probe.Submit(new Rect(82, 31, 22, 11));
        probe.WaitForPublish();
        AssertPixelsEqual(original, TargetProbe.Pixels(first), "first surface while borrowed");
        probe.Target.ReturnReady();
        var second = probe.Target.TakeReady();
        Assert.IsNotNull(second);
        Assert.AreNotSame(first.Surface, second.Surface);
        Assert.IsFalse(second.Partial);
        probe.Target.ReturnReady();

        probe.Submit(new Rect(41, 32, 16, 18));
        probe.Check(partial: true);
    }

    [TestMethod]
    public void ThreadTarget_StopDiscardsPendingPresentButProtectsReader()
    {
        using var probe = new TargetProbe();
        probe.Submit(new Rect(22, 24, 10, 10));
        var reading = probe.Take();
        var original = TargetProbe.Pixels(reading);
        probe.Submit(new Rect(71, 40, 27, 32));
        probe.WaitForPublish();
        Assert.IsTrue(probe.Target.HasReady);
        Assert.IsNull(probe.Target.TakeReady());
        var stopped = probe.Target.Stop();
        Assert.IsFalse(probe.Target.HasReady);
        Assert.IsFalse(stopped.IsCompleted);
        AssertPixelsEqual(original, TargetProbe.Pixels(reading), "borrowed surface");
        probe.Target.ReturnReady();
        stopped.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        Assert.IsNull(probe.Target.TakeReady());
    }
}
