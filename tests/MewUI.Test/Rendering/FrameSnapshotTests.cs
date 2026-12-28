using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;
using Aprillz.MewUI.Rendering.Retained;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Rendering;

public sealed partial class RetainedSceneTests
{
    [TestMethod]
    public void SceneValidation_RejectsInvalidPlansAndAllowsTheNextPass()
    {
        using var scene = new RenderScene();
        var update = new SceneUpdate(scene);
        var root = new Border();
        var node = update.GetOrCreateNode(root);
        var entry = new CompositionEntry { Kind = CompositionEntryKind.Child, Child = new Border() };
        update.StageComposition(node, new CompositionPlan([entry], 0), default, stateBakedIntoContent: false);
        var missing = Assert.ThrowsExactly<InvalidOperationException>(update.Validate);
        Assert.AreEqual("The scene update was rejected: Border names a child that has no scene node.", missing.Message);

        update.Begin(scene);
        node = update.GetOrCreateNode(root);
        update.StageSlot(node, 1, null, null, 0, 0);
        update.StageSlot(node, 1, null, null, 0, 0);
        var duplicate = Assert.ThrowsExactly<InvalidOperationException>(update.Validate);
        Assert.AreEqual("The scene update was rejected: Border staged slot 1 twice.", duplicate.Message);

        update.Begin(scene);
        node = update.GetOrCreateNode(root);
        update.StageSlot(node, 1, null, null, 0, 0);
        update.Validate();
        update.Discard();
    }

    [TestMethod]
    public void ContentRequests_AreServedByThePassThatConsumesThem()
    {
        var queue = new RenderDirtyRegistry();
        var editor = new MultiLineTextBox();
        queue.Add(editor, RenderDirtyKind.Layout);
        queue.BeginPass();
        queue.Add(editor, RenderDirtyKind.Content);
        queue.Consume(editor, RenderDirtyKind.Layout | RenderDirtyKind.Content);
        queue.EndPass();
        Assert.IsFalse(queue.ConsumedContent);
        Assert.IsTrue(queue.Has(editor, RenderDirtyKind.Content));

        queue.BeginPass();
        queue.Consume(editor, RenderDirtyKind.Content);
        queue.EndPass();
        Assert.IsTrue(queue.ConsumedContent);

        queue.BeginPass();
        queue.EndPass();
        Assert.IsFalse(queue.ConsumedContent);
    }

    [TestMethod]
    public void LayerRecordings_ReuseDifferentTableSizesWithoutSharingLiveData()
    {
        var cache = new RenderData.RecordingCache();
        var commands = new RenderCommand[48];
        var extents = new Rect[48];
        var values = new double[128];
        RenderData Acquire(int count) => RenderData.Build(
            commands.AsSpan(0, count), values, [], [], extents.AsSpan(0, count), default, cache);

        var background = Acquire(32);
        var text = Acquire(48);
        background.Dispose();
        text.Dispose();
        var nextBackground = Acquire(32);
        var nextText = Acquire(48);
        Assert.AreSame(background, nextBackground);
        Assert.AreSame(text, nextText);
        using var other = Acquire(32);
        Assert.AreNotSame(nextBackground, other);
        nextBackground.Dispose();
        nextText.Dispose();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 1024; index++)
        {
            using var first = Acquire(32);
            using var second = Acquire(48);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.AreEqual(0L, allocated);
    }

    [TestMethod]
    public void EmptyRecordings_ArePrivateUntilDisposedAndResetOnReuse()
    {
        var builder = new RenderDataBuilder();
        Assert.IsTrue(builder.TryBuild(out var first, reuseBuffers: true));
        first.RecordedBounds = new Rect(10, 20, 40, 30);
        first.SurfaceExtent = first.RecordedBounds;
        first.SurfaceReach = first.RecordedBounds;
        Assert.IsTrue(builder.TryBuild(out var live, reuseBuffers: true));
        Assert.AreNotSame(first, live);
        Assert.AreNotSame(RenderData.Empty, first);

        first.Dispose();
        first.Dispose();
        Assert.IsTrue(builder.TryBuild(out var recycled, reuseBuffers: true));
        Assert.AreSame(first, recycled);
        Assert.AreEqual(default(Rect), recycled.RecordedBounds);
        Assert.AreEqual(default(Rect), recycled.SurfaceExtent);
        Assert.AreEqual(default(Rect), recycled.SurfaceReach);
        Assert.IsTrue(builder.TryBuild(out var another, reuseBuffers: true));
        Assert.AreNotSame(recycled, another);
        recycled.Dispose();
        live.Dispose();
        another.Dispose();
    }

