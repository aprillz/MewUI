using System.Diagnostics;

namespace Aprillz.MewUI.Controls;

public abstract partial class FrameworkElement
{
    // Created by the first style resolution or StyleName assignment; an element no style reaches keeps null.
    private StyleState? _styleState;

    private sealed class StyleState
    {
        public string? StyleName { get; set; }

        public IOwnerStyleSource? StyleSource { get; set; }

        public bool ForceApply { get; set; }

        public bool NameResolved { get; set; }

        // ContextVersion at the time the style cascade was resolved; a mismatch means the ancestor
        // chain changed since and the style must be re-resolved.
        public int ContextVersion { get; set; } = -1;

        public Style? DefaultStyle { get; set; }

        public Style? Style { get; set; }

        // Properties the resolved style chain compares in trigger conditions, observed so a change re-applies the style.
        public int[] ObservedConditionIds { get; set; } = [];

        public Action? ConditionChangedCallback { get; set; }

        public bool ConditionsChanged { get; set; }

        public HashSet<Style>? ApplicationStyleChain { get; set; }

        public VisualStateFlags Flags { get; set; }

        public uint CustomFlags { get; set; }

        public Dictionary<int, ResolvedStyleValue>? AppliedValues { get; set; }

        public Dictionary<int, ResolvedStyleValue>? NextValues { get; set; }

        // What the style gives the elements the template registered by name; kept across template rebuilds.
        public Dictionary<TargetStyleKey, ResolvedStyleValue>? AppliedTargetValues { get; set; }

        public Dictionary<TargetStyleKey, ResolvedStyleValue>? NextTargetValues { get; set; }

        // A change handler of a value being written can ask for the style values again.
        public bool IsApplying { get; set; }

        public bool ReapplyPending { get; set; }

        public bool ReapplySnaps { get; set; }

        // Null unless a setter of the resolved style chain reads a property.
        public BoundSetters? Bound { get; set; }
    }

    private sealed class BoundSetters(Action sourceChangedCallback)
    {
        public Action SourceChangedCallback { get; } = sourceChangedCallback;

        // The setters in effect that read a property, each after the one that supplies what it reads.
        public List<Setter> Winners { get; } = new();

        public int[] ObservedSourceIds { get; set; } = [];

        // A property they read changed since they were resolved.
        public bool SourcesChanged { get; set; }
    }

    private readonly record struct TargetStyleKey(string Name, int PropertyId)
    {
        public override string ToString() => nameof(TargetStyleKey);
    }

    private readonly record struct ResolvedStyleValue(
        MewProperty Property,
        object Value,
        Style DeclaringStyle,
        StateTrigger? Trigger)
    {
        public override string ToString() => nameof(ResolvedStyleValue);
    }

    /// <summary>
    /// Gets or sets the named style key, resolved from the nearest StyleSheet up the tree and
    /// taking priority over StyleSheet type rules and the theme style.
    /// </summary>
    public string? StyleName
    {
        get => _styleState?.StyleName;
        set
        {
            if (_styleState?.StyleName != value)
            {
                var state = _styleState ??= new StyleState();
                state.StyleName = value;
                state.NameResolved = false;

                // Attached: apply now (with transitions). Detached elements resolve on attach or first Measure.
                if (FindVisualRoot() is Window)
                {
                    ResolveAndApplyStyle(animate: true);
                }
            }
        }
    }

    /// <summary>
    /// The control that owns this element and lays its settings for it, and the style it gives it, under the style
    /// the element selects.
    /// </summary>
    internal IOwnerStyleSource? StyleSource
    {
        get => _styleState?.StyleSource;
        set
        {
            if (!ReferenceEquals(_styleState?.StyleSource, value))
            {
                (_styleState ??= new StyleState()).StyleSource = value;
                ResolveAndApplyStyle();
            }
        }
    }

    // Whether the type takes part in style lookup even while no rule or default style targets a type like it.
    internal virtual bool StylesByDefault => false;

    private bool TakesPartInStyleLookup
        => StylesByDefault || StyleSheet.NonControlTypeRulesExist || DefaultStyles.NonControlStylesExist;

