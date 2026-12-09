namespace Aprillz.MewUI.Controls;

public abstract partial class FrameworkElement
{
    // Created by the first style resolution or StyleName assignment; an element no style reaches keeps null.
    private StyleState? _styleState;

    private sealed class StyleState
    {
        public string? StyleName { get; set; }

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
        if (IsMouseOver || IsMouseCaptured)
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

    internal void SetStyle(Style? style, bool snap = true)
    {
        style?.Freeze();
        ValidateStyleTarget(style);

        var defaultStyle = style?.OverridesDefaultStyle == true
            ? null
            : DefaultStyles.GetStyleForTypeChain(GetType());
        defaultStyle?.Freeze();
        ValidateStyleTarget(defaultStyle);

        var state = _styleState ??= new StyleState();
        state.ApplicationStyleChain = BuildStyleIdentitySet(style);
        state.DefaultStyle = defaultStyle;
        state.Style = style;
        state.ContextVersion = ContextVersion;
        ObserveConditionProperties(state, defaultStyle?.ConditionPropertyIds ?? [], style?.ConditionPropertyIds ?? []);
        state.ConditionsChanged = false;

        if (style == null && defaultStyle == null && !StylesByDefault &&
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
        var observed = state.ObservedConditionIds;
        if (observed.Length == 0 && defaultIds.Length == 0 && styleIds.Length == 0)
        {
            return;
        }

        var callback = state.ConditionChangedCallback ??= OnConditionPropertyChanged;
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
            next = defaultIds.Union(styleIds).ToArray();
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

        state.ObservedConditionIds = next;
    }

    internal int ObservedConditionPropertyCount => _styleState?.ObservedConditionIds.Length ?? 0;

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
        var resolved = StyleScopeResolver.Resolve(
            this, styleName, applicationStyleSheet, out string? unresolvedName);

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
        SetStyle(resolved, snap);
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
        var next = state.NextValues ??= new();
        next.Clear();
        var nextTargets = state.NextTargetValues;
        nextTargets?.Clear();
        CollectResolvedValues(
            state.DefaultStyle,
            state.Flags,
            state.CustomFlags,
            this,
            Theme,
            next,
            ref nextTargets,
            state.ApplicationStyleChain);
        CollectResolvedValues(
            state.Style, state.Flags, state.CustomFlags, this, Theme, next, ref nextTargets, skippedStyles: null);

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
            ApplyStyleCandidate(state, pair.Value.Property, pair.Value.Value, hasValue: true, pair.Value.Trigger, snap);
        }