    [TestMethod]
    public async Task DetachedFrame_ReplaysClipsGroupsAndTransformsAfterSceneDisposal()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        FrameSnapshot? snapshot = null;
        byte[] expected;
        using (var factory = new GdiGraphicsFactory())
        using (var factoryScope = new DefaultGraphicsFactoryScope(factory))
        using (var scene = new RenderScene { GroupFactory = factory })
        {
            var root = BuildTree();
            Layout(root);
            var capture = new SceneCapture { RecordChangingContent = true };
            RenderSurface(factory, context => capture.Capture(scene, root,
                new RenderDataRecorder(context) { SuppressDrawing = true }));
            expected = RenderSurface(factory, context => FrameRenderer.Replay(scene, context));
            snapshot = FrameSnapshot.TryCreate(scene);
            Assert.IsNotNull(snapshot);
            var actual = RenderSurface(factory, context => snapshot.Replay(context, factory));
            AssertPixelsEqual(expected, actual, "synchronous snapshot");
            root.Child = null;
        }

        int producer = Environment.CurrentManagedThreadId;
        var result = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var worker = new FrameWorker(frame =>
        {
            Assert.AreNotEqual(producer, Environment.CurrentManagedThreadId);
            using var renderer = new GdiGraphicsFactory();
            result.SetResult(RenderSurface(renderer, context => frame.Replay(context, renderer)));
        });
        Assert.IsTrue(worker.TryPost(snapshot));
        await Task.WhenAny(result.Task, worker.Completion).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsTrue(result.Task.IsCompleted);
        AssertPixelsEqual(expected, await result.Task, "worker snapshot");
    }

    [TestMethod]
    public void DetachedFrame_ReusesUnchangedSceneWithoutAllocation()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        using var scene = new RenderScene();
        var root = BuildTree();
        Layout(root);
        RenderSurface(factory, context => new SceneCapture().Capture(scene, root, context));
        var original = FrameSnapshot.TryCreate(scene);
        Assert.IsNotNull(original);
        for (int pass = 0; pass < 20; pass++)
        {
            Assert.AreSame(original, FrameSnapshot.TryCreate(scene, original));
        }

        long start = GC.GetAllocatedBytesForCurrentThread();
        var current = original;
        for (int pass = 0; pass < 100; pass++)
        {
            current = FrameSnapshot.TryCreate(scene, current);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.AreSame(original, current);
        Assert.AreEqual(0L, allocated);
    }

    [TestMethod]
    public void SynchronousFrame_ReusesChangingSlotsWithoutMutatingPublishedFrames()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        var fill = new Border { Background = Color.Black };
        Layout(fill);
        using var scene = new RenderScene { GroupFactory = factory };
        var capture = new SceneCapture { RecordChangingContent = true, ReuseChangingBuffers = true };
        var frame = new FrameSnapshot.Synchronous();
        FrameSnapshot? published = null;
        byte[]? original = null;
        long allocated = 0;
        RenderSurface(factory, context =>
        {
            var recorder = new RenderDataRecorder(context) { SuppressDrawing = true };
            for (int step = 0; step < 90; step++)
            {
                fill.Background = Color.FromArgb(255, (byte)(20 + step), 75, 160);
                capture.Capture(scene, fill, recorder);
                long start = GC.GetAllocatedBytesForCurrentThread();
                bool captured = frame.Capture(scene);
                if (step >= 30)
                {
                    allocated += GC.GetAllocatedBytesForCurrentThread() - start;
                }

                Assert.IsTrue(captured);
                if (step == 20)
                {
                    published = FrameSnapshot.TryCreate(scene);
                    original = RenderSurface(factory, target => FrameRenderer.Replay(scene, target));
                }
            }
        });

        Assert.AreEqual(0L, allocated, "Updating a fixed-shape synchronous frame allocated new nodes.");
        Assert.IsNotNull(published);
        Assert.IsNotNull(original);
        AssertPixelsEqual(original, RenderSurface(factory, context => published.Replay(context, factory)), "published");
        var current = RenderSurface(factory, context => frame.Replay(context, factory, null));
        Assert.IsFalse(current.AsSpan().SequenceEqual(original));
        AssertPixelsEqual(RenderSurface(factory, context => FrameRenderer.Replay(scene, context)), current, "reused");
    }

    [TestMethod]
    public void WindowSnapshot_ReplacesChangedContentAndReplaysText()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        var window = HeadlessWindow.Create(SURFACE_WIDTH, SURFACE_HEIGHT);
        window.UseFrameSnapshots = true;
        var fill = new Border { Background = Color.Black };
        window.Content = fill;
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(SURFACE_WIDTH, SURFACE_HEIGHT, 1, hasAlpha: false));
        using var reference = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(SURFACE_WIDTH, SURFACE_HEIGHT, 1, hasAlpha: false));

        void CheckFrame()
        {
            window.PerformLayout();
            window.RenderFrameToSurface(surface);
            window.RenderReferenceFrameToSurface(reference);
            AssertPixelsEqual(((ICpuPixelSurface)reference).GetReadOnlyPixelSpan().ToArray(),
                ((ICpuPixelSurface)surface).GetReadOnlyPixelSpan().ToArray(), "window");
        }

        CheckFrame();
        var first = window.LastFrameSnapshot;
        Assert.IsNotNull(first);
        var before = RenderSurface(factory, context => first.Replay(context, factory));
        fill.Background = Color.FromArgb(255, 45, 190, 70);
        CheckFrame();
        Assert.IsNotNull(window.LastFrameSnapshot);
        Assert.AreNotSame(first, window.LastFrameSnapshot);
        AssertPixelsEqual(before, RenderSurface(factory, context => first.Replay(context, factory)), "prior snapshot");
        window.Content = new TextBlock { Text = "Live text" };
        CheckFrame();
        Assert.IsNotNull(window.LastFrameSnapshot);
    }

    [TestMethod]
    public async Task DetachedFrame_RebuildsTextImagesAndFilteredBackdropOnWorker()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        FrameSnapshot? snapshot;
        byte[] expected;
        Func<IGraphicsFactory> create;
        using (var factory = new GdiGraphicsFactory())
        using (var factoryScope = new DefaultGraphicsFactoryScope(factory))
        using (var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(24, 18, 1, hasAlpha: true)))
        using (var scene = new RenderScene { GroupFactory = factory })
        {
            create = ((IFrameDevice)factory).CreateWorkerFactory();
            using var imageContext = factory.CreateContext(surface);
            imageContext.BeginFrame(surface);
            imageContext.Clear(Color.FromArgb(160, 50, 190, 240));
            imageContext.EndFrame();
            using var image = factory.CreateImageView(surface);
            var root = new Grid();
            root.Children(new OverloadBox { Image = image }, new Border
            {
                Margin = new Thickness(16),
                BackdropFilter = new Aprillz.MewUI.Rendering.Filters.BlurFilter(3),
                Background = Color.FromArgb(50, 220, 230, 240),
                Child = new TextBlock { Text = "Detached 한글 É", FontSize = 18 },
            });
            Layout(root);
            RenderSurface(factory, context => new SceneCapture().Capture(scene, root,
                new RenderDataRecorder(context) { SuppressDrawing = true }));
            snapshot = FrameSnapshot.TryCreate(scene);
            Assert.IsNotNull(snapshot);
            expected = RenderSurface(factory, context => FrameRenderer.Replay(scene, context));
            imageContext.BeginFrame(surface);
            imageContext.Clear(Color.Black);
            imageContext.EndFrame();
        }

        var result = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var worker = new FrameWorker(frame =>
        {
            using var renderer = (GdiGraphicsFactory)create();
            result.SetResult(RenderSurface(renderer, context => frame.Replay(context, renderer)));
        });
        Assert.IsTrue(worker.TryPost(snapshot));
        await Task.WhenAny(result.Task, worker.Completion).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsTrue(result.Task.IsCompleted);
        AssertPixelsEqual(expected, await result.Task, "text, image and blur after device disposal");
    }

    private sealed class ImageTiles(IImage source) : Control
    {
        protected override void OnRender(IGraphicsContext context)
        {
            var brush = new ImageBrush(source, new Rect(0, 0, 2, 2), new Rect(0, 0, 12, 12));
            context.DrawImage(source, new Rect(4, 4, 24, 24));
            context.FillRectangle(new Rect(40, 4, 48, 48), brush);
            context.DrawRectangle(new Rect(8, 64, 96, 48), new Pen(brush, 4));
        }
    }

    [TestMethod]
    public void DetachedFrame_RetainsRawPixelsForDirectAndTiledDrawing()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        FrameSnapshot? snapshot;
        byte[] expected;
        using (var image = factory.CreateImage(2, 2,
            [0, 0, 180, 255, 0, 120, 0, 192, 255, 0, 0, 255, 0, 255, 255, 128]))
        using (var scene = new RenderScene())
        {
            var tiles = new ImageTiles(image);
            Layout(tiles);
            expected = RenderSurface(factory, context => tiles.Render(context));
            var capture = new SceneCapture { RecordChangingContent = true };
            RenderSurface(factory, context => capture.Capture(scene, tiles,
                new RenderDataRecorder(context) { SuppressDrawing = true }));
            snapshot = FrameSnapshot.TryCreate(scene);
            Assert.IsNotNull(snapshot);
        }

        AssertPixelsEqual(expected, RenderSurface(factory, context => snapshot.Replay(context, factory)), "image paints");
    }

    private sealed class ClippedTiles : Control
    {
        protected override void OnRender(IGraphicsContext context)
        {
            void Row(int top)
            {
                for (int index = 0; index < 24; index++)
                {
                    context.FillRectangle(new Rect(index * 9 - 4.5, top, 11, 15),
                        Color.FromArgb(255, (byte)(index * 10), (byte)top, 120));
                }
            }

            context.Save();
            context.SetClip(new Rect(3.5, 4, 168.5, 104));
            Row(0);
            context.Save();
            context.SetClipRoundedRect(new Rect(12, 17, 100, 16), 6, 6);
            Row(17);
            context.Restore();
            context.Save();
            context.Translate(15, 2);
            Row(33);
            context.Restore();
            context.Save();
            context.GlobalAlpha = 0.5f;
            Row(52);
            context.Restore();
            context.SetClip(new Rect(11, 61, 140, 29));
            Row(70);
            context.Restore();
            context.FillRectangle(new Rect(12, 80, 100, 18), Color.FromArgb(90, 220, 12, 180));
            Row(95);
        }
    }

    [TestMethod]
    [DataRow(1.0)]
    [DataRow(1.25)]
    [DataRow(1.5)]
    public void DetachedFrame_MatchesMixedSolidRunsAndNestedClips(double scale)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        using var scene = new RenderScene();
        var tiles = new ClippedTiles();
        Layout(tiles);

        byte[] Draw(Action<IGraphicsContext> render)
        {
            using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(
                SURFACE_WIDTH, SURFACE_HEIGHT, scale, hasAlpha: false));
            using var context = factory.CreateContext(surface);
            context.BeginFrame(surface);
            context.Clear(Color.White);
            render(context);
            context.EndFrame();
            return ((ICpuPixelSurface)surface).GetReadOnlyPixelSpan().ToArray();
        }

        var expected = Draw(context => tiles.Render(context));
        Draw(context => new SceneCapture { RecordChangingContent = true }.Capture(scene, tiles,
            new RenderDataRecorder(context) { SuppressDrawing = true }));
        var frame = FrameSnapshot.TryCreate(scene);
        Assert.IsNotNull(frame);
        AssertPixelsEqual(expected, Draw(context => frame.Replay(context, factory)), "mixed solid runs");
    }

    private sealed class ChangingGrid : Control
    {
        internal int Step { get; set; }

        protected override void OnRender(IGraphicsContext context)
        {
            for (int index = 0; index < 1200; index++)
            {
                int offset = Step >= 3 && index == 0 ? 9 : 0;
                byte alpha = Step == 4 && index == 24 ? (byte)100 : (byte)255;
                context.FillRectangle(new Rect(index % 40 * 6 + offset, index / 40 * 5, 5, 4),
                    Color.FromArgb(alpha, (byte)(index + Step * 10), 44, 53));
            }
        }
    }

    [TestMethod]
    public void DetachedFrame_PreservesPreviousColorsAcrossGeometryAndAlphaChanges()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        using var scene = new RenderScene();
        var capture = new SceneCapture { RecordChangingContent = true };
        var grid = new ChangingGrid();
        Layout(grid);
        var frames = new List<(FrameSnapshot Frame, byte[] Pixels)>();
        FrameSnapshot? previous = null;
        for (int step = 0; step < 6; step++)
        {
            grid.Step = step;
            grid.InvalidateVisual();
            var expected = RenderSurface(factory, context => grid.Render(context));
            RenderSurface(factory, context => capture.Capture(scene, grid,
                new RenderDataRecorder(context) { SuppressDrawing = true }));
            previous = FrameSnapshot.TryCreate(scene, previous);
            Assert.IsNotNull(previous);
            frames.Add((previous, expected));
        }

        foreach (var (frame, pixels) in frames)
        {
            AssertPixelsEqual(pixels, RenderSurface(factory, context => frame.Replay(context, factory)), "grid");
        }
    }

    private sealed class DenseShape : Control
    {
        internal int Position { get; set; }

        protected override void OnRender(IGraphicsContext context)
        {
            for (int index = 0; index < 1024; index++)
            {
                context.FillRectangle(new Rect(index % 32, index / 32, 1, 1), Color.Black);
            }

            var path = new PathGeometry();
            path.MoveTo(Position, 60);
            path.LineTo(Position + 50, 70);
            path.LineTo(Position, 120);
            path.Close();
            context.FillPath(path, Color.FromArgb(255, 180, 20, 30));
        }
    }

    [TestMethod]
    public void DetachedFrame_KeepsPooledCommandsAndGeometryAcrossChangingFrames()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        var shape = new DenseShape();
        Layout(shape);
        using var scene = new RenderScene();
        var capture = new SceneCapture { RecordChangingContent = true };
        var expected = RenderSurface(factory, context => shape.Render(context));
        FrameSnapshot? first = null;
        RenderSurface(factory, context =>
        {
            var recorder = new RenderDataRecorder(context) { SuppressDrawing = true };
            for (int index = 0; index < 60; index++)
            {
                shape.Position = index * 3;
                shape.InvalidateVisual();
                capture.Capture(scene, shape, recorder);
                var snapshot = FrameSnapshot.TryCreate(scene);
                Assert.IsNotNull(snapshot);
                first ??= snapshot;
            }
        });
        Assert.IsNotNull(first);
        var latest = FrameSnapshot.TryCreate(scene);
        Assert.IsNotNull(latest);
        AssertPixelsEqual(expected, RenderSurface(factory, context => first.Replay(context, factory)), "initial frame");
        AssertPixelsEqual(RenderSurface(factory, context => shape.Render(context)),
            RenderSurface(factory, context => latest.Replay(context, factory)), "last frame");
    }

    [TestMethod]
    public void DetachedFrame_RefusesMissingSlotsAndAcceptsText()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        using var scene = new RenderScene();
        var leaf = new FillBox();
        Layout(leaf);
        var capture = new SceneCapture();
        RenderSurface(factory, context => capture.Capture(scene, leaf, context));
        Assert.IsNotNull(FrameSnapshot.TryCreate(scene));
        scene.FindNode(leaf)!.SetSlot(0, null);
        Assert.IsNull(FrameSnapshot.TryCreate(scene));
        var label = new TextBlock { Text = "Device text" };
        Layout(label);
        RenderSurface(factory, context => capture.Capture(scene, label, context));
        Assert.IsNotNull(FrameSnapshot.TryCreate(scene));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WorkerBuffers_RefreshTextAndPathsWithoutChangingActiveOrPublishedFrames(bool drawPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        using var scene = new RenderScene();
        var capture = new SceneCapture { RecordChangingContent = true, ReuseChangingBuffers = true };
        var pool = new FrameSnapshot.WorkerPool();
        var label = new TextBlock { Foreground = Color.FromRgb(24, 38, 57) };
        string[] labels = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"];
        var ring = new ProgressRing { Width = 86, Height = 86, Fill = Color.FromRgb(25, 90, 167) };
        UIElement root = drawPath ? ring : label;
        FrameSnapshot? active = null;
        FrameSnapshot? published = null;
        FrameSnapshot? current = null;
        byte[]? expected = null;
        long allocated = 0;
        try
        {
            RenderSurface(factory, context =>
            {
                var recorder = new RenderDataRecorder(context) { SuppressDrawing = true };
                for (int frame = 0; frame < 64; frame++)
                {
                    if (drawPath)
                    {
                        ring.Value = 5 + frame;
                        if (frame == 16)
                        {
                            ring.Width = 60;
                            ring.Fill = Color.FromRgb(166, 37, 52);
                        }
                    }
                    else
                    {
                        label.Text = labels[frame % labels.Length];
                        if (frame == 16)
                            label.Foreground = Color.FromRgb(170, 32, 42);
                    }
                    Layout(root);
                    capture.Capture(scene, root, recorder);
                    long start = GC.GetAllocatedBytesForCurrentThread();
                    current = pool.Capture(scene, current);
                    if (frame >= 24)
                    {
                        allocated += GC.GetAllocatedBytesForCurrentThread() - start;
                    }

                    Assert.IsNotNull(current);
                    if (frame == 11)
                    {
                        active = current;
                        active.AcquireRead();
                        published = FrameSnapshot.TryCreate(scene);
                        expected = RenderSurface(factory, output => root.Render(output));
                    }
                }
            });

            Assert.AreEqual(0L, allocated);
            Assert.IsNotNull(current);
            Assert.IsNotNull(active);
            Assert.IsNotNull(published);
            Assert.IsNotNull(expected);
            var latest = RenderSurface(factory, context => root.Render(context));
            Assert.IsFalse(expected.AsSpan().SequenceEqual(latest));
            AssertPixelsEqual(expected, RenderSurface(factory, context => active.Replay(context, factory)), "active");
            AssertPixelsEqual(expected, RenderSurface(factory, context => published.Replay(context, factory)), "published");
            AssertPixelsEqual(latest, RenderSurface(factory, context => current.Replay(context, factory)), "latest");
        }
        finally
        {
            active?.ReleaseRead();
        }
    }

    [TestMethod]
    public void WorkerBuffers_ReuseMovingGeometryWithoutChangingPublishedCommands()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        using var scene = new RenderScene();
        var capture = new SceneCapture { RecordChangingContent = true, ReuseChangingBuffers = true };
        var grid = new ChangingGrid();
        Layout(grid);
        var pool = new FrameSnapshot.WorkerPool();
        FrameSnapshot? current = null;
        FrameSnapshot? published = null;
        byte[]? expected = null;
        long allocated = 0;
        RenderSurface(factory, context =>
        {
            var recorder = new RenderDataRecorder(context) { SuppressDrawing = true };
            for (int frame = 0; frame < 60; frame++)
            {
                grid.Step = frame % 5;
                grid.InvalidateVisual();
                capture.Capture(scene, grid, recorder);
                long start = GC.GetAllocatedBytesForCurrentThread();
                current = pool.Capture(scene, current);
                if (frame >= 20)
                {
                    allocated += GC.GetAllocatedBytesForCurrentThread() - start;
                }

                Assert.IsNotNull(current);
                if (frame == 21)
                {
                    published = FrameSnapshot.TryCreate(scene);
                    expected = RenderSurface(factory, output => grid.Render(output));
                }
            }
        });

        Assert.AreEqual(0L, allocated);
        Assert.IsNotNull(published);
        Assert.IsNotNull(expected);
        Assert.IsNotNull(current);
        AssertPixelsEqual(expected, RenderSurface(factory, context => published.Replay(context, factory)), "observer");
        AssertPixelsEqual(RenderSurface(factory, context => grid.Render(context)),
            RenderSurface(factory, context => current.Replay(context, factory)), "latest");
    }

    [TestMethod]
    public async Task WorkerBuffers_ProtectActiveAndPublishedColorsAndRecycleDroppedFrames()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        using var scene = new RenderScene();
        var capture = new SceneCapture { RecordChangingContent = true, ReuseChangingBuffers = true };
        var grid = new ChangingGrid();
        Layout(grid);
        var pool = new FrameSnapshot.WorkerPool();
        FrameSnapshot? latest = null;
        FrameSnapshot Next(int step)
        {
            grid.Step = step;
            grid.InvalidateVisual();
            RenderSurface(factory, context => capture.Capture(scene, grid,
                new RenderDataRecorder(context) { SuppressDrawing = true }));
            latest = pool.Capture(scene, latest);
            Assert.IsNotNull(latest);
            return latest;
        }

        // Warm both writable slots and keep one private palette busy on the worker.
        for (int i = 0; i < 5; i++) Next(i + 6);
        var first = Next(11);
        var expected = RenderSurface(factory, context => grid.Render(context));
        var observer = FrameSnapshot.TryCreate(scene);
        Assert.IsNotNull(observer);
        using var entered = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        var timeout = TimeSpan.FromSeconds(5);
        var worker = new FrameWorker(frame =>
        {
            entered.Set();
            Assert.IsTrue(resume.Wait(timeout));
        });

        try
        {
            Assert.IsTrue(worker.TryPost(first));
            Assert.IsTrue(entered.Wait(timeout));
            var second = Next(12);
            Assert.IsTrue(worker.TryPost(second));
            var third = Next(13);
            Assert.AreNotSame(first, third);
            Assert.AreNotSame(second, third);
            Assert.IsTrue(worker.TryPost(third));
            Assert.AreSame(second, Next(14), "The superseded pending buffer must be writable again.");
            for (int step = 15; step < 25; step++)
            {
                var next = Next(step);
                Assert.AreNotSame(first, next);
                Assert.IsTrue(worker.TryPost(next));
            }

            AssertPixelsEqual(expected, RenderSurface(factory, context => first.Replay(context, factory)), "worker");
            AssertPixelsEqual(expected, RenderSurface(factory, context => observer.Replay(context, factory)), "observer");
        }
        finally
        {
            var stopped = worker.DisposeAsync();
            resume.Set();
            await stopped.AsTask().WaitAsync(timeout);
        }
    }

    [TestMethod]
    public async Task FrameWorker_SkipsSupersededFrameAndCancelsPendingOnStop()
    {
        var frames = CreateFrames();
        using var entered = new AutoResetEvent(false);
        using var resume = new AutoResetEvent(false);
        var seen = new List<FrameSnapshot>();
        var timeout = TimeSpan.FromSeconds(5);
        var worker = new FrameWorker(frame =>
        {
            seen.Add(frame);
            entered.Set();
            Assert.IsTrue(resume.WaitOne(timeout));
        });

        try
        {
            Assert.IsTrue(worker.TryPost(frames[0]));
            Assert.IsTrue(entered.WaitOne(timeout));
            Assert.IsTrue(worker.TryPost(frames[1]));
            Assert.IsTrue(worker.TryPost(frames[2]));
            resume.Set();
            Assert.IsTrue(entered.WaitOne(timeout));
            Assert.IsTrue(worker.TryPost(frames[3]));
            var stopped = worker.DisposeAsync();
            Assert.IsFalse(stopped.IsCompleted);
            Assert.IsFalse(worker.TryPost(frames[1]));
            resume.Set();
            await stopped.AsTask().WaitAsync(timeout);
            CollectionAssert.AreEqual(new[] { frames[0], frames[2] }, seen);
        }
        finally
        {
            resume.Set();
            await worker.DisposeAsync();
        }
    }

    [TestMethod]
    public async Task FrameWorker_FaultStopsFurtherSubmissions()
    {
        var frame = CreateFrames()[0];
        var failure = new InvalidOperationException("Render failed");
        var worker = new FrameWorker(_ => throw failure);
        Assert.IsTrue(worker.TryPost(frame));
        var reported = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => worker.Completion.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.AreSame(failure, reported);
        Assert.IsFalse(worker.TryPost(frame));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => worker.DisposeAsync().AsTask());
    }

    private static FrameSnapshot[] CreateFrames()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        using var scene = new RenderScene();
        var root = new FillBox();
        Layout(root);
        RenderSurface(factory, context => new SceneCapture().Capture(scene, root, context));
        return Enumerable.Range(0, 4).Select(_ => FrameSnapshot.TryCreate(scene)!).ToArray();
    }
}