    /// <summary>
    /// Ensures the element's style has been resolved at least once.
    /// Call from layout entry points that bypass measure (e.g. Window.PerformLayout).
    /// </summary>
    protected void EnsureStyleResolved()
    {
        var state = _styleState;
        if (state == null)
        {
            if (TakesPartInStyleLookup)
            {
                ResolveAndApplyStyle();
            }
        }
        else if (!state.NameResolved || state.ContextVersion != ContextVersion)
        {
            ResolveAndApplyStyle();
        }
    }

    protected override Size MeasureCore(Size availableSize)
    {
        // Resolved here rather than in MeasureOverride so an element that overrides it without calling the base still restyles.
        EnsureStyleResolved();
        return base.MeasureCore(availableSize);
    }

    /// <summary>Computes the framework state flags every element has: enabled, hot, focused, focus-visible and on-backdrop.</summary>
    private protected VisualStateFlags ComputeElementStateFlags()
    {
        var flags = PopupChrome.IsOnMaterial(this) ? VisualStateFlags.OnBackdrop : VisualStateFlags.None;
        if (!IsEffectivelyEnabled)
        {
            return flags;
        }

        flags |= VisualStateFlags.Enabled;
        // A drag keeps the element that holds the mouse hot wherever the pointer goes, and with it the elements
        // it is part of: a templated slider stays hot while its thumb is dragged off it.
        if (IsMouseOver || IsMouseCaptured || HoldsMouseCaptureWithin())
        {
            flags |= VisualStateFlags.Hot;
        }

        if (IsFocused || IsFocusWithin)
        {
            var window = FindVisualRoot() as Window;
            if (window == null || window.IsActive)
            {
                flags |= VisualStateFlags.Focused;
                if (window == null || window.FocusManager.IsFocusVisible)
                {
                    flags |= VisualStateFlags.FocusVisible;
                }
            }
        }

        return flags;
    }

    // The state bits style triggers match against.
    internal virtual void ComputeStyleStateBits(out VisualStateFlags flags, out uint customFlags)
    {
        flags = ComputeElementStateFlags();
        customFlags = 0;
    }

    // Runs before the style values of a new state are applied.
    internal virtual void OnStyleStateBitsChanging(VisualStateFlags flags, uint customFlags) { }

    // Runs after the style values of a new state were applied.
    internal virtual void OnStyleStateBitsChanged(
        VisualStateFlags oldFlags,
        uint oldCustomFlags,
        VisualStateFlags newFlags,
        uint newCustomFlags)
    { }

    /// <summary>
    /// Queues a visual-state reconciliation that re-applies style values even when the state
    /// flags compare equal, snapping instead of animating. Used when a virtualization-pinned
    /// container re-enters the visible range after a rebind: its cached visual state may be
    /// stale, and animating from the previous item's visuals would cross-fade between items.
    /// </summary>
    internal void ForceStyleSnap()
    {
        var state = _styleState;
        if (state == null)
        {
            return;
        }

        state.ForceApply = true;
        InvalidateVisualState();
    }

    /// <summary>
    /// The style layered under the selected one: the default style of the type with what the owner of the
    /// element lays over it, as far as <paramref name="layers"/> leaves them.
    /// </summary>
    private Style? ResolveDefaultStyle(DefaultStyleLayers layers)
        => _styleState?.StyleSource?.GetDefaultStyle(this, layers)
            ?? (layers == DefaultStyleLayers.None ? null : DefaultStyles.GetStyleForTypeChain(GetType()));

    /// <param name="isOwnerStyle">Whether <paramref name="style"/> is the application's own style for the place the element has in its owner.</param>
    internal void SetStyle(Style? style, bool snap = true, bool isOwnerStyle = false)
    {
        style?.Freeze();
        ValidateStyleTarget(style);

        var defaultStyle = ResolveDefaultStyle(
            style?.OverridesDefaultStyle == true ? DefaultStyleLayers.None
            : isOwnerStyle ? DefaultStyleLayers.WithoutOwnerStyle
            : DefaultStyleLayers.Full);
        defaultStyle?.Freeze();
        ValidateStyleTarget(defaultStyle);

        var state = _styleState ??= new StyleState();
        state.ApplicationStyleChain = BuildStyleIdentitySet(style);
        state.DefaultStyle = defaultStyle;
        state.Style = style;
        state.ContextVersion = ContextVersion;
        ObserveConditionProperties(state, defaultStyle?.ConditionPropertyIds ?? [], style?.ConditionPropertyIds ?? []);
        ObserveSourceProperties(state, defaultStyle?.SourcePropertyIds ?? [], style?.SourcePropertyIds ?? []);
        state.ConditionsChanged = false;

        if (style == null && defaultStyle == null && !StylesByDefault && !state.IsApplying &&
            (state.AppliedValues == null || state.AppliedValues.Count == 0))
        {
            // Nothing styles this element and nothing was applied before: only the resolved context is recorded.
            state.ForceApply = false;
            return;
        }

        // Apply the full style chain (base setters + matching triggers) immediately so
        // layout-affecting properties and current-state visuals are correct before the
        // next Measure/Arrange/Render. ApplyStyleValues also replaces the previous final
        // winner map, so properties absent from the new style are cleared in the same pass.
        ComputeStyleStateBits(out var flags, out uint customFlags);
        state.Flags = flags;
        state.CustomFlags = customFlags;
        OnStyleStateBitsChanging(flags, customFlags);
        ApplyStyleValues(state, snap || state.ForceApply);
        state.ForceApply = false;

        InvalidateVisual();
    }

