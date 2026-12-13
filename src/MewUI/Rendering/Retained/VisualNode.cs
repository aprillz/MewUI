using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering.Filters;

namespace Aprillz.MewUI.Rendering.Retained;

/// <summary>
/// Composition state of one visual: what applies to the whole visual rather than to a single
/// drawing command. A backdrop filter fills the visual's layout box, cut to its corners, with what
/// the surface holds behind it; the fallback brush stands in where that cannot be read. A system
/// backdrop hole clears the box instead, so the window's platform material shows there, and the
/// fallback brush stands in where it cannot.
/// </summary>
internal readonly record struct CompositionState(
    bool IsVisible,
    double Opacity,
    bool FillsBoundsOpaquely,
    ImageFilter? BackdropFilter = null,
    Brush? BackdropFallback = null,
    CornerRadius BackdropCornerRadius = default,
    bool SystemBackdropHole = false)
{
    public override string ToString() => nameof(CompositionState);

    internal bool HasBackdrop => BackdropFilter != null || SystemBackdropHole;

    /// <summary>Whether the backdrop reads what the target holds behind the visual.</summary>
    internal bool ReadsBackdrop => BackdropFilter != null;
}

/// <summary>
/// Scene node of one visual. Owns that visual's content slots and composition, and nothing of its
/// parent or its children.
/// </summary>
internal sealed class VisualNode : IDisposable
{
    private RenderData?[] _slots = [];

    internal VisualNode(UIElement element)
    {
        Element = element;
    }

    internal UIElement Element { get; }

    /// <summary>Bumped when the visual is detached and attached again, so stale data is not reused.</summary>
    internal int AttachmentGeneration { get; set; }

    /// <summary>Visual that composed this node in the last pass, or null for a surface root.</summary>
    internal UIElement? ParentElement { get; set; }

    /// <summary>Pass in which the scene last reached this node.</summary>
    internal int LastVisitedPass { get; set; } = -1;

    /// <summary>
    /// What the last update that looked into this node saw. While the visual still answers the same
    /// to all of it, nothing under the node can have changed, and an update passes over it.
    /// </summary>
    internal CaptureKey Captured { get; set; }

    /// <summary>Stamp of the last reachability sweep that found this node.</summary>
    internal int ReachMark { get; set; }

    /// <summary>Own-content version the recorded slots were taken from.</summary>
    internal int RecordedContentVersion { get; set; } = -1;

    /// <summary>Subtree repaint version the recorded slots were taken from.</summary>
    internal int RecordedSubtreeVersion { get; set; } = -1;

    /// <summary>Surface-space extent of this visual's own content, as the last pass drew it.</summary>
    internal Rect SurfaceBounds { get; set; }

    /// <summary>Surface-space extent of this visual and everything the scene draws under it.</summary>
    internal Rect SurfaceSubtreeBounds { get; set; }

    /// <summary>Where the visual stands in the committed scene; a slot is replayed moved from where it was recorded to here.</summary>
    internal Point PlacedOrigin { get; set; }

    /// <summary>Surface-space layout box of a visual with a backdrop, as the last pass that looked into it saw it.</summary>
    internal Rect BackdropBounds { get; set; }

    /// <summary>The backdrop's layout box now, the frame move included.</summary>
    internal Rect ShiftedBackdropBounds => Shifted(BackdropBounds, SurfaceShift);

    /// <summary>What stands behind the backdrop, kept between frames; null while the backdrop reads the target every time.</summary>
    internal BackdropInputCache? BackdropCache { get; set; }

    /// <summary>Whether this frame draws the backdrop from <see cref="BackdropCache"/>; decided when the dirty region is closed.</summary>
    internal bool BackdropRetained { get; set; }

    /// <summary>Whether nothing behind the backdrop changed this frame, so what it drew last time still holds.</summary>
    internal bool BackdropOutputReusable { get; set; }

    /// <summary>Whether a visual under this one has a backdrop, as of the last time the dirty region was closed.</summary>
    internal bool HasBackdropBelow { get; set; }

    /// <summary>
    /// Surface-space extent of the visual and everything under it before the clips opened outside its frame
    /// cut it down. A frame move tests this, shifted, against the clip to tell what came into view.
    /// </summary>
    internal Rect SurfaceSubtreeReach { get; set; }

    /// <summary>
    /// True when the last visit found the clips around the visual hide all of it. It holds no place on the
    /// surface then, and has to be visited again when a frame move brings it back.
    /// </summary>
    internal bool ClippedAwayAtVisit { get; set; }