        (state.AppliedValues, state.NextValues) = (next, applied);
        ApplyTargetStyleValues(state, nextTargets, snap);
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
                WriteTargetStyleValue(pair.Key.Name, pair.Value.Property, pair.Value.Value, hasValue: true, snap);
            }
        }

        (state.AppliedTargetValues, state.NextTargetValues) = (next, applied);
    }

    /// <summary>
    /// Writes what the style holds for named template elements to a template tree that was just built.
    /// </summary>
    private protected void ApplyTargetStyleValuesToNewTemplate()
    {
        var applied = _styleState?.AppliedTargetValues;
        if (applied == null)
        {
            return;
        }

        foreach (var pair in applied)
        {
            WriteTargetStyleValue(pair.Key.Name, pair.Value.Property, pair.Value.Value, hasValue: true, snap: true);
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
            styled.Animator.AnimateFromTo(property, from, mutation.NewValue, transition);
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
        int finalEntryIndex = -1;
        CollectStyleCascadeTrace(
            state?.DefaultStyle,
            StyleCascadeLayer.FrameworkDefault,
            isNewlyInherited: state?.Style != null,
            state?.ApplicationStyleChain,
            property,
            flags,
            customFlags,
            this,
            Theme,
            entries,
            ref finalEntryIndex);
        CollectStyleCascadeTrace(
            state?.Style,
            StyleCascadeLayer.Application,
            isNewlyInherited: false,
            skippedStyles: null,
            property,
            flags,
            customFlags,
            this,
            Theme,
            entries,
            ref finalEntryIndex);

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

    private static void CollectStyleCascadeTrace(
        Style? style,
        StyleCascadeLayer layer,
        bool isNewlyInherited,
        HashSet<Style>? skippedStyles,
        MewProperty property,
        VisualStateFlags flags,
        uint customFlags,
        MewObject target,
        Theme theme,
        List<StyleCascadeEntryTrace> entries,
        ref int finalEntryIndex)
    {
        if (style == null || skippedStyles?.Contains(style) == true)
        {
            return;
        }

        CollectStyleCascadeTrace(
            style.BasedOn,
            layer,
            isNewlyInherited,
            skippedStyles,
            property,
            flags,
            customFlags,
            target,
            theme,
            entries,
            ref finalEntryIndex);

        CollectStyleCascadeSetters(
            style,
            trigger: null,
            layer,
            isNewlyInherited,
            style.Setters,
            property,
            isActive: true,
            theme,
            entries,
            ref finalEntryIndex);

        for (int i = 0; i < style.Triggers.Count; i++)
        {
            var trigger = style.Triggers[i];
            CollectStyleCascadeSetters(
                style,
                trigger,
                layer,
                isNewlyInherited,
                trigger.Setters,
                property,
                trigger.Matches(flags, customFlags, target),
                theme,
                entries,
                ref finalEntryIndex);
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
                (isActive || valueSetter.ThemeResolver == null);
            object? resolvedValue = hasResolvedValue
                ? ((Setter)setter).ResolveValue(theme)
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
                IsFinal: false,
                IsWinner: false));

            if (!isActive)
            {
                continue;
            }

            finalEntryIndex = entryIndex;
        }
    }

    private static void CollectResolvedValues(
        Style? style,
        VisualStateFlags flags,
        uint customFlags,
        MewObject target,
        Theme theme,
        Dictionary<int, ResolvedStyleValue> result,
        ref Dictionary<TargetStyleKey, ResolvedStyleValue>? targetResult,
        HashSet<Style>? skippedStyles)
    {
        if (style == null || skippedStyles?.Contains(style) == true) return;

        // BasedOn first (lower priority - will be overwritten by derived)
        CollectResolvedValues(style.BasedOn, flags, customFlags, target, theme, result, ref targetResult, skippedStyles);

        // Base setters
        for (int i = 0; i < style.Setters.Count; i++)
        {
            if (style.Setters[i] is Setter setter)
            {
                var resolved = new ResolvedStyleValue(setter.Property, setter.ResolveValue(theme), style, Trigger: null);
                if (setter.TargetName == null)
                {
                    result[setter.Property.Id] = resolved;
                }
                else
                {
                    (targetResult ??= new())[new(setter.TargetName, setter.Property.Id)] = resolved;
                }
            }
            else if (style.Setters[i] is UnsetSetter unset)
                result.Remove(unset.Property.Id);
        }

        // Matching triggers (override base setters)
        for (int i = 0; i < style.Triggers.Count; i++)
        {
            var trigger = style.Triggers[i];
            if (trigger.Matches(flags, customFlags, target))
            {
                for (int j = 0; j < trigger.Setters.Count; j++)
                {
                    if (trigger.Setters[j] is Setter setter)
                    {
                        var resolved = new ResolvedStyleValue(setter.Property, setter.ResolveValue(theme), style, trigger);
                        if (setter.TargetName == null)
                        {
                            result[setter.Property.Id] = resolved;
                        }
                        else
                        {
                            (targetResult ??= new())[new(setter.TargetName, setter.Property.Id)] = resolved;
                        }
                    }
                    else if (trigger.Setters[j] is UnsetSetter unset)
                        result.Remove(unset.Property.Id);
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
            (trigger?.FindTransition(property.Id)
                ?? state.Style?.FindTransition(property.Id)
                ?? state.DefaultStyle?.FindTransition(property.Id)) is Transition transition)
        {
            Animator.AnimateFromTo(property, from, mutation.NewValue, transition);
        }
    }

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
    }
}