    private void ObserveConditionProperties(StyleState state, int[] defaultIds, int[] styleIds)
    {
        if (state.ObservedConditionIds.Length > 0 || defaultIds.Length > 0 || styleIds.Length > 0)
        {
            var callback = state.ConditionChangedCallback ??= OnConditionPropertyChanged;
            state.ObservedConditionIds = ObserveProperties(state.ObservedConditionIds, defaultIds, styleIds, callback);
        }
    }

    private void ObserveSourceProperties(StyleState state, int[] defaultIds, int[] styleIds)
    {
        if (defaultIds.Length > 0 || styleIds.Length > 0)
        {
            state.Bound ??= new BoundSetters(OnSourcePropertyChanged);
        }

        var bound = state.Bound;
        if (bound == null)
        {
            return;
        }

        bound.ObservedSourceIds = ObserveProperties(bound.ObservedSourceIds, defaultIds, styleIds, bound.SourceChangedCallback);
        if (bound.ObservedSourceIds.Length == 0)
        {
            state.Bound = null;
        }
    }

    /// <summary>
    /// Moves <paramref name="callback"/> from the properties in <paramref name="observed"/> to those either style names;
    /// returns the ones observed now.
    /// </summary>
    private int[] ObserveProperties(int[] observed, int[] defaultIds, int[] styleIds, Action callback)
    {
        for (int i = 0; i < observed.Length; i++)
        {
            RemovePropertyBindingCallback(observed[i], callback);
        }

        int[] next;
        if (styleIds.Length == 0)
        {
            next = defaultIds;
        }
        else if (defaultIds.Length == 0)
        {
            next = styleIds;
        }
        else
        {
            var merged = new int[defaultIds.Length + styleIds.Length];
            int count = AppendDistinct(merged, 0, defaultIds);
            count = AppendDistinct(merged, count, styleIds);
            Array.Resize(ref merged, count);
            next = merged;
        }

        if (next.Length > 0)
        {
            // Inherited changes reach only an object that has a store.
            _ = PropertyStore;
        }

        for (int i = 0; i < next.Length; i++)
        {
            AddPropertyBindingCallback(next[i], callback);
        }

        return next;
    }

    private static int AppendDistinct(int[] target, int count, int[] ids)
    {
        for (int i = 0; i < ids.Length; i++)
        {
            if (Array.IndexOf(target, ids[i], 0, count) < 0)
            {
                target[count++] = ids[i];
            }
        }

        return count;
    }

    internal int ObservedConditionPropertyCount => _styleState?.ObservedConditionIds.Length ?? 0;

    internal int ObservedSourcePropertyCount => _styleState?.Bound?.ObservedSourceIds.Length ?? 0;

    private void OnConditionPropertyChanged()
    {
        var state = _styleState;
        if (state == null)
        {
            return;
        }

        state.ConditionsChanged = true;
        InvalidateVisualState();
    }

    private void OnSourcePropertyChanged()
    {
        var state = _styleState;
        var bound = state?.Bound;
        if (state == null || bound == null)
        {
            return;
        }

        bound.SourcesChanged = true;
        if (!state.IsApplying && bound.Winners.Count > 0)
        {
            ApplyPendingStyleValues(state);
        }
    }

