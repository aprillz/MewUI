using System.Runtime.CompilerServices;

namespace Aprillz.MewUI;

/// <summary>
/// Source of a property value, ordered by priority (higher = wins).
/// </summary>
internal enum ValueSource : byte
{
    Default = 0,
    Inherited = 1,
    Style = 2,
    Binding = 3,

    // Written by the style of the control whose template registered the element under a name.
    TemplateTrigger = 4,
    ElementTrigger = 5,
    Local = 6,
}

internal readonly record struct ValueMutationResult(
    object? OldValue,
    object? NewValue,
    ValueSource OldSource,
    ValueSource NewSource)
{
    public bool IsEffectiveChange => !Equals(OldValue, NewValue);
}

/// <summary>Keeps repeated typed writes in one private cell and boxes a snapshot only for untyped readers.</summary>
internal struct PropertyValueStorage
{
    private object? _storage;

    internal object? Boxed
    {
        readonly get => _storage is Cell cell ? cell.Box() : _storage;
        set => _storage = value;
    }

    internal readonly AnimatedEntry? Animation => _storage as AnimatedEntry;

    internal readonly T Read<T>() => _storage is Cell<T> cell ? cell.Value : (T)_storage!;

    internal readonly bool Matches<T>(T value)
        => _storage is Cell<T> cell ? EqualityComparer<T>.Default.Equals(cell.Value, value)
            : _storage is T previous && EqualityComparer<T>.Default.Equals(previous, value);

    internal void Write<T>(T value)
    {
        if (!typeof(T).IsValueType)
            _storage = value;
        else if (_storage is Cell<T> cell)
            cell.Value = value;
        else
            _storage = new Cell<T>(value);
    }

    internal void WriteCoerced<T>(T value, in PropertyValueStorage raw)
    {
        // A nested write during coercion sees the tentative raw cell as its effective value.
        if (ReferenceEquals(_storage, raw._storage))
            _storage = null;
        Write(value);
    }

    private abstract class Cell
    {
        internal abstract object? Box();
    }

    private sealed class Cell<T>(T value) : Cell
    {
        internal T Value = value;
        internal override object? Box() => Value;
    }
}

/// <summary>
/// Wrapper allocated only when a property is being animated.
/// Preserves the base value so it can be restored when the animation completes.
/// </summary>
internal sealed class AnimatedEntry
{
    public required object BaseValue;
    public object? BaseRawValue;
    internal PropertyValueStorage Overlay;
    public required object AnimatedValue
    {
        get => Overlay.Boxed!;
        set => Overlay.Boxed = value;
    }
    public ValueSource BaseSource;
}

/// <summary>
/// Per-instance storage for <see cref="MewProperty{T}"/> values.
/// Every source (Local, ElementTrigger, Binding, Style, Inherited) is preserved simultaneously, so clearing a
/// higher-priority source reveals the preserved lower one without the caller re-deriving it.
/// The common single-source case stays inline: <c>RawValue</c>/<c>Value</c>/<c>Source</c> hold the
/// selected raw candidate, effective base, and source. A <see cref="SlotSet"/> is allocated only
/// when two or more sources coexist.
/// Animation is handled via an <see cref="AnimatedEntry"/> wrapper (allocated only when animating).
/// </summary>
internal sealed class PropertyValueStore
{
    private const int SPARSE_CAPACITY = 8;
    private const int MAX_JUSTIFIED_DENSE_ID = 256;

    // Small ints and the two most common doubles (Opacity/scale endpoints) are cached to avoid
    // a fresh box on every SetLocal/SetInherited call in the hot property path.
    private const int CACHED_INT_MIN = -1;
    private const int CACHED_INT_MAX = 8;

    private static readonly object _boxedTrue = true;
    private static readonly object _boxedFalse = false;

    private static readonly object[] _boxedInts = CreateBoxedInts();
    private static readonly object _boxedDoubleZero = 0.0;
    private static readonly object _boxedDoubleOne = 1.0;

    private static object[] CreateBoxedInts()
    {
        var boxedInts = new object[CACHED_INT_MAX - CACHED_INT_MIN + 1];
        for (int value = CACHED_INT_MIN; value <= CACHED_INT_MAX; value++)
            boxedInts[value - CACHED_INT_MIN] = value;
        return boxedInts;
    }

    private readonly WeakReference<IPropertyOwner> _ownerRef;
    private readonly Type _ownerType;
    private Entry[]? _entries;
    private SparseEntry[]? _sparseEntries;
    private int _sparseCount;
    // Inherited properties read while nothing above supplied them. They hold no slot, yet their reader saw the
    // default, so a new parent chain has to be compared against it like any cached inherited value.
    private List<int>? _inheritedDefaults;

    internal Type OwnerType => _ownerType;

    internal Action<int>? StopAnimationCallback;
    internal Action? StopAllAnimationsCallback;

    // Owner hook for element transitions: an external write to a property with a registered
    // transition is diverted to the animator, which owns the base-write itself. Returns true
    // when the write was taken over. Null (the overwhelmingly common case) costs one check.
    internal Func<MewProperty, object, ValueSource, bool>? AnimateSetCallback;

    public PropertyValueStore(IPropertyOwner owner)
    {
        _ownerRef = new WeakReference<IPropertyOwner>(owner);
        _ownerType = owner.GetType();
    }

