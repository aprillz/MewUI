using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering.Filters;

namespace Aprillz.MewUI.Rendering.Retained;

/// <summary>A complete frame that can be replayed after the source scene has changed or been disposed.</summary>
internal sealed class FrameSnapshot
{
    private readonly Node[] _roots;

    internal bool CanClip { get; private set; }

    private FrameSnapshot(Node[] roots)
    {
        _roots = roots;
        CanClip = Array.TrueForAll(roots, static root => root.CanClip);
    }

    /// <summary>
    /// Private to a window. The UI thread finishes replay before updating the scene again,
    /// so this tree can borrow its recordings and overwrite its own nodes on the next capture.
    /// It never lends nodes or buffers to a detached frame.
    /// </summary>
    internal sealed class Synchronous
    {
        private Node[]? _roots;

        internal bool CanClip { get; private set; }

        internal bool Capture(RenderScene scene)
        {
            var roots = CaptureRoots(scene, _roots, CaptureMode.Synchronous);
            _roots = roots;
            CanClip = roots != null && Array.TrueForAll(roots, static root => root.CanClip);
            return roots != null;
        }

        internal void Replay(IGraphicsContext context, IGraphicsFactory factory, Rect? damage)
        {
            foreach (var root in _roots!)
            {
                root.Replay(context, factory, damage);
            }
        }
    }

    /// <summary>Returns null on the UI thread when any visible part requires live drawing or a device resource.</summary>
    internal static FrameSnapshot? TryCreate(RenderScene scene, FrameSnapshot? previous = null)
    {
        var roots = CaptureRoots(scene, previous?._roots, CaptureMode.Immutable);
        return roots == null ? null : roots == previous?._roots ? previous : new FrameSnapshot(roots);
    }

    private enum CaptureMode { Immutable, Synchronous, Worker }

    // One UI writer, one active replay and one replaceable queued frame. A worker
    // releases its read lease even when a pending frame is superseded or cancelled.
    private int _readers;
    internal void AcquireRead() => Interlocked.Increment(ref _readers);
    internal void ReleaseRead() => Interlocked.Decrement(ref _readers);

    internal sealed class WorkerPool
    {
        private readonly FrameSnapshot?[] _buffers = new FrameSnapshot?[3];

        internal FrameSnapshot? Capture(RenderScene scene, FrameSnapshot? current)
        {
            for (int i = 0; i < _buffers.Length; i++)
            {
                var buffer = _buffers[i];
                if (buffer != null && (buffer == current || Volatile.Read(ref buffer._readers) != 0))
                {
                    continue;
                }

                var roots = CaptureRoots(scene, buffer?._roots, CaptureMode.Worker);
                if (roots == null)
                {
                    _buffers[i] = null;
                    return null;
                }

                if (buffer == null || roots != buffer._roots)
                {
                    return _buffers[i] = new FrameSnapshot(roots);
                }

                buffer.CanClip = Array.TrueForAll(roots, static root => root.CanClip);
                return buffer;
            }

            // Never block the UI or overwrite a reader during target retirement.
            return TryCreate(scene);
        }
    }

    private static Node[]? CaptureRoots(RenderScene scene, Node[]? oldRoots, CaptureMode mode)
    {
        if (scene.Root == null)
        {
            return null;
        }

        int count = 1 + scene.LayerRoots.Count;
        var roots = oldRoots?.Length == count ? oldRoots : new Node[count];
        for (int index = 0; index < roots.Length; index++)
        {
            var element = index == 0 ? scene.Root : scene.LayerRoots[index - 1];
            var source = scene.FindNode(element);
            if (source == null || !TryCapture(scene, source, roots[index], mode, out var captured))
            {
                return null;
            }

            if (roots[index] != captured)
            {
                if (mode == CaptureMode.Immutable && roots == oldRoots)
                {
                    roots = (Node[])roots.Clone();
                }

                roots[index] = captured;
            }
        }

        return roots;
    }

    /// <summary>Skips subtrees outside an optional surface-space clip already set by the caller.</summary>
    internal void Replay(IGraphicsContext context, IGraphicsFactory factory, Rect? damage = null)
    {
        foreach (var root in _roots)
        {
            root.Replay(context, factory, damage);
        }
    }