    private void ValidateStyleTarget(Style? style)
    {
        if (style != null && !style.TargetType.IsAssignableFrom(GetType()))
        {
            throw new InvalidOperationException(
                $"Style targeting '{style.TargetType.FullName}' cannot be applied to " +
                $"control type '{GetType().FullName}'.");
        }
    }

    private static HashSet<Style>? BuildStyleIdentitySet(Style? style)
    {
        if (style == null)
        {
            return null;
        }

        var result = new HashSet<Style>(ReferenceEqualityComparer.Instance);
        for (var current = style; current != null; current = current.BasedOn)
        {
            result.Add(current);
        }

        return result;
    }

    /// <summary>
    /// Resolves the effective Style for this element from:
    /// 1. StyleName (named style from nearest StyleSheet)
    /// 2. StyleSheet type rule (nearest container's type-matched rule)
    /// The selected named or type-rule style is layered over the nearest framework default style.
    /// </summary>
    /// <param name="animate">When true, a runtime style swap applies with the new style's transitions.</param>
    internal void ResolveAndApplyStyle(bool animate = false)
    {
        var state = _styleState;
        if (state == null && !TakesPartInStyleLookup)
        {
            return;
        }

        string? styleName = state?.StyleName;
        StyleSheet? applicationStyleSheet = Application.IsRunning
            ? Application.Current.StyleSheet
            : null;
        // 1. StyleName → walk StyleSheet chain
        // 2. StyleSheet type rule → nearest container type-matched rule, which may name its style rather
        //    than hold it. Either way an unresolved name is the same situation, so it is handled once.
        // An element its owner gives a style, and that names no style, first takes the application's own
        // definition of that style name, ahead of a type rule; the definition then stands in for the owner's style.
        string? ownerStyleName = state?.StyleSource?.GetStyleName(this);
        string? unresolvedName = null;
        var resolved = styleName == null && ownerStyleName != null
            ? StyleScopeResolver.ResolveApplicationDefined(this, ownerStyleName, applicationStyleSheet)
            : null;
        bool isOwnerStyle = resolved != null;
        if (resolved == null)
        {
            resolved = StyleScopeResolver.Resolve(
                this, styleName, applicationStyleSheet, out unresolvedName, out string? resolvedName);
            // An element that names the style its owner gives it wears that style alone, not the owner's style under it as well.
            isOwnerStyle = ownerStyleName != null && resolvedName == ownerStyleName;
        }

        if (styleName != null && resolved == null)
        {
            unresolvedName = styleName;
        }

        if (unresolvedName != null)
        {
            bool isAttached = FindVisualRoot() is Window;
            if (!isAttached || applicationStyleSheet == null)
            {
                // A detached element or a headless tree without an Application does not yet
                // have the complete scope chain. Retry on attach or the next layout pass.
                state ??= _styleState = new StyleState();
                state.NameResolved = false;
                return;
            }

            string scopes = StyleScopeResolver.DescribeScopes(this, includesApplication: true);
            throw new InvalidOperationException(
                $"StyleName '{unresolvedName}' was not found for control type '{GetType().FullName}'. " +
                $"Searched scopes: {scopes}.");
        }

        state ??= _styleState = new StyleState();
        state.NameResolved = true;

        // Transitions only make sense for a runtime swap on an attached, already-styled
        // element; initial attach, theme change, and detached resolution snap.
        bool snap = !animate || (state.Style == null && state.DefaultStyle == null) || FindVisualRoot() is not Window;
        SetStyle(resolved, snap, isOwnerStyle);
    }

    protected sealed override void ResolveVisualState(bool snap)
    {
        var state = _styleState;
        if (state == null)
        {
            return;
        }

        if (state.Style == null && state.DefaultStyle == null && !StylesByDefault)
        {
            state.ForceApply = false;
            state.ConditionsChanged = false;
            return;
        }

        ComputeStyleStateBits(out var newFlags, out uint newCustomFlags);
        var oldFlags = state.Flags;
        uint oldCustomFlags = state.CustomFlags;
        bool changed = newFlags != oldFlags || newCustomFlags != oldCustomFlags;

        if (changed || state.ForceApply || state.ConditionsChanged)
        {
            state.ConditionsChanged = false;
            // ForceApply (virtualization rebind via ForceStyleSnap) always snaps: a recycled
            // container must re-apply even with equal flags and must not animate from the previous
            // item's visuals. Otherwise the caller chooses - the visual-state update snaps for
            // offscreen elements, animates for on-screen.
            bool effectiveSnap = snap || state.ForceApply;
            bool notify = changed || state.ForceApply;
            state.ForceApply = false;
            state.Flags = newFlags;
            state.CustomFlags = newCustomFlags;
            OnStyleStateBitsChanging(newFlags, newCustomFlags);
            ApplyStyleValues(state, effectiveSnap);
            if (notify)
            {
                OnStyleStateBitsChanged(oldFlags, oldCustomFlags, newFlags, newCustomFlags);
            }
        }
    }