    /// <summary>
    /// Gets the current effective value of a property.
    /// Resolution: Animated over the highest set source (Local > ElementTrigger > TemplateTrigger > Binding > Style > Inherited > Default).
    /// </summary>
    public T GetValue<T>(MewProperty<T> property)
    {
        var entry = GetEntry(property.Id);

        if (entry.Effective.Animation is AnimatedEntry animated)
            return animated.Overlay.Read<T>();

        if (entry.Source == ValueSource.Default)
            return property.GetDefaultForType(_ownerType);

        return entry.Read<T>();
    }

    /// <summary>
    /// Gets the current value as <see cref="object"/>. Used by non-generic resolution paths.
    /// </summary>
    public object GetBoxedValue(MewProperty property)
    {
        var entry = GetEntry(property.Id);

        if (entry.Effective.Animation is AnimatedEntry animated)
            return animated.AnimatedValue;

        if (entry.Source == ValueSource.Default)
            return property.GetBoxedDefaultForType(_ownerType);

        return entry.Value!;
    }

    /// <summary>
    /// Sets the local (user-defined) value. Highest priority in resolution.
    /// </summary>
    public void SetLocal(MewProperty<bool> property, bool value)
    {
        // Effective Local already equals value: a no-op regardless of any shadowed lower slots
        // (they are unaffected). entry.Value is not a bool while animating, so that path is not
        // short-circuited here.
        var entry = GetEntry(property.Id);
        if (entry.Source == ValueSource.Local && entry.RawValue is bool existing && existing == value)
            return;

        object boxed = Box(value);
        if (AnimateSetCallback?.Invoke(property, boxed, ValueSource.Local) == true)
            return;

        SetValue(property, boxed, ValueSource.Local);
    }

    /// <summary>
    /// Sets the local (user-defined) value. Highest priority in resolution.
    /// </summary>
    public void SetLocal<T>(MewProperty<T> property, T value)
    {
        // Fast path: skip boxing when the effective Local value already equals value. Shadowed
        // lower slots are unaffected, so this holds whether or not a shadow exists.
        var entry = GetEntry(property.Id);
        if (entry.Source == ValueSource.Local &&
            entry.RawMatches(value))
            return;

        if (TryUpdateTyped(property, value, ValueSource.Local, in entry))
            return;

        object? boxed = BoxCached(value);
        if (boxed != null && AnimateSetCallback?.Invoke(property, boxed, ValueSource.Local) == true)
            return;

        SetValue(property, boxed, ValueSource.Local);
    }

    /// <summary>
    /// Sets a style base setter value.
    /// </summary>
    public void SetStyle(MewProperty property, object value)
    {
        SetValue(property, value, ValueSource.Style);
    }

    /// <summary>
    /// Sets an element-trigger value. Overrides binding and style values.
    /// </summary>
    internal void SetElementTrigger(MewProperty property, object value)
    {
        SetValue(property, value, ValueSource.ElementTrigger);
    }

    /// <summary>
    /// Sets a value supplied by a binding. The slot remains below element triggers and above style.
    /// </summary>
    internal void SetBinding<T>(MewProperty<T> property, T value)
    {
        if (TryUpdateTyped(property, value, ValueSource.Binding, GetEntry(property.Id)))
            return;

        object? boxed = BoxCached(value);
        if (boxed != null && AnimateSetCallback?.Invoke(property, boxed, ValueSource.Binding) == true)
            return;

        SetValue(property, boxed, ValueSource.Binding);
    }

    private bool TryUpdateTyped<T>(MewProperty<T> property, T value, ValueSource source, in Entry current)
    {
        // Source changes and active overlays still go through the full precedence and transition path.
        if (default(T) is null || current.Source != source || current.Effective.Animation != null ||
            AnimateSetCallback != null || !_ownerRef.TryGetTarget(out var owner) || owner is not Controls.MewObject target)
            return false;

        if (source == ValueSource.Binding && current.Shadow == null && current.RawMatches(value))
            return true;

        T previous = current.Read<T>();
        property.Validate?.Invoke(target, value);
        ref var entry = ref EnsureEntry(property.Id);
        if (entry.Source != source || entry.Effective.Animation != null)
        {
            SetValueCore(property, value, source, validateCandidate: false);
            return true;
        }

        var previousStorage = entry.Effective;
        if (typeof(T) == typeof(int) && property.Coerce == null && entry.Shadow == null)
        {
            entry.StoreInteger(Unsafe.As<T, int>(ref value));
        }
        else
        {
            entry.Raw.Write(value);
            entry.Shadow?.SetStorage(source, entry.Raw);
            entry.Effective = entry.Raw;
        }

        T effective = value;
        if (property.Coerce != null)
        {
            // Coercion may read this property, resize the store or even replace this source.
            effective = property.Coerce(target, value);
            ref var updated = ref EnsureEntry(property.Id);
            if (updated.Source != source || updated.Effective.Animation != null || !updated.RawMatches(value))
                return true;

            previousStorage.WriteCoerced(effective, in updated.Raw);
            updated.Effective = previousStorage;
        }

        if (!EqualityComparer<T>.Default.Equals(previous, effective))
            target.OnTypedPropertyChanged(property, previous, effective);
        return true;
    }

    /// <summary>
    /// Boxed binding-slot write used by direct MewProperty forwards.
    /// </summary>
    internal void SetBinding(MewProperty property, object? value)
    {
        if (value != null && AnimateSetCallback?.Invoke(property, value, ValueSource.Binding) == true)
            return;

        SetValue(property, value, ValueSource.Binding);
    }

    /// <summary>
    /// Sets a property value with the given source. The value is stored in that source's slot;
    /// lower-priority slots are preserved so a later clear reveals them.
    /// Stops any running animation on this property.
    /// </summary>
    public ValueMutationResult SetValue(MewProperty property, object? value, ValueSource source)
        => SetValueCore(property, value, source, validateCandidate: true);