    private static bool TryCapture(RenderScene scene, VisualNode source, Node? previous, CaptureMode mode, out Node node)
    {
        node = Node.Empty;
        var reach = source.ShiftedSurfaceSubtreeBounds;
        if (!source.State.IsVisible || reach.Width <= 0 || reach.Height <= 0)
        {
            // A scroll can hide and reveal the same row repeatedly. Keep only its storage.
            if (mode != CaptureMode.Immutable && previous != null && previous != Node.Empty)
            {
                previous.Hide();
                node = previous;
            }

            return true;
        }

        Backdrop? backdrop = null;
        if (source.State.HasBackdrop)
        {
            if (source.State.BackdropFallback is ImageBrush || !CanDetach(source.State.BackdropFilter))
            {
                return false;
            }

            bool hole = source.State.SystemBackdropHole &&
                source.Element is SystemBackdropElement element && element.ShowsMaterialThrough();
            backdrop = new Backdrop(source.State, source.Element.Bounds, hole);
        }

        var origin = source.ShiftedPlacedOrigin;
        if (previous == Node.Empty)
        {
            previous = null;
        }

        var oldSteps = previous?.Steps;
        if (source.StateBakedIntoContent)
        {
            var slot = CaptureSlot(source.GetSlot(0), oldSteps is [{ Slot: var prior }] ? prior : null, mode);
            if (slot == null)
            {
                return false;
            }

            var placement = new Placement(origin, default, reach, null, 1, false, backdrop, false);
            if (mode != CaptureMode.Immutable && previous != null && oldSteps is { Length: 1 })
            {
                oldSteps[0] = new Step(default, slot, null);
                previous.Update(placement);
                node = previous;
            }
            else if (previous != null && previous.State == placement && oldSteps is [{ Slot: var oldSlot }] && oldSlot == slot)
            {
                node = previous;
            }
            else
            {
                node = new Node([new Step(default, slot, null)], placement);
            }

            return true;
        }

        var entries = source.Plan.Entries;
        var steps = oldSteps?.Length == entries.Length ? oldSteps : new Step[entries.Length];
        for (int index = 0; index < entries.Length; index++)
        {
            ref readonly var entry = ref entries[index];
            Step next;
            switch (entry.Kind)
            {
                case CompositionEntryKind.Child:
                    var child = source.FindChildNode(scene, index, entry.Child!);
                    if (child == null || !TryCapture(scene, child, steps[index].Child, mode, out var captured))
                    {
                        return false;
                    }

                    next = new Step(default, null, captured);
                    break;
                case CompositionEntryKind.Content:
                    var slot = CaptureSlot(source.GetSlot(entry.SlotIndex), steps[index].Slot, mode);
                    if (slot == null)
                    {
                        return false;
                    }

                    next = new Step(default, slot, null);
                    break;
                default:
                    // Scope lengths still index this array, but no step may keep a visual alive.
                    next = new Step(entry with { Child = null }, null, null);
                    break;
            }

            if (mode != CaptureMode.Immutable)
            {
                steps[index] = next;
            }
            else if (next != steps[index])
            {
                if (steps == oldSteps)
                {
                    steps = (Step[])steps.Clone();
                }

                steps[index] = next;
            }
        }

        var state = new Placement(origin, source.PlanLocalShift, reach,
            source.State.FillsBoundsOpaquely ? source.Element.Bounds : null,
            source.State.Opacity, source.State.Opacity < 1 && source.DrawsOneShapeAtMost, backdrop, source.HasBackdropBelow);
        if (mode != CaptureMode.Immutable && steps == oldSteps && previous != null)
        {
            previous.Update(state);
            node = previous;
        }
        else
        {
            node = previous != null && steps == oldSteps && previous.State == state ? previous : new Node(steps, state);
        }
        return true;
    }

    private static IFrameSlot? CaptureSlot(RenderData? data, IFrameSlot? previous, CaptureMode mode)
        => mode == CaptureMode.Synchronous ? data :
            data?.FreezeSlot(previous as RenderData.FrozenSlot, mode == CaptureMode.Worker);

    private static bool CanDetach(ImageFilter? filter) => filter switch
    {
        null or SourceFilter or FloodFilter => true,
        BlurFilter blur => CanDetach(blur.Input),
        OffsetFilter offset => CanDetach(offset.Input),
        DropShadowFilter shadow => CanDetach(shadow.Input),
        ComposeFilter compose => CanDetach(compose.Inner) && CanDetach(compose.Outer),
        CompositeFilter composite => CanDetach(composite.Background) && CanDetach(composite.Foreground),
        _ => false,
    };