    /// <summary>
    /// Resolves the final Style candidate for each property and applies the difference from the
    /// previous map. StateTrigger values are provenance within the Style tier, not a separate
    /// property-system source.
    /// </summary>
    private void ApplyStyleValues(StyleState state, bool snap)
    {
        state.ReapplyPending = true;
        state.ReapplySnaps = snap;
        if (!state.IsApplying)
        {
            ApplyPendingStyleValues(state);
        }
    }

    /// <summary>
    /// Applies the style values that were asked for, or only those that read a property when no more than that changed.
    /// </summary>
    private void ApplyPendingStyleValues(StyleState state)
    {
        // A change handler of a value written here can ask again. The maps are being walked then, so it only leaves a mark.
        state.IsApplying = true;
        try
        {
            const int MAX_MERGED_PASSES = 4;
            int pass = 0;
            bool snap = false;
            do
            {
                if (state.ReapplyPending)
                {
                    state.ReapplyPending = false;
                    snap = state.ReapplySnaps;
                    ApplyStyleValuesCore(state, snap);
                }
                else if (state.Bound is BoundSetters bound)
                {
                    WriteBoundStyleValues(state, bound, snap);
                }
            }
            while (HasPendingStyleValues(state) && ++pass < MAX_MERGED_PASSES);

            if (HasPendingStyleValues(state))
            {
                Debug.WriteLine(
                    $"MewUI: the style of {GetType().Name} did not settle after {MAX_MERGED_PASSES} passes; a change handler keeps restyling the element, or setters of its styles read each other.");
            }
        }
        finally
        {
            state.IsApplying = false;
            state.ReapplyPending = false;
            if (state.Bound is BoundSetters bound)
            {
                bound.SourcesChanged = false;
            }
        }
    }

    private static bool HasPendingStyleValues(StyleState state)
        => state.ReapplyPending || state.Bound is { SourcesChanged: true };

    private void ApplyStyleValuesCore(StyleState state, bool snap)
    {
        var next = state.NextValues ??= new();
        next.Clear();
        var nextTargets = state.NextTargetValues;
        nextTargets?.Clear();
        var bound = state.Bound;
        bound?.Winners.Clear();
        var collector = new ResolvedValueCollector
        {
            Flags = state.Flags,
            CustomFlags = state.CustomFlags,
            Target = this,
            Theme = Theme,
            Result = next,
            TargetResult = nextTargets,
            Bound = bound?.Winners,
        };
        StyleDeclarationOrder.Visit(state.DefaultStyle, state.Style, state.ApplicationStyleChain, ref collector);
        nextTargets = collector.TargetResult;

        var applied = state.AppliedValues;
        if (applied != null)
        {
            foreach (var pair in applied)
            {
                if (!next.ContainsKey(pair.Key))
                {
                    ApplyStyleCandidate(state, pair.Value.Property, value: null, hasValue: false, trigger: null, snap);
                }
            }
        }

        foreach (var pair in next)
        {
            if (!ReferenceEquals(pair.Value.Value, SetterSources.Unresolved))
            {
                ApplyStyleCandidate(state, pair.Value.Property, pair.Value.Value, hasValue: true, pair.Value.Trigger, snap);
            }
        }

        (state.AppliedValues, state.NextValues) = (next, applied);
        ApplyTargetStyleValues(state, nextTargets, snap);

        if (bound != null)
        {
            if (!SetterSources.Order(bound.Winners))
            {
                Debug.WriteLine(
                    $"MewUI: setters of the default style and the application style of {GetType().Name} read each other in a circle.");
            }

            WriteBoundStyleValues(state, bound, snap);
        }
    }