    private ValueMutationResult SetValueCore(
        MewProperty property,
        object? value,
        ValueSource source,
        bool validateCandidate)
    {
        object? oldEffective = ResolveEffectiveValue(property);
        ValueSource oldSource = GetSource(property.Id);
        ref var entry = ref EnsureEntry(property.Id);

        // No change - skip to avoid infinite invalidation loops (only when the effective source and
        // value already match and nothing is animating).
        if (entry.Effective.Animation == null && entry.Shadow == null &&
            entry.Source == source && Equals(entry.RawValue, value))
            return new ValueMutationResult(oldEffective, oldEffective, oldSource, oldSource);

        // Reject the raw candidate before changing any source slot.
        if (validateCandidate)
        {
            ValidateCandidate(property, value);
        }

        SetSlotValuePreservingShadowedAnimation(ref entry, property, source, value);

        object? newEffective = ResolveEffectiveValue(property);
        ValueSource newSource = GetSource(property.Id);
        if (!Equals(oldEffective, newEffective))
        {
            NotifyChanged(property, oldEffective, newEffective);
        }

        return new ValueMutationResult(oldEffective, newEffective, oldSource, newSource);
    }

    /// <summary>
    /// Clears the value in the given source's slot, letting the next-highest preserved slot
    /// (or the default) take effect. Called when a trigger no longer matches.
    /// </summary>
    public ValueMutationResult ClearSource(int propertyId, ValueSource source)
    {
        var snapshot = GetEntry(propertyId);
        var property = MewPropertyRegistry.GetProperty(propertyId);
        object? oldEffective = property != null ? ResolveEffectiveValue(property) : null;
        ValueSource oldSource = GetSource(propertyId);

        if (!HasSlot(snapshot, source))
            return new ValueMutationResult(oldEffective, oldEffective, oldSource, oldSource);

        ref var entry = ref EnsureEntry(propertyId);
        ClearSlotValuePreservingShadowedAnimation(ref entry, propertyId, property, source);

        if (property != null)
        {
            object? newEffective = ResolveEffectiveValue(property);
            ValueSource newSource = GetSource(propertyId);
            if (!Equals(oldEffective, newEffective))
            {
                NotifyChanged(property, oldEffective, newEffective);
            }

            return new ValueMutationResult(oldEffective, newEffective, oldSource, newSource);
        }

        return new ValueMutationResult(oldEffective, null, oldSource, GetSource(propertyId));
    }

    /// <summary>
    /// Sets a pre-boxed value at the local tier. Used by the property-forward path so
    /// bindings sit above styles/triggers, consistent with the typed <see cref="SetLocal{T}"/>.
    /// </summary>
    public void SetLocal(MewProperty property, object? value)
    {
        if (value != null && AnimateSetCallback?.Invoke(property, value, ValueSource.Local) == true)
            return;

        SetValue(property, value, ValueSource.Local);
    }

    internal void ValidateValueCandidate(MewProperty property, object? value)
        => ValidateCandidate(property, value);

    internal void SetLocalPrevalidated(MewProperty property, object? value)
    {
        if (value != null && AnimateSetCallback?.Invoke(property, value, ValueSource.Local) == true)
            return;

        SetValueCore(property, value, ValueSource.Local, validateCandidate: false);
    }

    internal void SetBindingPrevalidated(MewProperty property, object? value)
    {
        if (value != null && AnimateSetCallback?.Invoke(property, value, ValueSource.Binding) == true)
            return;

        SetValueCore(property, value, ValueSource.Binding, validateCandidate: false);
    }

    /// <summary>
    /// Caches an inherited property value. Does not fire change notifications
    /// because the effective value hasn't actually changed - it was already
    /// resolved via parent chain traversal; we're just caching the result.
    /// </summary>
    internal void SetInherited<T>(MewProperty<T> property, T value)
    {
        _inheritedDefaults?.Remove(property.Id);
        ref var entry = ref EnsureEntry(property.Id);
        // Inherited is a re-resolvable cache, not a preserved slot: skip it (and any shadow
        // allocation) when a higher source already wins, since clearing that source re-resolves
        // inheritance from the parent chain anyway.
        if (BaseSource(entry) > ValueSource.Inherited)
            return;
        SetSlotValuePreservingShadowedAnimation(
            ref entry,
            property,
            ValueSource.Inherited,
            BoxCached(value));
    }

    /// <summary>
    /// Boxed counterpart of <see cref="SetInherited{T}"/> used by the non-generic inherited-change
    /// propagation path. Caches the resolved inherited value without firing notifications.
    /// </summary>
    internal void SetInheritedBoxed(MewProperty property, object? value)
    {
        _inheritedDefaults?.Remove(property.Id);
        ref var entry = ref EnsureEntry(property.Id);
        if (BaseSource(entry) > ValueSource.Inherited)
            return;
        SetSlotValuePreservingShadowedAnimation(ref entry, property, ValueSource.Inherited, value);
    }

    /// <summary>
    /// Clears a cached inherited value, allowing the next GetValue call
    /// to re-resolve via the parent chain.
    /// </summary>
    internal void ClearInherited(int propertyId)
    {
        _inheritedDefaults?.Remove(propertyId);
        var snapshot = GetEntry(propertyId);
        if (!HasSlot(snapshot, ValueSource.Inherited))
            return;

        ref var entry = ref EnsureEntry(propertyId);
        ClearSlotValuePreservingShadowedAnimation(
            ref entry,
            propertyId,
            MewPropertyRegistry.GetProperty(propertyId),
            ValueSource.Inherited);
    }

