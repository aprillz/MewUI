using System.Collections;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform.Win32;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Direct2D;
using Aprillz.MewUI.Resources;

using MewUI.Test.Infrastructure;

namespace MewUI.Test.Rendering;

/// <summary>
/// What Direct2D and a window do after the GPU device is lost. The loss is reported by the test, either
/// directly or as the result of the native call that reports it, so the old native device still works:
/// the tests check which device an object belongs to, not only its pixels.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class Direct2DDeviceRecoveryTests
{
    private const int DEVICE_REMOVED = unchecked((int)0x887A0005);
    private const int DEVICE_RESET = unchecked((int)0x887A0007);
    private const int INVALID_ARGUMENT = unchecked((int)0x80070057);
    private const int UNSPECIFIED_FAILURE = unchecked((int)0x80004005);
    private const int WRONG_RESOURCE_DOMAIN = unchecked((int)0x88990015);
    private const int NOT_CURRENTLY_AVAILABLE = unchecked((int)0x887A0022);
    private const int WIDTH = 144;
    private const int HEIGHT = 96;
    private const int CENTER = (HEIGHT / 2 * WIDTH + WIDTH / 2) * 4;
    private const int REPEATED_LOSSES = 24;
    private const int END_DRAW_SLOT = 49;
    private const int PRESENT_SLOT = 8;
    private const int RESIZE_BUFFERS_SLOT = 13;
    private const int IS_CURRENT_SLOT = 13;
    private const int CREATE_DEVICE_CONTEXT_SLOT = 4;
    private const int CREATE_HWND_TARGET_SLOT = 14;
    private const int CREATE_D2D_DEVICE_SLOT = 17;
    private const int DEVICE_REMOVED_REASON_SLOT = 39;
    private const int LAST_PRESENT_COUNT_SLOT = 17;
    private const BindingFlags HIDDEN = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly TimeSpan THREAD_LIMIT = TimeSpan.FromSeconds(20);
    private static readonly Color TILE_COLOR = Color.FromRgb(193, 47, 23);

    [TestInitialize]
    public void RequireWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Direct2D is only on Windows.");
        }
    }

    [TestMethod]
    [DataRow(DEVICE_REMOVED)]
    [DataRow(DEVICE_RESET)]
    public void OffscreenFirst_AfterDeviceLoss_RecreatesDeviceContext(int result)
    {
        using var factory = new Direct2DGraphicsFactory();
        using var old = CreateSurface(factory);
        var oldGpu = RequireGpu(old);
        Paint(factory, old, Color.Black);
        nint oldContext = oldGpu.DeviceContext;
        var oldIdentity = factory.RenderIdentity;
        var notices = new List<GpuInteropInvalidatedEventArgs>();
        factory.GpuInteropInvalidated += (_, args) => notices.Add(args);

        Assert.IsFalse(factory.NotifyGpuDeviceLost(INVALID_ARGUMENT));
        Assert.AreEqual(0, notices.Count);
        Assert.IsTrue(oldGpu.IsDeviceCurrent);

        Assert.IsTrue(factory.NotifyGpuDeviceLost(result));
        Assert.AreEqual(1, notices.Count);
        Assert.AreEqual(GpuInteropInvalidationReason.DeviceLost, notices[0].Reason);
        Assert.IsFalse(oldGpu.IsDeviceCurrent);

        // Reading a native device or an affinity here would recover the device and hide the defect.
        using var fresh = CreateSurface(factory);
        var freshGpu = RequireGpu(fresh);
        Assert.IsTrue(freshGpu.IsDeviceCurrent);
        Assert.AreNotEqual(oldIdentity, factory.RenderIdentity, "the surface was made on the context of the lost device");
        var recovered = factory.RenderIdentity;
        nint context = freshGpu.DeviceContext;
        Assert.AreNotEqual((nint)0, factory.NativeD3D11Device);
        Assert.AreEqual(recovered, factory.RenderIdentity, "the device was recovered only after the surface was made");
        Assert.IsTrue(freshGpu.IsDeviceCurrent);

        using var next = CreateSurface(factory);
        Assert.AreEqual(context, RequireGpu(next).DeviceContext, "the recovered context was not reused");
        Assert.AreEqual(recovered, factory.RenderIdentity);
        Assert.AreNotEqual(oldContext, (nint)0);

        Paint(factory, fresh, Color.White);
        AssertUniform(ReadPixels(factory, fresh), 255);
    }

    [TestMethod]
    public void RetainedFrame_DeviceLoss_RecreatesSurfaceAtSameSize()
    {
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        using var dimensions = factory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(WIDTH, HEIGHT));
        var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        window.RaiseLoaded();
        try
        {
            var acquire = typeof(Window).GetMethod("AcquireRetainedFrameSurface", HIDDEN)!;
            var first = (IRenderSurface)acquire.Invoke(window, [dimensions])!;
            var firstGpu = RequireGpu(first);
            Assert.AreSame(first, acquire.Invoke(window, [dimensions]));

            Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_RESET));
            Assert.IsFalse(firstGpu.IsDeviceCurrent);

            var second = (IRenderSurface)acquire.Invoke(window, [dimensions])!;
            Assert.AreNotSame(first, second, "a surface of the lost device was taken for its size");
            Assert.IsTrue(first.IsDisposed);
            Assert.IsTrue(RequireGpu(second).IsDeviceCurrent);
            Assert.AreSame(second, acquire.Invoke(window, [dimensions]));
            Paint(factory, second, Color.White);
            AssertUniform(ReadPixels(factory, second), 255);
        }
        finally
        {
            CloseWindow(window, window.Handle);
        }
    }

    [TestMethod]
    public void DeviceLoss_DrawsTheWholeFrameAgain()
    {
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(WIDTH, HEIGHT));
        var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        window.Content = new Tile();
        window.RaiseLoaded();
        try
        {
            window.RenderFrameToSurface(surface);
            window.RenderFrameToSurface(surface);
            window.RenderFrameToSurface(surface);
            Assert.IsNotNull(window.LastRetainedDirtyRect, "an unchanged frame has to repaint nothing before the loss");

            Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));
            window.RenderFrameToSurface(surface);
            Assert.IsNull(window.LastRetainedDirtyRect, "the first frame on the new device repainted only a part");

            window.RenderFrameToSurface(surface);
            Assert.IsNotNull(window.LastRetainedDirtyRect, "the frames after it went on drawing everything");
        }
        finally
        {
            CloseWindow(window, window.Handle);
        }
    }

    [TestMethod]
    public void BitmapCache_DeviceLoss_RebuildsWithoutContentChange()
    {
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        using var before = CreateSurface(factory);
        RequireGpu(before);
        var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        var tile = new Tile { CacheMode = new BitmapCache() };
        window.Content = tile;
        window.RaiseLoaded();
        try
        {
            window.RenderFrameToSurface(before);
            window.RenderFrameToSurface(before);
            object previous = CacheOf(tile);
            int draws = tile.Draws;
            byte[] expected = ReadPixels(factory, before);
            Assert.AreEqual(TILE_COLOR.R, expected[CENTER + 2]);

            Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));
            using var after = CreateSurface(factory);
            RequireGpu(after);
            window.RenderFrameToSurface(after);
            object replacement = CacheOf(tile);
            Assert.AreNotSame(previous, replacement);
            Assert.IsTrue(tile.Draws > draws);
            CollectionAssert.AreEqual(expected, ReadPixels(factory, after));

            int rebuilt = tile.Draws;
            window.RenderFrameToSurface(after);
            Assert.AreSame(replacement, CacheOf(tile));
            Assert.AreEqual(rebuilt, tile.Draws);
            CollectionAssert.AreEqual(expected, ReadPixels(factory, after));
        }
        finally
        {
            tile.CacheMode = null;
            CloseWindow(window, window.Handle);
        }
    }

    [TestMethod]
    public void VectorImageCache_DeviceLoss_IsRasterizedAgain()
    {
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        using var before = CreateSurface(factory);
        RequireGpu(before);
        var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        var image = new Image { Source = new SolidVector(), StretchMode = Stretch.Fill };
        window.Content = image;
        window.RaiseLoaded();
        try
        {
            window.RenderFrameToSurface(before);
            byte[] expected = ReadPixels(factory, before);
            Assert.AreEqual(TILE_COLOR.R, expected[CENTER + 2]);

            Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));
            using var after = CreateSurface(factory);
            RequireGpu(after);
            window.RenderFrameToSurface(after);
            CollectionAssert.AreEqual(expected, ReadPixels(factory, after));
        }
        finally
        {
            window.Content = null;
            CloseWindow(window, window.Handle);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ScratchSurface_OfALostDevice_IsNotHandedOutAgain(bool pooledAtTheLoss)
    {
        using var factory = new Direct2DGraphicsFactory();
        var rented = factory.AcquireScratchSurface(WIDTH, HEIGHT);
        if (pooledAtTheLoss)
        {
            factory.ReleaseScratchSurface(rented);
        }

        Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));
        if (!pooledAtTheLoss)
        {
            factory.ReleaseScratchSurface(rented);
        }

        var next = factory.AcquireScratchSurface(WIDTH, HEIGHT);
        Assert.IsTrue(RequireGpu(RenderSurfaceResource.ResolveBackendSurface(next)).IsDeviceCurrent);
        factory.ReleaseScratchSurface(next);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void PassEndingInDeviceLoss_ReportsItOnce(bool failsAtPresent)
    {
        using var factory = new Direct2DGraphicsFactory();
        using var surface = CreateSurface(factory);
        var gpu = RequireGpu(surface);
        int presents = 0;
        int losses = 0;
        factory.GpuInteropInvalidated += (_, _) => losses++;
        using var context = new Direct2DGraphicsContext(
            factory,
            hwnd: 0,
            factory.Factory1Handle,
            dwriteFactory: 0,
            defaultStrokeStyle: 0,
            onRecreateTarget: null,
            onPresentTarget: () =>
            {
                presents++;
                return failsAtPresent ? DEVICE_REMOVED : 0;
            },
            ownsRenderTarget: false);

        using (var failure = failsAtPresent ? null : new FailingCall(gpu.DeviceContext, END_DRAW_SLOT, DEVICE_REMOVED))
        {
            context.BeginFrame(surface);
            context.Clear(Color.White);
            context.EndFrame();
            Assert.AreEqual(failsAtPresent ? 0 : 1, failure?.Calls ?? 0);
        }

        Assert.AreEqual(failsAtPresent ? 1 : 0, presents);
        Assert.AreEqual(1, losses);
        Assert.IsFalse(gpu.IsDeviceCurrent);

        using var fresh = CreateSurface(factory);
        Assert.IsTrue(RequireGpu(fresh).IsDeviceCurrent);
        Paint(factory, fresh, Color.White);
        AssertUniform(ReadPixels(factory, fresh), 255);
        Assert.AreEqual(1, losses);
    }

    [TestMethod]
    public void DeviceLossInsideAPass_KeepsNestedPassesPaired()
    {
        using var factory = new Direct2DGraphicsFactory();
        using var outer = CreateSurface(factory);
        RequireGpu(outer);
        using (var outerContext = factory.CreateContext(outer))
        {
            outerContext.BeginFrame(outer);
            outerContext.Clear(Color.Black);
            Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));

            using var inner = CreateSurface(factory);
            Assert.IsTrue(RequireGpu(inner).IsDeviceCurrent);
            Paint(factory, inner, Color.White);
            AssertUniform(ReadPixels(factory, inner), 255);
            outerContext.EndFrame();
        }

        using var next = CreateSurface(factory);
        Assert.IsTrue(RequireGpu(next).IsDeviceCurrent);
        Paint(factory, next, Color.White);
        AssertUniform(ReadPixels(factory, next), 255);
    }

    [TestMethod]
    public void PassOfTheLostDevice_DoesNotLoseTheRecoveredOne()
    {
        using var factory = new Direct2DGraphicsFactory();
        using var old = CreateSurface(factory);
        var oldGpu = RequireGpu(old);
        using var context = factory.CreateContext(old);
        using var failure = new FailingCall(oldGpu.DeviceContext, END_DRAW_SLOT, DEVICE_REMOVED);
        context.BeginFrame(old);
        Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));
        using var fresh = CreateSurface(factory);
        Assert.IsTrue(RequireGpu(fresh).IsDeviceCurrent);

        context.EndFrame();

        Assert.AreEqual(1, failure.Calls);
        Assert.IsTrue(RequireGpu(fresh).IsDeviceCurrent, "the end of a pass on the lost device took the new device with it");
    }

    [TestMethod]
    public void ImageDrawnBeforeTheLoss_IsUploadedToTheNewDevice()
    {
        using var factory = new Direct2DGraphicsFactory();
        using var image = factory.CreateImageView(new SolidPixels());
        for (int round = 0; round < 6; round++)
        {
            int losses = 0;
            void Count(object? sender, GpuInteropInvalidatedEventArgs args) => losses++;
            factory.GpuInteropInvalidated += Count;
            using (var surface = CreateSurface(factory))
            {
                RequireGpu(surface);
                using (var context = factory.CreateContext(surface))
                {
                    context.BeginFrame(surface);
                    context.DrawImage(image, new Rect(0, 0, WIDTH, HEIGHT));
                    context.EndFrame();
                }

                Assert.AreEqual(0, losses, $"round {round}: drawing the image failed the pass");
                AssertUniform(ReadPixels(factory, surface), 255);
            }

            factory.GpuInteropInvalidated -= Count;
            Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));
        }
    }

    [TestMethod]
    public void RepeatedDeviceLoss_RecoversWithoutResourceGrowth()
    {
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        var tile = new Tile { CacheMode = new BitmapCache() };
        window.Content = tile;
        window.RaiseLoaded();
        try
        {
            (int Contexts, int Surfaces, RenderResourceCacheStatistics Cache) baseline = default;
            for (int round = 0; round < REPEATED_LOSSES; round++)
            {
                using (var surface = CreateSurface(factory))
                {
                    Assert.IsTrue(RequireGpu(surface).IsDeviceCurrent, $"round {round}");
                    window.RenderFrameToSurface(surface);
                    window.RenderFrameToSurface(surface);
                    Assert.AreEqual(TILE_COLOR.R, ReadPixels(factory, surface)[CENTER + 2], $"round {round}");

                    var counts = (
                        CountOf(factory, "_threadDeviceContexts"),
                        CountOf(factory, "_trackedGpuPixelSurfaces"),
                        ((RenderResourceCache)factory.ResourceCache!).GetStatistics());
                    if (round == 1)
                    {
                        baseline = counts;
                    }
                    else if (round > 1)
                    {
                        Assert.AreEqual(baseline, counts, $"round {round}");
                    }
                }

                Assert.IsTrue(factory.NotifyGpuDeviceLost(round % 2 == 0 ? DEVICE_REMOVED : DEVICE_RESET));
            }
        }
        finally
        {
            tile.CacheMode = null;
            CloseWindow(window, window.Handle);
        }
    }

    [TestMethod]
    public void BackgroundRendering_DeviceLoss_RecoversSafely()
    {
        using var factory = new Direct2DGraphicsFactory();
        using var ui = CreateSurface(factory);
        RequireGpu(ui);
        using var passOpen = new ManualResetEventSlim();
        using var lost = new ManualResetEventSlim();
        Exception? failure = null;
        bool oldLost = false;
        bool newCurrent = false;
        byte[]? pixels = null;
        var worker = new Thread(() =>
        {
            try
            {
                using var background = factory.AcquireBackgroundRenderScope();
                using var old = CreateSurface(factory);
                using (var context = factory.CreateContext(old))
                {
                    context.BeginFrame(old);
                    context.Clear(Color.Black);
                    passOpen.Set();
                    Assert.IsTrue(lost.Wait(THREAD_LIMIT));
                    context.FillRectangle(new Rect(0, 0, WIDTH, HEIGHT), Color.White);
                    context.EndFrame();
                }

                oldLost = !RequireGpu(old).IsDeviceCurrent;
                using var fresh = CreateSurface(factory);
                newCurrent = RequireGpu(fresh).IsDeviceCurrent;
                Paint(factory, fresh, Color.White);
                pixels = ReadPixels(factory, fresh);
            }
            catch (Exception error)
            {
                failure = error;
                passOpen.Set();
            }
        });
        worker.Start();
        Assert.IsTrue(passOpen.Wait(THREAD_LIMIT));

        // The device is lost and recovered here while the worker still has a pass open on the old one.
        Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));
        using var recovered = CreateSurface(factory);
        Assert.IsTrue(RequireGpu(recovered).IsDeviceCurrent);
        lost.Set();
        Assert.IsTrue(worker.Join(THREAD_LIMIT), "the worker did not finish");

        Assert.IsNull(failure, failure?.ToString());
        Assert.IsTrue(oldLost);
        Assert.IsTrue(newCurrent);
        AssertUniform(pixels!, 255);
        Assert.IsTrue(RequireGpu(recovered).IsDeviceCurrent, "the worker's old pass took the new device with it");
        Paint(factory, recovered, Color.White);
        AssertUniform(ReadPixels(factory, recovered), 255);
    }

    [TestMethod]
    public void DeviceLossDuringAnExternalWrite_DoesNotDeadlock()
    {
        using var factory = new Direct2DGraphicsFactory();
        using var writing = new ManualResetEventSlim();
        using var reported = new ManualResetEventSlim();
        Exception? failure = null;
        var writer = new Thread(() =>
        {
            try
            {
                using var target = CreateSurface(factory);
                using var write = RequireGpu(target).BeginExternalWrite();
                writing.Set();

                // Long enough for the reporting thread to reach the surface it cannot enter.
                _ = reported.Wait(TimeSpan.FromMilliseconds(500));
                using var other = CreateSurface(factory);
            }
            catch (Exception error)
            {
                failure = error;
                writing.Set();
            }
        })
        { IsBackground = true };
        var reporter = new Thread(() =>
        {
            _ = factory.NotifyGpuDeviceLost(DEVICE_REMOVED);
            reported.Set();
        })
        { IsBackground = true };
        writer.Start();
        Assert.IsTrue(writing.Wait(THREAD_LIMIT));
        reporter.Start();

        bool finished = writer.Join(TimeSpan.FromSeconds(5)) & reporter.Join(TimeSpan.FromSeconds(5));

        Assert.IsTrue(finished, "the writer and the thread reporting the loss wait for each other");
        Assert.IsNull(failure, failure?.ToString());
    }

    [TestMethod]
    public void ConcurrentRendering_SurvivesRepeatedDeviceLoss()
    {
        const int WORKERS = 3;
        using var factory = new Direct2DGraphicsFactory();
        using var stop = new ManualResetEventSlim();
        int[] passes = new int[WORKERS];
        Exception? failure = null;
        var workers = new Thread[WORKERS];
        for (int index = 0; index < WORKERS; index++)
        {
            int slot = index;
            workers[index] = new Thread(() =>
            {
                try
                {
                    while (!stop.IsSet)
                    {
                        using var surface = CreateSurface(factory);
                        Paint(factory, surface, Color.White);
                        Interlocked.Increment(ref passes[slot]);
                    }
                }
                catch (Exception error)
                {
                    Interlocked.CompareExchange(ref failure, error, null);
                }
            });
            workers[index].Start();
        }

        for (int round = 0; round < REPEATED_LOSSES; round++)
        {
            int seen = Volatile.Read(ref passes[round % WORKERS]);
            Assert.IsTrue(SpinWait.SpinUntil(
                () => Volatile.Read(ref failure) != null || Volatile.Read(ref passes[round % WORKERS]) > seen, THREAD_LIMIT));
            _ = factory.NotifyGpuDeviceLost(DEVICE_REMOVED);
        }

        stop.Set();
        foreach (var worker in workers)
        {
            Assert.IsTrue(worker.Join(THREAD_LIMIT), "a worker did not finish");
        }

        Assert.IsNull(failure, failure?.ToString());
        using var last = CreateSurface(factory);
        Assert.IsTrue(RequireGpu(last).IsDeviceCurrent);
        Paint(factory, last, Color.White);
        AssertUniform(ReadPixels(factory, last), 255);
    }

    [TestMethod]
    public void ExternalHandles_KeepTheDeviceTheyWereMadeOn()
    {
        using var factory = new Direct2DGraphicsFactory();
        using var old = CreateSurface(factory);
        var oldGpu = RequireGpu(old);
        nint oldDevice = factory.NativeD3D11Device;
        using var lease = oldGpu.Acquire();
        using (var write = oldGpu.BeginExternalWrite())
        {
            nint texture = write.NativeHandle;
            Assert.AreEqual(oldDevice, DeviceOf(lease));
            Assert.AreEqual(oldDevice, write.NativeDeviceHandle);

            Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));

            Assert.AreEqual(oldDevice, write.NativeDeviceHandle, "a texture of the lost device was offered with the new device");
            Assert.AreEqual(oldDevice, DeviceOf(write));
            Assert.AreEqual(texture, write.NativeHandle, "the texture went away while it was being written");
        }

        Assert.AreEqual(oldDevice, DeviceOf(lease), "a texture of the lost device was labelled with the new device");
        Assert.AreNotEqual(oldDevice, factory.NativeD3D11Device);
        using var fresh = CreateSurface(factory);
        using var freshLease = RequireGpu(fresh).Acquire();
        Assert.AreEqual(factory.NativeD3D11Device, DeviceOf(freshLease));
    }

    [TestMethod]
    public void DrawingAResourceOfAnotherDevice_FailsThePassAndKeepsTheDevice()
    {
        using var factory = new Direct2DGraphicsFactory();
        using var old = CreateSurface(factory);
        using var stale = factory.CreateImageFromNativeBitmap(RequireGpu(old).Bitmap, WIDTH, HEIGHT);
        Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));
        using var bystander = CreateSurface(factory);
        using var surface = CreateSurface(factory);
        var identity = factory.RenderIdentity;
        var notices = new List<GpuInteropInvalidationReason>();
        factory.GpuInteropInvalidated += (_, args) => notices.Add(args.Reason);

        using (var context = factory.CreateContext(surface))
        {
            context.BeginFrame(surface);
            context.DrawImage(stale, new Rect(0, 0, WIDTH, HEIGHT));
            context.EndFrame();
        }

        CollectionAssert.AreEqual(new[] { GpuInteropInvalidationReason.ExternalResourceMismatch }, notices);
        Assert.AreEqual(identity, factory.RenderIdentity, "a mistake of the caller cost every window its device");
        Assert.IsTrue(RequireGpu(bystander).IsDeviceCurrent);
        Assert.IsTrue(RenderSurfaceResource.IsContentLost(surface), "the failed pass left its surface marked as good");

        Paint(factory, surface, Color.White);
        Assert.IsFalse(RenderSurfaceResource.IsContentLost(surface));
        AssertUniform(ReadPixels(factory, surface), 255);
        Assert.AreEqual(1, notices.Count);
    }

    [TestMethod]
    [DataRow(UNSPECIFIED_FAILURE)]
    [DataRow(WRONG_RESOURCE_DOMAIN)]
    public void FailureThatDoesNotNameTheLoss_IsCheckedWithTheDevice(int result)
    {
        using var factory = new Direct2DGraphicsFactory();
        using var surface = CreateSurface(factory);
        var gpu = RequireGpu(surface);
        Assert.IsFalse(factory.NotifyGpuDeviceLost(result));
        Assert.IsTrue(gpu.IsDeviceCurrent);

        using var removed = new FailingCall(factory.NativeD3D11Device, DEVICE_REMOVED_REASON_SLOT, DEVICE_REMOVED);
        Assert.IsTrue(factory.NotifyGpuDeviceLost(result));
        Assert.IsFalse(gpu.IsDeviceCurrent);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void HardwareDeviceMissingAfterTheLoss_IsTakenBackOnceItCanBeMade(bool adaptersChange)
    {
        using var factory = new Direct2DGraphicsFactory();
        RequireHardware(factory);
        using (var missing = new FailingCall(factory.Factory1Handle, CREATE_D2D_DEVICE_SLOT, UNSPECIFIED_FAILURE, runsOriginal: false))
        {
            Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));
            using var standIn = CreateSurface(factory);
            Assert.IsNotInstanceOfType<Direct2DGpuPixelRenderSurface>(standIn);
            Paint(factory, standIn, Color.White);
            AssertUniform(ReadPixels(factory, standIn), 255);

            // The change is answered with one attempt, not with one for every frame after it.
            int before = missing.Calls;
            using (AdaptersChanged(factory))
            {
                Assert.IsFalse(factory.TryLeaveStandInDevice());
            }

            Assert.AreEqual(before + 1, missing.Calls);
            Assert.IsFalse(factory.TryLeaveStandInDevice());
            Assert.AreEqual(before + 1, missing.Calls);
        }

        if (adaptersChange)
        {
            using (AdaptersChanged(factory))
            {
                Assert.IsTrue(factory.TryLeaveStandInDevice());
            }
        }
        else
        {
            Assert.IsTrue(SpinWait.SpinUntil(factory.TryLeaveStandInDevice, THREAD_LIMIT), "the stand-in stayed for good");
        }

        using var after = CreateSurface(factory);
        Assert.IsTrue(RequireGpu(after).IsDeviceCurrent);
        Assert.IsFalse(factory.TryLeaveStandInDevice());
    }

    [TestMethod]
    [TestCategory("WindowsDesktop")]
    [DataRow(false)]
    [DataRow(true)]
    public void WindowOnTheStandIn_ReturnsToTheHardwareDeviceWhenItDraws(bool transparent)
    {
        RequireDesktop();
        using var native = new NativeSurface(transparent);
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        RequireHardware(factory);
        PromoteToSwapChain(factory, native);
        var window = CreateWindow(transparent);
        window.RaiseLoaded();
        int frames = 0;
        window.FrameRendered += () => frames++;
        try
        {
            window.RenderFrame(native);
            _ = VerifyChain(factory, native);
            Assert.AreEqual(1, frames);

            // Without any device only an opaque window can be shown, through an HWND target.
            int shown = transparent ? 1 : 2;
            using (new FailingCall(factory.Factory1Handle, CREATE_D2D_DEVICE_SLOT, UNSPECIFIED_FAILURE, runsOriginal: false))
            {
                Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));
                window.RenderFrame(native);
                Assert.AreEqual(shown, frames);
            }

            using (AdaptersChanged(factory))
            {
                window.RenderFrame(native);
                Assert.AreEqual(shown, frames, "the frame drawn on the stand-in was taken for one on the new device");
            }

            window.RenderFrame(native);
            Assert.AreEqual(shown + 1, frames);
            _ = VerifyChain(factory, native);
        }
        finally
        {
            CloseWindow(window, native.Hwnd);
        }
    }

    [TestMethod]
    [TestCategory("WindowsDesktop")]
    [DataRow(false)]
    [DataRow(true)]
    public void ResizeReportingDeviceLoss_RecoversWithASwapChain(bool transparent)
    {
        RequireDesktop();
        using var native = new NativeSurface(transparent);
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        PromoteToSwapChain(factory, native);
        var window = CreateWindow(transparent);
        window.RaiseLoaded();
        int frames = 0;
        int losses = 0;
        window.FrameRendered += () => frames++;
        factory.GpuInteropInvalidated += (_, args) => losses += args.Reason == GpuInteropInvalidationReason.DeviceLost ? 1 : 0;
        try
        {
            window.RenderFrame(native);
            object target = VerifyChain(factory, native);
            native.Resize(WIDTH + 32, HEIGHT + 16);
            using (var failure = new FailingCall(HandleOf(target, "SwapChain"), RESIZE_BUFFERS_SLOT, DEVICE_REMOVED, runsOriginal: false))
            {
                window.RenderFrame(native);
                Assert.AreEqual(1, failure.Calls);
            }

            Assert.AreEqual(1, losses, "the loss the resize reported was dropped");
            Assert.AreEqual(1, frames, "the failed frame was reported as shown");
            window.RenderFrame(native);
            Assert.AreEqual(2, frames);
            Assert.AreNotSame(target, VerifyChain(factory, native));
        }
        finally
        {
            CloseWindow(window, native.Hwnd);
        }
    }

    [TestMethod]
    [TestCategory("WindowsDesktop")]
    [DataRow(false)]
    [DataRow(true)]
    public void SwapChainThatCannotBeMade_FailsTheFrameAndIsTriedAgain(bool transparent)
    {
        RequireDesktop();
        using var native = new NativeSurface(transparent);
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        PromoteToSwapChain(factory, native);
        var window = CreateWindow(transparent);
        window.RaiseLoaded();
        int frames = 0;
        window.FrameRendered += () => frames++;
        try
        {
            using (CreateSurface(factory))
            using (var failure = new FailingCall(factory.NativeD2DDevice, CREATE_DEVICE_CONTEXT_SLOT, UNSPECIFIED_FAILURE, runsOriginal: false))
            {
                window.RenderFrame(native);
                Assert.IsTrue(failure.Calls > 0);
                Assert.AreEqual(0, frames, "a frame that could not be shown was taken for one that was");
            }

            window.RenderFrame(native);
            Assert.AreEqual(1, frames);
            _ = VerifyChain(factory, native);
        }
        finally
        {
            CloseWindow(window, native.Hwnd);
        }
    }

    [TestMethod]
    [TestCategory("WindowsDesktop")]
    [DataRow(false)]
    [DataRow(true)]
    public void PresentThatIsNotAvailableYet_FailsTheFrameOnly(bool transparent)
    {
        RequireDesktop();
        using var native = new NativeSurface(transparent);
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        PromoteToSwapChain(factory, native);
        var window = CreateWindow(transparent);
        window.RaiseLoaded();
        int frames = 0;
        int losses = 0;
        window.FrameRendered += () => frames++;
        factory.GpuInteropInvalidated += (_, _) => losses++;
        try
        {
            window.RenderFrame(native);
            object target = VerifyChain(factory, native);
            using (var failure = new FailingCall(HandleOf(target, "SwapChain"), PRESENT_SLOT, NOT_CURRENTLY_AVAILABLE, runsOriginal: false))
            {
                window.NotePresentedFrameLost();
                window.RenderFrame(native);
                Assert.AreEqual(1, failure.Calls);
                Assert.AreEqual(1, frames, "a frame that was not presented was taken for one that was");
            }

            window.RenderFrame(native);
            Assert.AreEqual(2, frames);
            Assert.AreEqual(0, losses);
            Assert.AreSame(target, VerifyChain(factory, native));
        }
        finally
        {
            CloseWindow(window, native.Hwnd);
        }
    }

    [TestMethod]
    [TestCategory("WindowsDesktop")]
    public void WindowTargetMadeOnALostDevice_DoesNotThrow()
    {
        RequireDesktop();
        using var native = new NativeSurface(transparent: false);
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        var window = CreateWindow(transparent: false);
        window.RaiseLoaded();
        int frames = 0;
        window.FrameRendered += () => frames++;
        try
        {
            using (var failure = new FailingCall(factory.Factory1Handle, CREATE_HWND_TARGET_SLOT, DEVICE_REMOVED, runsOriginal: false))
            {
                window.RenderFrame(native);
                Assert.IsTrue(failure.Calls > 0);
                Assert.AreEqual(0, frames);
            }

            window.RenderFrame(native);
            Assert.AreEqual(1, frames);
        }
        finally
        {
            CloseWindow(window, native.Hwnd);
        }
    }

    [TestMethod]
    [TestCategory("WindowsDesktop")]
    [DataRow(false)]
    [DataRow(true)]
    public void WindowTargetGivenAResourceOfAnotherDevice_DrawsTheFrameAgain(bool transparent)
    {
        RequireDesktop();
        using var native = new NativeSurface(transparent);
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        PromoteToSwapChain(factory, native);
        var window = CreateWindow(transparent);
        window.RaiseLoaded();
        int frames = 0;
        window.FrameRendered += () => frames++;
        try
        {
            window.RenderFrame(native);
            object target = VerifyChain(factory, native);
            var identity = factory.RenderIdentity;
            window.NotePresentedFrameLost();
            using (var failure = new FailingCall(HandleOf(target, "RenderTarget"), END_DRAW_SLOT, WRONG_RESOURCE_DOMAIN))
            {
                window.RenderFrame(native);
                Assert.AreEqual(1, failure.Calls);
            }

            Assert.AreEqual(1, frames, "the failed frame was reported as shown");
            Assert.AreEqual(identity, factory.RenderIdentity);
            window.RenderFrame(native);
            Assert.AreEqual(2, frames);
            Assert.AreSame(target, VerifyChain(factory, native));
        }
        finally
        {
            CloseWindow(window, native.Hwnd);
        }
    }

    [TestMethod]
    [TestCategory("WindowsDesktop")]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void DeviceLossDuringRetainedFrame_DiscardsCurrentFrame(bool transparent, bool inGroup)
    {
        RequireDesktop();
        using var native = new NativeSurface(transparent);
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        PromoteToSwapChain(factory, native);
        var window = CreateWindow(transparent);
        var tile = new Tile();
        window.Content = inGroup ? new Border { Opacity = 0.5, Child = tile } : tile;
        window.RaiseLoaded();
        int firstFrames = 0;
        int frames = 0;
        window.FirstFrameRendered += () => firstFrames++;
        window.FrameRendered += () => frames++;
        tile.OnDraw = () =>
        {
            tile.OnDraw = null;
            Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));
        };
        try
        {
            window.RenderFrame(native);
            Assert.IsNull(tile.OnDraw, "the frame did not reach the element");
            Assert.AreEqual((0, 0), (firstFrames, frames), "a frame that never reached the screen was reported as shown");
            Assert.AreEqual(0, window.PresentCounts.Presented);

            window.RenderFrame(native);
            Assert.AreEqual((1, 1), (firstFrames, frames));
            Assert.AreEqual(1, window.PresentCounts.Presented);
            Assert.IsTrue(RequireGpu(FrameOf(window)).IsDeviceCurrent);
            Assert.IsTrue(ReadPixels(factory, FrameOf(window))[CENTER + 2] > 60);
            _ = VerifyChain(factory, native);

            window.RenderFrame(native);
            Assert.AreEqual(2, frames);
        }
        finally
        {
            CloseWindow(window, native.Hwnd);
        }
    }

    [TestMethod]
    [TestCategory("WindowsDesktop")]
    [DataRow(false, true)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    [DataRow(true, false)]
    public void WindowTargetReportingDeviceLoss_DiscardsCurrentFrame(bool transparent, bool failsAtPresent)
    {
        RequireDesktop();
        using var native = new NativeSurface(transparent);
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        PromoteToSwapChain(factory, native);
        var window = CreateWindow(transparent);
        var tile = new Tile();
        window.Content = tile;
        window.RaiseLoaded();
        int frames = 0;
        window.FrameRendered += () => frames++;
        try
        {
            window.RenderFrame(native);
            Assert.AreEqual(1, frames);
            object target = VerifyChain(factory, native);
            byte[] expected = ReadPixels(factory, FrameOf(window));
            tile.InvalidateVisual();
            using (var failure = new FailingCall(
                HandleOf(target, failsAtPresent ? "SwapChain" : "RenderTarget"),
                failsAtPresent ? PRESENT_SLOT : END_DRAW_SLOT,
                DEVICE_REMOVED))
            {
                window.RenderFrame(native);
                Assert.AreEqual(1, failure.Calls);
            }

            Assert.AreEqual(1, frames, "the failed frame was reported as shown");
            Assert.AreEqual(1, window.PresentCounts.Presented);
            Assert.AreEqual(0, TargetsOf(factory).Count);

            window.RenderFrame(native);
            Assert.AreEqual(2, frames);
            Assert.AreEqual(2, window.PresentCounts.Presented);
            Assert.AreNotSame(target, VerifyChain(factory, native));
            CollectionAssert.AreEqual(expected, ReadPixels(factory, FrameOf(window)));
        }
        finally
        {
            CloseWindow(window, native.Hwnd);
        }
    }

    [TestMethod]
    [TestCategory("WindowsDesktop")]
    [DataRow(false)]
    [DataRow(true)]
    public void MultipleWindows_DeviceLoss_RecoversAllTargets(bool transparentFirst)
    {
        RequireDesktop();
        using var opaqueNative = new NativeSurface(transparent: false);
        using var clearNative = new NativeSurface(transparent: true);
        using var factory = new Direct2DGraphicsFactory();
        using var scope = new DefaultGraphicsFactoryScope(factory);
        PromoteToSwapChain(factory, opaqueNative);
        var opaque = CreateWindow(transparent: false);
        var clear = CreateWindow(transparent: true);
        opaque.RaiseLoaded();
        clear.RaiseLoaded();
        try
        {
            opaque.RenderFrame(opaqueNative);
            clear.RenderFrame(clearNative);
            byte[] opaquePixels = ReadPixels(factory, FrameOf(opaque));
            byte[] clearPixels = ReadPixels(factory, FrameOf(clear));
            Assert.AreEqual((byte)195, opaquePixels[CENTER]);
            Assert.IsTrue(clearPixels[CENTER + 3] is >= 127 and <= 129);

            for (int round = 0; round < REPEATED_LOSSES; round++)
            {
                object opaqueTarget = VerifyChain(factory, opaqueNative);
                object clearTarget = VerifyChain(factory, clearNative);
                var opaqueFrame = FrameOf(opaque);
                var clearFrame = FrameOf(clear);

                Assert.IsTrue(factory.NotifyGpuDeviceLost(DEVICE_REMOVED));
                Assert.AreEqual(0, TargetsOf(factory).Count);
                AssertReleased(opaqueTarget);
                AssertReleased(clearTarget);

                if (transparentFirst)
                {
                    clear.RenderFrame(clearNative);
                    opaque.RenderFrame(opaqueNative);
                }
                else
                {
                    opaque.RenderFrame(opaqueNative);
                    clear.RenderFrame(clearNative);
                }

                Assert.AreEqual(2, TargetsOf(factory).Count);
                Assert.AreNotSame(opaqueTarget, VerifyChain(factory, opaqueNative));
                Assert.AreNotSame(clearTarget, VerifyChain(factory, clearNative));
                Assert.AreNotSame(opaqueFrame, FrameOf(opaque));
                Assert.AreNotSame(clearFrame, FrameOf(clear));
                Assert.AreEqual(1, CountOf(factory, "_threadDeviceContexts"));
                CollectionAssert.AreEqual(opaquePixels, ReadPixels(factory, FrameOf(opaque)));
                CollectionAssert.AreEqual(clearPixels, ReadPixels(factory, FrameOf(clear)));
            }
        }
        finally
        {
            CloseWindow(clear, clearNative.Hwnd);
            CloseWindow(opaque, opaqueNative.Hwnd);
        }
    }

    private static void RequireDesktop()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10) || !Environment.UserInteractive)
        {
            Assert.Inconclusive("Needs an interactive Windows 10 desktop.");
        }
    }

    private static Window CreateWindow(bool transparent)
    {
        var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        window.PlatformReportsLostFrames = true;
        window.AllowsTransparency = transparent;
        window.Background = transparent ? Color.FromArgb(128, 255, 0, 0) : Color.FromRgb(15, 35, 195);
        return window;
    }

    private static void CloseWindow(Window window, nint handle)
    {
        window.ReleaseWindowGraphicsResources(handle);
        window.RaiseClosed();
    }

    private static IRenderSurface CreateSurface(Direct2DGraphicsFactory factory)
        => factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(WIDTH, HEIGHT, 1.0, hasAlpha: true));

    private static void RequireHardware(Direct2DGraphicsFactory factory)
    {
        using (var surface = CreateSurface(factory))
        {
            RequireGpu(surface);
        }

        if (!(bool)typeof(Direct2DGraphicsFactory).GetField("_hadHardwareDevice", HIDDEN)!.GetValue(factory)!)
        {
            Assert.Inconclusive("Needs a hardware D3D11 device.");
        }
    }

    /// <summary>Reports a display adapter that came or went, until disposed or until the factory has seen it.</summary>
    private static FailingCall AdaptersChanged(Direct2DGraphicsFactory factory)
        => new((nint)typeof(Direct2DGraphicsFactory).GetField("_adapterWatch", HIDDEN)!.GetValue(factory)!, IS_CURRENT_SLOT, 0, runsOriginal: false);

    private static Direct2DGpuPixelRenderSurface RequireGpu(IRenderSurface surface)
        => surface as Direct2DGpuPixelRenderSurface
            ?? throw new AssertFailedException("No D3D11 device, hardware or WARP: the surface fell back to a DIB.");

    private static void Paint(Direct2DGraphicsFactory factory, IRenderSurface surface, Color color)
    {
        using var context = factory.CreateContext(surface);
        context.BeginFrame(surface);
        context.Clear(color);
        context.EndFrame();
    }

    private static byte[] ReadPixels(Direct2DGraphicsFactory factory, IRenderSurface surface)
    {
        var pixels = new byte[WIDTH * HEIGHT * 4];
        Assert.IsTrue(((IRenderDevice)factory).TryReadPixels(surface, pixels, WIDTH * 4));
        return pixels;
    }

    private static nint DeviceOf(object handles)
        => ((IGpuResourceAffinityProvider)handles).Affinity?.Device?.NativeHandle ?? 0;

    private static void AssertUniform(byte[] pixels, byte expected)
        => Assert.AreEqual(-1, Array.FindIndex(pixels, value => value != expected));

    private static object CacheOf(UIElement element)
        => typeof(UIElement).GetField("_cache", HIDDEN)!.GetValue(element)
            ?? throw new AssertFailedException("The element was not drawn through a bitmap cache.");

    private static IRenderSurface FrameOf(Window window)
        => (IRenderSurface?)typeof(Window).GetField("_retainedFrameSurface", HIDDEN)!.GetValue(window)
            ?? throw new AssertFailedException("The window did not keep its frame in a surface.");

    private static int CountOf(Direct2DGraphicsFactory factory, string field)
        => ((ICollection)typeof(Direct2DGraphicsFactory).GetField(field, HIDDEN)!.GetValue(factory)!).Count;

    private static IDictionary TargetsOf(Direct2DGraphicsFactory factory)
        => (IDictionary)typeof(Direct2DGraphicsFactory).GetField("_windowTargets", HIDDEN)!.GetValue(factory)!;

    private static nint HandleOf(object target, string field)
        => (nint)target.GetType().GetField(field, HIDDEN)!.GetValue(target)!;

    /// <summary>An opaque window has no swap chain until it draws a DXGI image, so it is asked for one up front.</summary>
    private static void PromoteToSwapChain(Direct2DGraphicsFactory factory, NativeSurface native)
    {
        if (!native.TransparentComposition)
        {
            _ = factory.RequireDeviceContextTargetForExternalDxgiContent(native.Hwnd);
        }
    }

    private static object VerifyChain(Direct2DGraphicsFactory factory, NativeSurface native)
    {
        object target = TargetsOf(factory)[native.Hwnd] ?? throw new AssertFailedException("The window has no target.");
        nint chain = HandleOf(target, "SwapChain");
        Assert.AreNotEqual((nint)0, chain, "the window did not present through a swap chain");
        Assert.AreEqual(native.TransparentComposition, HandleOf(target, "DcompVisual") != 0);
        nint function = Marshal.ReadIntPtr(Marshal.ReadIntPtr(chain), LAST_PRESENT_COUNT_SLOT * IntPtr.Size);
        int result = Marshal.GetDelegateForFunctionPointer<LastPresentCountCall>(function)(chain, out uint count);
        Assert.IsTrue(result >= 0 && count > 0, $"nothing was presented on the chain (0x{result:X8}, {count})");
        return target;
    }

    private static void AssertReleased(object target)
    {
        foreach (string field in new[] { "RenderTarget", "TargetBitmap", "SwapChain", "DcompVisual", "DcompTarget", "DcompDevice" })
        {
            Assert.AreEqual((nint)0, HandleOf(target, field), field);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int LastPresentCountCall(nint chain, out uint count);

    private sealed class Tile : Control
    {
        public int Draws { get; private set; }

        public Action? OnDraw { get; set; }

        protected override Size MeasureContent(Size availableSize) => new(WIDTH, HEIGHT);

        protected override void OnRender(IGraphicsContext context)
        {
            Draws++;
            context.FillRectangle(Bounds, TILE_COLOR);
            OnDraw?.Invoke();
        }
    }

    private sealed class SolidVector : IVectorImageSource
    {
        public Size IntrinsicSize => new(WIDTH, HEIGHT);

        public IImage CreateImage(IGraphicsFactory factory) => throw new NotSupportedException();

        public void Render(IGraphicsContext context, Rect destRect) => context.FillRectangle(destRect, TILE_COLOR);
    }

    private sealed class SolidPixels : IPixelBufferSource
    {
        private readonly byte[] _pixels = Enumerable.Repeat((byte)255, WIDTH * HEIGHT * 4).ToArray();

        public int PixelWidth => WIDTH;

        public int PixelHeight => HEIGHT;

        public int StrideBytes => WIDTH * 4;

        public int Version => 1;

        public bool IsPremultiplied => true;

        public bool HasAlpha => true;

        public PixelBufferLock Lock() => new(_pixels, WIDTH, HEIGHT, StrideBytes, Version, dirtyRegion: null, release: null);
    }

    /// <summary>
    /// Makes one method of a live COM object return a failure, after doing its work unless told not to, until
    /// disposed. The object gets a copy of its method table with that one entry replaced.
    /// </summary>
    private sealed class FailingCall : IDisposable
    {
        private const int COPIED_SLOTS = 160;

        private readonly nint _target;
        private readonly nint _originalTable;
        private readonly nint _table;
        private readonly int _result;
        private readonly Delegate _replacement;

        public FailingCall(nint target, int slot, int result, bool runsOriginal = true)
        {
            Assert.AreNotEqual((nint)0, target);
            _target = target;
            _result = result;
            Marshal.AddRef(target);
            _originalTable = Marshal.ReadIntPtr(target);
            nint original = Marshal.ReadIntPtr(_originalTable, slot * IntPtr.Size);
            _table = Marshal.AllocHGlobal(COPIED_SLOTS * IntPtr.Size);
            var entries = new nint[COPIED_SLOTS];
            Marshal.Copy(_originalTable, entries, 0, COPIED_SLOTS);

            // The calls that still run take two pointer-sized arguments or fewer after the object.
            var call = Marshal.GetDelegateForFunctionPointer<TwoArgumentCall>(original);
            _replacement = new TwoArgumentCall((self, first, second) =>
            {
                Calls++;
                if (runsOriginal)
                {
                    _ = call(self, first, second);
                }

                return _result;
            });
            entries[slot] = Marshal.GetFunctionPointerForDelegate(_replacement);
            Marshal.Copy(entries, 0, _table, COPIED_SLOTS);
            Marshal.WriteIntPtr(target, _table);
        }

        public int Calls { get; private set; }

        public void Dispose()
        {
            Marshal.WriteIntPtr(_target, _originalTable);
            Marshal.FreeHGlobal(_table);
            Marshal.Release(_target);
            GC.KeepAlive(_replacement);
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int TwoArgumentCall(nint self, nint first, nint second);
    }

    /// <summary>A native window that is never shown, which is enough for a swap chain to present to.</summary>
    private sealed class NativeSurface : IWin32WindowSurface, IDisposable
    {
        private const uint STYLE_POPUP = 0x80000000;
        private const uint EXTENDED_STYLE_NO_REDIRECTION_BITMAP = 0x00200000;

        public NativeSurface(bool transparent)
        {
            TransparentComposition = transparent;
            Hwnd = CreateWindowExW(
                transparent ? EXTENDED_STYLE_NO_REDIRECTION_BITMAP : 0, "STATIC", "", STYLE_POPUP, 0, 0, WIDTH, HEIGHT, 0, 0, 0, 0);
            if (Hwnd == 0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        public nint Hwnd { get; }

        public nint Handle => Hwnd;

        public nint Hdc => 0;

        public bool TransparentComposition { get; }

        public int PixelWidth { get; private set; } = WIDTH;

        public int PixelHeight { get; private set; } = HEIGHT;

        public double DpiScale => 1.0;

        public void Resize(int width, int height)
        {
            const uint KEEP_PLACE_AND_ORDER = 0x0002 | 0x0004 | 0x0010;
            Assert.IsTrue(SetWindowPos(Hwnd, 0, 0, 0, width, height, KEEP_PLACE_AND_ORDER));
            PixelWidth = width;
            PixelHeight = height;
        }

        public void Dispose() => DestroyWindow(Hwnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern nint CreateWindowExW(
            uint extendedStyle, string className, string title, uint style, int x, int y, int width, int height,
            nint parent, nint menu, nint instance, nint parameter);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool DestroyWindow(nint window);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    }
}