    /// <summary>The frame this node was staged in, or null before its first staging.</summary>
    internal SceneFrame? Frame { get; set; }

    /// <summary>The frame this node's visual roots, when the visual that composes it opened one for it.</summary>
    internal SceneFrame? RootedFrame { get; set; }

    /// <summary>Where <see cref="Frame"/> stood in window coordinates when this node was last staged.</summary>
    internal Point CapturedFrameLocalOrigin { get; set; }

    /// <summary>Where <see cref="Frame"/> stood in surface coordinates when this node was last staged.</summary>
    internal Point CapturedFrameSurfaceOrigin { get; set; }

    /// <summary>
    /// Where <see cref="Frame"/> stood in window coordinates when <see cref="Plan"/> was built. A node the
    /// frame carried along keeps its plan, whose clips and transforms stand where the visual stood then.
    /// </summary>
    internal Point PlanFrameLocalOrigin { get; set; }

    /// <summary>How far the frame has moved since the plan was built, which offsets every clip and transform in it.</summary>
    internal Vector PlanLocalShift => Frame == null ? default : Frame.LocalOrigin - PlanFrameLocalOrigin;

    /// <summary>
    /// True when the visual and everything under it draw one filled shape or one image at most, so nothing
    /// of it can show through another part of it when it fades.
    /// </summary>
    internal bool DrawsOneShapeAtMost
    {
        get
        {
            bool drawn = false;
            var entries = Plan.Entries;
            for (int entryIndex = 0; entryIndex < entries.Length; entryIndex++)
            {
                var entry = entries[entryIndex];
                if (entry.Kind == CompositionEntryKind.Child)
                {
                    return false;
                }

                if (entry.Kind == CompositionEntryKind.Content && GetSlot(entry.SlotIndex) is RenderData data && !data.IsEmpty)
                {
                    if (drawn || !data.DrawsOneShapeAtMost)
                    {
                        return false;
                    }

                    drawn = true;
                }
            }

            return true;
        }
    }