    /// <summary>
    /// Clears all cached inherited values. Called when the element's parent changes
    /// so stale cached values from the old parent chain are discarded.
    /// </summary>
    internal void ClearAllInherited()
    {
        _inheritedDefaults?.Clear();
        if (_entries != null)
        {
            for (int i = 0; i < _entries.Length; i++)
            {
                if (HasSlot(_entries[i], ValueSource.Inherited))
                    ClearSlotValuePreservingShadowedAnimation(
                        ref _entries[i],
                        i,
                        MewPropertyRegistry.GetProperty(i),
                        ValueSource.Inherited);
            }
            return;
        }

        if (_sparseEntries == null) return;
        for (int i = 0; i < _sparseCount; i++)
        {
            if (HasSlot(_sparseEntries[i].Entry, ValueSource.Inherited))
                ClearSlotValuePreservingShadowedAnimation(
                    ref _sparseEntries[i].Entry,
                    _sparseEntries[i].PropertyId,
                    MewPropertyRegistry.GetProperty(_sparseEntries[i].PropertyId),
                    ValueSource.Inherited);
        }
    }

    /// <summary>
    /// Appends every property that holds a local value, with the value as it was set.
    /// </summary>
    internal void CollectLocalValues(List<KeyValuePair<int, object?>> result)
    {
        if (_entries != null)
        {
            for (int i = 0; i < _entries.Length; i++)
            {
                if (HasSlot(_entries[i], ValueSource.Local))
                    result.Add(new(i, RawSlotValue(_entries[i], ValueSource.Local)));
            }
            return;
        }

        if (_sparseEntries == null) return;
        for (int i = 0; i < _sparseCount; i++)
        {
            if (HasSlot(_sparseEntries[i].Entry, ValueSource.Local))
                result.Add(new(_sparseEntries[i].PropertyId, RawSlotValue(_sparseEntries[i].Entry, ValueSource.Local)));
        }
    }

    private static object? RawSlotValue(in Entry entry, ValueSource source)
        => entry.Shadow != null ? entry.Shadow.Get(source) : entry.RawValue;

    /// <summary>
    /// Puts back a local value recorded earlier. It was valid when it was set, and it is written
    /// straight to the slot: a transition does not animate the property back to it.
    /// </summary>
    internal void RestoreLocal(MewProperty property, object? value)
        => SetValueCore(property, value, ValueSource.Local, validateCandidate: false);

    /// <summary>Records that an inherited property was read as its default: no ancestor supplied it.</summary>
    internal void MarkInheritedDefault(int propertyId)
    {
        _inheritedDefaults ??= new List<int>();
        if (!_inheritedDefaults.Contains(propertyId))
        {
            _inheritedDefaults.Add(propertyId);
        }
    }

    /// <summary>
    /// Appends the ids of properties currently holding a cached inherited value, and of those read as their default.
    /// Used by reparent propagation to diff them against the new context chain.
    /// </summary>
    internal void GetInheritedPropertyIds(List<int> result)
    {
        if (_inheritedDefaults != null)
        {
            result.AddRange(_inheritedDefaults);
        }

        if (_entries != null)
        {
            for (int i = 0; i < _entries.Length; i++)
            {
                if (HasSlot(_entries[i], ValueSource.Inherited))
                    result.Add(i);
            }
            return;
        }

        if (_sparseEntries == null) return;
        for (int i = 0; i < _sparseCount; i++)
        {
            if (HasSlot(_sparseEntries[i].Entry, ValueSource.Inherited))
                result.Add(_sparseEntries[i].PropertyId);
        }
    }

    /// <summary>
    /// Returns true if this store has any non-default value for the property.
    /// </summary>
    public bool HasOwnValue(int propertyId)
    {
        var entry = GetEntry(propertyId);
        return entry.Source != ValueSource.Default || entry.Effective.Animation != null;
    }

    /// <summary>
    /// Gets the source of the current effective (base) value for a property.
    /// </summary>
    internal ValueSource GetSource(int propertyId)
    {
        return GetEntry(propertyId).Source;
    }

    internal bool HasValue(int propertyId, ValueSource source)
        => HasSlot(GetEntry(propertyId), source);

    internal T GetTypedSourceValue<T>(MewProperty<T> property, ValueSource source)
    {
        var entry = GetEntry(property.Id);
        if (entry.Source != source || default(T) is null)
            return (T)GetSourceValue(property, source)!;

        T value = entry.Read<T>(raw: true);
        if (property.Coerce != null && _ownerRef.TryGetTarget(out var owner))
            value = property.Coerce(owner, value);
        return value;
    }

    internal object? GetSourceValue(MewProperty property, ValueSource source)
    {
        var entry = GetEntry(property.Id);
        if (!HasSlot(entry, source))
        {
            throw new InvalidOperationException(
                $"Property '{property.Name}' has no {source} value.");
        }

        object? rawValue = entry.Shadow != null
            ? entry.Shadow.Get(source)
            : entry.RawValue;
        return rawValue == null ? null : CoerceCandidate(property, rawValue);
    }

    /// <summary>Gets what the current source gave for a property, before coercion; null when no source gave a value.</summary>
    internal object? GetRawValue(MewProperty property) => GetRawValue(property, out _, out _);

    internal object? GetRawValue(MewProperty property, out ValueSource source, out bool isAnimated)
    {
        var entry = GetEntry(property.Id);
        source = entry.Source;
        var animation = entry.Effective.Animation;
        isAnimated = animation != null;
        return animation != null ? animation.BaseRawValue : entry.RawValue;
    }

