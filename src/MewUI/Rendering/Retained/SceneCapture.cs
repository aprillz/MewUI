using System.Numerics;
using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Rendering.Retained;

/// <summary>
/// Builds or refreshes a <see cref="RenderScene"/> while the frame paints: a visual whose content
/// is dirty draws through the recorder, and a visual whose content is still valid replays the data
/// it already owns, so an unchanged visual is never asked to render again. The result is staged and
/// applied as one update, leaving the previous scene intact if the pass fails.
/// </summary>
internal sealed class SceneCapture
{
    internal bool RecordChangingContent { get; set; }
    internal bool ReuseChangingBuffers { get; set; }

    private const int OWN_CONTENT_SLOT = 0;

    // Layout rounding leaves device-pixel positions this close to whole numbers.
    private const double PLACEMENT_EPSILON = 0.001;

    private readonly CompositionPlanBuilder _planBuilder = new();
    private readonly RenderDataBuilder _slotBuilder = new();

    // The clip of the composition scopes the visit currently stands inside, in surface space.
    private Rect? _ambientClip;
    private SceneUpdate? _update;

    // The frame the visit currently stands in; the root frame outside any scroll content.
    private SceneFrame _frame = new(null);

    // The frame the innermost clip scope was opened in: the clip moves with that frame, and a key holds it relative to it.
    private SceneFrame _clipFrame = new(null);

    // The clip of the scopes opened inside the current frame alone, in surface space; it moves with the frame.
    private Rect? _frameClip;

    /// <summary>What a visit returns for a subtree: where it shows, and where it reaches before the clips outside its frame cut it.</summary>
    private readonly record struct SubtreeExtent(Rect Visible, Rect Reach);

    /// <summary>
    /// Updates <paramref name="scene"/> from <paramref name="root"/> and paints the result into
    /// <paramref name="context"/>. A null dirty set records every visual.
    /// </summary>
    internal void Capture(
        RenderScene scene,
        UIElement root,
        IGraphicsContext context,
        IReadOnlySet<UIElement>? dirtyContent = null)
        => Capture(scene, root, [], context, new DirtyView(dirtyContent, null));

    /// <summary>Updates <paramref name="scene"/> from the invalidations queued in the registry.</summary>
    internal void Capture(
        RenderScene scene,
        UIElement root,
        IGraphicsContext context,
        RenderDirtyRegistry registry)
        => Capture(scene, root, [], context, registry);

    /// <summary>
    /// Updates <paramref name="scene"/> for a whole surface: the body root and the layer roots drawn over
    /// it, in order, as one update.
    /// </summary>
    internal void Capture(
        RenderScene scene,
        UIElement root,
        IReadOnlyList<UIElement> layerRoots,
        IGraphicsContext context,
        RenderDirtyRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(layerRoots);

        scene.NoteFrameWorkStarted();
        PromoteChangesOfVisualsWithoutNodes(scene, registry);
        QueueVisualsThatSettled(scene, registry);
        registry.BeginPass();
        try
        {
            Capture(scene, root, layerRoots, context, new DirtyView(null, registry));
        }
        finally
        {
            registry.EndPass();
        }
    }

    /// <summary>
    /// A visual drawn live because it kept changing has no recording. Once a pass has gone by without it
    /// changing, it is queued so that this pass takes one and later frames replay it again.
    /// </summary>
    private static void QueueVisualsThatSettled(RenderScene scene, RenderDirtyRegistry registry)
    {
        var drawnLive = scene.DrawnLiveWhileChanging;
        for (int index = drawnLive.Count - 1; index >= 0; index--)
        {
            var node = drawnLive[index];
            bool gone = !ReferenceEquals(scene.FindNode(node.Element), node);
            if (gone || node.LastChangedPass < scene.PassId)
            {
                drawnLive.RemoveAt(index);
                if (!gone && node.NonRecordableReason == VisualNode.CHANGES_EVERY_PASS)
                {
                    // Through the visual, so that the visuals above it are looked into as well.
                    node.Element.InvalidateVisual();
                }
            }
        }
    }

    private readonly List<UIElement> _withoutNodes = [];

    /// <summary>
    /// A visual under a bitmap-cached ancestor has no node of its own, so a change of it is a change of
    /// the recording that holds its pixels: the nearest visual above it that has a node. A visual that is
    /// merely new gets its node in this pass; its parent then records again for nothing, finds the same
    /// drawing and repaints nothing.
    /// </summary>
    private void PromoteChangesOfVisualsWithoutNodes(RenderScene scene, RenderDirtyRegistry registry)
    {
        _withoutNodes.Clear();
        foreach (var queued in registry.Queued)
        {
            if (scene.FindNode(queued.Key) == null)
            {
                _withoutNodes.Add(queued.Key);
            }
        }

        for (int index = 0; index < _withoutNodes.Count; index++)
        {
            Element? ancestor = _withoutNodes[index].Parent;
            while (ancestor != null && (ancestor is not UIElement visual || scene.FindNode(visual) == null))
            {
                ancestor = ancestor.Parent;
            }

            if (ancestor is UIElement owner)
            {
                registry.Add(owner, RenderDirtyKind.Content);
            }
        }

        _withoutNodes.Clear();
    }

    private void Capture(
        RenderScene scene,
        UIElement root,
        IReadOnlyList<UIElement> layerRoots,
        IGraphicsContext context,
        DirtyView dirty)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(context);

        var recorder = context as RenderDataRecorder ?? new RenderDataRecorder(context);
        var update = _update ??= new SceneUpdate(scene);
        update.Begin(scene);
        update.StageRoot(root);
        _ambientClip = null;
        _frame = scene.RootFrame;
        _clipFrame = scene.RootFrame;
        _frameClip = null;
        _surfaceBox = RetainedGeometry.TransformRect(root.Bounds, context.GetTransform());
        update.StageLayerRoots(layerRoots);

