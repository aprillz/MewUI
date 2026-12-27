using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Diagnostics;

using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Base class for all UI elements, providing the measure and arrange layout passes.
/// </summary>
public abstract partial class Element : MewObject
{
    private Element? _cachedVisualRoot;
    private int _visualRootCacheVersion = -1;
    private int _dpiCacheVersion = -1;
    private uint _cachedDpi;

    // Version of this element's ancestor context. Bumped for the whole subtree when the
    // parent chain changes; caches resolved through that chain stamp it and re-resolve on mismatch.
    private int _contextVersion;

    // _contextVersion at the time inherited values were last cached. A mismatch means the
    // cached entries came from a previous chain and must be flushed before the next resolve.
    private int _inheritedCacheVersion = -1;

    internal int ContextVersion => _contextVersion;
    private Size _lastMeasureConstraint;
    private bool _hasMeasureConstraint;

    private protected override bool IsInheritedCacheCurrent() => _inheritedCacheVersion == _contextVersion;

    private void EnsureInheritedEpoch()
    {
        if (_inheritedCacheVersion != _contextVersion)
        {
            if (HasPropertyStore)
            {
                PropertyStore.ClearAllInherited();
            }
            _inheritedCacheVersion = _contextVersion;
        }
    }

    /// <summary>
    /// Assigns the field when the value differs and returns whether it changed.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected static bool Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        return true;
    }

    /// <summary>
    /// Assigns the field when the value differs and returns whether it changed; NaN equals NaN.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected static bool SetDouble(ref double field, double value)
    {
        // Needed for NaN == NaN semantics (double.Equals treats NaN as equal).
        if (field.Equals(value))
        {
            return false;
        }

        field = value;
        return true;
    }

    /// <summary>
    /// Gets the desired size calculated during the Measure pass.
    /// </summary>
    public Size DesiredSize { get; private set; }

    /// <summary>
    /// Gets the size the last Measure pass asked for before it was clipped to the measure constraint.
    /// </summary>
    internal Size UnclippedDesiredSize { get; private set; }

    /// <summary>
    /// Gets the bounds from the arrange pass in window coordinates, not the parent's, left untransformed
    /// under an element that transforms its children.
    /// </summary>
    /// <remarks>
    /// Panels arrange children by offsetting from their own window-absolute bounds, so custom panels must
    /// pass window-absolute rects to <see cref="Arrange"/>. <see cref="TranslatePoint"/> and
    /// <see cref="TranslateRect"/> follow any child transform. Prefer <see cref="RenderSize"/> for
    /// WPF-like usage.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Rect Bounds { get; private set; }

    /// <summary>
    /// Gets the size from the arrange pass, equivalent to WPF's RenderSize.
    /// </summary>
    public Size RenderSize => new(Bounds.Width, Bounds.Height);

    /// <summary>
    /// Gets the visual parent element, or null when detached.
    /// </summary>
    public Element? Parent
    {
        get;
        internal set
        {
            if (field != value)
            {
                // Normalize a direct non-null to non-null reassignment into detach then attach,
                // so no caller can bypass detach-side context handling (focus unwinding,
                // style release, visual-root notifications).
                if (field != null && value != null)
                {
                    Parent = null;
                }

                var oldRoot = FindVisualRoot();

                // Detaching: release window-scoped state (focus) while the parent chain is still intact,
                // so focus-within can unwind up to the retained ancestor before the link is severed.
                if (value == null)
                {
                    OnDetaching(oldRoot);
                }

                var previousParent = field;
                field = value;
                BumpContextVersionDeep();
                if (value != null)
                {
                    // The callbacks below change values anywhere in the subtree, so all of it is held first.
                    UIElement.HoldTransitionsUnder(this);
                }

                OnParentChanged();

                if (Automation.AutomationGate.IsSupported)
                {
                    Automation.ElementAutomationEvents.OnParentChanged(this, previousParent, value);
                }

                // Which children a visual draws, and in what order, is its composition.
                (previousParent as UIElement)?.RaiseRenderDirty(Rendering.Retained.RenderDirtyKind.Composition);
                (value as UIElement)?.RaiseRenderDirty(Rendering.Retained.RenderDirtyKind.Composition);

                // A subtree already dirty (new elements default dirty, or invalidated while
                // detached) must re-propagate into the new parent chain on attach - the Window
                // learns about pending layout only through invalidation arrivals (update-pass
                // generation), so a silent attach would never get laid out.
                if (value != null)
                {
                    if (IsMeasureDirty)
                    {
                        value.InvalidateMeasure();
                    }
                    else if (IsArrangeDirty)
                    {
                        value.InvalidateArrange();
                    }
                }

                var newRoot = FindVisualRoot();
                if (!ReferenceEquals(oldRoot, newRoot))
                {
                    NotifyVisualRootChanged(oldRoot, newRoot);
                }

                // Both attach and detach change the subtree's inherited context. The epoch flush is
                // lazy, so eagerly diff observed/cached inherited values for consumers that need a
                // pushed update instead of a later property read.
                RefreshInheritedSubtree();
            }
        }
    }

    private Element? _contextParentOverride;

    // Elements shown on another surface that resolve through this one, the reverse of ContextParentOverride.
    private List<Element>? _contextChildren;

    /// <summary>
    /// Optional resolution-context parent for elements visually hosted outside their
    /// conceptual owner (e.g. overlay-hosted content owned by an element deeper in the tree).
    /// Style and inherited-property resolution divert through it; layout, DPI, and
    /// visual-root resolution keep following <see cref="Parent"/>.
    /// </summary>
    internal Element? ContextParentOverride
    {
        get => _contextParentOverride;
        set
        {
            if (_contextParentOverride != value)
            {
                _contextParentOverride?._contextChildren?.Remove(this);
                _contextParentOverride = value;
                if (value != null)
                {
                    (value._contextChildren ??= new List<Element>()).Add(this);
                }

                // Invalidate context-stamped caches resolved through the old chain, then
                // eagerly diff cached inherited values so layout/observers react even when
                // the override changes while the element stays attached (owner switch).
                BumpContextVersionDeep();
                RefreshInheritedSubtree();
            }
        }
    }

    /// <summary>
    /// Next element in the context resolution chain: the override when set,
    /// otherwise the visual parent.
    /// </summary>
    internal Element? ContextParent => _contextParentOverride ?? Parent;

    /// <summary>
    /// Visits the elements whose <see cref="ContextParent"/> is this one: the visual children, then what an
    /// overlay, a popup or an adorner shows for it on another surface.
    /// </summary>
    internal void VisitContextChildren(Func<Element, bool> visitor)
    {
        (this as IVisualTreeHost)?.VisitChildren(visitor);
        VisitSurfaceContextChildren(visitor);
    }

    private void VisitSurfaceContextChildren(Func<Element, bool> visitor)
    {
        if (_contextChildren == null || _contextChildren.Count == 0)
        {
            return;
        }

        // A visited value change may close a popup, which takes itself out of the list.
        var children = _contextChildren.ToArray();
        for (int i = 0; i < children.Length; i++)
        {
            visitor(children[i]);
        }
    }

    /// <summary>
    /// Attaches a child element to this element; derived controls use this instead of setting
    /// <see cref="Parent"/> directly.
    /// </summary>
    /// <param name="child">The child to attach.</param>
    /// <exception cref="InvalidOperationException">The child already has a different parent.</exception>
    protected void AttachChild(Element child)
    {
        ArgumentNullException.ThrowIfNull(child);

        if (child.Parent == this)
        {
            return;
        }

        if (child.Parent != null)
        {
            throw new InvalidOperationException("The element already has a parent.");
        }

        child.Parent = this;
    }

    /// <summary>
    /// Detaches a child element from this element if attached.
    /// </summary>
    /// <param name="child">The child to detach.</param>
    protected void DetachChild(Element child)
    {
        ArgumentNullException.ThrowIfNull(child);

        if (child.Parent == this)
        {
            child.Parent = null;
        }
    }

    /// <summary>
    /// Gets the logical owner of this element. Independent from the visual <see cref="Parent"/>;
    /// a logical child may exist without being attached to any visual tree.
    /// </summary>
    public Element? LogicalParent { get; internal set; }

    /// <summary>
    /// Makes this element the logical owner of <paramref name="child"/> without touching
    /// its visual <see cref="Parent"/>.
    /// </summary>
    /// <param name="child">The element to own logically.</param>
    /// <exception cref="InvalidOperationException">The child is this element, already has a different logical parent, or is a logical ancestor of this element.</exception>
    protected void AttachLogicalChild(Element child)
    {
        ArgumentNullException.ThrowIfNull(child);

        if (ReferenceEquals(child, this))
        {
            throw new InvalidOperationException("An element cannot be its own logical child.");
        }

        if (child.LogicalParent == this)
        {
            return;
        }

        if (child.LogicalParent != null)
        {
            throw new InvalidOperationException("The element already has a logical parent.");
        }

        for (var ancestor = LogicalParent; ancestor != null; ancestor = ancestor.LogicalParent)
        {
            if (ReferenceEquals(ancestor, child))
            {
                throw new InvalidOperationException("Attaching the element would create a logical tree cycle.");
            }
        }

        var oldRoot = child.FindLogicalRoot();
        child.LogicalParent = this;
        child.OnLogicalParentChanged();
        NotifyLogicalRootChanged(child, oldRoot, child.FindLogicalRoot());
    }

    /// <summary>
    /// Releases the logical ownership of <paramref name="child"/> if this element is its owner.
    /// Does not touch the visual <see cref="Parent"/> and never disposes the child.
    /// </summary>
    /// <param name="child">The element to release.</param>
    protected void DetachLogicalChild(Element child)
    {
        ArgumentNullException.ThrowIfNull(child);

        if (child.LogicalParent != this)
        {
            return;
        }

        var oldRoot = child.FindLogicalRoot();
        child.LogicalParent = null;
        child.OnLogicalParentChanged();
        NotifyLogicalRootChanged(child, oldRoot, child);
    }

    /// <summary>
    /// Transfers this element out of its current logical owner: the owner is asked to clear
    /// its record first (<see cref="OnLogicalChildTaken"/>), so no stale slot or child-list
    /// entry keeps pointing at a child that moved elsewhere.
    /// </summary>
    internal void DetachFromCurrentLogicalOwner()
    {
        var owner = LogicalParent;
        if (owner == null)
        {
            return;
        }

        owner.OnLogicalChildTaken(this);

        // The owner's cleanup normally detaches us (e.g. clearing its slot). Force it if not.
        if (LogicalParent == owner)
        {
            owner.DetachLogicalChild(this);
        }
    }

    /// <summary>
    /// Called on the current logical owner when another host takes this owner's child.
    /// Owners clear the record that referenced the child (slot property, children list)
    /// so ownership transfer never leaves a stale entry behind.
    /// </summary>
    /// <param name="child">The child being taken over.</param>
    protected virtual void OnLogicalChildTaken(Element child) { }

    /// <summary>
    /// Rejects a proposed logical child before it is committed: self, an element owned by a
    /// different logical parent (unless the caller transfers ownership), or a logical ancestor
    /// of this element (cycle). Intended for use in a property validate callback so a rejecting
    /// throw leaves no store/tree mismatch.
    /// </summary>
    /// <param name="candidate">The proposed logical child; null is always valid.</param>
    /// <param name="allowTransfer">True when the caller adopts owned elements via <see cref="DetachFromCurrentLogicalOwner"/>.</param>
    /// <exception cref="InvalidOperationException">The candidate is rejected for one of the reasons above.</exception>
    protected void ValidateLogicalChild(Element? candidate, bool allowTransfer = false)
    {
        if (candidate == null)
        {
            return;
        }

        if (ReferenceEquals(candidate, this))
        {
            throw new InvalidOperationException("An element cannot be its own logical child.");
        }

        if (!allowTransfer && candidate.LogicalParent != null && candidate.LogicalParent != this)
        {
            throw new InvalidOperationException("The element already has a logical parent.");
        }

        for (var ancestor = LogicalParent; ancestor != null; ancestor = ancestor.LogicalParent)
        {
            if (ReferenceEquals(ancestor, candidate))
            {
                throw new InvalidOperationException("Attaching the element would create a logical tree cycle.");
            }
        }
    }

    /// <summary>
    /// Replaces a logical child slot: detaches the old child logically and visually, then
    /// attaches the new one the same way. All failure causes must have been rejected up front
    /// (see <see cref="ValidateLogicalChild"/>); the mutation itself does not fail. When the
    /// slot validated with transfer allowed, an owned incoming child is transferred out of its
    /// previous owner first.
    /// </summary>
    /// <param name="oldChild">The child leaving the slot.</param>
    /// <param name="newChild">The child entering the slot.</param>
    protected void ChangeLogicalChild(Element? oldChild, Element? newChild)
    {
        if (oldChild != null)
        {
            DetachLogicalChild(oldChild);
            if (oldChild.Parent == this)
            {
                oldChild.Parent = null;
            }
        }

        if (newChild != null)
        {
            // No-op for strict slots (their validation already rejected foreign owners).
            if (newChild.LogicalParent != this)
            {
                newChild.DetachFromCurrentLogicalOwner();
            }
            AttachLogicalChild(newChild);
            newChild.Parent = this;
        }
    }

    /// <summary>
    /// Returns the topmost element of the logical parent chain,
    /// this element itself when it has no logical owner.
    /// </summary>
    public Element FindLogicalRoot()
    {
        var current = this;
        while (current.LogicalParent != null)
        {
            current = current.LogicalParent;
        }

        return current;
    }

    /// <summary>
    /// Called when <see cref="LogicalParent"/> changes.
    /// </summary>
    protected virtual void OnLogicalParentChanged() { }

    /// <summary>
    /// Called on every element of the logical subtree when its logical root changes.
    /// </summary>
    protected virtual void OnLogicalRootChanged(Element? oldRoot, Element? newRoot) { }

    private static void NotifyLogicalRootChanged(Element element, Element? oldRoot, Element? newRoot)
    {
        if (!ReferenceEquals(oldRoot, newRoot))
        {
            LogicalTree.Visit(element, node => node.OnLogicalRootChanged(oldRoot, newRoot));
        }
    }

    /// <summary>
    /// Gets whether a new Measure pass is needed.
    /// </summary>
    public bool IsMeasureDirty { get; private set; } = true;

    /// <summary>
    /// Gets whether a new Arrange pass is needed.
    /// </summary>
    public bool IsArrangeDirty { get; private set; } = true;

    /// <summary>Gets the constraint the element was last measured with, when that measure still holds.</summary>
    internal bool TryGetCurrentMeasureConstraint(out Size constraint)
    {
        constraint = _lastMeasureConstraint;
        return !IsMeasureDirty && _hasMeasureConstraint;
    }

    /// <summary>
    /// Measures the element and determines its desired size; a clean element measured again with the same constraint is skipped.
    /// </summary>
    public void Measure(Size availableSize)
    {
        if (!IsMeasureDirty && _hasMeasureConstraint && _lastMeasureConstraint == availableSize)
        {
            return;
        }

        MarkArrangeDirtyForMeasure();
        var previousDesiredSize = DesiredSize;
        Size measured;
        using (DevToolsGate.IsSupported ? PerformanceProfiler.Instance.SampleElement(GetType(), ProfilerSampleCategory.Measure) : default)
        {
            measured = MeasureCore(availableSize);
        }

        var clamped = new Size(
            double.IsPositiveInfinity(availableSize.Width)
                ? measured.Width
                : Math.Min(measured.Width, availableSize.Width),
            double.IsPositiveInfinity(availableSize.Height)
                ? measured.Height
                : Math.Min(measured.Height, availableSize.Height));

        DesiredSize = ApplyLayoutRounding(clamped);
        UnclippedDesiredSize = ApplyLayoutRounding(measured);
        IsMeasureDirty = false;
        _lastMeasureConstraint = availableSize;
        _hasMeasureConstraint = true;
        OnMeasured(previousDesiredSize);
    }

    /// <summary>
    /// Measures the element's content for the available size.
    /// </summary>
    protected abstract Size MeasureCore(Size availableSize);

    /// <summary>Makes sure a measure the window layout does not cover is arranged, as WPF queues every measured element.</summary>
    private void OnMeasured(Size previousDesiredSize)
    {
        if (FindVisualRoot() is not Window window)
        {
            return;
        }

        if (window.IsArrangingContent)
        {
            window.NoteArrangeRequest(this);
            return;
        }

        if (window.IsInUpdatePass)
        {
            return;
        }

        // Outside any pass nothing would arrange it, and a parent that did not ask for the new size must measure again.
        MarkArrangeDirtyThroughAncestors();
        if (DesiredSize != previousDesiredSize && Parent is Element parent)
        {
            parent.InvalidateMeasure();
        }

        window.RequestUpdatePass();
    }

    /// <summary>Marks this element and every ancestor for arranging, so the next window arrange reaches it.</summary>
    internal void MarkArrangeDirtyThroughAncestors()
    {
        for (Element? current = this; current != null; current = current.Parent)
        {
            current.IsArrangeDirty = true;
        }
    }

    /// <summary>Marks this element and its ancestors for arranging, as a measured element is arranged again.</summary>
    private void MarkArrangeDirtyForMeasure()
    {
        // An ancestor already waiting to arrange reaches this element; flags rather than InvalidateArrange ask no extra round.
        for (Element? current = this; current != null && !current.IsArrangeDirty; current = current.Parent)
        {
            current.IsArrangeDirty = true;
        }
    }

    /// <summary>
    /// Positions and sizes the element within the given bounds, measuring it first when its measure is out of date.
    /// </summary>
    public void Arrange(Rect finalRect)
    {
        // A host can arrange a child it did not measure, and no later pass would arrange it again once measured.
        if (IsMeasureDirty)
        {
            Measure(_hasMeasureConstraint ? _lastMeasureConstraint : finalRect.Size);
        }

        var arrangedRect = ApplyLayoutRounding(GetArrangedBounds(finalRect));

        if (!IsArrangeDirty && Bounds == arrangedRect)
        {
            return;
        }

        // A visual arranged only because it was moved keeps everything inside it where it was, and one
        // arranged only to reach a descendant draws what it drew unless that moved one of its children.
        bool layoutInvalidated = _ownLayoutInvalidated;
        _ownLayoutInvalidated = false;
        _childBoundsChanged = false;
        var previousBounds = Bounds;
        Bounds = arrangedRect;
        if (previousBounds != arrangedRect)
        {
            // A child that kept its size and moved exactly as far as its parent is being carried, as
            // everything under a scroll is; it did not move inside the parent.
            if (Parent is Element parent && !parent.CarriesAlong(previousBounds, arrangedRect))
            {
                parent._childBoundsChanged = true;
            }

            OnBoundsChanged(previousBounds);
        }

        _arrangeShiftX = arrangedRect.X - previousBounds.X;
        _arrangeShiftY = arrangedRect.Y - previousBounds.Y;
        try
        {
            using (DevToolsGate.IsSupported ? PerformanceProfiler.Instance.SampleElement(GetType(), ProfilerSampleCategory.Arrange) : default)
            {
                ArrangeCore(arrangedRect);
            }
        }
        finally
        {
            // Only a child arranged from inside this arrange can be carried by it.
            _arrangeShiftX = 0;
            _arrangeShiftY = 0;
        }

        IsArrangeDirty = false;
        if (layoutInvalidated || _childBoundsChanged)
        {
            OnArrangeCompleted();
        }
    }

    /// <summary>
    /// Arranges the element within its final bounds.
    /// </summary>
    protected abstract void ArrangeCore(Rect finalRect);

    /// <summary>
    /// Gets the element inside the applied template that measures and arranges this element's own content;
    /// its layout is invalidated whenever this element invalidates its own. Null without one.
    /// </summary>
    internal virtual Element? TemplateLayoutArea => null;

    /// <summary>
    /// Invalidates the Measure pass, causing a re-measure on next layout.
    /// </summary>
    /// <remarks>
    /// Idempotent per dirty cycle: if already dirty, returns immediately (Measure will reset the
    /// flag). This bounds both the upward propagation and the optional subtree cascade to a single
    /// visit per node per cycle.
    /// For hosts that implement <see cref="ISubtreeInvalidationHost"/>, the dirty flag also
    /// cascades into the visual subtree so private composition (e.g. ScrollViewer/presenter) does
    /// not get skipped by <see cref="Measure"/>'s same-constraint short-circuit.
    /// </remarks>
    public virtual void InvalidateMeasure()
    {
        bool raisedByDescendant = TakeLayoutInvalidationHandOff();
        MarkMeasureInvalid(raisedByDescendant);
        if (!raisedByDescendant)
        {
            // Measuring this element at an unchanged constraint does not reach into its template.
            TemplateLayoutArea?.InvalidateMeasure();
        }
    }

    private void MarkMeasureInvalid(bool raisedByDescendant)
    {
        if (!raisedByDescendant)
        {
            _ownLayoutInvalidated = true;
        }

        if (IsMeasureDirty)
        {
            // Unconditional on purpose: an already-dirty parent's flag can be stale (a
            // virtualizing presenter may have skipped a still-dirty child), so it cannot be
            // trusted to have already notified its own ancestors. This walk also doubles as the
            // render-request wake up to the Window, which must run every time.
            PropagateMeasureInvalidation();
            return;
        }
        IsMeasureDirty = true;
        IsArrangeDirty = true;
        PropagateMeasureInvalidation();

        // The marker gates the *entry* of a cascade. Once started, the subtree is descended
        // unconditionally via the helper - otherwise a non-marker intermediate like ScrollViewer
        // would halt the cascade before it reaches the presenter that needs to re-measure.
        if (this is ISubtreeInvalidationHost)
        {
            CascadeMeasureInvalidationToSubtree();
        }

        // The visual this was called on changed something about itself. An ancestor reached on the way
        // up is only laid out again, and says so itself once that layout has run.
        if (!raisedByDescendant)
        {
            InvalidateVisual();
        }
    }

    private void CascadeMeasureInvalidationToSubtree()
    {
        if (this is not IVisualTreeHost host) return;
        host.VisitChildren(static child =>
        {
            if (child.IsMeasureDirty) return true; // idempotent
            child.IsMeasureDirty = true;
            child.IsArrangeDirty = true;
            child.CascadeMeasureInvalidationToSubtree();
            return true;
        });
    }

    /// <summary>
    /// Invalidates the Arrange pass, causing a re-arrange on next layout.
    /// </summary>
    /// <remarks>
    /// Mirrors <see cref="InvalidateMeasure"/>: even when this node is already dirty, the
    /// upward propagation is re-issued so a parent that cleared its own dirty flag mid-pass
    /// (e.g. a child re-dirtying after the parent's <c>ArrangeCore</c> finished arranging it)
    /// still gets notified. Without this, ScrollIntoView-style re-arrange requests issued
    /// during a parent's Arrange would silently drop. Cascades into
    /// <see cref="ISubtreeInvalidationHost"/> subtrees so private composition re-arranges
    /// instead of short-circuiting on unchanged bounds.
    /// </remarks>
    public virtual void InvalidateArrange()
    {
        bool raisedByDescendant = TakeLayoutInvalidationHandOff();
        MarkArrangeInvalid(raisedByDescendant);
        if (!raisedByDescendant)
        {
            // Arranging this element at unchanged bounds does not reach into its template.
            TemplateLayoutArea?.InvalidateArrange();
        }
    }

    private void MarkArrangeInvalid(bool raisedByDescendant)
    {
        if (!raisedByDescendant)
        {
            _ownLayoutInvalidated = true;

            // An ancestor that already arranged it clears its own flag when it finishes, so the window has to come back.
            if (FindVisualRoot() is Window window && !ReferenceEquals(window, this) && window.IsArrangingContent)
            {
                window.NoteArrangeRequest(this);
            }
        }

        if (IsArrangeDirty)
        {
            PropagateArrangeInvalidation();
            return;
        }
        IsArrangeDirty = true;
        PropagateArrangeInvalidation();

        if (this is ISubtreeInvalidationHost)
        {
            CascadeArrangeInvalidationToSubtree();
        }

        // Arranging again moves things; whether any drawing changed is settled when the arrange runs.
        RequestRepaintAfterLayout();
    }

    // Set by a child right before it passes a layout invalidation up, so this element knows the call
    // is not about itself without having to work that out from how it was reached.
    private bool _layoutInvalidationHandedOff;

    // True when this element asked for its own layout, as opposed to being on the way up from a descendant.
    private bool _ownLayoutInvalidated = true;

    // Set by a child whose bounds changed, so the parent knows its arrange moved something.
    private bool _childBoundsChanged;

    // How far this element moved in the arrange now running, read by the children it arranges.
    private double _arrangeShiftX;
    private double _arrangeShiftY;

    // Same size, moved by the same distance as this element: the child kept its place inside it.
    private bool CarriesAlong(Rect childBefore, Rect childAfter)
    {
        const double EPSILON = 1e-6;
        return (_arrangeShiftX != 0 || _arrangeShiftY != 0) &&
            childBefore.Width == childAfter.Width &&
            childBefore.Height == childAfter.Height &&
            Math.Abs(childAfter.X - childBefore.X - _arrangeShiftX) < EPSILON &&
            Math.Abs(childAfter.Y - childBefore.Y - _arrangeShiftY) < EPSILON;
    }

    private bool TakeLayoutInvalidationHandOff()
    {
        bool handedOff = _layoutInvalidationHandedOff;
        _layoutInvalidationHandedOff = false;
        return handedOff;
    }

    private void PropagateMeasureInvalidation()
    {
        if (Parent is Element parent)
        {
            parent._layoutInvalidationHandedOff = true;
            parent.InvalidateMeasure();

            // An override that does not reach the base never takes the hand-off, and a hand-off left
            // standing would make the parent's next invalidation of its own look like this one.
            parent._layoutInvalidationHandedOff = false;
        }
    }

    private void PropagateArrangeInvalidation()
    {
        if (Parent is Element parent)
        {
            parent._layoutInvalidationHandedOff = true;
            parent.InvalidateArrange();
            parent._layoutInvalidationHandedOff = false;
        }
    }

    /// <summary>Wakes the surface for a layout that has yet to run, claiming no change of its own.</summary>
    internal virtual void RequestRepaintAfterLayout() => Parent?.RequestRepaintAfterLayout();

    /// <summary>Called after <see cref="ArrangeCore"/> ran because this element's layout was invalidated.</summary>
    internal virtual void OnArrangeCompleted()
    {
    }

    /// <summary>
    /// Marks this element and its private layout subtree for arrange without propagating a new
    /// layout request to ancestors. Use only while an ancestor-driven layout pass is already
    /// measuring this element and the current pass will immediately proceed to arrange.
    /// </summary>
    protected void InvalidateArrangeForCurrentLayoutPass()
    {
        IsArrangeDirty = true;
        if (this is ISubtreeInvalidationHost)
        {
            CascadeArrangeInvalidationToSubtree();
        }
    }

    private void CascadeArrangeInvalidationToSubtree()
    {
        if (this is not IVisualTreeHost host) return;
        host.VisitChildren(static child =>
        {
            if (child.IsArrangeDirty) return true;
            child.IsArrangeDirty = true;
            child.CascadeArrangeInvalidationToSubtree();
            return true;
        });
    }

    /// <summary>
    /// Invalidates the element's visuals so the next frame repaints them.
    /// </summary>
    public virtual void InvalidateVisual() =>
        Parent?.InvalidateVisual();

    /// <summary>
    /// Carries a descendant's invalidation up to the surface that draws it. This is a separate path from
    /// <see cref="InvalidateVisual"/> so that an ancestor is never told its own drawing changed.
    /// </summary>
    internal virtual void NotifyDescendantRenderDirty(ref Rendering.Retained.RenderDirtyRequest request)
        => Parent?.NotifyDescendantRenderDirty(ref request);

    /// <summary>Called after an arrange changed <see cref="Bounds"/>.</summary>
    internal virtual void OnBoundsChanged(Rect previousBounds)
    {
    }

    /// <summary>
    /// Called when the parent element changes.
    /// </summary>
    protected virtual void OnParentChanged() { }

    /// <summary>
    /// Called when this element's visual root changes (attach/detach from a Window).
    /// Raised for the entire subtree starting at the element whose Parent changed.
    /// </summary>
    protected virtual void OnVisualRootChanged(Element? oldRoot, Element? newRoot) { }

    /// <summary>
    /// Occurs after this element's visual root changes, with the old and new root; a null new root means
    /// the element left its window. Handlers must not change the tree that is being attached or detached.
    /// </summary>
    public event Action<Element?, Element?>? VisualRootChanged;

    /// <summary>
    /// Called on the element whose <see cref="Parent"/> is being cleared, before the link is severed
    /// (parent chain still intact). Override to release state that depends on the old ancestor chain.
    /// </summary>
    internal virtual void OnDetaching(Element? oldRoot) { }

    /// <summary>
    /// Renders the element to the graphics context; subclasses override <see cref="OnRender"/> instead.
    /// </summary>
    public virtual void Render(IGraphicsContext context)
    {
        OnRender(context);
    }

    /// <summary>
    /// When overridden, performs the actual rendering.
    /// </summary>
    protected virtual void OnRender(IGraphicsContext context) { }

    /// <summary>
    /// Gets the <see cref="Window"/> at the root of this element's visual tree, or null when the tree is not rooted in a window.
    /// </summary>
    public Element? FindVisualRoot()
    {
        if (_visualRootCacheVersion == _contextVersion)
        {
            return _cachedVisualRoot;
        }

        Element? root;
        if (Parent == null)
        {
            root = this is Window ? this : null;
        }
        else
        {
            var current = Parent;
            while (current.Parent != null)
            {
                current = current.Parent;
            }
            root = current is Window ? current : null;
        }

        _cachedVisualRoot = root;
        _visualRootCacheVersion = _contextVersion;
        return root;
    }

    private protected override bool IsKnownOutside(MewObject root)
    {
        if (FindVisualRoot() == null)
        {
            return false;
        }

        // What a popup or an overlay shows for an element belongs to that element.
        for (Element? current = this; current != null; current = current.ContextParent)
        {
            if (ReferenceEquals(current, root))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The popup window hosting this element as a portal subtree, when this element is that subtree's
    /// boundary (the popup chrome overrides this); otherwise <see langword="null"/>. Descendants use it
    /// to resolve the surface that actually owns their input even though their visual root stays the
    /// owner window (portal model).
    /// </summary>
    internal virtual Window? HostedPopupSurface => null;

    /// <summary>
    /// Resolves the window that owns this element's mouse input. For content hosted in a native popup
    /// window (portal model) this is that popup window - the surface input actually flows through - not
    /// the owner window returned by <see cref="FindVisualRoot"/>. Falls back to the visual root.
    /// </summary>
    internal Window? ResolveInputHostWindow()
    {
        for (Element? ancestor = this; ancestor != null; ancestor = ancestor.Parent)
        {
            if (ancestor.HostedPopupSurface is Window host)
            {
                return host;
            }
        }

        return FindVisualRoot() as Window;
    }

    private void NotifyVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        VisualTree.Visit(this, element =>
        {
            element.OnVisualRootChanged(oldRoot, newRoot);
            element.VisualRootChanged?.Invoke(oldRoot, newRoot);
        });
    }

    /// <summary>The last DPI resolved by <see cref="GetDpiCached"/>, or 0 if never resolved.
    /// Reads the raw cache without re-resolving, so subclasses can detect a change on re-attach.</summary>
    private protected uint LastResolvedDpi => _cachedDpi;

    internal uint GetDpiCached()
    {
        if (_dpiCacheVersion == _contextVersion)
        {
            return _cachedDpi;
        }

        uint dpi = 0;
        for (Element? current = this; current != null; current = current.Parent)
        {
            if (current is Window window)
            {
                dpi = window.Dpi;
                break;
            }
        }

        if (dpi == 0)
        {
            dpi = DpiHelper.GetSystemDpi();
        }

        _cachedDpi = dpi;
        _dpiCacheVersion = _contextVersion;
        return dpi;
    }

    internal double GetDpiScaleCached() => GetDpiCached() / 96.0;

    internal void ClearDpiCache() => _dpiCacheVersion = -1;

    internal void ClearDpiCacheDeep() => VisualTree.Visit(this, static element => element.ClearDpiCache());

    private void BumpContextVersionDeep()
    {
        VisualTree.Visit(this, static element =>
        {
            element._contextVersion++;
            // Drop the root reference so a detached subtree does not keep a closed Window alive.
            element._cachedVisualRoot = null;
            element.VisitSurfaceContextChildren(static child =>
            {
                child.BumpContextVersionDeep();
                return true;
            });
        });
    }

    /// <summary>
    /// Determines whether this element is an ancestor of the specified element.
    /// </summary>
    /// <param name="descendant">The potential descendant element.</param>
    /// <returns>True if this element is an ancestor; otherwise, false.</returns>
    public bool IsAncestorOf(Element descendant)
    {
        ArgumentNullException.ThrowIfNull(descendant);

        return descendant.IsDescendantOf(this);
    }

    /// <summary>
    /// Determines whether this element is a descendant of the specified element.
    /// </summary>
    /// <param name="ancestor">The potential ancestor element.</param>
    /// <returns>True if this element is a descendant; otherwise, false.</returns>
    public bool IsDescendantOf(Element ancestor)
    {
        ArgumentNullException.ThrowIfNull(ancestor);

        for (var current = Parent; current != null; current = current.Parent)
        {
            if (current == ancestor)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns a transform from this element's coordinate space to the specified ancestor's coordinate space,
    /// including any transform an element between them applies to its children.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="ancestor"/> is not an ancestor of this element.</exception>
    public GeneralTransform TransformToAncestor(Element ancestor)
    {
        ArgumentNullException.ThrowIfNull(ancestor);

        if (ancestor == this)
        {
            return IdentityGeneralTransform.Instance;
        }

        if (!IsDescendantOf(ancestor))
        {
            throw new InvalidOperationException("The specified element is not an ancestor of this element.");
        }

        return CreateTransform(this, ancestor, ancestor);
    }

    /// <summary>
    /// Returns a transform from this element's coordinate space to the specified descendant's coordinate space.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="descendant"/> is not a descendant of this element.</exception>
    public GeneralTransform TransformToDescendant(Element descendant)
    {
        ArgumentNullException.ThrowIfNull(descendant);

        if (descendant == this)
        {
            return IdentityGeneralTransform.Instance;
        }

        if (!descendant.IsDescendantOf(this))
        {
            throw new InvalidOperationException("The specified element is not a descendant of this element.");
        }

        return descendant.TransformToAncestor(this).Inverse;
    }

    /// <summary>
    /// Returns a transform from this element's coordinate space to the specified visual's coordinate space,
    /// including any transform an element between them applies to its children.
    /// Both elements must be in the same visual tree.
    /// </summary>
    /// <exception cref="InvalidOperationException">The elements are not in the same visual tree.</exception>
    public GeneralTransform TransformToVisual(Element visual)
    {
        ArgumentNullException.ThrowIfNull(visual);

        if (visual == this)
        {
            return IdentityGeneralTransform.Instance;
        }

        var root = FindVisualRoot();
        if (root == null || root != visual.FindVisualRoot())
        {
            throw new InvalidOperationException("The specified element is not in the same visual tree.");
        }

        return CreateTransform(this, visual, FindCommonAncestor(this, visual));
    }

    /// <summary>
    /// Gets the transform this element applies to its children when drawing them, mapping window coordinates
    /// before the transform to window coordinates after it; false when the children are drawn untransformed.
    /// </summary>
    protected virtual bool TryGetChildTransform(out System.Numerics.Matrix3x2 transform)
    {
        transform = System.Numerics.Matrix3x2.Identity;
        return false;
    }

    /// <summary>The child transform as seen by the framework; same answer as <see cref="TryGetChildTransform"/>.</summary>
    internal bool GetChildTransform(out System.Numerics.Matrix3x2 transform) => TryGetChildTransform(out transform);

    private static GeneralTransform CreateTransform(Element source, Element target, Element common)
    {
        // Transforms above the common ancestor apply to both sides alike and cancel out.
        var sourceChain = ComposeChildTransforms(source, common, includeCommon: ReferenceEquals(target, common));
        var targetChain = ComposeChildTransforms(target, common, includeCommon: ReferenceEquals(source, common));
        if (sourceChain == null && targetChain == null)
        {
            double dx = source.Bounds.X - target.Bounds.X;
            double dy = source.Bounds.Y - target.Bounds.Y;
            return new TranslateGeneralTransform(dx, dy);
        }

        var sourceToWindow = MatrixGeneralTransform.Translation(source.Bounds.X, source.Bounds.Y);
        if (sourceChain != null)
        {
            sourceToWindow = sourceToWindow.Then(sourceChain);
        }

        var targetToWindow = MatrixGeneralTransform.Translation(target.Bounds.X, target.Bounds.Y);
        if (targetChain != null)
        {
            targetToWindow = targetToWindow.Then(targetChain);
        }

        return sourceToWindow.Then(targetToWindow.Invert());
    }

    /// <summary>
    /// The child transforms of the ancestors of <paramref name="element"/> up to <paramref name="common"/>, nearest
    /// first, mapping window coordinates before them to window coordinates after them; null when none applies.
    /// </summary>
    internal static MatrixGeneralTransform? ComposeChildTransforms(Element element, Element common, bool includeCommon)
    {
        MatrixGeneralTransform? chain = null;
        for (var current = element; !ReferenceEquals(current, common) && current.Parent != null; current = current.Parent)
        {
            var parent = current.Parent;
            if ((includeCommon || !ReferenceEquals(parent, common)) && parent.TryGetChildTransform(out var matrix))
            {
                var step = MatrixGeneralTransform.FromMatrix(matrix);
                if (chain == null)
                {
                    chain = step;
                }
                else
                {
                    chain = chain.Then(step);
                }
            }
        }

        return chain;
    }

    private static Element FindCommonAncestor(Element first, Element second)
    {
        int firstDepth = Depth(first);
        int secondDepth = Depth(second);
        var firstCursor = first;
        var secondCursor = second;
        for (; firstDepth > secondDepth; firstDepth--)
        {
            firstCursor = firstCursor.Parent!;
        }

        for (; secondDepth > firstDepth; secondDepth--)
        {
            secondCursor = secondCursor.Parent!;
        }

        while (!ReferenceEquals(firstCursor, secondCursor))
        {
            firstCursor = firstCursor.Parent!;
            secondCursor = secondCursor.Parent!;
        }

        return firstCursor;
    }

    private static int Depth(Element element)
    {
        int depth = 0;
        for (var current = element.Parent; current != null; current = current.Parent)
        {
            depth++;
        }

        return depth;
    }

    /// <summary>
    /// Converts a point in this element's coordinate space to the specified element's coordinate space.
    /// </summary>
    /// <exception cref="InvalidOperationException">The elements are not in the same visual tree.</exception>
    public Point TranslatePoint(Point point, Element relativeTo)
        => TransformToVisual(relativeTo).Transform(point);

    /// <summary>
    /// Converts a rectangle in this element's coordinate space to the specified element's coordinate space.
    /// </summary>
    /// <exception cref="InvalidOperationException">The elements are not in the same visual tree.</exception>
    public Rect TranslateRect(Rect rect, Element relativeTo)
        => TransformToVisual(relativeTo).TransformBounds(rect);

    /// <summary>
    /// Allows an element to adjust its final arranged bounds (e.g. alignment, margin, rounding).
    /// </summary>
    protected virtual Rect GetArrangedBounds(Rect finalRect) => finalRect;

    /// <summary>
    /// Resolves an inherited property value by walking the parent chain and caches it.
    /// </summary>
    internal T ResolveInheritedValue<T>(MewProperty<T> property)
    {
        EnsureInheritedEpoch();

        for (var ancestor = ContextParent; ancestor != null; ancestor = ancestor.ContextParent)
        {
            if (ancestor.HasPropertyStore && ancestor.PropertyStore.HasOwnValue(property.Id))
            {
                var value = ancestor.PropertyStore.GetValue(property);
                PropertyStore.SetInherited(property, value);
                return value;
            }
        }

        // Nothing above supplies it; the default is what this reader saw, and a later parent chain is compared with it.
        PropertyStore.MarkInheritedDefault(property.Id);
        return property.GetDefaultForType(PropertyStore.OwnerType);
    }

    /// <summary>
    /// Boxed, non-generic mirror of <see cref="ResolveInheritedValue{T}"/>. Resolves the inherited
    /// value from the parent chain and caches it, so a re-resolve during inherited-change propagation
    /// can read and forward the fresh value without knowing the property's static type.
    /// </summary>
    internal override object? ResolveInheritedValueBoxed(MewProperty property)
    {
        EnsureInheritedEpoch();

        for (var ancestor = ContextParent; ancestor != null; ancestor = ancestor.ContextParent)
        {
            if (ancestor.HasPropertyStore && ancestor.PropertyStore.HasOwnValue(property.Id))
            {
                var value = ancestor.PropertyStore.GetBoxedValue(property);
                PropertyStore.SetInheritedBoxed(property, value);
                return value;
            }
        }

        PropertyStore.MarkInheritedDefault(property.Id);
        return property.GetBoxedDefaultForType(PropertyStore.OwnerType);
    }

    /// <summary>
    /// Re-resolves cached inherited values for this subtree against the current context chain,
    /// invalidating layout/render and notifying observers for values that actually changed.
    /// The lazy epoch flush alone cannot do that: nothing re-reads a property whose change
    /// must wake layout (Measure short-circuits on same constraints) or a binding.
    /// </summary>
    internal void RefreshInheritedSubtree()
    {
        List<int> inheritedIds = new();
        List<int> observedIds = new();
        List<object?> oldValues = new();

        VisualTree.Visit(this, element =>
        {
            Refresh(element);
            element.VisitSurfaceContextChildren(static child =>
            {
                child.RefreshInheritedSubtree();
                return true;
            });
        });

        void Refresh(Element element)
        {
            if (!element.HasPropertyStore)
            {
                return;
            }

            inheritedIds.Clear();
            element.PropertyStore.GetInheritedPropertyIds(inheritedIds);

            // An inherited property nobody has resolved yet has no cached entry, but a binding
            // sourced from it still captured the registered default when it was created; include
            // whatever is observed so those bindings pick the value up on attach.
            observedIds.Clear();
            element.GetObservedPropertyIds(observedIds);
            for (int i = 0; i < observedIds.Count; i++)
            {
                int id = observedIds[i];
                if (!inheritedIds.Contains(id) && MewPropertyRegistry.GetProperty(id) is MewProperty observed && observed.Inherits)
                {
                    inheritedIds.Add(id);
                }
            }

            if (inheritedIds.Count == 0)
            {
                return;
            }

            // Capture all old values first: the first re-resolve flushes the element's
            // whole inherited epoch, which would destroy the remaining old entries.
            oldValues.Clear();
            for (int i = 0; i < inheritedIds.Count; i++)
            {
                var property = MewPropertyRegistry.GetProperty(inheritedIds[i]);
                oldValues.Add(property != null ? element.PropertyStore.GetBoxedValue(property) : null);
            }

            for (int i = 0; i < inheritedIds.Count; i++)
            {
                var property = MewPropertyRegistry.GetProperty(inheritedIds[i]);
                if (property == null)
                {
                    continue;
                }

                object? newValue = element.GetBindingValue(property);
                if (Equals(oldValues[i], newValue))
                {
                    continue;
                }

                if (property.AffectsLayout)
                {
                    element.InvalidateMeasure();
                }
                else if (property.AffectsRender)
                {
                    element.InvalidateVisual();
                }

                if (element is Controls.Control control)
                {
                    control.InvalidateFontCache(property);
                }

                if (element.HasChangeObservers(property.Id))
                {
                    element.NotifyObserversBoxed(property, oldValues[i], newValue);
                }
            }
        }
    }

    /// <summary>Gets the device pixel scale layout rounds to, or 0 when the window does not round layout.</summary>
    internal double LayoutRoundingScale
        => FindVisualRoot() is ILayoutRoundingHost host && host.UseLayoutRounding ? host.DpiScale : 0;

    private Size ApplyLayoutRounding(Size size)
    {
        var root = FindVisualRoot();
        if (root is not ILayoutRoundingHost host || !host.UseLayoutRounding)
        {
            return size;
        }

        return LayoutRounding.RoundSizeToPixels(size, host.DpiScale);
    }

    private Rect ApplyLayoutRounding(Rect rect)
    {
        var root = FindVisualRoot();
        if (root is not ILayoutRoundingHost host || !host.UseLayoutRounding)
        {
            return rect;
        }

        return LayoutRounding.RoundRectToPixels(rect, host.DpiScale);
    }
}