    /// <summary>
    /// Gets the current visual value (animated if running, otherwise the base value).
    /// Used by the animation system to capture the "from" value.
    /// </summary>
    internal object? GetCurrentVisualValue(int propertyId)
    {
        var entry = GetEntry(propertyId);
        if (entry.Effective.Animation is AnimatedEntry animated)
            return animated.AnimatedValue;
        return entry.Value;
    }

    /// <summary>
    /// Gets the value a source above the inherited one supplies, seeing through a running animation to the value it ends
    /// at; false when no such source is set.
    /// </summary>
    internal bool TryGetSettledValue(int propertyId, out object? value)
    {
        var entry = GetEntry(propertyId);
        if (BaseSource(entry) <= ValueSource.Inherited)
        {
            value = null;
            return false;
        }

        value = entry.Effective.Animation is AnimatedEntry animated ? animated.BaseValue : entry.Value;
        return true;
    }

    internal PropertyValueTrace GetValueTrace(MewProperty property, BindingStateSnapshot? bindingState)
    {
        var entry = GetEntry(property.Id);
        bool isAnimated = entry.Effective.Animation != null;
        object? baseValue = entry.Effective.Animation is AnimatedEntry animated
            ? animated.BaseValue
            : entry.Value;
        object? visualValue = entry.Effective.Animation is AnimatedEntry currentAnimation
            ? currentAnimation.AnimatedValue
            : entry.Value;
        if (entry.Source == ValueSource.Default)
        {
            baseValue = property.GetBoxedDefaultForType(_ownerType);
            if (!isAnimated)
            {
                visualValue = baseValue;
            }
        }

        var defaultCandidate = new PropertyValueCandidateTrace(
            ValueSource.Default,
            true,
            entry.Source == ValueSource.Default,
            property.GetBoxedDefaultForType(_ownerType));

        return new PropertyValueTrace(
            property,
            baseValue,
            visualValue,
            entry.Source,
            isAnimated,
            CreateCandidateTrace(entry, ValueSource.Local),
            CreateCandidateTrace(entry, ValueSource.ElementTrigger),
            CreateCandidateTrace(entry, ValueSource.TemplateTrigger),
            CreateCandidateTrace(entry, ValueSource.Binding),
            CreateCandidateTrace(entry, ValueSource.Style),
            CreateCandidateTrace(entry, ValueSource.Inherited),
            defaultCandidate,
            bindingState);
    }

    private static PropertyValueCandidateTrace CreateCandidateTrace(
        in Entry entry,
        ValueSource source)
    {
        bool isSet = HasSlot(entry, source);
        object? rawValue = !isSet
            ? null
            : entry.Shadow != null
                ? entry.Shadow.Get(source)
                : entry.RawValue;
        return new PropertyValueCandidateTrace(
            source,
            isSet,
            isSet && entry.Source == source,
            rawValue);
    }

    internal void UpdateAnimation<T>(MewProperty<T> property, T value)
    {
        var overlay = GetEntry(property.Id).Effective.Animation;
        if (default(T) is null || overlay == null || !_ownerRef.TryGetTarget(out var owner) || owner is not Controls.MewObject target)
        {
            SetAnimatedValue(property.Id, value!);
            return;
        }

        T previous = overlay.Overlay.Read<T>();
        if (property.Coerce != null)
            value = property.Coerce(target, value);

        overlay.Overlay.Write(value);
        target.OnTypedPropertyChanged(property, previous, value);
    }

    /// <summary>
    /// Sets the animated (interpolated) value for a property.
    /// Wraps the current base value in an <see cref="AnimatedEntry"/> if not already wrapped.
    /// </summary>
    internal void SetAnimatedValue(int propertyId, object value)
    {
        ref var entry = ref EnsureEntry(propertyId);
        var property = MewPropertyRegistry.GetProperty(propertyId);
        var oldValue = property != null ? CaptureEffective(ref entry, property) : null;
        if (property != null)
        {
            value = CoerceCandidate(property, value);
        }

        if (entry.Effective.Animation is AnimatedEntry animated)
        {
            animated.AnimatedValue = value;
        }
        else
        {
            entry.Value = new AnimatedEntry
            {
                BaseValue = entry.Value!,
                BaseRawValue = entry.RawValue,
                AnimatedValue = value,
                BaseSource = entry.Source,
            };
        }

        if (property != null)
            NotifyChanged(property, oldValue, value);
    }

    /// <summary>
    /// Clears the animated value, restoring the base value.
    /// </summary>
    internal void ClearAnimatedValue(int propertyId)
    {
        var snapshot = GetEntry(propertyId);

        if (snapshot.Effective.Animation is not AnimatedEntry animated)
            return;

        ref var entry = ref EnsureEntry(propertyId);

        var property = MewPropertyRegistry.GetProperty(propertyId);
        var oldValue = property != null ? (object?)animated.AnimatedValue : null;

        entry.Value = animated.BaseValue;
        entry.RawValue = animated.BaseRawValue;
        entry.Source = animated.BaseSource;

        // A default base stores no value, so observers get the type's default rather than null.
        if (property != null)
            NotifyChanged(property, oldValue, CaptureEffective(ref entry, property));
    }

    /// <summary>
    /// Clears the local value for a property, allowing style/trigger/inherited to take effect.
    /// </summary>
    internal void ClearLocalValue(MewProperty property)
    {
        ClearSource(property.Id, ValueSource.Local);
    }

    /// <summary>
    /// Clears all stored values, stops animations, and releases references.
    /// </summary>
    public void Clear()
    {
        StopAllAnimationsCallback?.Invoke();

        if (_entries != null)
            Array.Clear(_entries);

        if (_sparseEntries != null)
        {
            Array.Clear(_sparseEntries, 0, _sparseCount);
            _sparseCount = 0;
        }
    }

