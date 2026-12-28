using System.Runtime.CompilerServices;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.HotReload;

namespace MewUI.Headless.Test;

[TestClass]
[DoNotParallelize]
public sealed class HotReloadAllocationTests
{
    [TestMethod]
    public void WarmInputAndBuildChecks_DoNotAllocate()
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            var editor = new TextBox();
            var root = new StackPanel().Children(editor, new CheckBox(), new Slider());
            HotReloadState.RecordBuild(root);
            Assert.IsFalse(HotReloadState.IsRestoring(editor));
            long start = GC.GetAllocatedBytesForCurrentThread();
            bool restoring = false;
            for (int i = 0; i < 100_000; i++)
            {
                restoring |= HotReloadState.IsRestoring(editor);
                HotReloadState.RecordBuild(root);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.IsFalse(restoring);
            Assert.AreEqual(0L, allocated);
        });
    }

    [TestMethod]
    public void RecordingExistingDefaults_AllocatesNothingAndKeepsTheFirstValues()
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            static StackPanel Create(TextBox editor) =>
                new StackPanel().Children(new Border { Child = editor }, new CheckBox(), new Slider());
            var edit = new TextBox();
            var root = new Border { Child = Create(edit) };
            HotReloadState.RecordDefaults(root);
            edit.Text = "edited";
            HotReloadState.RecordDefaults(root);
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                HotReloadState.RecordDefaults(root);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.AreEqual(0L, allocated);
            var next = new TextBox();
            HotReloadState.Rebuild(root, () => root.Child = Create(next));
            Assert.AreEqual("edited", next.Text);
        });
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(10)]
    public void Rebuild_AllocatesForValuesWithinBudget(int rows)
    {
        string? report = null;
        HeadlessTestHost.Shared.Run(() =>
        {
            var window = new Window { WindowSize = WindowSize.Fixed(500, 400) };
            var previous = Design.IsPreviewMode;
            try
            {
                window.Show();
                Design.IsPreviewMode = true;
                TextBox editor = null!;
                void Build()
                {
                    var entries = new Element[rows];
                    for (int i = 0; i < rows; ++i)
                    {
                        entries[i] = new StackPanel().Children(
                            editor = new TextBox { Text = "seed" }, new CheckBox(), new Slider());
                    }
                    window.Content = new StackPanel().Children(entries);
                }

                Action replace = Build;
                void Setup()
                {
                    replace();
                    HotReloadState.RecordBuild(window);
                    editor.Text = "draft";
                    editor.Select(1, 2);
                }

                long first = Median(replace, () => HotReloadState.RecordBuild(window));
                long repeat = Median(null, () => HotReloadState.RecordBuild(window));
                long raw = Median(Setup, replace);
                long restored = Median(Setup, () => HotReloadState.Rebuild(window, replace));
                long delta = restored - raw;
                report = $"Rows={rows} first={first} repeat={repeat} replace={raw} restore={restored} delta={delta} B";
                Assert.AreEqual(("draft", 1, 2), (editor.Text, editor.SelectionStart, editor.SelectionLength));
                Assert.AreEqual(0L, repeat);
                // Allow for different pointer sizes and text-engine bookkeeping, but catch
                // the return of per-parent lookups or per-leaf dictionaries.
                Assert.IsLessThanOrEqualTo(rows * 512L, first, $"Initial recording allocated {first} bytes.");
                Assert.IsLessThanOrEqualTo(4096 + rows * 1024L, delta, $"Transfer added {delta} bytes.");
            }
            finally
            {
                Design.IsPreviewMode = previous;
                window.Close();
            }
        });
        Console.WriteLine(report);
    }

    [TestMethod]
    [DataRow(30)]
    [DataRow(1100)]
    public void UnchangedControls_ReuseSnapshotsOnARepeatedPass(int count)
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            var entries = new Element[count];
            for (int index = 0; index < count; index++)
            {
                entries[index] = (index % 5) switch
                {
                    0 => new TextBox { Text = "seed" },
                    1 => new CheckBox(),
                    2 => new ToggleButton(),
                    3 => new Slider { Value = 3 },
                    _ => new TextBox(),
                };
            }
            var root = new StackPanel().Children(entries);
            HotReloadState.RecordDefaults(root);
            // A very large buffer is weakly cached. A collection may require one new
            // buffer, so check the steady-state median rather than any one pass.
            long bytes = Median(null, () => HotReloadState.Rebuild(root, static () => { }));
            Assert.AreEqual(0L, bytes, $"Repeated pass over {count} controls allocated {bytes} bytes.");
        });
    }

    [TestMethod]
    public void EditedScalarSnapshots_ReuseTheStoresCandidatesEvenUnderAnimation()
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            var box = new CheckBox { IsThreeState = true };
            var toggle = new ToggleSwitch();
            var slider = new Slider { Maximum = 100, Value = 5 };
            var root = new StackPanel().Children(box, toggle, slider);
            HotReloadState.RecordDefaults(root);
            box.IsChecked = null;
            toggle.IsChecked = true;
            slider.Value = 75.5;
            slider.PropertyStore.SetAnimatedValue(RangeBase.ValueProperty.Id, 25d);

            long bytes = Median(null, () => HotReloadState.Rebuild(root, static () => { }));
            Assert.AreEqual(0L, bytes);
        });
    }

    // Measure only UI-thread work, excluding construction of the old tree and user edits.
    // The median excludes occasional weak-table growth and unrelated framework startup.
    private static long Median(Action? setup, Action work)
    {
        Span<long> samples = stackalloc long[100];
        for (int i = -15; i < samples.Length; i++)
        {
            setup?.Invoke();
            long start = GC.GetAllocatedBytesForCurrentThread();
            work();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            if (i >= 0) samples[i] = bytes;
        }
        samples.Sort();
        return samples[samples.Length / 2];
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReusableBuffers_ReleaseOldElementsEvenWhenBuildThrows(bool fail)
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            var weak = RebuildAndRelease(fail);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.IsFalse(weak.TryGetTarget(out _));
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<TextBox> RebuildAndRelease(bool fail)
    {
        var editor = new TextBox { Text = "seed" };
        var root = new Border { Child = editor };
        HotReloadState.RecordDefaults(root);
        editor.Text = "draft";
        try
        {
            HotReloadState.Rebuild(root, () =>
            {
                if (fail) throw new InvalidOperationException("failed build");
                root.Child = new TextBox { Text = "seed" };
            });
            Assert.IsFalse(fail);
            Assert.AreEqual("draft", ((TextBox)root.Child!).Text);
        }
        catch (InvalidOperationException ex) when (fail && ex.Message == "failed build")
        {
            Assert.AreSame(editor, root.Child);
        }
        return new WeakReference<TextBox>(editor);
    }
}
