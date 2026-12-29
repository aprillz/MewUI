using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Rendering.Retained;

internal interface IFrameSlot
{
    bool CanClip { get; }
    void Replay(IGraphicsContext context, Point origin, IGraphicsFactory factory);
}

/// <summary>
/// Completed drawing data of one visual's content slot. Immutable once built; owns the resource
/// leases its commands hold and releases them on <see cref="Dispose"/>.
/// </summary>
internal sealed class RenderData : IDisposable, IFrameSlot
{
    // A recording whose command table reaches this many bytes takes its tables from the shared pools and gives
    // them back when it is disposed. A visual redrawn with many calls every frame would otherwise leave tables
    // on the large object heap each frame, which only a full collection frees.
    private const long POOLED_COMMAND_BYTES = 32 * 1024;

    private readonly RenderCommand[] _commands;
    private readonly double[] _values;
    private readonly object?[] _resources;
    private readonly IDisposable[] _leases;

    // Where each command reaches in the owning visual's local space, under the transform and clip it was recorded in.
    private readonly Rect[] _extents;

    // The tables can be longer than what they hold when they came from the pools.
    private readonly int _commandCount;
    private readonly int _valueCount;
    private readonly int _resourceCount;
    private readonly int _leaseCount;
    private readonly bool _pooled;
    private RecordingCache? _cache;
    private bool _disposed;
    private FrozenSlot? _frozen;

    // 0 until asked, then 1 for yes and 2 for no.
    private byte _drawsOneShapeAtMost;

    internal static RenderData Empty { get; } = new([], [], [], [], [], default);

    private RenderData(
        RenderCommand[] commands,
        double[] values,
        object?[] resources,
        IDisposable[] leases,
        Rect[] extents,
        Rect localBounds)
        : this(commands, commands.Length, values, values.Length, resources, resources.Length, leases, leases.Length, extents,
            localBounds, pooled: false)
    {
    }

    private RenderData(
        RenderCommand[] commands,
        int commandCount,
        double[] values,
        int valueCount,
        object?[] resources,
        int resourceCount,
        IDisposable[] leases,
        int leaseCount,
        Rect[] extents,
        Rect localBounds,
        bool pooled)
    {
        _extents = extents;
        _commands = commands;
        _values = values;
        _resources = resources;
        _leases = leases;
        _commandCount = commandCount;
        _valueCount = valueCount;
        _resourceCount = resourceCount;
        _leaseCount = leaseCount;
        _pooled = pooled;
        LocalBounds = localBounds;
    }

    /// <summary>Union of the recorded command bounds in the owning visual's local space.</summary>
    internal Rect LocalBounds { get; private set; }

    /// <summary>
    /// Where the owning visual stood when this was recorded. The commands carry that position, so a
    /// visual that has only moved since is replayed under the difference instead of being recorded again.
    /// </summary>
    internal Rect RecordedBounds { get; set; }

    /// <summary>Where this recording reached the surface in the last pass that looked at it.</summary>
    internal Rect SurfaceExtent { get; set; }

    /// <summary>
    /// Where this recording stood on the surface before the clips around it cut it down. A recording wider
    /// than its clip on both sides keeps the same extent when it moves, and only this tells that it did.
    /// </summary>
    internal Rect SurfaceReach { get; set; }

    /// <summary>The transform to the surface this was recorded under.</summary>
    internal Matrix3x2 SurfaceTransform { get; set; }

    /// <summary>False when the commands replace, rotate or scale the transform, which a moved replay cannot carry.</summary>
    internal bool CanBePlaced { get; set; } = true;

    /// <summary>True when the visual read the transform while recording, so what it drew may depend on the scale it stood under.</summary>
    internal bool ReadsTransform { get; set; }

    /// <summary>
    /// How many device pixels past <see cref="LocalBounds"/> the strokes in this recording can reach when it is
    /// replayed under another scale than it was recorded under; zero without strokes.
    /// </summary>
    internal double StrokeReach { get; set; }

    /// <summary>True when the commands reset the clip they are replayed under, so they can ink outside it.</summary>
    internal bool EscapesAmbientClip { get; set; }

    internal int CommandCount => _commandCount;

    /// <summary>
    /// True when the commands draw one filled shape or one image at most. Nothing in such a recording can lie
    /// over another part of it, so fading it call by call gives what fading it as a group gives.
    /// </summary>
    internal bool DrawsOneShapeAtMost
    {
        get
        {
            if (_drawsOneShapeAtMost == 0)
            {
                _drawsOneShapeAtMost = FindsOneShapeAtMost() ? (byte)1 : (byte)2;
            }

            return _drawsOneShapeAtMost == 1;
        }
    }

    private bool FindsOneShapeAtMost()
    {
        int shapes = 0;
        for (int commandIndex = 0; commandIndex < _commandCount; commandIndex++)
        {
            switch (_commands[commandIndex].Kind)
            {
                case RenderCommandKind.FillRectangle:
                case RenderCommandKind.FillRoundedRectangle:
                case RenderCommandKind.FillEllipse:
                case RenderCommandKind.DrawImage:
                    shapes++;
                    break;

                // A stroke can cross itself, text is many glyphs, and a scope of its own blends as a group.
                case RenderCommandKind.DrawLine:
                case RenderCommandKind.DrawRectangle:
                case RenderCommandKind.DrawRoundedRectangle:
                case RenderCommandKind.DrawEllipse:
                case RenderCommandKind.DrawPath:
                case RenderCommandKind.FillPath:
                case RenderCommandKind.DrawBoxShadow:
                case RenderCommandKind.DrawText:
                case RenderCommandKind.DrawTextBackground:
                case RenderCommandKind.DrawTextForeground:
                case RenderCommandKind.BeginOpacity:
                    return false;
            }
        }

        return shapes <= 1;
    }