    private void NotifyChanged(MewProperty property, object? oldValue, object? newValue)
    {
        if (_ownerRef.TryGetTarget(out var owner))
            owner.OnPropertyChanged(property, oldValue, newValue);
    }

    internal ValueMutationResult CoerceValue(MewProperty property)
    {
        object? oldEffective = ResolveEffectiveValue(property);
        ValueSource oldSource = GetSource(property.Id);
        ref var entry = ref EnsureEntry(property.Id);

        if (entry.Effective.Animation is AnimatedEntry animated)
        {
            UnwrapAnimation(ref entry);
            ApplyCoercion(ref entry, property);
            RewrapAnimation(ref entry, animated);
        }
        else
        {
            ApplyCoercion(ref entry, property);
        }

        object? newEffective = ResolveEffectiveValue(property);
        ValueSource newSource = GetSource(property.Id);
        if (!Equals(oldEffective, newEffective))
        {
            NotifyChanged(property, oldEffective, newEffective);
        }

        return new ValueMutationResult(oldEffective, newEffective, oldSource, newSource);
    }

    private void ApplyCoercion(ref Entry entry, MewProperty property)
    {
        if (entry.Source == ValueSource.Default)
        {
            entry.RawValue = null;
            entry.Value = null;
            return;
        }

        entry.Value = entry.RawValue == null
            ? null
            : CoerceCandidate(property, entry.RawValue);
    }

    private object CoerceCandidate(MewProperty property, object value)
    {
        if (property.CoerceCallback != null && _ownerRef.TryGetTarget(out var owner))
        {
            return property.CoerceCallback(owner, value);
        }

        return value;
    }

    internal object CoerceValueCandidate(MewProperty property, object value)
        => CoerceCandidate(property, value);

    private void ValidateCandidate(MewProperty property, object? value)
    {
        if (property.ValidateCallback != null && _ownerRef.TryGetTarget(out var owner))
        {
            property.ValidateCallback(owner, value);
        }
    }

    private object? ResolveEffectiveValue(MewProperty property)
    {
        if (_ownerRef.TryGetTarget(out var owner) && owner is Controls.MewObject mewObject)
            return mewObject.GetBindingValue(property);

        var entry = GetEntry(property.Id);
        return ComputeEffective(ref entry, property);
    }

    private static object Box(bool value) => value ? _boxedTrue : _boxedFalse;

    private static object BoxCached<T>(T value)
    {
        if (typeof(T) == typeof(int))
        {
            int intValue = Unsafe.As<T, int>(ref value);
            if (intValue >= CACHED_INT_MIN && intValue <= CACHED_INT_MAX)
                return _boxedInts[intValue - CACHED_INT_MIN];
        }
        else if (typeof(T) == typeof(double))
        {
            double doubleValue = Unsafe.As<T, double>(ref value);
            if (doubleValue == 0.0)
                return _boxedDoubleZero;
            if (doubleValue == 1.0)
                return _boxedDoubleOne;
        }

        return value!;
    }

    /// <summary>
    /// Captures the current effective value before a mutation.
    /// </summary>
    private object? CaptureEffective(ref Entry entry, MewProperty? property)
    {
        // OnMewPropertyChanged also depends on the comparison below. Capture the real old
        // value even without a value-aware callback, or a non-null -> null transition looks
        // like null -> null and silently loses its property side effects.
        if (property == null)
            return null;

        if (entry.Effective.Animation is AnimatedEntry animated)
            return animated.AnimatedValue;

        if (entry.Source != ValueSource.Default)
            return entry.Value;

        return property.GetBoxedDefaultForType(_ownerType);
    }

    /// <summary>
    /// Computes the effective value after a mutation (for change notification comparison).
    /// </summary>
    private object? ComputeEffective(ref Entry entry, MewProperty property)
    {
        if (entry.Effective.Animation is AnimatedEntry animated)
            return animated.AnimatedValue;

        if (entry.Source == ValueSource.Default)
            return property.GetBoxedDefaultForType(_ownerType);

        return entry.Value;
    }

    // ----- multi-slot base storage -----
    //
    // A slot being "set" is tracked independently of its value, so an explicit null (e.g. a local
    // null override that must hide a style value) is a real slot value, not an absent one. In the
    // inline form Source != Default marks the single set slot; the shadow set carries its own mask.

    // True if the given source currently has a value slot set.
    private static bool HasSlot(in Entry entry, ValueSource source)
    {
        if (entry.Shadow != null)
            return entry.Shadow.IsSet(source);

        return BaseSource(entry) == source;
    }

    // The effective base source, seeing through an animation wrapper.
    private static ValueSource BaseSource(in Entry entry)
        => entry.Effective.Animation?.BaseSource ?? entry.Source;

    // Sets a source slot to a value (null is a legitimate value) and keeps Value/Source (the
    // effective base cache) in sync. Never touches an animation overlay: callers unwrap first when a
    // direct set must drop the animation.
    private static void SetSlotValue(ref Entry entry, ValueSource source, object? value)
    {
        if (entry.Shadow == null)
        {
            if (entry.Source == ValueSource.Default || entry.Source == source)
            {
                entry.RawValue = value;
                entry.Value = value;
                entry.Source = source;
                return;
            }

            // The single set slot is a re-resolvable Inherited cache and a higher source arrives:
            // replace it inline instead of allocating a shadow to preserve it.
            if (entry.Source == ValueSource.Inherited && source > ValueSource.Inherited)
            {
                entry.RawValue = value;
                entry.Value = value;
                entry.Source = source;
                return;
            }

            // A second, distinct slot appears: promote to a shadow set holding both.
            var shadow = new SlotSet();
            shadow.Set(entry.Source, entry.RawValue);
            shadow.Set(source, value);
            entry.Shadow = shadow;
            RecomputeFromShadow(ref entry);
            return;
        }

        entry.Shadow.Set(source, value);
        RecomputeFromShadow(ref entry);
    }