    /// <summary>True when a slot's recording cannot be replayed moved, so a move of the visual records it again.</summary>
    internal bool HasUnplaceableSlot
    {
        get
        {
            for (int slotIndex = 0; slotIndex < _slots.Length; slotIndex++)
            {
                if (_slots[slotIndex] is RenderData data && !data.CanBePlaced)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// How far the frame has moved in window coordinates since this node was staged. The node's own geometry
    /// was not written again for the move, so every window-space value it holds is read offset by this.
    /// </summary>
    internal Vector LocalShift => Frame == null ? default : Frame.LocalOrigin - CapturedFrameLocalOrigin;

    /// <summary>The same move in surface coordinates, which offsets every surface-space value the node holds.</summary>
    internal Vector SurfaceShift => Frame == null ? default : Frame.SurfaceOrigin - CapturedFrameSurfaceOrigin;

    /// <summary>Where the visual and everything under it stand on the surface now, the frame move included.</summary>
    internal Rect ShiftedSurfaceSubtreeBounds => Shifted(SurfaceSubtreeBounds, SurfaceShift);

    /// <summary>Where the visual's own content stands on the surface now, the frame move included.</summary>
    internal Rect ShiftedSurfaceBounds => Shifted(SurfaceBounds, SurfaceShift);

    /// <summary>Where a slot's recording stands now, for a replay that moves it from where it was recorded.</summary>
    internal Point ShiftedPlacedOrigin => PlacedOrigin + LocalShift;

    internal static Rect Shifted(Rect rect, Vector shift)
        => shift.X == 0 && shift.Y == 0 ? rect : rect.Offset(shift);

    internal CompositionState State { get; set; } = new(true, 1, false);

    internal CompositionPlan Plan { get; set; } = CompositionPlan.Empty;

    /// <summary>
    /// True when the recorded data already contains this visual's own composition state, which is
    /// the case for a compatibility subtree recorded through the element's own render path.
    /// </summary>
    internal bool StateBakedIntoContent { get; set; }

    internal string? NonRecordableReason { get; set; }

    /// <summary>Reason given for a slot that is left unrecorded because its visual changes every pass.</summary>
    internal const string CHANGES_EVERY_PASS = "the visual changes every pass";

    // A recording is worth taking once it gets replayed; a run this long says it will not be.
    private const int CHANGED_PASSES_BEFORE_DRAWN_LIVE = 30;

    private int _changedPassRun;
    private long _lastChangedTimestamp;

    /// <summary>Last pass that found this visual's content changed.</summary>
    internal int LastChangedPass { get; private set; } = -1;

    /// <summary>
    /// Notes that a pass found the content changed, and keeps the run of passes in a row. A visual drawn
    /// live answers for its own box alone, so a recording that inked past that box ends the run.
    /// </summary>
    internal void NoteContentChanged(int pass, long timestamp, long animationGapTicks, bool inkStaysInsideTheVisual)
    {
        if (!inkStaysInsideTheVisual)
        {
            _changedPassRun = 0;
            LastChangedPass = pass;
        }
        else if (LastChangedPass != pass)
        {
            bool continuesTheRun = LastChangedPass == pass - 1 && timestamp - _lastChangedTimestamp <= animationGapTicks;
            _changedPassRun = continuesTheRun ? _changedPassRun + 1 : 1;
            LastChangedPass = pass;
        }

        _lastChangedTimestamp = timestamp;
    }

    /// <summary>
    /// Whether the content has changed in every one of the passes leading up to <paramref name="pass"/>,
    /// each close enough to the one before to be frames of an animation, the last of them just now.
    /// </summary>
    internal bool ChangesEveryPass(int pass, long timestamp, long animationGapTicks)
        => _changedPassRun >= CHANGED_PASSES_BEFORE_DRAWN_LIVE && LastChangedPass >= pass - 1 && timestamp - _lastChangedTimestamp <= animationGapTicks;

    internal bool HasContent
    {
        get
        {
            for (int slotIndex = 0; slotIndex < _slots.Length; slotIndex++)
            {
                if (_slots[slotIndex] != null)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Bytes the recorded slots of this visual hold, commands and their payload together.</summary>
    internal long EstimatedCommandBytes
    {
        get
        {
            long bytes = 0;
            for (int slotIndex = 0; slotIndex < _slots.Length; slotIndex++)
            {
                bytes += _slots[slotIndex]?.EstimatedBytes ?? 0;
            }

            return bytes;
        }
    }

    internal RenderData? GetSlot(int slotIndex)
        => slotIndex >= 0 && slotIndex < _slots.Length ? _slots[slotIndex] : null;

    /// <summary>Replaces one slot's data as a whole and releases the data it held.</summary>
    internal void SetSlot(int slotIndex, RenderData? data)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slotIndex);

        if (slotIndex >= _slots.Length)
        {
            Array.Resize(ref _slots, slotIndex + 1);
        }

        var previous = _slots[slotIndex];
        _slots[slotIndex] = data;
        if (!ReferenceEquals(previous, data))
        {
            previous?.Dispose();
        }
    }

    /// <summary>
    /// Forgets where the visual and its slots reached the surface, as a visit that found them clipped away
    /// would: a node without an extent is left out of every replay.
    /// </summary>
    internal void ClearSurfaceExtents()
    {
        SurfaceBounds = default;
        SurfaceSubtreeBounds = default;
        for (int slotIndex = 0; slotIndex < _slots.Length; slotIndex++)
        {
            if (_slots[slotIndex] is RenderData data)
            {
                data.SurfaceExtent = default;
            }
        }
    }

    internal void ClearSlots()
    {
        for (int slotIndex = 0; slotIndex < _slots.Length; slotIndex++)
        {
            _slots[slotIndex]?.Dispose();
            _slots[slotIndex] = null;
        }
    }

    // The nodes of the plan's child entries, by entry index, as far as a replay has looked them up.
    private VisualNode?[]? _childNodes;
    private bool _disposed;

    /// <summary>
    /// The node of the child at <paramref name="entryIndex"/> of the plan. A replay that repaints several
    /// areas walks the same children once per area, and this spares it the scene's lookup after the first.
    /// </summary>
    internal VisualNode? FindChildNode(RenderScene scene, int entryIndex, UIElement child)
    {
        var known = _childNodes;
        if (known == null || known.Length != Plan.Entries.Length)
        {
            known = _childNodes = new VisualNode?[Plan.Entries.Length];
        }

        var node = known[entryIndex];
        if (node != null && !node._disposed && ReferenceEquals(node.Element, child))
        {
            return node;
        }

        node = scene.FindNode(child);
        known[entryIndex] = node;
        return node;
    }

    public void Dispose()
    {
        _disposed = true;
        _childNodes = null;
        ClearSlots();
        Plan = CompositionPlan.Empty;
        ReleaseBackdropCache();
    }

    internal void ReleaseBackdropCache()
    {
        BackdropCache?.Dispose();
        BackdropCache = null;
    }
}