    internal bool IsEmpty => _commandCount == 0;

    /// <summary>Bytes the command records, their arguments and their resource table take.</summary>
    internal long EstimatedBytes
        => ((long)_commandCount * Unsafe.SizeOf<RenderCommand>()) +
            ((long)_valueCount * sizeof(double)) +
            ((long)_commandCount * Unsafe.SizeOf<Rect>()) +
            ((long)_resourceCount * IntPtr.Size);

    /// <summary>
    /// Whether this draws exactly what <paramref name="other"/> draws: the same commands with the same
    /// arguments and the very same resources. A visual recorded again only because it was laid out again
    /// usually comes out identical, and then nothing on the surface has to change.
    /// </summary>
    internal bool DrawsTheSameAs(RenderData other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (_commandCount != other._commandCount ||
            _valueCount != other._valueCount ||
            _resourceCount != other._resourceCount ||
            RecordedBounds != other.RecordedBounds ||
            LocalBounds != other.LocalBounds ||
            CanBePlaced != other.CanBePlaced)
        {
            return false;
        }

        if (!MemoryMarshal.AsBytes(_commands.AsSpan(0, _commandCount))
                .SequenceEqual(MemoryMarshal.AsBytes(other._commands.AsSpan(0, other._commandCount))) ||
            !_values.AsSpan(0, _valueCount).SequenceEqual(other._values.AsSpan(0, other._valueCount)))
        {
            return false;
        }

        for (int resourceIndex = 0; resourceIndex < _resourceCount; resourceIndex++)
        {
            if (!IsSameResource(_resources[resourceIndex], other._resources[resourceIndex]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Finds where this draws differently from <paramref name="previous"/>, in the owning visual's local
    /// space. Succeeds only when the two differ by drawing calls alone: a differing call that sets a clip,
    /// a transform or a scope changes what the calls after it do, which leaves the difference unbounded.
    /// </summary>
    internal bool TryFindChange(RenderData previous, out Rect change)
    {
        change = default;
        if (RecordedBounds != previous.RecordedBounds || CanBePlaced != previous.CanBePlaced)
        {
            return false;
        }

        int commonLength = Math.Min(_commandCount, previous._commandCount);
        int leading = 0;
        while (leading < commonLength && IsSameCommand(leading, previous, leading))
        {
            leading++;
        }

        int trailing = 0;
        while (trailing < commonLength - leading &&
            IsSameCommand(_commandCount - 1 - trailing, previous, previous._commandCount - 1 - trailing))
        {
            trailing++;
        }

        var accumulator = default(BoundsAccumulator);
        if (!TryAddDrawnExtents(leading, _commandCount - trailing, ref accumulator) ||
            !previous.TryAddDrawnExtents(leading, previous._commandCount - trailing, ref accumulator))
        {
            return false;
        }

        change = accumulator.Result;
        return true;
    }

    private bool TryAddDrawnExtents(int startIndex, int endIndex, ref BoundsAccumulator accumulator)
    {
        for (int commandIndex = startIndex; commandIndex < endIndex; commandIndex++)
        {
            if (_commands[commandIndex].Kind < RenderCommandKind.DrawLine)
            {
                return false;
            }

            accumulator.Add(_extents[commandIndex]);
        }

        return true;
    }

    private bool IsSameCommand(int commandIndex, RenderData other, int otherIndex)
    {
        ref readonly var command = ref _commands[commandIndex];
        ref readonly var otherCommand = ref other._commands[otherIndex];
        if (command.Kind != otherCommand.Kind ||
            command.Bounds != otherCommand.Bounds ||
            command.Color != otherCommand.Color ||
            command.Flags != otherCommand.Flags ||
            command.ResourcePolicy != otherCommand.ResourcePolicy ||
            command.ValueCount != otherCommand.ValueCount ||
            _extents[commandIndex] != other._extents[otherIndex])
        {
            return false;
        }

        if (!_values.AsSpan(command.ValueOffset, command.ValueCount)
                .SequenceEqual(other._values.AsSpan(otherCommand.ValueOffset, otherCommand.ValueCount)))
        {
            return false;
        }

        return IsSameResource(ResourceAt(command.ResourceIndex), other.ResourceAt(otherCommand.ResourceIndex)) &&
            IsSameResource(ResourceAt(command.PaintIndex), other.ResourceAt(otherCommand.PaintIndex));
    }

    private object? ResourceAt(int resourceIndex) => resourceIndex < 0 ? null : _resources[resourceIndex];

    private static bool IsSameResource(object? first, object? second)
    {
        if (Equals(first, second))
        {
            return true;
        }

        // Drawing code commonly builds its outline and its text spans anew on every call, so those are
        // told apart by what they hold.
        if (first is TextDrawOptions firstOptions && second is TextDrawOptions secondOptions)
        {
            return HoldSameTextOptions(in firstOptions, in secondOptions);
        }

        // Text measured again gets a new layout for the same request, and the same request lays out the same.
        if (first is ManagedTextLayout firstLayout && second is ManagedTextLayout secondLayout)
        {
            return firstLayout.Snapshot.ContentEquals(secondLayout.Snapshot);
        }

        return first is PathGeometry firstPath && second is PathGeometry secondPath && HoldSamePath(firstPath, secondPath);
    }

    // The previous recording already owns a boxed, immutable copy. A new string or
    // layout does not change the paint. Never substitute an equal but different owner.
    internal object? FindTextOptions(int index, in TextDrawOptions options)
    {
        if ((uint)index >= (uint)_commandCount)
        {
            return null;
        }

        var paint = ResourceAt(_commands[index].PaintIndex);
        return paint is TextDrawOptions prior && ReferenceEquals(prior.Owner, options.Owner) &&
            HoldSameTextOptions(in prior, in options) ? paint : null;
    }

    private static bool HoldSameTextOptions(in TextDrawOptions first, in TextDrawOptions second)
        => first.Foreground == second.Foreground &&
            first.Transient == second.Transient &&
            Equals(first.Owner, second.Owner) &&
            first.PaintSpans.Span.SequenceEqual(second.PaintSpans.Span) &&
            first.Overlays.Span.SequenceEqual(second.Overlays.Span);

    private static bool HoldSamePath(PathGeometry first, PathGeometry second)
    {
        var firstCommands = first.Commands;
        var secondCommands = second.Commands;
        if (first.FillRule != second.FillRule || firstCommands.Length != secondCommands.Length)
        {
            return false;
        }

        for (int commandIndex = 0; commandIndex < firstCommands.Length; commandIndex++)
        {
            ref readonly var firstCommand = ref firstCommands[commandIndex];
            ref readonly var secondCommand = ref secondCommands[commandIndex];
            if (firstCommand.Type != secondCommand.Type ||
                firstCommand.X0 != secondCommand.X0 || firstCommand.Y0 != secondCommand.Y0 ||
                firstCommand.X1 != secondCommand.X1 || firstCommand.Y1 != secondCommand.Y1 ||
                firstCommand.X2 != secondCommand.X2 || firstCommand.Y2 != secondCommand.Y2)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns a recording that survives the source slot being replaced or disposed.</summary>
    internal FrozenSlot? FreezeSlot(FrozenSlot? previous, bool worker = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_frozen != null)
        {
            return _frozen;
        }

        if (worker && previous != null && previous.TryRefresh(this))
        {
            return previous;
        }

        var resources = _resourceCount == 0 ? Array.Empty<object?>() : new object?[_resourceCount];
        bool needsDevice = false;
        for (int index = 0; index < resources.Length; index++)
        {
            var frozen = DetachedResources.Freeze(_resources[index]);
            if (frozen == null)
            {
                return null;
            }

            resources[index] = frozen;
            needsDevice |= DetachedResources.NeedsDevice(frozen);
        }

        var slot = new FrozenSlot(this, resources, needsDevice, previous, worker);
        // A retained surface can be updated in place between two captures.
        if (_leaseCount == 0 && !slot.IsWorkerOwned)
        {
            _frozen = slot;
        }

        return slot;
    }

    /// <summary>A device-independent command block shared by successive snapshots.</summary>
    internal sealed class FrozenSlot : IFrameSlot
    {
        private readonly RenderCommand[] _commands;
        private readonly double[] _values;
        private readonly object?[] _resources;
        private Point _origin;

        private readonly bool _needsDevice;

        public bool CanClip { get; }

        private readonly Color[]? _colors;

        // Only a worker buffer with no readers may update private command storage or its palette.
        internal bool IsWorkerOwned { get; }

        internal bool TryRefresh(RenderData source)
        {
            if (!IsWorkerOwned || source._resourceCount != _resources.Length || source._leaseCount != 0 ||
                _commands.Length != source._commandCount || _values.Length != source._valueCount ||
                CanClip != !source.EscapesAmbientClip)
            {
                return false;
            }

            if (_colors != null)
            {
                if (!MatchesRectangles(source))
                {
                    return false;
                }

                CopyColors(source);
            }
            else
            {
                if (_resources.Length != 0 && !TryRefreshResources(source))
                {
                    return false;
                }

                source._commands.AsSpan(0, _commands.Length).CopyTo(_commands);
                source._values.AsSpan(0, _values.Length).CopyTo(_values);
            }

            _origin = new Point(source.RecordedBounds.X, source.RecordedBounds.Y);
            return true;
        }

        private bool TryRefreshResources(RenderData source)
        {
            // A different resource kind can require leases or a different device resolution path.
            for (int index = 0; index < _resources.Length; index++)
            {
                bool compatible = _resources[index] switch
                {
                    TextLayoutRequestSnapshot => source._resources[index] is ManagedTextLayout { Snapshot.Inlines.Length: 0 },
                    TextDrawOptions => source._resources[index] is TextDrawOptions,
                    PathGeometry => source._resources[index] is PathGeometry,
                    Pen => source._resources[index] is Pen { Brush: SolidColorBrush or GradientBrush },
                    _ => false,
                };
                if (!compatible)
                {
                    return false;
                }
            }

            for (int index = 0; index < _resources.Length; index++)
            {
                var next = source._resources[index];
                if (next is PathGeometry { IsFrozen: false } path)
                {
                    // Only the idle worker buffer owns this mutable copy. Frozen paths may be shared.
                    if (_resources[index] is PathGeometry { IsFrozen: false } copy)
                        RenderResourceSnapshot.CopyPath(path, copy);
                    else
                        _resources[index] = RenderResourceSnapshot.SnapshotPath(path);
                    continue;
                }

                if (next is TextDrawOptions options && _resources[index] is TextDrawOptions prior)
                {
                    var detached = options with { Owner = null };
                    if (HoldSameTextOptions(in prior, in detached))
                    {
                        continue;
                    }
                }

                _resources[index] = DetachedResources.Freeze(next);
            }

            return true;
        }

        private void CopyColors(RenderData source)
        {
            for (int index = 0; index < source._commandCount; index++)
            {
                _colors![index] = source._commands[index].Color;
            }
        }

        internal FrozenSlot(RenderData source, object?[] resources, bool needsDevice, FrozenSlot? previous, bool worker)
        {
            CanClip = !source.EscapesAmbientClip && source._leaseCount == 0;
            // Never let a published frame share writable tables with a later recording.
            bool reusable = source._pooled || source._cache != null;
            if (reusable && previous != null && previous.MatchesRectangles(source))
            {
                // A grid with unchanged geometry only needs new colors. Older snapshots keep their own colors.
                _commands = previous._commands;
                _colors = new Color[source._commandCount];
                IsWorkerOwned = worker;
                CopyColors(source);
            }
            else
            {
                _commands = reusable ? source._commands[..source._commandCount] : source._commands;
                IsWorkerOwned = worker && reusable && previous != null && source._leaseCount == 0 &&
                    (resources.Length == 0 || Array.TrueForAll(resources,
                        static resource => resource is TextLayoutRequestSnapshot or TextDrawOptions or
                            PathGeometry or Pen { Brush: SolidColorBrush or GradientBrush }));
            }

            _values = reusable ? source._values[..source._valueCount] : source._values;
            _origin = new Point(source.RecordedBounds.X, source.RecordedBounds.Y);
            _resources = resources;
            _needsDevice = needsDevice;
        }

        public void Replay(IGraphicsContext context, Point origin, IGraphicsFactory factory)
        {
            if (!_needsDevice)
            {
                ReplayCore(context, origin, _origin, _commands, _values, _resources, _colors);
                return;
            }

            var resolved = DetachedResources.Resolve(_resources, factory);
            try
            {
                ReplayCore(context, origin, _origin, _commands, _values, resolved, _colors);
            }
            finally
            {
                DetachedResources.Release(resolved, _resources.Length);
            }
        }

        private bool MatchesRectangles(RenderData source)
        {
            if (source._commandCount != _commands.Length || source._resourceCount != 0 || source._valueCount != 0)
            {
                return false;
            }

            for (int index = 0; index < _commands.Length; index++)
            {
                ref readonly var current = ref source._commands[index];
                ref readonly var previous = ref _commands[index];
                if (!IsOpaqueRectangle(in current) || !IsOpaqueRectangle(in previous) || current.Bounds != previous.Bounds)
                {
                    return false;
                }
            }

            return true;
        }
    }

    bool IFrameSlot.CanClip => !EscapesAmbientClip && _leaseCount == 0;

    void IFrameSlot.Replay(IGraphicsContext context, Point origin, IGraphicsFactory factory)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ReplayCore(context, origin, new Point(RecordedBounds.X, RecordedBounds.Y),
            _commands.AsSpan(0, _commandCount), _values, _resources, null);
    }

    private static bool IsOpaqueRectangle(in RenderCommand command)
        => command.Kind == RenderCommandKind.FillRectangle && command.PaintIndex < 0 && command.Color.A == 255;

    private static void ReplayCore(IGraphicsContext context, Point origin, Point recordedOrigin,
        ReadOnlySpan<RenderCommand> commands, double[] values, object?[] resources, Color[]? colors)
    {
        double offsetX = origin.X - recordedOrigin.X;
        double offsetY = origin.Y - recordedOrigin.Y;
        bool moved = offsetX != 0 || offsetY != 0;
        if (moved)
        {
            context.Save();
        }

        try
        {
            if (moved)
            {
                context.Translate(offsetX, offsetY);
            }

            var batch = context as IRectangleBatch;
            if (colors != null)
            {
                if (batch == null || !batch.TryFillRectangles(commands, colors))
                {
                    for (int index = 0; index < commands.Length; index++)
                    {
                        context.FillRectangle(commands[index].Bounds, colors[index]);
                    }
                }

                return;
            }

            ReplayCommands(context, commands, values, resources, offsetX, offsetY, batch);
        }
        finally
        {
            if (moved)
            {
                context.Restore();
            }
        }
    }

    private static void ReplayCommands(IGraphicsContext context, ReadOnlySpan<RenderCommand> commands,
        double[] values, object?[] resources, double offsetX, double offsetY, IRectangleBatch? batch)
    {
        var rounded = context as IRoundedRectangleBatch;
        int nextCandidate = 0;
        for (int index = 0; index < commands.Length; index++)
        {
            ref readonly var command = ref commands[index];
            if (rounded != null && index >= nextCandidate && IsSolidRoundedBox(in command))
            {
                nextCandidate = index + 1;
                while (nextCandidate < commands.Length && IsSolidRoundedBox(in commands[nextCandidate]))
                {
                    nextCandidate++;
                }

                int drawn = rounded.DrawRoundedRectangles(commands[index..nextCandidate], values);
                if (drawn > 0)
                {
                    index += drawn - 1;
                    continue;
                }
            }
            if (batch != null && index >= nextCandidate && IsOpaqueRectangle(in command))
            {
                nextCandidate = index + 1;
                while (nextCandidate < commands.Length && IsOpaqueRectangle(in commands[nextCandidate]))
                {
                    nextCandidate++;
                }

                int count = nextCandidate - index;
                if (count >= 8 && batch.TryFillRectangles(commands.Slice(index, count), default))
                {
                    index = nextCandidate - 1;
                    continue;
                }
            }

            RenderDataReplayer.Replay(context, in command, values, resources, offsetX, offsetY);
        }

        static bool IsSolidRoundedBox(in RenderCommand command)
            => command.PaintIndex < 0 &&
               command.Kind is RenderCommandKind.FillRoundedRectangle or RenderCommandKind.DrawRoundedRectangle;
    }

    /// <summary>Replays the recorded commands into <paramref name="context"/> as they were called.</summary>
    internal void Replay(IGraphicsContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ObjectDisposedException.ThrowIf(_disposed, this);

        ReplayCommands(context, _commands.AsSpan(0, _commandCount), _values, _resources,
            0, 0, context as IRectangleBatch);
    }

    /// <summary>Replays the commands under a context the caller has translated by the given move.</summary>
    internal void ReplayMoved(IGraphicsContext context, double offsetX, double offsetY)
    {
        ArgumentNullException.ThrowIfNull(context);
        ObjectDisposedException.ThrowIf(_disposed, this);

        ReplayCommands(context, _commands.AsSpan(0, _commandCount), _values, _resources,
            offsetX, offsetY, context as IRectangleBatch);
    }

    public void Dispose()
    {
        // Only privately cached empty recordings can be recycled. The shared Empty stays valid.
        if (_disposed || (_commandCount == 0 && _cache == null))
        {
            return;
        }

        _disposed = true;
        for (int leaseIndex = 0; leaseIndex < _leaseCount; leaseIndex++)
        {
            _leases[leaseIndex].Dispose();
        }

        for (int resourceIndex = 0; resourceIndex < _resourceCount; resourceIndex++)
        {
            // An unfrozen path is a copy this recording took; a frozen one is the visual's own or a copy the
            // replay froze, which a backend may have cached and so cannot be refilled for another recording.
            if (_resources[resourceIndex] is PathGeometry copy && !copy.IsFrozen)
            {
                _resources[resourceIndex] = null;
                RenderResourceSnapshot.ReturnPath(copy);
            }
        }

        if (_cache != null)
        {
            // A cached recording must not keep layouts, paints or owners alive.
            _frozen = null;
            Array.Clear(_resources);
            _cache.Return(this);
        }
        else if (_pooled)
        {
            // Disposed data is never replayed again, so its tables can serve the next recording.
            Return(_commands, clearArray: false);
            Return(_values, clearArray: false);
            Return(_extents, clearArray: false);
            Return(_resources, clearArray: true);
            Return(_leases, clearArray: true);
        }
    }

    private const int MAX_CACHED_BYTES = 512 * 1024;

    private static long TableBytes(int commands, int values, int resources, int extents)
        => (long)commands * Unsafe.SizeOf<RenderCommand>() + (long)values * sizeof(double) +
            (long)resources * IntPtr.Size + (long)extents * Unsafe.SizeOf<Rect>();

    internal sealed class RecordingCache
    {
        private const int MAX_RECORDINGS = 9;
        private readonly List<RenderData> _spares = new(MAX_RECORDINGS);
        private long _bytes;

        private RenderData Remove(int index)
        {
            var data = _spares[index];
            _spares.RemoveAt(index);
            _bytes -= TableBytes(data._commandCount, data._valueCount, data._resourceCount, data._extents.Length);
            return data;
        }

        internal void Return(RenderData data)
        {
            // Several layers of the same visual can require different table sizes in every pass.
            long bytes = TableBytes(data._commandCount, data._valueCount, data._resourceCount, data._extents.Length);
            if (bytes > MAX_CACHED_BYTES)
                return;

            while (_spares.Count >= MAX_RECORDINGS || _bytes + bytes > MAX_CACHED_BYTES)
            {
                Remove(0);
            }

            _spares.Add(data);
            _bytes += bytes;
        }

        internal RenderData? Take(int commands, int values, int resources, int extents)
        {
            for (int index = _spares.Count - 1; index >= 0; index--)
            {
                var data = _spares[index];
                if (data._commandCount == commands && data._valueCount == values &&
                    data._resourceCount == resources && data._extents.Length == extents)
                {
                    return Remove(index);
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Builds data from the staged tables, copying them into tables of its own: pooled ones for large recordings,
    /// tables of the exact size otherwise.
    /// </summary>
    internal static RenderData Build(
        ReadOnlySpan<RenderCommand> commands,
        ReadOnlySpan<double> values,
        ReadOnlySpan<object?> resources,
        ReadOnlySpan<IDisposable> leases,
        ReadOnlySpan<Rect> extents,
        Rect localBounds,
        RecordingCache? cache)
    {
        // Bound idle storage even when a visual once produced an unusually large recording.
        long bytes = TableBytes(commands.Length, values.Length, resources.Length, extents.Length);
        if (cache != null && leases.IsEmpty && bytes <= MAX_CACHED_BYTES)
        {
            var data = cache.Take(commands.Length, values.Length, resources.Length, extents.Length);
            if (data == null)
            {
                return new RenderData(commands.ToArray(), values.ToArray(), resources.ToArray(), [], extents.ToArray(), localBounds)
                {
                    _cache = cache,
                };
            }

            commands.CopyTo(data._commands);
            values.CopyTo(data._values);
            resources.CopyTo(data._resources);
            extents.CopyTo(data._extents);
            data.LocalBounds = localBounds;
            data.RecordedBounds = default;
            data.SurfaceExtent = default;
            data.SurfaceReach = default;
            data.SurfaceTransform = default;
            data._drawsOneShapeAtMost = 0;
            data._disposed = false;
            return data;
        }

        bool pooled = (long)commands.Length * Unsafe.SizeOf<RenderCommand>() >= POOLED_COMMAND_BYTES;
        return new RenderData(
            Copy(commands, pooled),
            commands.Length,
            Copy(values, pooled),
            values.Length,
            Copy(resources, pooled),
            resources.Length,
            Copy(leases, pooled),
            leases.Length,
            Copy(extents, pooled),
            localBounds,
            pooled);
    }

    private static T[] Copy<T>(ReadOnlySpan<T> source, bool pooled)
    {
        if (source.IsEmpty)
        {
            return [];
        }

        var table = pooled ? ArrayPool<T>.Shared.Rent(source.Length) : new T[source.Length];
        source.CopyTo(table);
        return table;
    }

    private static void Return<T>(T[] table, bool clearArray)
    {
        if (table.Length > 0)
        {
            ArrayPool<T>.Shared.Return(table, clearArray);
        }
    }
}

/// <summary>
/// Stages the commands of one content slot. A staged slot holds resource leases, so it must end in
/// either <see cref="TryBuild"/> or <see cref="Discard"/>.
/// </summary>
internal sealed class RenderDataBuilder
{
    private RenderData.RecordingCache? _changingRecordings;
    internal bool CopyImages { get; set; }
    internal RenderData? PreviousRecording { get; set; }
    internal bool HasCommands => _commands.Count != 0;

    private const int TRANSFORM_STACK_CAPACITY = 8;

    private readonly List<RenderCommand> _commands = [];
    private readonly List<double> _values = [];
    private readonly List<object?> _resources = [];
    private readonly List<IDisposable> _leases = [];
    private readonly List<Rect> _extents = [];
    private readonly Dictionary<object, int> _resourceIndices = new(ReferenceEqualityComparer.Instance);
    private Matrix3x2[] _transformStack = new Matrix3x2[TRANSFORM_STACK_CAPACITY];

    // The clip the recorded commands are drawn under, in the slot's own space, saved alongside the
    // transform. What a command asks to draw past it never reaches the surface, so it is not ink.
    private Rect?[] _clipStack = new Rect?[TRANSFORM_STACK_CAPACITY];
    private Rect? _clip;
    private Matrix3x2 _transform = Matrix3x2.Identity;
    // Undoes the transform the slot is drawn under, which a transform set outright already contains.
    private Matrix3x2 _fromAmbient = Matrix3x2.Identity;
    private Rect _localBounds;
    private bool _hasBounds;
    private int _transformDepth;
    private int _saveDepth;
    private int _opacityDepth;
    private int _backdropDepth;
    // A transform set outright ignores what the replay put around it, and text inside a rotation or a
    // scale cannot take a move added to its origin, so neither kind of content can be moved.
    private bool _replacesTransform;
    // A visual that reads the transform can pick what it draws by the scale, such as the resolution of a raster.
    private bool _readsTransform;
    private double _strokeReach;
    // A clip reset outside any Save of the slot's own drops the clip the replay draws it under.
    private bool _escapesAmbientClip;
    private string? _rejectionReason;

    internal bool IsRejected => _rejectionReason != null;

    internal string? RejectionReason => _rejectionReason;

    internal int CommandCount => _commands.Count;

    /// <summary>
    /// Starts a slot drawn under <paramref name="ambientTransform"/>, which a transform the slot sets
    /// outright is measured against.
    /// </summary>
    internal void Begin(Matrix3x2 ambientTransform)
    {
        if (Matrix3x2.Invert(ambientTransform, out var fromAmbient))
        {
            _fromAmbient = fromAmbient;
        }
        else
        {
            Reject("the slot is drawn under a transform that cannot be inverted");
        }
    }

    /// <summary>Records one command, snapshotting and interning the resources it references.</summary>
    internal void Add(
        RenderCommandKind kind,
        Rect bounds,
        RenderResourcePolicy resourcePolicy,
        RenderCommandFlags flags,
        Color color,
        object? resource,
        object? paint,
        ReadOnlySpan<double> values,
        Rect inkBounds,
        double strokeReach)
    {
        if (IsRejected)
        {
            return;
        }

        if (!TryInternResource(kind, resourcePolicy, resource, out int resourceIndex) ||
            !TryInternPaint(kind, resourcePolicy, paint, out int paintIndex))
        {
            return;
        }

        _strokeReach = Math.Max(_strokeReach, strokeReach);
        Commit(kind, bounds, resourcePolicy, flags, color, resourceIndex, paintIndex, values, inkBounds);
    }

    /// <summary>Records one text call, keeping the layout and a self-contained copy of its options.</summary>
    internal void AddText(RenderCommandKind kind, Rect bounds, ITextLayout layout, in TextDrawOptions options)
    {
        if (IsRejected)
        {
            return;
        }

        if (layout is not ManagedTextLayout managedLayout || managedLayout.Snapshot.Inlines.Length != 0)
        {
            Reject($"{kind} draws a text layout that cannot be preserved");
            return;
        }

        if (!TryInternResource(kind, RenderResourcePolicy.Value, layout, out int layoutIndex))
        {
            return;
        }

        var paint = PreviousRecording?.FindTextOptions(_commands.Count, in options)
            ?? RenderResourceSnapshot.SnapshotTextOptions(in options);
        int optionsIndex = AddResource(paint, null);
        Commit(
            kind,
            bounds,
            RenderResourcePolicy.TextLayoutLeaseRequired,
            RenderCommandFlags.None,
            default,
            layoutIndex,
            optionsIndex,
            default,
            TextInk(bounds));
    }

    /// <summary>
    /// Glyphs ink past the box they were measured in: a slanted stroke, an antialiased edge, a mark above
    /// the line. The layout does not say by how much until a backend has drawn it, so the extent allows
    /// for a share of the line height on every side.
    /// </summary>
    private static Rect TextInk(Rect measured)
    {
        if (measured.Width <= 0 || measured.Height <= 0)
        {
            return measured;
        }

        double overhang = Math.Ceiling(Math.Min(measured.Height, TEXT_INK_LINE_HEIGHT_LIMIT) * TEXT_INK_OVERHANG_RATIO) + 1;
        return measured.Inflate(overhang, overhang);
    }

    private const double TEXT_INK_OVERHANG_RATIO = 0.2;

    // A block of many lines is as tall as its text, but its glyphs overhang by what one line allows.
    private const double TEXT_INK_LINE_HEIGHT_LIMIT = 40;

    /// <summary>Notes that the visual read the transform it is drawn under while this slot was recorded.</summary>
    internal void NoteTransformRead() => _readsTransform = true;

    /// <summary>Marks the slot unrecordable; the reason is kept for diagnostics.</summary>
    internal void Reject(string? reason)
    {
        if (IsRejected)
        {
            return;
        }

        _rejectionReason = reason ?? "unspecified";
        ReleaseStagedLeases();
    }

    internal bool TryBuild(out RenderData data, bool reuseBuffers = false)
    {
        if (IsRejected)
        {
            data = RenderData.Empty;
            return false;
        }

        if (_saveDepth != 0 || _opacityDepth != 0 || _backdropDepth != 0)
        {
            Reject("the content slot leaves a graphics scope open");
            data = RenderData.Empty;
            return false;
        }

        data = RenderData.Build(
            CollectionsMarshal.AsSpan(_commands),
            CollectionsMarshal.AsSpan(_values),
            CollectionsMarshal.AsSpan(_resources),
            CollectionsMarshal.AsSpan(_leases),
            CollectionsMarshal.AsSpan(_extents),
            _localBounds,
            reuseBuffers ? _changingRecordings ??= new RenderData.RecordingCache() : null);
        data.CanBePlaced = !_replacesTransform;
        data.ReadsTransform = _readsTransform;
        data.StrokeReach = _strokeReach;
        data.EscapesAmbientClip = _escapesAmbientClip;

        // The built data owns the leases from here on, so they must be dropped without releasing.
        _leases.Clear();
        ClearStaging();
        Reset();
        return true;
    }

    internal void Discard()
    {
        ReleaseStagedLeases();
        Reset();
        _rejectionReason = null;
    }

    private void Reset()
    {
        _transform = Matrix3x2.Identity;
        _fromAmbient = Matrix3x2.Identity;
        _transformDepth = 0;
        _clip = null;
        _saveDepth = 0;
        _opacityDepth = 0;
        _backdropDepth = 0;
        _localBounds = default;
        _hasBounds = false;
        _replacesTransform = false;
        _readsTransform = false;
        _strokeReach = 0;
        _escapesAmbientClip = false;
    }

    private void ClearStaging()
    {
        _commands.Clear();
        _values.Clear();
        _extents.Clear();
        _resources.Clear();
        _resourceIndices.Clear();
    }

    private void ReleaseStagedLeases()
    {
        for (int leaseIndex = 0; leaseIndex < _leases.Count; leaseIndex++)
        {
            _leases[leaseIndex].Dispose();
        }

        _leases.Clear();
        ClearStaging();
    }

    private void Commit(
        RenderCommandKind kind,
        Rect bounds,
        RenderResourcePolicy resourcePolicy,
        RenderCommandFlags flags,
        Color color,
        int resourceIndex,
        int paintIndex,
        ReadOnlySpan<double> values,
        Rect inkBounds = default)
    {
        TrackScope(kind);
        if (IsRejected)
        {
            return;
        }

        TrackTransform(kind, values);

        // The stored rect is the shape to draw again; the ink rect is what it actually covers, which
        // is wider wherever a stroke straddles the shape's edge.
        var inkArea = inkBounds.IsEmpty ? bounds : inkBounds;
        bool isClip = TrackClip(kind, bounds);
        var extent = default(Rect);
        if (!isClip && !inkArea.IsEmpty)
        {
            var transformed = RetainedGeometry.TransformRect(inkArea, _transform);
            if (_clip is Rect activeClip)
            {
                transformed = transformed.Intersect(activeClip);
            }

            if (transformed.Width > 0 && transformed.Height > 0)
            {
                extent = transformed;
                if (_hasBounds)
                {
                    _localBounds = _localBounds.Union(transformed);
                }
                else
                {
                    _localBounds = transformed;
                    _hasBounds = true;
                }
            }
        }

        int valueOffset = _values.Count;
        for (int valueIndex = 0; valueIndex < values.Length; valueIndex++)
        {
            _values.Add(values[valueIndex]);
        }

        _extents.Add(extent);
        _commands.Add(new RenderCommand(
            kind,
            bounds,
            resourcePolicy,
            flags,
            color,
            valueOffset,
            (byte)values.Length,
            resourceIndex,
            paintIndex));
    }

    private int AddResource(object? snapshot, IDisposable? lease)
    {
        if (lease != null)
        {
            _leases.Add(lease);
        }

        _resources.Add(snapshot);
        return _resources.Count - 1;
    }

    private bool TryInternResource(
        RenderCommandKind kind,
        RenderResourcePolicy resourcePolicy,
        object? resource,
        out int index)
    {
        index = -1;
        if (resource == null)
        {
            return true;
        }

        // A path that can still change is often one object cleared and filled again for every outline,
        // so the same object does not mean the same outline: each use keeps a snapshot of its own.
        if (resource is PathGeometry changingPath && !changingPath.IsFrozen)
        {
            index = AddResource(RenderResourceSnapshot.SnapshotPath(changingPath), null);
            return true;
        }

        // Interning keys on the object the visual drew with, so one snapshot and one lease serve
        // every command that repeats it.
        if (_resourceIndices.TryGetValue(resource, out index))
        {
            return true;
        }

        object snapshot = resource;
        IDisposable? lease = null;
        if ((resourcePolicy & RenderResourcePolicy.ImageLeaseRequired) != 0)
        {
            if (resource is not IRetainableImage && !(CopyImages && resource is IFrameImageSource))
            {
                Reject($"{kind} draws an image that cannot be retained");
                return false;
            }

            try
            {
                var retainedImage = resource is IRetainableImage retainable
                    ? retainable.Retain() : ((IFrameImageSource)resource).CopyForRecording();
                snapshot = retainedImage;
                lease = retainedImage;
            }
            catch (ObjectDisposedException)
            {
                Reject($"{kind} draws an image that was already disposed");
                return false;
            }
            catch (NotSupportedException)
            {
                Reject($"{kind} draws an image whose backend refuses a lease");
                return false;
            }
        }

        index = AddResource(snapshot, lease);
        _resourceIndices.Add(resource, index);
        return true;
    }

    private bool TryInternPaint(
        RenderCommandKind kind,
        RenderResourcePolicy resourcePolicy,
        object? paint,
        out int index)
    {
        index = -1;
        if (paint == null)
        {
            return true;
        }

        if (_resourceIndices.TryGetValue(paint, out index))
        {
            return true;
        }

        if (!RenderResourceSnapshot.TrySnapshotPaint(paint, out object? snapshot, out var lease, CopyImages))
        {
            Reject($"{kind} paints with an image brush that cannot be retained");
            return false;
        }

        if (lease != null && (resourcePolicy & RenderResourcePolicy.ImageLeaseRequired) != 0)
        {
            Reject($"{kind} needs two image leases in one command");
            lease.Dispose();
            index = -1;
            return false;
        }

        index = AddResource(snapshot, lease);
        _resourceIndices.Add(paint, index);
        return true;
    }

    private void TrackScope(RenderCommandKind kind)
    {
        switch (kind)
        {
            case RenderCommandKind.Save:
                _saveDepth++;
                break;
            case RenderCommandKind.Restore:
                if (_saveDepth == 0)
                {
                    Reject("the content slot closes an unopened graphics state scope");
                    return;
                }

                _saveDepth--;
                break;
            case RenderCommandKind.BeginOpacity:
                _opacityDepth++;
                break;
            case RenderCommandKind.EndOpacity:
                if (_opacityDepth == 0)
                {
                    Reject("the content slot closes an unopened opacity scope");
                    return;
                }

                _opacityDepth--;
                break;
            case RenderCommandKind.BeginOpaqueBackdrop:
                _backdropDepth++;
                break;
            case RenderCommandKind.EndOpaqueBackdrop:
                if (_backdropDepth == 0)
                {
                    Reject("the content slot closes an unopened opaque backdrop scope");
                    return;
                }

                _backdropDepth--;
                break;
        }
    }

    /// <summary>
    /// Follows the clip the slot draws under and says whether the command is one. A clip narrows what
    /// the following commands ink; a reset goes back to the clip the last Save stood under.
    /// </summary>
    // In layout units. One covers a device pixel at every scale of one or more.
    private const double CLIP_ROUNDING_MARGIN = 1;

    private bool TrackClip(RenderCommandKind kind, Rect bounds)
    {
        switch (kind)
        {
            case RenderCommandKind.SetClip:
            case RenderCommandKind.IntersectClip:
            case RenderCommandKind.SetClipRoundedRect:
            case RenderCommandKind.SetClipPath:
                var clipped = RetainedGeometry.TransformRect(bounds, _transform);

                // A backend rounds a clip to whole pixels in its own way, and may let through a pixel
                // that the rectangle asked for only part of. The extent must not fall short of that.
                clipped = clipped.Inflate(CLIP_ROUNDING_MARGIN, CLIP_ROUNDING_MARGIN);
                _clip = _clip is Rect current ? current.Intersect(clipped) : clipped;
                return true;
            case RenderCommandKind.ResetClip:
                _clip = _transformDepth > 0 ? _clipStack[_transformDepth - 1] : null;
                _escapesAmbientClip |= _transformDepth == 0;
                return true;
            default:
                return false;
        }
    }

    private void TrackTransform(RenderCommandKind kind, ReadOnlySpan<double> values)
    {
        switch (kind)
        {
            case RenderCommandKind.Save:
                if (_transformDepth == _transformStack.Length)
                {
                    Array.Resize(ref _transformStack, _transformStack.Length * 2);
                    Array.Resize(ref _clipStack, _clipStack.Length * 2);
                }

                _clipStack[_transformDepth] = _clip;
                _transformStack[_transformDepth++] = _transform;
                break;
            case RenderCommandKind.Restore:
                if (_transformDepth > 0)
                {
                    _transform = _transformStack[--_transformDepth];
                    _clip = _clipStack[_transformDepth];
                }
                break;
            case RenderCommandKind.Translate:
                _transform = Matrix3x2.CreateTranslation((float)values[0], (float)values[1]) * _transform;
                break;
            case RenderCommandKind.Rotate:
                _replacesTransform = true;
                _transform = Matrix3x2.CreateRotation((float)values[0]) * _transform;
                break;
            case RenderCommandKind.Scale:
                _replacesTransform = true;
                _transform = Matrix3x2.CreateScale((float)values[0], (float)values[1]) * _transform;
                break;
            case RenderCommandKind.SetTransform:
                _replacesTransform = true;
                _transform = new Matrix3x2(
                    (float)values[0],
                    (float)values[1],
                    (float)values[2],
                    (float)values[3],
                    (float)values[4],
                    (float)values[5]) * _fromAmbient;
                break;
            case RenderCommandKind.ResetTransform:
                _replacesTransform = true;
                _transform = _fromAmbient;
                break;
        }
    }
}