        try
        {
            CaptureVisual(scene, update, root, recorder, dirty, parent: null, context.GetTransform());
            for (int layerIndex = 0; layerIndex < layerRoots.Count; layerIndex++)
            {
                CaptureVisual(scene, update, layerRoots[layerIndex], recorder, dirty, parent: null, context.GetTransform());
            }

            update.Validate();
        }
        catch
        {
            update.Discard();
            throw;
        }

        update.Commit(dirty.Registry);
        if (update.StructureChanged)
        {
            scene.PruneUnreachable();
        }

        dirty.Registry?.RemoveVisualsNotIn(scene);
    }

    /// <summary>Records or replays one visual and returns its surface-space subtree extent.</summary>
    private SubtreeExtent CaptureVisual(
        RenderScene scene,
        SceneUpdate update,
        UIElement element,
        RenderDataRecorder recorder,
        DirtyView dirty,
        UIElement? parent,
        Matrix3x2 transform)
    {
        // Nothing here touches the scene: the node may exist only in the update, and what the visit
        // changes about it is applied when the update lands.
        var node = update.GetOrCreateNode(element);
        bool attachmentChanged = node.ParentElement != null && !ReferenceEquals(node.ParentElement, parent);

        // Read before anything under the visual is looked at, so a change made while the pass is
        // under way shows as a newer version next time instead of being taken for seen. Where the visual
        // stands and what clips it are held relative to the frames that carry them, so a whole-pixel move
        // of a frame changes neither.
        var frame = _frame;
        var key = new CaptureKey(
            true,
            element.SubtreeContentVersion,
            Relative(element.Bounds, frame.PendingLocalOrigin),
            transform,
            _ambientClip is Rect ambient ? Relative(ambient, _clipFrame.PendingSurfaceOrigin) : null,
            recorder.DpiScale);

        // Every change under a visual bumps its subtree version on the way to the surface, and every
        // visual draws where its bounds put it. Reached the same way, standing in the same place and
        // with the same version, nothing the scene knows about this subtree can have changed. A pass
        // that draws has to replay it all the same, so only an update passes over it.
        if (!recorder.Draws &&
            !attachmentChanged &&
            ReferenceEquals(node.ParentElement, parent) &&
            node.Captured.IsValid &&
            node.Captured.Matches(in key) &&
            ReferenceEquals(node.Frame, frame) &&
            !frame.ForcesVisit)
        {
            // A node that was clipped away is asked every time whether it shows now, since a frame that
            // moved away and back leaves it where it was staged and still hidden.
            var surfaceShift = frame.PendingSurfaceOrigin - node.CapturedFrameSurfaceOrigin;
            if (!node.ClippedAwayAtVisit && IsZero(surfaceShift))
            {
                return new SubtreeExtent(node.SurfaceSubtreeBounds, node.SurfaceSubtreeReach);
            }

            // The frame moved since the node was staged. What goes out of view is marked hidden, what stays
            // in view is carried along, and what was hidden and comes into view is visited below: it has no
            // place on the surface yet, and its changes stopped at it while it was hidden.
            var reach = node.SurfaceSubtreeReach.Offset(surfaceShift);
            if (Visible(reach).IsEmpty)
            {
                if (!node.ClippedAwayAtVisit && IsClippedAway(element, transform, default))
                {
                    update.StageHidden(node);
                }

                return new SubtreeExtent(default, reach);
            }

            // A recording that cannot be replayed moved has to be taken again where the visual stands now.
            if (!node.ClippedAwayAtVisit && !node.HasUnplaceableSlot)
            {
                return CarrySubtree(
                    scene,
                    update,
                    node,
                    recorder,
                    dirty,
                    transform,
                    key,
                    surfaceShift,
                    frame.PendingLocalOrigin - node.CapturedFrameLocalOrigin,
                    frame.PendingLocalOrigin - node.PlanFrameLocalOrigin);
            }
        }

        scene.Statistics.CapturedNodeCount++;
        update.StageVisit(node, parent, attachmentChanged);

        double opacity = element.Opacity;
        bool isVisible = element.IsVisible && opacity > 0;
        var state = StateOf(element, isVisible, opacity);

        if (!isVisible)
        {
            update.StageComposition(node, CompositionPlan.Empty, state, stateBakedIntoContent: false);
            update.StageBounds(node, default, default, default, Origin(element), clippedAway: false, key, frame);
            return default;
        }

        // A cached element serves its pixels from its own bitmap inside its render path, so the scene
        // records that path as a whole instead of splitting it into slots.
        if (element.HasBitmapCache)
        {
            return CaptureCompatibilitySubtree(
                scene, update, element, node, recorder, dirty, attachmentChanged, transform);
        }

        var plan = BuildPlan(update, element, node, attachmentChanged);
        update.StageComposition(node, plan, state, stateBakedIntoContent: false);

        // A pass that only brings the scene up to date draws nothing, so it opens no scope on the
        // surface either: a backend may realize a scope as a layer that it blends back when the scope
        // closes, and blending back what the surface already holds changes every translucent pixel.
        var context = recorder.Inner;
        bool opacityScope = opacity < 1 && recorder.Draws;
        if (opacityScope)
        {
            context.BeginOpacity(opacity);
        }

        bool backdropScope = state.FillsBoundsOpaquely && recorder.Draws;
        if (backdropScope)
        {
            context.BeginOpaqueBackdrop();
        }

        var ownBounds = default(BoundsAccumulator);
        var subtreeBounds = default(BoundsAccumulator);
        var subtreeReach = default(BoundsAccumulator);

        try
        {
            CaptureEntries(
                scene,
                update,
                node,
                plan,
                recorder,
                dirty,
                attachmentChanged,
                0,
                plan.Entries.Length,
                transform,
                ref ownBounds,
                ref subtreeBounds,
                ref subtreeReach);
        }
        finally
        {
            if (backdropScope)
            {
                context.EndOpaqueBackdrop();
            }

            if (opacityScope)
            {
                context.EndOpacity();
            }
        }

        var backdropBounds = BackdropBox(element, state, transform, ref ownBounds, ref subtreeReach);
        subtreeBounds.Add(ownBounds.Result);
        update.StageBounds(
            node,
            ownBounds.Result,
            subtreeBounds.Result,
            subtreeReach.Result,
            Origin(element),
            IsClippedAway(element, transform, subtreeBounds.Result),
            key,
            frame,
            backdropBounds: backdropBounds);
        return new SubtreeExtent(subtreeBounds.Result, subtreeReach.Result);
    }

    /// <summary>The composition state the visual answers with now.</summary>
    private static CompositionState StateOf(UIElement element, bool isVisible, double opacity)
    {
        var filter = element.EffectiveBackdropFilter;
        bool hole = filter == null && element.PunchesSystemBackdrop;
        bool hasBackdrop = filter != null || hole;
        return new CompositionState(
            isVisible,
            opacity,
            element is Control control && control.OpensOpaqueBackdropScope,
            filter,
            hasBackdrop ? element.BackdropFallbackBrush : null,
            hasBackdrop ? element.BackdropCornerRadius : default,
            hole);
    }

    /// <summary>
    /// The surface-space layout box a backdrop fills, added to the visual's extent: it is drawn whatever the
    /// visual itself draws. Empty for a visual without one.
    /// </summary>
    private Rect BackdropBox(UIElement element, CompositionState state, Matrix3x2 transform, ref BoundsAccumulator ownBounds, ref BoundsAccumulator subtreeReach)
    {
        if (!state.HasBackdrop)
        {
            return default;
        }

        var box = RetainedGeometry.TransformRect(element.Bounds, transform);
        ownBounds.Add(Visible(box));
        subtreeReach.Add(box);
        return box;
    }

    /// <summary>
    /// Stages a node its frame carried along without looking into it: its place is staged shifted, its
    /// slots' extents with it, and its children are reached so that whatever comes into view under it is
    /// visited. Its plan is kept as built, so its clips and transforms read under <paramref name="planShift"/>.
    /// </summary>
    private SubtreeExtent CarrySubtree(
        RenderScene scene,
        SceneUpdate update,
        VisualNode node,
        RenderDataRecorder recorder,
        DirtyView dirty,
        Matrix3x2 transform,
        CaptureKey key,
        Vector surfaceShift,
        Vector localShift,
        Vector planShift)
    {
        scene.Statistics.CarriedNodeCount++;

        var ownBounds = default(BoundsAccumulator);
        var subtreeBounds = default(BoundsAccumulator);
        var subtreeReach = default(BoundsAccumulator);
        CarryEntries(
            scene,
            update,
            node,
            recorder,
            dirty,
            0,
            node.Plan.Entries.Length,
            transform,
            surfaceShift,
            planShift,
            ref ownBounds,
            ref subtreeBounds,
            ref subtreeReach);

        var backdropBounds = default(Rect);
        if (node.State.HasBackdrop)
        {
            backdropBounds = VisualNode.Shifted(node.BackdropBounds, surfaceShift);
            ownBounds.Add(Visible(backdropBounds));
            subtreeReach.Add(backdropBounds);
        }

        subtreeBounds.Add(ownBounds.Result);
        update.StageBounds(
            node,
            ownBounds.Result,
            subtreeBounds.Result,
            subtreeReach.Result,
            node.PlacedOrigin + localShift,
            IsClippedAway(node.Element, transform, subtreeBounds.Result),
            key,
            _frame,
            planStaged: false,
            backdropBounds: backdropBounds);
        return new SubtreeExtent(subtreeBounds.Result, subtreeReach.Result);
    }

    private void CarryEntries(
        RenderScene scene,
        SceneUpdate update,
        VisualNode node,
        RenderDataRecorder recorder,
        DirtyView dirty,
        int startIndex,
        int count,
        Matrix3x2 transform,
        Vector surfaceShift,
        Vector planShift,
        ref BoundsAccumulator ownBounds,
        ref BoundsAccumulator subtreeBounds,
        ref BoundsAccumulator subtreeReach)
    {
        var entries = node.Plan.Entries;
        int entryIndex = startIndex;
        int endIndex = startIndex + count;

        while (entryIndex < endIndex)
        {
            var entry = entries[entryIndex];
            switch (entry.Kind)
            {
                case CompositionEntryKind.Content:
                    int slotIndex = entry.SlotIndex;
                    var data = node.GetSlot(slotIndex);
                    Rect slotReach;
                    if (data != null)
                    {
                        slotReach = data.SurfaceReach.Offset(surfaceShift);
                    }
                    else if (node.NonRecordableReason != null)
                    {
                        slotReach = RetainedGeometry.TransformRect(node.Element.Bounds.Inflate(LIVE_INK_MARGIN, LIVE_INK_MARGIN), transform);
                    }
                    else
                    {
                        slotReach = default;
                    }

                    var slotExtent = data != null && data.EscapesAmbientClip ? slotReach : Visible(slotReach);
                    if (data != null)
                    {
                        update.StageSlotExtent(node, slotIndex, slotExtent, slotReach, staysInsideTheVisual: false);
                    }

                    ownBounds.Add(slotExtent);
                    subtreeReach.Add(FrameVisible(slotReach, data));
                    entryIndex++;
                    break;

                case CompositionEntryKind.Child:
                    var child = CaptureVisual(scene, update, entry.Child!, recorder, dirty, node.Element, transform);
                    subtreeBounds.Add(child.Visible);
                    subtreeReach.Add(child.Reach);
                    entryIndex++;
                    break;

                case CompositionEntryKind.Frame:
                    // A frame under a carried node was not staged this pass, so it stands where it stood
                    // relative to the frame that carries it.
                    var innerFrame = update.FindNode(entries[entryIndex + 1].Child!)?.RootedFrame;
                    var outerFrame = _frame;
                    var outerFrameClip = _frameClip;
                    if (innerFrame != null && ReferenceEquals(innerFrame.Parent, outerFrame))
                    {
                        _frame = innerFrame;
                        _frameClip = null;
                    }

                    try
                    {
                        CarryEntries(
                            scene,
                            update,
                            node,
                            recorder,
                            dirty,
                            entryIndex + 1,
                            entry.ScopeLength,
                            transform,
                            surfaceShift,
                            planShift,
                            ref ownBounds,
                            ref subtreeBounds,
                            ref subtreeReach);
                    }
                    finally
                    {
                        _frame = outerFrame;
                        _frameClip = outerFrameClip;
                    }

                    entryIndex += entry.ScopeLength + 1;
                    break;

                default:
                    var outerClip = _ambientClip;
                    var outerClipFrame = _clipFrame;
                    var outerScopeFrameClip = _frameClip;
                    try
                    {
                        if (entry.Kind is CompositionEntryKind.ClipRect or CompositionEntryKind.ClipRoundedRect)
                        {
                            EnterClip(RetainedGeometry.TransformRect(entry.Rect.Offset(planShift), transform));
                        }

                        var scopeTransform = entry.Kind == CompositionEntryKind.Transform
                            ? RetainedGeometry.Shifted(entry.Matrix, planShift) * transform
                            : transform;
                        CarryEntries(
                            scene,
                            update,
                            node,
                            recorder,
                            dirty,
                            entryIndex + 1,
                            entry.ScopeLength,
                            scopeTransform,
                            surfaceShift,
                            planShift,
                            ref ownBounds,
                            ref subtreeBounds,
                            ref subtreeReach);
                    }
                    finally
                    {
                        _ambientClip = outerClip;
                        _clipFrame = outerClipFrame;
                        _frameClip = outerScopeFrameClip;
                    }

                    entryIndex += entry.ScopeLength + 1;
                    break;
            }
        }
    }

    /// <summary>Narrows the ambient clip by a scope's clip, noting that the scope was opened in the current frame.</summary>
    private void EnterClip(Rect scopeClip)
    {
        _ambientClip = _ambientClip is Rect outer ? outer.Intersect(scopeClip) : scopeClip;
        _clipFrame = _frame;
        _frameClip = _frameClip is Rect inner ? inner.Intersect(scopeClip) : scopeClip;
    }

    /// <summary>
    /// Captures the one child a frame scope encloses as the root of its frame. A frame the scene already
    /// holds that moved by whole pixels is moved rather than visited: its origin is staged, where its subtree
    /// showed and where it shows now are dirty, and the nodes under it are carried or visited as they stand.
    /// </summary>
    private void CaptureFrame(
        RenderScene scene,
        SceneUpdate update,
        VisualNode node,
        CompositionPlan plan,
        RenderDataRecorder recorder,
        DirtyView dirty,
        bool attachmentChanged,
        int scopeIndex,
        Matrix3x2 transform,
        ref BoundsAccumulator ownBounds,
        ref BoundsAccumulator subtreeBounds,
        ref BoundsAccumulator subtreeReach)
    {
        var entries = plan.Entries;
        if (entries[scopeIndex].ScopeLength != 1 || entries[scopeIndex + 1].Kind != CompositionEntryKind.Child)
        {
            throw new InvalidOperationException("A frame scope encloses exactly one child.");
        }

        var rootElement = entries[scopeIndex + 1].Child!;
        var rootNode = update.GetOrCreateNode(rootElement);
        var outerFrame = _frame;
        var frame = rootNode.RootedFrame;
        bool created = frame == null || !ReferenceEquals(frame.Parent, outerFrame);
        if (created)
        {
            frame = new SceneFrame(outerFrame);
        }

        var localOrigin = rootElement.Bounds.TopLeft;
        var surfaceOrigin = RetainedGeometry.TransformPoint(localOrigin, transform);
        bool forcesVisit = false;
        if (!created)
        {
            var move = (localOrigin - outerFrame.PendingLocalOrigin) - frame!.LocalOriginInParent;
            if (!IsZero(move))
            {
                if (IsWholeDevicePixels(move.X * recorder.DpiScale) && IsWholeDevicePixels(move.Y * recorder.DpiScale))
                {
                    scene.Statistics.FrameMoveCount++;

                    // Where the subtree showed and where it shows now are both stale. No node under the
                    // frame answers for them, since the ones that only moved are not written again.
                    update.StageDirty(rootNode.ShiftedSurfaceSubtreeBounds);
                    update.StageDirty(Visible(rootNode.SurfaceSubtreeReach.Offset(surfaceOrigin - rootNode.CapturedFrameSurfaceOrigin)));
                }
                else
                {
                    // Moved by a fraction of a pixel, no recording under the frame draws where it stands now.
                    forcesVisit = true;
                }
            }
        }

        frame!.Stage(localOrigin, surfaceOrigin, forcesVisit);
        update.StageFrame(rootNode, frame);

        var outerFrameClip = _frameClip;
        _frame = frame;
        _frameClip = null;
        try
        {
            CaptureEntries(
                scene,
                update,
                node,
                plan,
                recorder,
                dirty,
                attachmentChanged,
                scopeIndex + 1,
                1,
                transform,
                ref ownBounds,
                ref subtreeBounds,
                ref subtreeReach);
        }
        finally
        {
            _frame = outerFrame;
            _frameClip = outerFrameClip;
        }
    }

    private static Rect Relative(Rect rect, Point origin)
        => new(rect.X - origin.X, rect.Y - origin.Y, rect.Width, rect.Height);

    /// <summary>Whether a frame has not moved, past the noise a fractional scale leaves in where it stands.</summary>
    private static bool IsZero(Vector vector)
        => LayoutRounding.IsSamePlace(vector.X, 0) && LayoutRounding.IsSamePlace(vector.Y, 0);

    // The reach of a recording that resets the clip around it: wherever the frame goes, it may ink in view.
    private static readonly Rect _everywhere = new(-1e9, -1e9, 2e9, 2e9);

    /// <summary>
    /// The part of a reach that the clips opened inside the current frame let through. Those clips move with
    /// the frame, so the result stays right across a frame move; the clips outside it do not cut it.
    /// </summary>
    private Rect FrameVisible(Rect reach, RenderData? data)
    {
        if (data != null && data.EscapesAmbientClip)
        {
            return _everywhere;
        }

        if (_frameClip is not Rect clip || reach.IsEmpty)
        {
            return reach;
        }

        var visible = reach.Intersect(clip);
        return visible.Width > 0 && visible.Height > 0 ? visible : default;
    }

    /// <summary>
    /// Reads the visual's composition from its children, clips and transform every pass. A composition
    /// that has not changed returns the plan the node already holds, so nothing is allocated and no dirty
    /// region is reported; that is what lets a visual whose children or geometry did change be noticed
    /// without a separate signal.
    /// </summary>
    private CompositionPlan BuildPlan(SceneUpdate update, UIElement element, VisualNode node, bool attachmentChanged)
    {
        element.WritePlan(_planBuilder);
        var plan = _planBuilder.Build(attachmentChanged ? null : node.Plan);
        update.StageConsumption(element, RenderDirtyKind.Composition | RenderDirtyKind.State | RenderDirtyKind.Placement);
        return plan;
    }

    private SubtreeExtent CaptureCompatibilitySubtree(
        RenderScene scene,
        SceneUpdate update,
        UIElement element,
        VisualNode node,
        RenderDataRecorder recorder,
        DirtyView dirty,
        bool attachmentChanged,
        Matrix3x2 transform)
    {
        // The element's own render path applies its opacity and backdrop, so the data carries them.
        double opacity = element.Opacity;
        var state = StateOf(element, isVisible: true, opacity);
        update.StageComposition(node, CompositionPlan.Empty, state, stateBakedIntoContent: true);

        // One recording carries the whole subtree, so it answers for every kind of change in it.
        update.StageConsumption(
            element,
            RenderDirtyKind.Composition | RenderDirtyKind.State | RenderDirtyKind.Placement);

        // A frame that carried the visual by whole pixels leaves the recording where the visual stands.
        var frame = _frame;
        var carried = ReferenceEquals(node.Frame, frame) && !frame.ForcesVisit
            ? frame.PendingLocalOrigin - node.CapturedFrameLocalOrigin
            : default;
        if (NeedsCompatibilityRecording(node, element, dirty, attachmentChanged, transform, carried))
        {
            RecordSlot(scene, update, node, OWN_CONTENT_SLOT, recorder, compatibilitySubtree: true);
            update.StageConsumption(element, RenderDirtyKind.Content | RenderDirtyKind.Resource | RenderDirtyKind.Layout);
        }
        else
        {
            ReplaySlot(scene, node, OWN_CONTENT_SLOT, recorder);
        }

        var bounds = default(BoundsAccumulator);
        var subtreeReach = SlotReach(update, node, OWN_CONTENT_SLOT, transform, recorder.DpiScale);
        var subtreeExtent = SlotVisible(update, node, OWN_CONTENT_SLOT, subtreeReach);
        update.StageSlotExtent(node, OWN_CONTENT_SLOT, subtreeExtent, subtreeReach, StaysInsideTheVisual(subtreeExtent, element, transform));
        StageChangeWithinSlot(update, node, OWN_CONTENT_SLOT, transform);
        bounds.Add(subtreeExtent);
        var frameReach = FrameVisible(subtreeReach, update.TryGetStagedSlot(node, OWN_CONTENT_SLOT, out var staged) ? staged : node.GetSlot(OWN_CONTENT_SLOT));
        var reach = default(BoundsAccumulator);
        reach.Add(frameReach);
        var backdropBounds = BackdropBox(element, state, transform, ref bounds, ref reach);
        update.StageBounds(
            node,
            bounds.Result,
            bounds.Result,
            reach.Result,
            Origin(element),
            IsClippedAway(element, transform, bounds.Result),
            captured: default,
            frame,
            backdropBounds: backdropBounds);
        return new SubtreeExtent(bounds.Result, frameReach);
    }

    private void CaptureEntries(
        RenderScene scene,
        SceneUpdate update,
        VisualNode node,
        CompositionPlan plan,
        RenderDataRecorder recorder,
        DirtyView dirty,
        bool attachmentChanged,
        int startIndex,
        int count,
        Matrix3x2 transform,
        ref BoundsAccumulator ownBounds,
        ref BoundsAccumulator subtreeBounds,
        ref BoundsAccumulator subtreeReach)
    {
        var entries = plan.Entries;
        var context = recorder.Inner;
        int entryIndex = startIndex;
        int endIndex = startIndex + count;

        while (entryIndex < endIndex)
        {
            var entry = entries[entryIndex];
            switch (entry.Kind)
            {
                case CompositionEntryKind.Content:
                    int slotIndex = entry.SlotIndex;
                    if (NeedsRecording(node, node.Element, slotIndex, dirty, attachmentChanged, recorder.DpiScale, transform))
                    {
                        RecordSlot(scene, update, node, slotIndex, recorder, compatibilitySubtree: false);
                    }
                    else
                    {
                        ReplaySlot(scene, node, slotIndex, recorder);
                    }

                    var slotReach = SlotReach(update, node, slotIndex, transform, recorder.DpiScale);
                    var slotExtent = SlotVisible(update, node, slotIndex, slotReach);
                    update.StageSlotExtent(node, slotIndex, slotExtent, slotReach, StaysInsideTheVisual(slotExtent, node.Element, transform));
                    StageChangeWithinSlot(update, node, slotIndex, transform);
                    ownBounds.Add(slotExtent);
                    subtreeReach.Add(FrameVisible(slotReach, update.TryGetStagedSlot(node, slotIndex, out var stagedSlot) ? stagedSlot : node.GetSlot(slotIndex)));
                    entryIndex++;
                    break;

                case CompositionEntryKind.Child:
                    var child = CaptureVisual(
                        scene, update, entry.Child!, recorder, dirty, node.Element, transform);
                    subtreeBounds.Add(child.Visible);
                    subtreeReach.Add(child.Reach);
                    entryIndex++;
                    break;

                case CompositionEntryKind.Frame:
                    CaptureFrame(
                        scene,
                        update,
                        node,
                        plan,
                        recorder,
                        dirty,
                        attachmentChanged,
                        entryIndex,
                        transform,
                        ref ownBounds,
                        ref subtreeBounds,
                        ref subtreeReach);
                    entryIndex += entry.ScopeLength + 1;
                    break;

                default:
                    context.Save();
                    var outerClip = _ambientClip;
                    var outerClipFrame = _clipFrame;
                    var outerFrameClip = _frameClip;
                    try
                    {
                        ApplyScope(context, in entry);
                        if (entry.Kind is CompositionEntryKind.ClipRect or CompositionEntryKind.ClipRoundedRect)
                        {
                            // What lies past the clip never reaches the surface, so it is neither ink nor dirty.
                            EnterClip(RetainedGeometry.TransformRect(entry.Rect, transform));
                        }

                        var scopeTransform = entry.Kind == CompositionEntryKind.Transform
                            ? entry.Matrix * transform
                            : transform;
                        CaptureEntries(
                            scene,
                            update,
                            node,
                            plan,
                            recorder,
                            dirty,
                            attachmentChanged,
                            entryIndex + 1,
                            entry.ScopeLength,
                            scopeTransform,
                            ref ownBounds,
                            ref subtreeBounds,
                            ref subtreeReach);
                    }
                    finally
                    {
                        _ambientClip = outerClip;
                        _clipFrame = outerClipFrame;
                        _frameClip = outerFrameClip;
                        context.Restore();
                    }

                    entryIndex += entry.ScopeLength + 1;
                    break;
            }
        }

        if (startIndex == 0)
        {
            update.StageConsumption(node.Element, RenderDirtyKind.Content | RenderDirtyKind.Resource | RenderDirtyKind.Layout);
        }
    }

    /// <summary>Where a slot reaches on the surface before the clips around it cut it down.</summary>
    private static Rect SlotReach(SceneUpdate update, VisualNode node, int slotIndex, Matrix3x2 transform, double dpiScale)
    {
        var reach = RetainedGeometry.TransformRect(SlotBounds(update, node, slotIndex), transform);
        if (reach.IsEmpty || update.TryGetStagedSlot(node, slotIndex, out _))
        {
            return reach;
        }

        // The recorded extent holds stroke widths as they rounded under the scale of the recording.
        var data = node.GetSlot(slotIndex);
        if (data == null || data.StrokeReach == 0 || dpiScale <= 0 || HaveTheSameLinearPart(data.SurfaceTransform, transform))
        {
            return reach;
        }

        double margin = data.StrokeReach / dpiScale;
        return reach.Inflate(margin, margin);
    }

    /// <summary>Local bounds of a slot, taken from this pass's staged data when it was re-recorded.</summary>
    private static Rect SlotBounds(SceneUpdate update, VisualNode node, int slotIndex)
    {
        bool stagedThisPass = update.TryGetStagedSlot(node, slotIndex, out var staged);
        var data = stagedThisPass ? staged : node.GetSlot(slotIndex);
        if (data == null)
        {
            // A slot that could not be recorded is drawn live. What it inks is not known, so it answers
            // for the bounds of its visual: enough to be found by a dirty area and to mark its own dirty.
            bool drawnLive = stagedThisPass || node.NonRecordableReason != null;
            return drawnLive ? node.Element.Bounds.Inflate(LIVE_INK_MARGIN, LIVE_INK_MARGIN) : default;
        }

        if (data.LocalBounds.IsEmpty)
        {
            return default;
        }

        // The recorded extent stands where the recording was taken; the visual may have moved since.
        var bounds = node.Element.Bounds;
        return data.LocalBounds.Offset(bounds.X - data.RecordedBounds.X, bounds.Y - data.RecordedBounds.Y);
    }

    private static void ApplyScope(IGraphicsContext context, in CompositionEntry entry)
    {
        switch (entry.Kind)
        {
            case CompositionEntryKind.ClipRect:
                context.SetClip(entry.Rect);
                break;
            case CompositionEntryKind.ClipRoundedRect:
                context.SetClipRoundedRect(entry.Rect, entry.RadiusX, entry.RadiusY);
                break;
            case CompositionEntryKind.Transform:
                context.SetTransform(entry.Matrix * context.GetTransform());
                if (entry.DisablesTextPixelSnap)
                {
                    context.TextPixelSnap = false;
                }

                break;
            case CompositionEntryKind.Alpha:
                CompositionAlpha.Multiply(context, entry.Alpha);
                break;
            default:
                throw new InvalidOperationException($"The composition entry {entry.Kind} is not a drawing scope.");
        }
    }

    private static bool NeedsRecording(
        VisualNode node,
        UIElement element,
        int slotIndex,
        DirtyView dirty,
        bool attachmentChanged,
        double dpiScale,
        Matrix3x2 transform)
    {
        var data = node.GetSlot(slotIndex);
        bool changed = attachmentChanged ||
            node.RecordedContentVersion != element.RenderContentVersion ||
            dirty.IsDirty(element, RenderDirtyKind.Content | RenderDirtyKind.Resource | RenderDirtyKind.Layout);
        if (data == null)
        {
            // A slot already found unrecordable is tried again only when its visual changed; trying it
            // every pass would mark its area dirty every frame for nothing.
            return changed || node.NonRecordableReason == null;
        }

        return changed || !CanPlaceRecording(data, element.Bounds, dpiScale) || !IsDrawnUnderTheSameTransform(data, transform);
    }

    /// <summary>
    /// Whether a recording replays as it was drawn under <paramref name="transform"/>. A transform set outright
    /// carries the one the slot stood under when it was recorded, and a visual that read the transform may have
    /// drawn for its scale, so a new scale or rotation records it again while a move alone does not.
    /// </summary>
    private static bool IsDrawnUnderTheSameTransform(RenderData data, Matrix3x2 transform)
    {
        var recorded = data.SurfaceTransform;
        return (data.CanBePlaced || recorded == transform) && (!data.ReadsTransform || HaveTheSameLinearPart(recorded, transform));
    }

    private static bool HaveTheSameLinearPart(Matrix3x2 first, Matrix3x2 second)
        => first.M11 == second.M11 && first.M12 == second.M12 && first.M21 == second.M21 && first.M22 == second.M22;

    /// <summary>
    /// A compatibility subtree owns its descendants' drawing, so any repaint under it invalidates it.
    /// Its drawing is not known to be independent of where it stands, so a move of its own records it
    /// again too; only a whole-pixel move of the frame that carries it (<paramref name="carried"/>) leaves it.
    /// </summary>
    private static bool NeedsCompatibilityRecording(
        VisualNode node,
        UIElement element,
        DirtyView dirty,
        bool attachmentChanged,
        Matrix3x2 transform,
        Vector carried)
    {
        var data = node.GetSlot(OWN_CONTENT_SLOT);
        return attachmentChanged ||
            data == null ||
            node.RecordedContentVersion != element.RenderContentVersion ||
            dirty.IsDirty(element, RenderDirtyKind.Content | RenderDirtyKind.Resource | RenderDirtyKind.Layout) ||
            node.RecordedSubtreeVersion != element.SubtreeContentVersion ||
            !StandsAt(data.RecordedBounds.Offset(carried), element.Bounds) ||
            !IsDrawnUnderTheSameTransform(data, transform);
    }

    /// <summary>Whether two boxes are the same box, within what layout rounding leaves of a whole-pixel move.</summary>
    private static bool StandsAt(Rect recorded, Rect current)
        => Math.Abs(recorded.X - current.X) < PLACEMENT_EPSILON &&
           Math.Abs(recorded.Y - current.Y) < PLACEMENT_EPSILON &&
           recorded.Width == current.Width &&
           recorded.Height == current.Height;

    /// <summary>
    /// Whether a recording still draws the visual correctly when
    /// moved to <paramref name="current"/>. The size has to be the same, and the move has to be whole
    /// device pixels: drawing snaps to the pixel grid, so a fractional move changes what was drawn.
    /// </summary>
    private static bool CanPlaceRecording(RenderData data, Rect current, double dpiScale)
    {
        var recorded = data.RecordedBounds;
        if (recorded.Width != current.Width || recorded.Height != current.Height)
        {
            return false;
        }

        if (!data.CanBePlaced && (recorded.X != current.X || recorded.Y != current.Y))
        {
            return false;
        }

        return IsWholeDevicePixels((current.X - recorded.X) * dpiScale) &&
            IsWholeDevicePixels((current.Y - recorded.Y) * dpiScale);
    }

    private static bool IsWholeDevicePixels(double devicePixels)
        => Math.Abs(devicePixels - Math.Round(devicePixels)) < PLACEMENT_EPSILON;

    /// <summary>
    /// True when the visual has a box but the clips around it let none of it, nor of anything under it,
    /// reach the surface. A visual that merely draws nothing is not clipped away: once it has something
    /// to draw, that has to be able to show.
    /// </summary>
    private bool IsClippedAway(UIElement element, Matrix3x2 transform, Rect visibleSubtree)
    {
        if (_ambientClip == null || (visibleSubtree.Width > 0 && visibleSubtree.Height > 0))
        {
            return false;
        }

        var box = RetainedGeometry.TransformRect(element.Bounds, transform);
        return box.Width > 0 && box.Height > 0 && Visible(box).IsEmpty;
    }

    private const double CHANGED_CALL_MARGIN = 1;

    private void StageChangeWithinSlot(SceneUpdate update, VisualNode node, int slotIndex, Matrix3x2 transform)
    {
        if (!update.TryGetStagedSlot(node, slotIndex, out var staged) || staged == null)
        {
            return;
        }

        // A recording that also stands elsewhere on the surface differs everywhere, whatever its commands say.
        staged.SurfaceTransform = transform;
        var previous = node.GetSlot(slotIndex);
        if (previous != null && previous.SurfaceTransform == transform && staged.TryFindChange(previous, out var change))
        {
            // Antialiasing blends a call into the pixels beside it, where the calls left as they were also reach.
            var reached = RetainedGeometry.TransformRect(change, transform);
            update.StageSlotChange(node, slotIndex, Visible(reached.IsEmpty ? reached : reached.Inflate(CHANGED_CALL_MARGIN, CHANGED_CALL_MARGIN)));
        }
    }

    /// <summary>
    /// The part of a slot's reach that reaches the surface. A recording that resets the clip around it inks
    /// past that clip, so the clip does not cut it down.
    /// </summary>
    private Rect SlotVisible(SceneUpdate update, VisualNode node, int slotIndex, Rect reach)
    {
        var data = update.TryGetStagedSlot(node, slotIndex, out var staged) ? staged : node.GetSlot(slotIndex);
        if (data != null && data.EscapesAmbientClip)
        {
            return reach;
        }

        return Visible(reach);
    }

    /// <summary>The part of an extent that the clips around it let reach the surface.</summary>
    private Rect Visible(Rect extent)
    {
        if (_ambientClip is not Rect clip || extent.IsEmpty)
        {
            return extent;
        }

        var visible = extent.Intersect(clip);
        return visible.Width > 0 && visible.Height > 0 ? visible : default;
    }

    // How far past its box a visual drawn live is taken to ink: an antialiased edge, the overhang of a glyph.
    private const double LIVE_INK_MARGIN = 2;

    // The box of the root, which is as far as the surface shows anything.
    private Rect _surfaceBox;

    /// <summary>Whether everything the slot shows on the surface lies within the box of its visual.</summary>
    private bool StaysInsideTheVisual(Rect slotExtent, UIElement element, Matrix3x2 transform)
    {
        var shown = slotExtent.Intersect(_surfaceBox);
        if (shown.Width <= 0 || shown.Height <= 0)
        {
            return true;
        }

        return RetainedGeometry.TransformRect(element.Bounds.Inflate(LIVE_INK_MARGIN, LIVE_INK_MARGIN), transform).Contains(shown);
    }

    private static Point Origin(UIElement element) => new(element.Bounds.X, element.Bounds.Y);

    private void RecordSlot(
        RenderScene scene,
        SceneUpdate update,
        VisualNode node,
        int slotIndex,
        RenderDataRecorder recorder,
        bool compatibilitySubtree)
    {
        if (!RecordChangingContent && node.ChangesEveryPass(scene.PassId + 1, scene.Clock(), scene.AnimationGapTicks))
        {
            // Nothing replays a recording of content that is different again next frame, so none is taken
            // and the frame draws the visual itself, as it does for a slot that cannot be recorded.
            update.StageSlot(
                node,
                slotIndex,
                null,
                VisualNode.CHANGES_EVERY_PASS,
                node.Element.RenderContentVersion,
                node.Element.SubtreeContentVersion);
            return;
        }

        _slotBuilder.Discard();
        _slotBuilder.CopyImages = RecordChangingContent;
        _slotBuilder.Begin(recorder.Inner.GetTransform());
        _slotBuilder.PreviousRecording = ReuseChangingBuffers ? node.GetSlot(slotIndex) : null;
        recorder.Slot = _slotBuilder;
        try
        {
            if (compatibilitySubtree)
            {
                node.Element.Render(recorder);
            }
            else
            {
                node.Element.RenderOwnSlot(recorder, slotIndex);
            }
        }
        finally
        {
            recorder.Slot = null;
            _slotBuilder.PreviousRecording = null;
        }

        scene.Statistics.ContentRecordCount++;

        int contentVersion = node.Element.RenderContentVersion;
        int subtreeVersion = node.Element.SubtreeContentVersion;

        // A slot can change repeatedly with idle presents between updates. Recycle
        // replacements independently of the pass counter, never a live recording.
        bool reuse = ReuseChangingBuffers && (!_slotBuilder.HasCommands || node.GetSlot(slotIndex) != null);
        if (_slotBuilder.TryBuild(out var data, reuse))
        {
            data.RecordedBounds = node.Element.Bounds;
            update.StageSlot(node, slotIndex, data, null, contentVersion, subtreeVersion);
        }
        else
        {
            update.StageSlot(node, slotIndex, null, _slotBuilder.RejectionReason, contentVersion, subtreeVersion);
            scene.Statistics.RejectedSlotCount++;
            _slotBuilder.Discard();
        }
    }

    private static void ReplaySlot(RenderScene scene, VisualNode node, int slotIndex, RenderDataRecorder recorder)
    {
        // A pass that only updates the scene has nothing to put on the surface for a valid slot.
        if (!recorder.Draws)
        {
            return;
        }

        var data = node.GetSlot(slotIndex);
        if (data == null)
        {
            return;
        }

        ReplayPlaced(data, recorder.Inner, Origin(node.Element));
        scene.Statistics.ContentReplayCount++;
    }

    /// <summary>Replays a recording moved from where it was taken to where the visual stands now.</summary>
    internal static void ReplayPlaced(RenderData data, IGraphicsContext context, Point placedOrigin)
    {
        double offsetX = placedOrigin.X - data.RecordedBounds.X;
        double offsetY = placedOrigin.Y - data.RecordedBounds.Y;
        if (offsetX == 0 && offsetY == 0)
        {
            data.Replay(context);
            return;
        }

        context.Save();
        try
        {
            context.Translate(offsetX, offsetY);
            data.ReplayMoved(context, offsetX, offsetY);
        }
        finally
        {
            context.Restore();
        }
    }

    /// <summary>
    /// What this pass treats as dirty. A pass driven by a plain element set records those elements,
    /// a pass driven by the registry records what the registry queued, and a pass with neither
    /// records everything.
    /// </summary>
    private readonly struct DirtyView(IReadOnlySet<UIElement>? elements, RenderDirtyRegistry? registry)
    {
        internal bool IsDirty(UIElement element, RenderDirtyKind kind)
        {
            if (registry != null)
            {
                return registry.Has(element, kind);
            }

            if (elements != null)
            {
                return elements.Contains(element);
            }

            return true;
        }

        internal RenderDirtyRegistry? Registry => registry;
    }
}
