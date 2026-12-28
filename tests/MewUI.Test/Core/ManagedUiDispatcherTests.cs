using Aprillz.MewUI;
using Aprillz.MewUI.Platform;

namespace MewUI.Test.Core;

[TestClass]
public sealed class ManagedUiDispatcherTests
{
    [TestMethod]
    public void BeginInvoke_RunsOnProcessWorkItems()
    {
        var dispatcher = new TestDispatcher();
        bool ran = false;
        dispatcher.BeginInvoke(() => ran = true);

        Assert.IsTrue(dispatcher.HasPendingWork);
        dispatcher.ProcessWorkItems();

        Assert.IsTrue(ran);
        Assert.IsFalse(dispatcher.HasPendingWork);
    }

    [TestMethod]
    public void ZeroDelayTimer_IsDueAndRuns()
    {
        var dispatcher = new TestDispatcher();
        bool ran = false;
        dispatcher.Schedule(TimeSpan.Zero, () => ran = true);

        Assert.IsTrue(dispatcher.HasPendingWork);
        dispatcher.ProcessWorkItems();

        Assert.IsTrue(ran);
    }

    [TestMethod]
    public void CanceledTimer_DoesNotRun()
    {
        var dispatcher = new TestDispatcher();
        bool ran = false;
        IDisposable handle = dispatcher.Schedule(TimeSpan.Zero, () => ran = true);
        handle.Dispose();

        dispatcher.ProcessWorkItems();

        Assert.IsFalse(ran);
    }

    [TestMethod]
    public void NoTimers_PollTimeoutUsesPolicy()
    {
        var dispatcher = new TestDispatcher();

        // TestDispatcher's NoTimerPollTimeout returns maxMs unchanged.
        Assert.AreEqual(500, dispatcher.GetPollTimeoutMs(500));
    }

    [TestMethod]
    public void FutureTimer_IsNotPendingAndBoundsPoll()
    {
        var dispatcher = new TestDispatcher();
        dispatcher.Schedule(TimeSpan.FromSeconds(10), static () => { });

        Assert.IsFalse(dispatcher.HasPendingWork);

        int timeout = dispatcher.GetPollTimeoutMs(500);
        Assert.IsTrue(timeout > 0 && timeout <= 500, $"Expected a bounded poll timeout, got {timeout}.");
    }

    [TestMethod]
    public void Wake_FiresOncePerDrainCycle()
    {
        var dispatcher = new TestDispatcher();
        int wakes = 0;
        dispatcher.SetWake(() => wakes++);

        dispatcher.BeginInvoke(static () => { });
        dispatcher.BeginInvoke(static () => { });
        Assert.AreEqual(1, wakes, "Coalesced posts should request a single wake until cleared.");

        dispatcher.ClearWakeRequest();
        dispatcher.BeginInvoke(static () => { });
        Assert.AreEqual(2, wakes);
    }

    [TestMethod]
    public void BackgroundWorkThatKeepsPostingItself_ReturnsToTheHost()
    {
        var dispatcher = new TestDispatcher();
        bool stopped = false;
        void Repost()
        {
            if (!stopped)
            {
                Thread.Sleep(1);
                dispatcher.BeginInvoke(DispatcherPriority.Background, Repost);
            }
        }
        dispatcher.BeginInvoke(DispatcherPriority.Background, Repost);
        using var guard = new Timer(_ => stopped = true, null, 5000, Timeout.Infinite);

        dispatcher.ProcessWorkItems();

        Assert.IsFalse(stopped, "background work held the thread until it was told to stop");
        Assert.IsTrue(dispatcher.HasDeferredWork);
        Assert.IsTrue(dispatcher.HasPendingWork);
    }

    [TestMethod]
    public void DeferredWork_RunsInOrderAndAfterNormalWork()
    {
        var dispatcher = new TestDispatcher();
        var order = new List<int>();
        for (int index = 0; index < 20; index++)
        {
            int number = index;
            dispatcher.BeginInvoke(DispatcherPriority.Idle, () =>
            {
                Thread.Sleep(1);
                order.Add(number);
            });
        }

        dispatcher.ProcessWorkItems();
        Assert.IsTrue(dispatcher.HasDeferredWork);
        int ranBefore = order.Count;
        dispatcher.BeginInvoke(() => order.Add(-1));
        for (int pass = 0; pass < 100 && dispatcher.HasPendingWork; pass++)
        {
            dispatcher.ProcessWorkItems();
        }

        Assert.AreEqual(-1, order[ranBefore], "normal work waited for background work");
        order.RemoveAt(ranBefore);
        CollectionAssert.AreEqual(Enumerable.Range(0, 20).ToArray(), order);
        Assert.IsFalse(dispatcher.HasDeferredWork);
    }