    /// <summary>
    /// Resolves the setters in effect that read a property and writes the values that differ from the ones they gave last.
    /// </summary>
    private void WriteBoundStyleValues(StyleState state, BoundSetters bound, bool snap)
    {
        bound.SourcesChanged = false;
        for (int i = 0; i < bound.Winners.Count; i++)
        {
            var setter = bound.Winners[i];
            if (setter.TargetName == null)
            {
                WriteBoundValue(state.AppliedValues!, state, setter, snap);
            }
            else
            {
                WriteBoundTargetValue(state.AppliedTargetValues!, setter, setter.TargetName, snap);
            }
        }
    }

    private void WriteBoundValue(Dictionary<int, ResolvedStyleValue> values, StyleState state, Setter setter, bool snap)
    {
        // With a transition of its own the property heads for where the source ends, or every step would start it over.
        var applied = values[setter.Property.Id];
        bool animates = FindAppliedTransition(state, setter.Property.Id, applied.Trigger) != null;
        object value = setter.ResolveValue(Theme, this, settled: animates);
        if (!Equals(value, applied.Value))
        {
            ApplyStyleCandidate(state, setter.Property, value, hasValue: true, applied.Trigger, snap);
            values[setter.Property.Id] = applied with { Value = value };
        }
    }

    private void WriteBoundTargetValue(
        Dictionary<TargetStyleKey, ResolvedStyleValue> values,
        Setter setter,
        string targetName,
        bool snap)
    {
        var key = new TargetStyleKey(targetName, setter.Property.Id);
        var applied = values[key];
        bool animates = FindStyleTarget(targetName) is FrameworkElement target &&
            target.FindStyleTransition(setter.Property.Id) != null;
        object value = setter.ResolveValue(Theme, this, settled: animates);
        if (!Equals(value, applied.Value))
        {
            WriteTargetStyleValue(targetName, setter.Property, value, hasValue: true, snap);
            values[key] = applied with { Value = value };
        }
    }

    /// <summary>The element the applied template registered under <paramref name="name"/>; null when there is none.</summary>
    internal virtual Element? FindStyleTarget(string name) => null;

    private void ApplyTargetStyleValues(
        StyleState state,
        Dictionary<TargetStyleKey, ResolvedStyleValue>? next,
        bool snap)
    {
        var applied = state.AppliedTargetValues;
        if (applied != null)
        {
            foreach (var pair in applied)
            {
                if (next == null || !next.ContainsKey(pair.Key))
                {
                    WriteTargetStyleValue(pair.Key.Name, pair.Value.Property, value: null, hasValue: false, snap);
                }
            }
        }

        if (next != null)
        {
            foreach (var pair in next)
            {
                if (!ReferenceEquals(pair.Value.Value, SetterSources.Unresolved))
                {
                    WriteTargetStyleValue(pair.Key.Name, pair.Value.Property, pair.Value.Value, hasValue: true, snap);
                }
            }
        }

        (state.AppliedTargetValues, state.NextTargetValues) = (next, applied);
    }

    /// <summary>
    /// Writes what the style holds for named template elements to a template tree that was just built.
    /// </summary>
    private protected void ApplyTargetStyleValuesToNewTemplate()
    {
        var state = _styleState;
        var applied = state?.AppliedTargetValues;
        if (state == null || applied == null)
        {
            return;
        }

        bool wasApplying = state.IsApplying;
        state.IsApplying = true;
        try
        {
            foreach (var pair in applied)
            {
                if (!ReferenceEquals(pair.Value.Value, SetterSources.Unresolved))
                {
                    WriteTargetStyleValue(pair.Key.Name, pair.Value.Property, pair.Value.Value, hasValue: true, snap: true);
                }
            }
        }
        finally
        {
            state.IsApplying = wasApplying;
        }

        if (!wasApplying && HasPendingStyleValues(state))
        {
            ApplyPendingStyleValues(state);
        }
    }