    private void SetSlotValuePreservingShadowedAnimation(
        ref Entry entry,
        MewProperty property,
        ValueSource source,
        object? value)
    {
        if (entry.Effective.Animation is not AnimatedEntry animated)
        {
            SetSlotValue(ref entry, source, value);
            ApplyCoercion(ref entry, property);
            return;
        }

        object? oldBaseValue = animated.BaseValue;
        ValueSource oldBaseSource = animated.BaseSource;
        UnwrapAnimation(ref entry);
        SetSlotValue(ref entry, source, value);
        ApplyCoercion(ref entry, property);

        if (entry.Source == oldBaseSource && Equals(entry.Value, oldBaseValue))
        {
            RewrapAnimation(ref entry, animated);
            return;
        }

        StopAnimationCallback?.Invoke(property.Id);
    }

    // Unsets a source slot, revealing the next-highest set slot (or the default).
    private static void ClearSlotValue(ref Entry entry, ValueSource source)
    {
        if (entry.Shadow == null)
        {
            if (entry.Source == source)
            {
                entry.RawValue = null;
                entry.Value = null;
                entry.Source = ValueSource.Default;
            }
            return;
        }

        entry.Shadow.Unset(source);
        RecomputeFromShadow(ref entry);
    }

    private void ClearSlotValuePreservingShadowedAnimation(
        ref Entry entry,
        int propertyId,
        MewProperty? property,
        ValueSource source)
    {
        if (entry.Effective.Animation is not AnimatedEntry animated)
        {
            ClearSlotValue(ref entry, source);
            if (property != null)
                ApplyCoercion(ref entry, property);
            return;
        }

        object? oldBaseValue = animated.BaseValue;
        ValueSource oldBaseSource = animated.BaseSource;
        UnwrapAnimation(ref entry);
        ClearSlotValue(ref entry, source);
        if (property != null)
            ApplyCoercion(ref entry, property);

        if (entry.Source == oldBaseSource && Equals(entry.Value, oldBaseValue))
        {
            RewrapAnimation(ref entry, animated);
            return;
        }

        StopAnimationCallback?.Invoke(propertyId);
    }

    // Recomputes Value/Source from the shadow set and folds back to the inline form when at most one
    // slot remains set.
    private static void RecomputeFromShadow(ref Entry entry)
    {
        var shadow = entry.Shadow!;
        int setCount = 0;
        ValueSource highest = ValueSource.Default;
        object? highestValue = null;

        for (var source = ValueSource.Local; source > ValueSource.Default; source--)
        {
            if (shadow.IsSet(source))
            {
                setCount++;
                if (highest == ValueSource.Default)
                {
                    highest = source;
                    highestValue = shadow.Get(source);
                }
            }
        }

        if (setCount <= 1)
        {
            entry.Shadow = null;
            entry.RawValue = highestValue;
            entry.Value = highestValue;
            entry.Source = highest;
            return;
        }

        entry.RawValue = highestValue;
        entry.Value = highestValue;
        entry.Source = highest;
    }

    private void UnwrapAnimation(ref Entry entry)
    {
        if (entry.Effective.Animation is AnimatedEntry animated)
        {
            entry.Value = animated.BaseValue;
            entry.RawValue = animated.BaseRawValue;
            entry.Source = animated.BaseSource;
        }
    }

    private void RewrapAnimation(ref Entry entry, AnimatedEntry animated)
    {
        // After WriteSlot updated the base cache in Value/Source, restore the animation overlay.
        animated.BaseValue = entry.Value!;
        animated.BaseRawValue = entry.RawValue;
        animated.BaseSource = entry.Source;
        entry.Value = animated;
    }

    private Entry GetEntry(int id)
    {
        if (_entries != null)
        {
            if (id < _entries.Length)
                return _entries[id];
            return default;
        }

        if (_sparseEntries != null)
        {
            for (int i = 0; i < _sparseCount; i++)
            {
                if (_sparseEntries[i].PropertyId == id)
                    return _sparseEntries[i].Entry;
            }
        }

        return default;
    }

    private ref Entry EnsureEntry(int id)
    {
        if (_entries != null)
        {
            if (id >= _entries.Length)
                Array.Resize(ref _entries, Math.Max(id + 1, _entries.Length * 2));

            return ref _entries[id];
        }

        _sparseEntries ??= new SparseEntry[SPARSE_CAPACITY];

        for (int i = 0; i < _sparseCount; i++)
        {
            if (_sparseEntries[i].PropertyId == id)
                return ref _sparseEntries[i].Entry;
        }

        if (_sparseCount < _sparseEntries.Length)
        {
            _sparseEntries[_sparseCount].PropertyId = id;
            return ref _sparseEntries[_sparseCount++].Entry;
        }

        int maxTouchedId = id;
        for (int i = 0; i < _sparseCount; i++)
            maxTouchedId = Math.Max(maxTouchedId, _sparseEntries[i].PropertyId);

        if (maxTouchedId < MAX_JUSTIFIED_DENSE_ID)
        {
            var dense = new Entry[Math.Max(maxTouchedId + 1, SPARSE_CAPACITY)];
            for (int i = 0; i < _sparseCount; i++)
                dense[_sparseEntries[i].PropertyId] = _sparseEntries[i].Entry;

            _entries = dense;
            _sparseEntries = null;
            _sparseCount = 0;

            if (id >= _entries.Length)
                Array.Resize(ref _entries, Math.Max(id + 1, _entries.Length * 2));

            return ref _entries[id];
        }

        Array.Resize(ref _sparseEntries, _sparseEntries.Length * 2);
        _sparseEntries[_sparseCount].PropertyId = id;
        return ref _sparseEntries[_sparseCount++].Entry;
    }