    private readonly record struct Backdrop(CompositionState State, Rect Box, bool Hole);

    private readonly record struct Step(CompositionEntry Scope, IFrameSlot? Slot, Node? Child);

    private readonly record struct Placement(Point Origin, Vector PlanShift, Rect Reach,
        Rect? OpaqueBounds, double Opacity, bool SingleShape, Backdrop? Backdrop = null, bool Readable = false);

    private sealed class Node
    {
        private readonly Step[] steps;
        private Placement state;

        internal Node(Step[] entries, in Placement placement)
        {
            steps = entries;
            Update(placement);
        }

        internal static readonly Node Empty = new([], new Placement(default, default, default, null, 1, false));

        internal bool CanClip { get; private set; }

        internal void Hide()
        {
            if (!state.Reach.IsEmpty)
            {
                Array.Clear(steps);
                state = Empty.State;
                CanClip = true;
            }
        }

        internal void Update(in Placement placement)
        {
            state = placement;
            CanClip = state.Backdrop == null && state.Opacity >= 1 &&
                Array.TrueForAll(steps, static step => step.Slot?.CanClip != false && step.Child?.CanClip != false);
        }

        internal Step[] Steps => steps;
        internal Placement State => state;

        internal void Replay(IGraphicsContext context, IGraphicsFactory factory, Rect? damage = null)
        {
            if (state.Reach.IsEmpty || (damage is Rect area && !state.Reach.IntersectsWith(area)))
            {
                return;
            }

            var prepared = state.Backdrop is Backdrop backdrop
                ? BackdropPass.PrepareDetached(context, factory, backdrop.State, backdrop.Hole, backdrop.Box)
                : default;
            if (state.Opacity >= 1)
            {
                Draw(context, factory, prepared, damage);
            }
            else if (state.SingleShape)
            {
                context.Save();
                try
                {
                    CompositionAlpha.Multiply(context, state.Opacity);
                    Draw(context, factory, prepared, damage);
                }
                finally
                {
                    context.Restore();
                }
            }
            else
            {
                var group = OpacityGroup.Begin(context, factory, state.Opacity, state.Reach, state.Readable);
                try
                {
                    Draw(group.Target, factory, prepared, null);
                }
                finally
                {
                    group.End();
                }
            }
        }

        private void Draw(IGraphicsContext context, IGraphicsFactory factory, in BackdropPass.Prepared prepared, Rect? damage)
        {
            if (prepared.HasDrawing)
            {
                // A compatibility slot already carries its own opacity, but its backdrop does not.
                if (state.Opacity >= 1 && prepared.State.Opacity < 1)
                {
                    context.Save();
                    try
                    {
                        CompositionAlpha.Multiply(context, prepared.State.Opacity);
                        BackdropPass.Draw(context, prepared, erase: false);
                    }
                    finally
                    {
                        context.Restore();
                    }
                }
                else
                {
                    BackdropPass.Draw(context, prepared, erase: state.Opacity >= 1 && context.GlobalAlpha >= 1);
                }
            }

            if (state.OpaqueBounds is not Rect bounds)
            {
                DrawRange(context, factory, 0, steps.Length, damage);
                return;
            }

            OpaqueBackdropScope.Begin(context, bounds);
            try
            {
                DrawRange(context, factory, 0, steps.Length, damage);
            }
            finally
            {
                context.EndOpaqueBackdrop();
            }
        }

        private void DrawRange(IGraphicsContext context, IGraphicsFactory factory, int start, int end, Rect? damage)
        {
            for (int index = start; index < end; index++)
            {
                ref readonly var step = ref steps[index];
                if (step.Slot != null)
                {
                    step.Slot.Replay(context, state.Origin, factory);
                }
                else if (step.Child != null)
                {
                    step.Child.Replay(context, factory, damage);
                }
                else if (step.Scope.Kind != CompositionEntryKind.Frame)
                {
                    // A frame's placement has already been included in each descendant's state.Origin.
                    context.Save();
                    try
                    {
                        FrameRenderer.ApplyScope(context, step.Scope, state.PlanShift);
                        DrawRange(context, factory, index + 1, index + 1 + step.Scope.ScopeLength, damage);
                    }
                    finally
                    {
                        context.Restore();
                    }

                    index += step.Scope.ScopeLength;
                }
            }
        }
    }
}