    [TestMethod]
    public void NormalWork_IsNotCutShort()
    {
        var dispatcher = new TestDispatcher();
        int ran = 0;
        for (int index = 0; index < 20; index++)
        {
            dispatcher.BeginInvoke(() =>
            {
                Thread.Sleep(1);
                ran++;
            });
        }

        dispatcher.ProcessWorkItems();

        Assert.AreEqual(20, ran);
        Assert.IsFalse(dispatcher.HasDeferredWork);
    }

    [TestMethod]
    public void FrameCallbacks_PreserveSequenceAndReuseStorage()
    {
        var dispatcher = new TestDispatcher();
        IDispatcherCore queue = dispatcher;
        int expected = 0;
        int delivered = 0;
        bool ordered = true;
        Action<int> callback = sequence =>
        {
            ordered &= sequence == expected++;
            delivered++;
        };
        var key = new DispatcherMergeKey(DispatcherPriority.Render);
        Action merged = () => delivered++;
        void Pump(int first)
        {
            queue.Post(DispatcherPriority.Render, callback, first);
            queue.Post(DispatcherPriority.Render, callback, first + 1);
            queue.PostMerged(key, merged, DispatcherPriority.Render);
            queue.PostMerged(key, merged, DispatcherPriority.Render);
            dispatcher.ProcessWorkItems();
        }

        Pump(0);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 1; frame <= 256; frame++)
        {
            Pump(frame * 2);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.IsTrue(ordered);
        Assert.AreEqual(257 * 3, delivered);
        Assert.AreEqual(0L, allocated);
    }

    [TestMethod]
    public void RearmedTimer_CanBeCanceledWithoutAStaleCallback()
    {
        var dispatcher = new TestDispatcher();
        int calls = 0;
        Action callback = () => calls++;
        var timer = (IRearmableTimer)dispatcher.Schedule(TimeSpan.Zero, callback);
        dispatcher.ProcessWorkItems();
        timer.Rearm(TimeSpan.Zero, callback);
        dispatcher.ProcessWorkItems();
        timer.Rearm(TimeSpan.Zero, callback);
        timer.Dispose();
        dispatcher.ProcessWorkItems();
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    public void FirstSimultaneousTimers_DispatchWithoutAllocating()
    {
        var dispatcher = new TestDispatcher();
        dispatcher.Schedule(TimeSpan.Zero, static () => { });
        dispatcher.ProcessWorkItems();

        int calls = 0;
        Action callback = () => calls++;
        for (int index = 0; index < 4; index++)
            dispatcher.Schedule(TimeSpan.Zero, callback);

        long start = GC.GetAllocatedBytesForCurrentThread();
        dispatcher.ProcessWorkItems();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;

        Assert.AreEqual(4, calls);
        Assert.AreEqual(0L, allocated);
    }

    [TestMethod]
    [DataRow(2, 1)]
    [DataRow(8, 5)]
    public void NestedDueTimerBatch_DoesNotOverwriteOuterCallbacks(int batchSize, int nestedAt)
    {
        var dispatcher = new TestDispatcher();
        var order = new List<int>();
        void ScheduleNumber(int number) => dispatcher.Schedule(TimeSpan.Zero, () => order.Add(number));

        for (int number = batchSize * 2; number > batchSize + nestedAt; number--)
            ScheduleNumber(number);

        dispatcher.Schedule(TimeSpan.Zero, () =>
        {
            order.Add(nestedAt);
            for (int number = batchSize + nestedAt; number > nestedAt; number--)
                ScheduleNumber(number);
            dispatcher.ProcessWorkItems();
        });
        for (int number = nestedAt - 1; number > 0; number--)
            ScheduleNumber(number);

        dispatcher.ProcessWorkItems();

        CollectionAssert.AreEqual(Enumerable.Range(1, batchSize * 2).ToArray(), order);
    }

    private sealed class TestDispatcher : ManagedUiDispatcher
    {
        protected override int MaxPumpIterations => 8;

        protected override int NoTimerPollTimeout(int maxMs) => maxMs;

        protected override void DispatchDueTimer(Action action) => action();
    }
}