    private void WriteTargetStyleValue(string name, MewProperty property, object? value, bool hasValue, bool snap)
    {
        // A name the template does not register is skipped, so a replaced template leaves the style usable.
        var target = FindStyleTarget(name);
        if (target == null)
        {
            return;
        }

        if (!property.Inherits && !property.OwnerType.IsAssignableFrom(target.GetType()))
        {
            throw new InvalidOperationException(
                $"A setter of the {GetType().Name} style targets '{name}' with property " +
                $"'{property.OwnerType.FullName}.{property.Name}', which a {target.GetType().Name} does not have.");
        }

        var store = target.PropertyStore;
        object? from = store.GetCurrentVisualValue(property.Id) ?? target.GetBindingValue(property);
        var mutation = hasValue
            ? store.SetValue(property, value, ValueSource.TemplateTrigger)
            : store.ClearSource(property.Id, ValueSource.TemplateTrigger);

        if (!snap && mutation.IsEffectiveChange && from != null && mutation.NewValue != null &&
            target is FrameworkElement styled &&
            styled.FindStyleTransition(property.Id) is Transition transition)
        {
            styled.StartTransition(property, from, mutation.NewValue, transition);
        }
    }

    /// <summary>The names the style's setters target that the applied template does not register.</summary>
    internal IReadOnlyList<string> GetUnresolvedStyleTargetNames()
    {
        var applied = _styleState?.AppliedTargetValues;
        if (applied == null || applied.Count == 0)
        {
            return [];
        }

        List<string>? names = null;
        foreach (var key in applied.Keys)
        {
            if (FindStyleTarget(key.Name) == null && (names == null || !names.Contains(key.Name)))
            {
                (names ??= new()).Add(key.Name);
            }
        }

        return names ?? (IReadOnlyList<string>)[];
    }

    internal StyleCascadeTrace GetStyleCascadeTrace(MewProperty property)
    {
        ArgumentNullException.ThrowIfNull(property);

        var state = _styleState;
        var flags = state?.Flags ?? VisualStateFlags.None;
        uint customFlags = state?.CustomFlags ?? 0;
        var entries = new List<StyleCascadeEntryTrace>();
        var collector = new CascadeTraceCollector
        {
            Property = property,
            Flags = flags,
            CustomFlags = customFlags,
            Target = this,
            Theme = Theme,
            Entries = entries,
            HasApplicationStyle = state?.Style != null,
            FinalEntryIndex = -1,
        };
        StyleDeclarationOrder.Visit(state?.DefaultStyle, state?.Style, state?.ApplicationStyleChain, ref collector);
        int finalEntryIndex = collector.FinalEntryIndex;

        ResolvedStyleValue applied = default;
        bool hasStyleCandidate = state?.AppliedValues?.TryGetValue(property.Id, out applied) == true;
        object? styleValue = hasStyleCandidate ? applied.Value : null;

        if (finalEntryIndex >= 0)
        {
            var finalEntry = entries[finalEntryIndex];
            entries[finalEntryIndex] = finalEntry with
            {
                IsFinal = true,
                IsWinner = hasStyleCandidate && !finalEntry.IsUnset,
            };
        }

        var valueTrace = GetPropertyValueTrace(property);
        return new StyleCascadeTrace(
            property,
            entries.ToArray(),
            hasStyleCandidate,
            styleValue,
            valueTrace.EffectiveSource,
            valueTrace.IsAnimated);
    }

    private struct CascadeTraceCollector : IStyleDeclarationVisitor
    {
        public MewProperty Property;
        public VisualStateFlags Flags;
        public uint CustomFlags;
        public MewObject Target;
        public Theme Theme;
        public List<StyleCascadeEntryTrace> Entries;
        public bool HasApplicationStyle;
        public int FinalEntryIndex;

        public void Visit(Style style, StateTrigger? trigger, bool reachedFromDefaultStyle)
        {
            CollectStyleCascadeSetters(
                style,
                trigger,
                reachedFromDefaultStyle ? StyleCascadeLayer.FrameworkDefault : StyleCascadeLayer.Application,
                isNewlyInherited: reachedFromDefaultStyle && HasApplicationStyle,
                trigger == null ? style.Setters : trigger.Setters,
                Property,
                isActive: trigger == null || trigger.Matches(Flags, CustomFlags, Target),
                Target,
                Theme,
                Entries,
                ref FinalEntryIndex);
        }
    }