    private struct Entry
    {
        internal PropertyValueStorage Effective;
        internal PropertyValueStorage Raw;

        // A single uncoerced integer has identical raw and effective values. It fits beside
        // Source in the entry's alignment gap on 64-bit runtimes, without a separate cell.
        private int _integer;
        private bool _hasInteger;

        internal void StoreInteger(int value)
        {
            Raw = Effective = default;
            _integer = value;
            _hasInteger = true;
        }

        internal readonly T Read<T>(bool raw = false)
        {
            if (typeof(T) == typeof(int) && _hasInteger)
            {
                int value = _integer;
                return Unsafe.As<int, T>(ref value);
            }

            return raw ? Raw.Read<T>() : Effective.Read<T>();
        }

        internal readonly bool RawMatches<T>(T value)
            => typeof(T) == typeof(int) && _hasInteger
                ? _integer == Unsafe.As<T, int>(ref value)
                : Raw.Matches(value);

        internal object? Value
        {
            readonly get => _hasInteger ? BoxCached(_integer) : Effective.Boxed;
            set
            {
                // An animation can replace only the effective value. Preserve its base independently.
                if (_hasInteger)
                {
                    Raw.Boxed = BoxCached(_integer);
                    _hasInteger = false;
                }

                Effective.Boxed = value;
            }
        }

        internal object? RawValue
        {
            readonly get => _hasInteger ? BoxCached(_integer) : Raw.Boxed;
            set
            {
                if (_hasInteger)
                {
                    Effective.Boxed = BoxCached(_integer);
                    _hasInteger = false;
                }

                Raw.Boxed = value;
            }
        }

        public ValueSource Source;  // effective base source
        public SlotSet? Shadow;     // non-null only when two or more base sources are set at once
    }

    private struct SparseEntry
    {
        public int PropertyId;
        public Entry Entry;
    }

    // Holds every set base slot when two or more coexist. A per-slot mask tracks set-ness
    // independently of the value, so an explicit null is a real slot value rather than "unset".
    // Default is never stored (it is the absence of any slot). Animation is not a slot here - it
    // wraps the effective base value.
    private sealed class SlotSet
    {
        private PropertyValueStorage _inherited;
        private PropertyValueStorage _style;
        private PropertyValueStorage _binding;
        private PropertyValueStorage _templateTrigger;
        private PropertyValueStorage _elementTrigger;
        private PropertyValueStorage _local;
        private int _setMask;

        private static int Bit(ValueSource source) => 1 << (int)source;

        public bool IsSet(ValueSource source) => (_setMask & Bit(source)) != 0;

        public object? Get(ValueSource source) => source switch
        {
            ValueSource.Inherited => _inherited.Boxed,
            ValueSource.Style => _style.Boxed,
            ValueSource.Binding => _binding.Boxed,
            ValueSource.TemplateTrigger => _templateTrigger.Boxed,
            ValueSource.ElementTrigger => _elementTrigger.Boxed,
            ValueSource.Local => _local.Boxed,
            _ => null,
        };

        public void Set(ValueSource source, object? value)
            => SetStorage(source, new PropertyValueStorage { Boxed = value });

        internal void SetStorage(ValueSource source, PropertyValueStorage value)
        {
            switch (source)
            {
                case ValueSource.Inherited: _inherited = value; break;
                case ValueSource.Style: _style = value; break;
                case ValueSource.Binding: _binding = value; break;
                case ValueSource.TemplateTrigger: _templateTrigger = value; break;
                case ValueSource.ElementTrigger: _elementTrigger = value; break;
                case ValueSource.Local: _local = value; break;
                default: return;
            }
            _setMask |= Bit(source);
        }

        public void Unset(ValueSource source)
        {
            switch (source)
            {
                case ValueSource.Inherited: _inherited = default; break;
                case ValueSource.Style: _style = default; break;
                case ValueSource.Binding: _binding = default; break;
                case ValueSource.TemplateTrigger: _templateTrigger = default; break;
                case ValueSource.ElementTrigger: _elementTrigger = default; break;
                case ValueSource.Local: _local = default; break;
                default: return;
            }
            _setMask &= ~Bit(source);
        }
    }
}

/// <summary>
/// Stores MewProperty references indexed by property Id for fast lookup.
/// </summary>
internal static class MewPropertyRegistry
{
    private static MewProperty?[] _properties = new MewProperty?[16];
    private static readonly object _lock = new();

    /// <summary>
    /// Registers a property reference. Called during <see cref="MewProperty{T}"/> construction.
    /// </summary>
    internal static void Register(MewProperty property)
    {
        lock (_lock)
        {
            int id = property.Id;
            if (id >= _properties.Length)
            {
                int newSize = Math.Max(id + 1, _properties.Length * 2);
                Array.Resize(ref _properties, newSize);
            }
            _properties[id] = property;
        }
    }

    internal static MewProperty? GetProperty(int id)
    {
        return id < _properties.Length ? _properties[id] : null;
    }
}