    private static void CollectStyleCascadeSetters(
        Style style,
        StateTrigger? trigger,
        StyleCascadeLayer layer,
        bool isNewlyInherited,
        IReadOnlyList<SetterBase> setters,
        MewProperty property,
        bool isActive,
        MewObject target,
        Theme theme,
        List<StyleCascadeEntryTrace> entries,
        ref int finalEntryIndex)
    {
        for (int i = 0; i < setters.Count; i++)
        {
            var setter = setters[i];
            if (!ReferenceEquals(setter.Property, property) || setter is Setter { TargetName: not null })
            {
                continue;
            }

            bool isUnset = setter is UnsetSetter;
            bool hasResolvedValue = setter is Setter valueSetter &&
                (isActive || (valueSetter.ThemeResolver == null && valueSetter.SourceProperty == null));
            object? resolvedValue = hasResolvedValue
                ? ((Setter)setter).ResolveValue(theme, target)
                : null;
            int entryIndex = entries.Count;
            entries.Add(new StyleCascadeEntryTrace(
                style,
                trigger,
                layer,
                isNewlyInherited,
                isActive,
                isUnset,
                hasResolvedValue,
                resolvedValue,
                setter.SourceProperty,
                IsFinal: false,
                IsWinner: false));

            if (!isActive)
            {
                continue;
            }

            finalEntryIndex = entryIndex;
        }
    }

    private struct ResolvedValueCollector : IStyleDeclarationVisitor
    {
        public VisualStateFlags Flags;
        public uint CustomFlags;
        public MewObject Target;
        public Theme Theme;
        public Dictionary<int, ResolvedStyleValue> Result;
        public Dictionary<TargetStyleKey, ResolvedStyleValue>? TargetResult;
        public List<Setter>? Bound;

        public void Visit(Style style, StateTrigger? trigger, bool reachedFromDefaultStyle)
        {
            if (trigger != null && !trigger.Matches(Flags, CustomFlags, Target))
            {
                return;
            }

            var setters = trigger == null ? style.Setters : trigger.Setters;
            for (int i = 0; i < setters.Count; i++)
            {
                if (setters[i] is Setter setter)
                {
                    if (Bound != null)
                    {
                        SetterSources.Declare(Bound, setter);
                    }

                    object value = setter.SourceProperty == null
                        ? setter.ResolveValue(Theme, Target)
                        : SetterSources.Unresolved;
                    var resolved = new ResolvedStyleValue(setter.Property, value, style, trigger);
                    if (setter.TargetName == null)
                    {
                        Result[setter.Property.Id] = resolved;
                    }
                    else
                    {
                        (TargetResult ??= new())[new(setter.TargetName, setter.Property.Id)] = resolved;
                    }
                }
                else if (setters[i] is UnsetSetter unset)
                {
                    Result.Remove(unset.Property.Id);
                    if (Bound != null)
                    {
                        SetterSources.Remove(Bound, targetName: null, unset.Property);
                    }
                }
            }
        }
    }

    private void ApplyStyleCandidate(
        StyleState state,
        MewProperty property,
        object? value,
        bool hasValue,
        StateTrigger? trigger,
        bool snap)
    {
        object? from = PropertyStore.GetCurrentVisualValue(property.Id)
            ?? GetBindingValue(property);
        var mutation = hasValue
            ? PropertyStore.SetValue(property, value, ValueSource.Style)
            : PropertyStore.ClearSource(property.Id, ValueSource.Style);

        if (!snap && mutation.IsEffectiveChange && from != null && mutation.NewValue != null &&
            FindAppliedTransition(state, property.Id, trigger) is Transition transition)
        {
            StartTransition(property, from, mutation.NewValue, transition);
        }
    }

    private static Transition? FindAppliedTransition(StyleState state, int propertyId, StateTrigger? trigger)
        => trigger?.FindTransition(propertyId)
            ?? state.Style?.FindTransition(propertyId)
            ?? state.DefaultStyle?.FindTransition(propertyId);

    internal Transition? FindStyleTransition(int propertyId)
        => _styleState?.Style?.FindTransition(propertyId)
            ?? _styleState?.DefaultStyle?.FindTransition(propertyId);

    // The scope a type rule is looked up in changed, so the next measure resolves the style again.
    private void InvalidateResolvedStyle()
    {
        var state = _styleState;
        if (state != null)
        {
            state.ContextVersion = -1;
        }
    }

    // Detached from the visual tree: the resolved style references are released, the applied values stay.
    private void ReleaseResolvedStyle()
    {
        var state = _styleState;
        if (state == null)
        {
            return;
        }

        state.DefaultStyle = null;
        state.Style = null;
        state.ApplicationStyleChain = null;
        ObserveConditionProperties(state, [], []);
        ObserveSourceProperties(state, [], []);
    }
}
