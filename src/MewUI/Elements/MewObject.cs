using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Base class providing the MewProperty system (per-instance value storage, change notification and
/// data binding), analogous to WPF's DependencyObject.
/// </summary>
public abstract partial class MewObject : IPropertyOwner
{
    private PropertyValueStore? _propertyStore;
    private Dictionary<int, IPropertyBinding>? _propertyBindings;
    private Dictionary<int, BindingRuntimeState>? _bindingStates;
    private Dictionary<int, Action<BindingError?>>? _bindingErrorChangedCallbacks;
    private Dictionary<int, Action>? _propertyBindingCallbacks;
    // Value is a PropertyForwardEntry for the common single-forward case, or a
    // List<PropertyForwardEntry> once a second forward is registered for the same source property.
    private Dictionary<int, object>? _propertyForwards;
    // What is writing a property, the property an assignment is passing to its binding, and the exception a change
    // handler of that one threw.
    private PropertyWrite _write;
    private MewProperty? _assignedProperty;
    private Exception? _handlerFailure;

    // The objects being given another item to show, the innermost last.
    [ThreadStatic]
    private static List<MewObject>? _protectingRoots;

    /// <summary>
    /// Per-instance value storage and animation management.
    /// Lazy - objects that don't use MewProperty have no allocation.
    /// </summary>
    internal PropertyValueStore PropertyStore
        => _propertyStore ??= new PropertyValueStore(this);

    /// <summary>
    /// Returns true if the lazy <see cref="PropertyStore"/> has been allocated.
    /// Used by inheritance resolution to avoid unnecessary allocation on ancestor elements.
    /// </summary>
    internal bool HasPropertyStore => _propertyStore != null;

    /// <summary>
    /// IPropertyOwner - notification pipeline:
    /// 1. OnMewPropertyChanged (virtual) - cross-cutting: layout/render invalidation, font cache, inheritance
    /// 2. ChangedCallback - per-property side effects registered at MewProperty.Register time
    /// 3. Binding callbacks - propagate final value to bound ObservableValues
    /// </summary>
    void IPropertyOwner.OnPropertyChanged(MewProperty property, object? oldValue, object? newValue)
        => NotifyPropertyChanged(property, oldValue, newValue);

    internal void OnTypedPropertyChanged<T>(MewProperty<T> property, T oldValue, T newValue)
        => NotifyPropertyChanged(property, oldValue, newValue);

    private void NotifyPropertyChanged<T>(MewProperty property, T oldValue, T newValue)
    {
        if (!ReferenceEquals(_assignedProperty, property))
        {
            OnMewPropertyChanged(property);
            NotifyObservers(property, oldValue, newValue);
            return;
        }

        try
        {
            OnMewPropertyChanged(property);
            NotifyObservers(property, oldValue, newValue);
        }
        catch (Exception ex)
        {
            _handlerFailure ??= ex;
            throw;
        }
    }

    // Fires the binding-observer side of a value change (property forwards, binding callbacks,
    // ChangedWithValues), WITHOUT the cross-cutting OnMewPropertyChanged work. The inherited-change
    // propagation path uses this directly so it doesn't re-trigger inheritance recursion.
    private void NotifyObservers<T>(MewProperty property, T oldValue, T newValue)
    {
        NotifyBindings(property, newValue);
        if (property is MewProperty<T> typed)
        {
            typed.Changed?.Invoke(this, oldValue, newValue);
        }
        else
        {
            property.ChangedWithValuesCallback?.Invoke(this, oldValue, newValue);
        }
    }

    private void NotifyBindings<T>(MewProperty property, T newValue)
    {
        if (_propertyForwards != null &&
            _propertyForwards.TryGetValue(property.Id, out var forward))
        {
            if (forward is List<PropertyForwardEntry> list)
            {
                for (var index = 0; index < list.Count; index++)
                {
                    var entry = list[index];
                    if (entry.TryGetTarget(out var target))
                    {
                        // A previous target may have changed the source during its notification.
                        if (index == 0)
                        {
                            entry.UpdateTarget(target, newValue);
                        }
                        else if (property is MewProperty<T> typed)
                        {
                            entry.UpdateTarget(target, GetBindingValue(typed));
                        }
                        else
                        {
                            entry.UpdateTarget(target, GetBindingValue(property));
                        }
                    }
                    else
                    {
                        list.RemoveAt(index);
                        index--;
                    }
                }

                if (list.Count == 0)
                    _propertyForwards.Remove(property.Id);
            }
            else
            {
                var entry = (PropertyForwardEntry)forward;
                if (entry.TryGetTarget(out var target))
                {
                    entry.UpdateTarget(target, newValue);
                }
                else
                {
                    _propertyForwards.Remove(property.Id);
                }
            }
        }

        if (_propertyBindingCallbacks?.TryGetValue(property.Id, out var cb) == true)
        {
            cb();
        }
    }

    /// <summary>
    /// True if a property-to-property forward or a binding callback is registered for the property.
    /// Used by inherited-change propagation to decide whether to eagerly resolve + notify.
    /// </summary>
    internal bool HasChangeObservers(int propertyId)
        => (_propertyForwards?.ContainsKey(propertyId) ?? false)
           || (_propertyBindingCallbacks?.ContainsKey(propertyId) ?? false);

    /// <summary>Adds the ids of every property something is observing on this object.</summary>
    internal void GetObservedPropertyIds(List<int> result)
    {
        if (_propertyForwards != null)
        {
            foreach (int id in _propertyForwards.Keys)
            {
                result.Add(id);
            }
        }

        if (_propertyBindingCallbacks != null)
        {
            foreach (int id in _propertyBindingCallbacks.Keys)
            {
                if (!result.Contains(id))
                {
                    result.Add(id);
                }
            }
        }
    }

    /// <summary>
    /// Fires observers (forwards/binding callbacks) for an inherited-value change that was resolved
    /// outside the normal SetValue path. Does not run OnMewPropertyChanged (the caller already
    /// invalidates and walks descendants).
    /// </summary>
    internal void NotifyObserversBoxed(MewProperty property, object? oldValue, object? newValue)
        => NotifyObservers(property, oldValue, newValue);

    /// <summary>
    /// Called when a MewProperty value changes. Override to add control-specific handling.
    /// </summary>
    protected virtual void OnMewPropertyChanged(MewProperty property) { }

    /// <summary>
    /// Called when a mutation through this object's API moved a property to a different value tier,
    /// whether or not the effective value changed.
    /// </summary>
    /// <remarks>
    /// Override for state that depends on which tier supplies a value ("the caller supplied content"
    /// versus "nothing did") rather than on the value itself.
    /// </remarks>
    /// <param name="property">The property whose value source changed.</param>
    protected virtual void OnValueSourceChanged(MewProperty property) { }

    // A mutation can move a property between tiers while the effective value stays equal, and the
    // change pipeline stays silent then (see PropertyValueStore.SetValueCore). Provenance-dependent
    // state would go stale, so the tier transition itself is reported here.
    private void NotifyIfValueSourceChanged(MewProperty property, ValueSource oldSource)
    {
        if (PropertyStore.GetSource(property.Id) != oldSource)
        {
            OnValueSourceChanged(property);
        }
    }

    /// <summary>
    /// Gets the effective (possibly animated) value of a property, following the parent chain for a
    /// property with <see cref="MewPropertyOptions.Inherits"/> when this object has no value of its own.
    /// </summary>
    public T GetValue<T>(MewProperty<T> property)
    {
        if (!property.Inherits)
            return PropertyStore.GetValue(property);

        var source = PropertyStore.GetSource(property.Id);
        if (source > ValueSource.Inherited)
            return PropertyStore.GetValue(property);

        if (source == ValueSource.Inherited && IsInheritedCacheCurrent())
            return PropertyStore.GetValue(property);

        // A generic virtual call here would make NativeAOT keep every inherited property's type as constructed.
        if (this is Element element)
        {
            return element.ResolveInheritedValue(property);
        }
        else
        {
            return property.GetDefaultForType(PropertyStore.OwnerType);
        }
    }

    /// <summary>
    /// Reads an effective property value for the binding infrastructure, including inheritance.
    /// </summary>
    internal T GetBindingValue<T>(MewProperty<T> property) => GetValue(property);

    /// <summary>
    /// Boxed effective-value read for binding and inherited-context refresh paths.
    /// </summary>
    internal object? GetBindingValue(MewProperty property)
    {
        if (!property.Inherits)
            return PropertyStore.GetBoxedValue(property);

        var source = PropertyStore.GetSource(property.Id);
        if (source > ValueSource.Inherited)
            return PropertyStore.GetBoxedValue(property);

        if (source == ValueSource.Inherited && IsInheritedCacheCurrent())
            return PropertyStore.GetBoxedValue(property);

        return ResolveInheritedValueBoxed(property);
    }

    /// <summary>
    /// Boxed effective-value read that sees through running animations, of this object or of the ancestor an inherited
    /// value comes from, to the value they end at.
    /// </summary>
    internal object? GetSettledValue(MewProperty property)
    {
        // Read for its side effect: a later change of an inherited value is told apart by the value cached here.
        _ = GetBindingValue(property);
        for (MewObject? supplier = this; supplier != null; supplier = property.Inherits ? (supplier as Element)?.ContextParent : null)
        {
            if (supplier.HasPropertyStore && supplier.PropertyStore.TryGetSettledValue(property.Id, out object? settled))
            {
                return settled;
            }
        }

        return property.GetBoxedDefaultForType(PropertyStore.OwnerType);
    }

    // Whether cached inherited values still match the current ancestor chain.
    // Elements override this with a context-version check so a reparent invalidates lazily.
    private protected virtual bool IsInheritedCacheCurrent() => true;

    /// <summary>
    /// Resolves an inherited property value as a boxed object; the base returns the registered default.
    /// </summary>
    internal virtual object? ResolveInheritedValueBoxed(MewProperty property)
        => property.GetBoxedDefaultForType(PropertyStore.OwnerType);

    /// <summary>
    /// Assigns a value to a property. A two-way binding on it stays and writes the value to its source; without
    /// one, the value becomes the local value, the highest-priority source, and replaces a one-way binding.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="property"/> was registered via
    /// <see cref="MewProperty{T}.RegisterReadOnly{TOwner}"/>. Use the
    /// <see cref="SetValue{T}(MewPropertyKey{T}, T)"/> overload instead.
    /// </exception>
    public void SetValue<T>(MewProperty<T> property, T value)
    {
        if (property.IsReadOnly)
        {
            throw new InvalidOperationException(
                $"'{property.Name}' is a read-only property. " +
                $"Use SetValue(MewPropertyKey<T>, T) with the registered key.");
        }

        var oldSource = PropertyStore.GetSource(property.Id);
        var outerWrite = _write;
        _write = outerWrite.Then(property);
        try
        {
            if (_propertyBindings == null || !_propertyBindings.TryGetValue(property.Id, out var binding))
            {
                PropertyStore.SetLocal(property, value);
            }
            else
            {
                AssignToBound(property, value, binding);
            }
        }
        finally
        {
            _write = outerWrite;
        }

        NotifyIfValueSourceChanged(property, oldSource);
    }

    private void AssignToBound<T>(MewProperty<T> property, T value, IPropertyBinding binding)
    {
        PropertyStore.ValidateValueCandidate(property, value);
        if (binding.Capabilities.AcceptsTargetCommit && !ProtectsSources())
        {
            AssignThroughBinding(property, value, binding);
            return;
        }

        BindingDiagnostics.ReportDirectWrite(this, property);
        DisposeExistingBinding(property.Id);
        PropertyStore.SetLocalPrevalidated(property, value);
        PropertyStore.ClearSource(property.Id, ValueSource.Binding);
    }

    private void AssignThroughBinding<T>(MewProperty<T> property, T value, IPropertyBinding binding)
    {
        object? written = value;
        object? candidate = written == null ? null : PropertyStore.CoerceValueCandidate(property, written);
        var outerAssigned = _assignedProperty;
        var outerFailure = _handlerFailure;
        Exception? failure;
        _assignedProperty = property;
        _handlerFailure = null;
        try
        {
            RecordBindingCandidate(property.Id, written);
            CommitCandidate(property, written, candidate, binding);
            ClearLocalAboveBinding(property.Id, binding);
        }
        finally
        {
            failure = _handlerFailure;
            _assignedProperty = outerAssigned;
            _handlerFailure = outerFailure;
        }

        if (failure != null)
        {
            // A binding keeps the exceptions it meets as its own error; one of a change handler belongs to the caller.
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    /// <summary>
    /// Until <see cref="EndProtectingSources"/>, neither this object nor anything it holds writes to a binding
    /// source: an assignment removes a two-way binding, and what a control commits stays in the target. For an object
    /// about to show another item, whose bindings may still lead to the previous one.
    /// </summary>
    internal void BeginProtectingSources()
        => (_protectingRoots ??= new List<MewObject>()).Add(this);

    /// <summary>Ends what the latest <see cref="BeginProtectingSources"/> on this thread began.</summary>
    internal static void EndProtectingSources()
        => _protectingRoots!.RemoveAt(_protectingRoots.Count - 1);

    /// <summary>Whether this object is, or may be, part of what <see cref="BeginProtectingSources"/> was called for.</summary>
    internal bool ProtectsSources()
    {
        var roots = _protectingRoots;
        if (roots == null)
        {
            return false;
        }

        for (int index = roots.Count - 1; index >= 0; index--)
        {
            if (!IsKnownOutside(roots[index]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether this object certainly is no part of <paramref name="root"/>. False when that cannot be told, as for a
    /// detached element.
    /// </summary>
    private protected virtual bool IsKnownOutside(MewObject root) => false;

    /// <summary>
    /// Updates a binding-owned target value without bypassing read-only, validation, or coercion
    /// rules.
    /// </summary>
    internal void UpdateBindingTarget<T>(MewProperty<T> property, T value)
    {
        ThrowIfReadOnly(property);
        PropertyStore.SetBinding(property, value);
    }

    internal void UpdateBindingTarget(MewProperty property, object? value)
    {
        ThrowIfReadOnly(property);
        PropertyStore.SetBinding(property, value);
    }

    internal bool ApplyBindingTargetValue<T>(MewProperty<T> property, T value)
    {
        RecordBindingCandidate(property.Id, value);

        var outerWrite = _write;
        _write = new PropertyWrite(property, isFromBinding: true, isWithinSupply: true);
        try
        {
            UpdateBindingTarget(property, value);
            RecordAppliedBindingValue(property);
            return true;
        }
        catch (Exception ex)
        {
            if (!HasPropertyBinding(property.Id))
            {
                throw;
            }

            ReportBindingError(
                property,
                value,
                BindingStatus.ValidationError,
                BindingErrorStage.TargetValidation,
                ex);
            return false;
        }
        finally
        {
            _write = outerWrite;
        }
    }

    internal bool ApplyBindingTargetValue(MewProperty property, object? value)
    {
        RecordBindingCandidate(property.Id, value);

        var outerWrite = _write;
        _write = new PropertyWrite(property, isFromBinding: true, isWithinSupply: true);
        try
        {
            UpdateBindingTarget(property, value);
            RecordAppliedBindingValue(property);
            return true;
        }
        catch (Exception ex)
        {
            if (!HasPropertyBinding(property.Id))
            {
                throw;
            }

            ReportBindingError(
                property,
                value,
                BindingStatus.ValidationError,
                BindingErrorStage.TargetValidation,
                ex);
            return false;
        }
        finally
        {
            _write = outerWrite;
        }
    }

    /// <summary>
    /// Changes the current target value without replacing a binding or writing to its source. A later
    /// binding update can replace this value. When no binding supplies a target value, this sets a local value.
    /// </summary>
    public void SetCurrentValue<T>(MewProperty<T> property, T value)
    {
        ArgumentNullException.ThrowIfNull(property);
        ThrowIfReadOnly(property);

        var oldSource = PropertyStore.GetSource(property.Id);
        var outerWrite = _write;
        _write = outerWrite.Then(null);
        try
        {
            if (_propertyBindings?.TryGetValue(property.Id, out var binding) == true &&
                binding.Capabilities.ProvidesTargetValue)
            {
                object? current = value;
                RecordBindingCandidate(property.Id, current);
                UpdateTargetOnly(property, current, binding);
            }
            else
            {
                PropertyStore.SetLocal(property, value);
            }
        }
        finally
        {
            _write = outerWrite;
        }

        NotifyIfValueSourceChanged(property, oldSource);
    }

    /// <summary>
    /// Commits a target value to a TwoWay binding. OneWay bindings retain the target candidate
    /// without updating their source, and an unbound property receives a local value.
    /// </summary>
    protected void CommitTargetValue<T>(MewProperty<T> property, T value)
    {
        ArgumentNullException.ThrowIfNull(property);
        ThrowIfReadOnly(property);

        var oldSource = PropertyStore.GetSource(property.Id);
        var outerWrite = _write;
        _write = outerWrite.Then(property);
        try
        {
            if (_propertyBindings == null ||
                !_propertyBindings.TryGetValue(property.Id, out var binding) ||
                !binding.Capabilities.ProvidesTargetValue)
            {
                PropertyStore.SetLocal(property, value);
            }
            else
            {
                CommitToBinding(property, value, binding);
                ClearLocalAboveBinding(property.Id, binding);
            }
        }
        finally
        {
            _write = outerWrite;
        }

        NotifyIfValueSourceChanged(property, oldSource);
    }

    /// <summary>Shows what the source of a bound property holds, in place of a current value set since.</summary>
    internal void UpdateTargetFromSource(MewProperty property)
    {
        if (_propertyBindings?.TryGetValue(property.Id, out var binding) == true)
        {
            binding.UpdateTargetFromSource();
        }
    }

    private bool IsCurrentBinding(int propertyId, IPropertyBinding binding)
        => _propertyBindings?.TryGetValue(propertyId, out var current) == true && ReferenceEquals(current, binding);

    private void ClearLocalAboveBinding(int propertyId, IPropertyBinding binding)
    {
        if (IsCurrentBinding(propertyId, binding))
        {
            // A template binding leaves the part's own value above it, where it would hide the written one.
            ClearSourceWithTransition(propertyId, ValueSource.Local);
        }
    }

    /// <summary>Clears the value of a source; an element with a transition for the property animates to what that reveals.</summary>
    private protected virtual void ClearSourceWithTransition(int propertyId, ValueSource source)
        => PropertyStore.ClearSource(propertyId, source);

    /// <summary>
    /// Whether the value of a property is being written by input or an assignment, which its source and the sources of
    /// the properties that follow it are to receive. False for <see cref="SetCurrentValue"/>, for what a binding
    /// supplies, and while a view is given another item.
    /// </summary>
    internal bool IsWritten(MewProperty property)
        => ReferenceEquals(_write.Property, property) && !_write.IsFromBinding && !ProtectsSources();

    /// <summary>
    /// Whether the binding of a property is supplying its value, which the sources of the properties that follow it
    /// are to receive and its own is not. False while a view is given another item.
    /// </summary>
    internal bool IsSupplied(MewProperty property)
        => ReferenceEquals(_write.Property, property) && _write.IsFromBinding && !ProtectsSources();

    private void CommitToBinding<T>(MewProperty<T> property, T value, IPropertyBinding binding)
    {
        object? written = value;
        RecordBindingCandidate(property.Id, written);

        // A binding path that several bindings share changes for one of them after the other: the value one supplies
        // is not for the object the other is about to leave.
        if (!binding.Capabilities.AcceptsTargetCommit || ProtectsSources() ||
            (_write.IsWithinSupply && !binding.LeadsToCurrentSource))
        {
            UpdateTargetOnly(property, written, binding);
            return;
        }

        object? candidate = written;
        try
        {
            PropertyStore.ValidateValueCandidate(property, written);
            if (candidate != null)
            {
                candidate = PropertyStore.CoerceValueCandidate(property, candidate);
            }
        }
        catch (Exception ex)
        {
            ReportBindingError(
                property,
                written,
                BindingStatus.ValidationError,
                BindingErrorStage.TargetValidation,
                ex);
            return;
        }

        CommitCandidate(property, written, candidate, binding);
    }

    private void UpdateTargetOnly(MewProperty property, object? value, IPropertyBinding binding)
    {
        try
        {
            binding.UpdateTargetValue(value);
            RecordAppliedBindingValue(property);
        }
        catch (Exception ex)
        {
            ReportBindingError(
                property,
                value,
                BindingStatus.ValidationError,
                BindingErrorStage.TargetValidation,
                ex);
        }
    }

    /// <summary>
    /// Writes a value to the source and shows what the source made of it. <paramref name="written"/> has passed
    /// validation; <paramref name="candidate"/> is what coercion made of it.
    /// </summary>
    private void CommitCandidate(MewProperty property, object? written, object? candidate, IPropertyBinding binding)
    {
        BindingCommitResult result = binding.CommitTargetValue(candidate);
        if (!IsCurrentBinding(property.Id, binding))
        {
            // A change handler removed or replaced the binding; what it left behind stands.
            return;
        }

        if (!result.Succeeded)
        {
            try
            {
                PropertyStore.SetBindingPrevalidated(property, written);
            }
            catch (Exception ex)
            {
                ReportBindingError(
                    property,
                    written,
                    BindingStatus.ValidationError,
                    BindingErrorStage.TargetValidation,
                    ex);
                return;
            }

            ReportBindingError(property.Id, candidate, result.Error!);
            return;
        }

        try
        {
            if (Equals(result.Value, written))
            {
                PropertyStore.SetBindingPrevalidated(property, written);
            }
            else
            {
                binding.UpdateTargetValue(result.Value);
            }

            RecordAppliedBindingValue(property);
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(ex, _handlerFailure))
            {
                // Source and target hold the value; the assignment hands the exception on.
                RecordAppliedBindingValue(property);
                return;
            }

            ReportBindingError(
                property,
                candidate,
                BindingStatus.BindingError,
                BindingErrorStage.Consistency,
                ex);
        }
    }

    /// <summary>
    /// Clears only the local value for a property. Attached bindings and their target values are
    /// preserved.
    /// </summary>
    public void ClearLocalValue<T>(MewProperty<T> property)
    {
        ArgumentNullException.ThrowIfNull(property);
        ThrowIfReadOnly(property);
        if (PropertyStore.HasValue(property.Id, ValueSource.Local))
        {
            BindingDiagnostics.ReportLocalClear(this, property);
        }

        var oldSource = PropertyStore.GetSource(property.Id);
        PropertyStore.ClearLocalValue(property);
        NotifyIfValueSourceChanged(property, oldSource);
    }

    /// <summary>
    /// Returns a property to the local value it had before an earlier write, or to no local value.
    /// Framework bookkeeping, so it reports nothing to the binding diagnostics.
    /// </summary>
    internal void RestoreLocalValue(MewProperty property, bool hadLocal, object? value)
    {
        var oldSource = PropertyStore.GetSource(property.Id);
        if (hadLocal)
        {
            PropertyStore.RestoreLocal(property, value);
        }
        else
        {
            PropertyStore.ClearLocalValue(property);
        }

        NotifyIfValueSourceChanged(property, oldSource);
    }

    /// <summary>
    /// Sets the local value of a read-only property using its capability key.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="key"/> does not match the property's registered key.</exception>
    protected void SetValue<T>(MewPropertyKey<T> key, T value)
    {
        ArgumentNullException.ThrowIfNull(key);

        var property = key.Property;
        if (!ReferenceEquals(property.ReadOnlyKey, key))
        {
            throw new ArgumentException(
                $"Key does not match the registered read-only key for '{property.Name}'.",
                nameof(key));
        }

        PropertyStore.SetLocal(property, value);
    }

    /// <summary>
    /// Re-runs the coerce callback of a property after external state it depends on changed.
    /// </summary>
    protected void CoerceValue<T>(MewProperty<T> property)
    {
        if (property.CoerceCallback == null) return;
        PropertyStore.CoerceValue(property);
    }

    /// <summary>
    /// Binds a <see cref="MewProperty{T}"/> to an <see cref="ObservableValue{T}"/>.
    /// Replaces any existing binding for the same property.
    /// </summary>
    public void SetBinding<T>(MewProperty<T> property, ObservableValue<T> source,
        BindingMode? mode = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(source);
        ThrowIfReadOnly(property);

        // Dispose existing binding BEFORE creating the new one.
        // The new binding's constructor registers a callback by property.Id;
        // if the old binding were disposed afterwards, it would remove the new callback.
        PreparePropertyBinding(property.Id);

        var resolvedMode = mode ?? (property.BindsTwoWayByDefault ? BindingMode.TwoWay : BindingMode.OneWay);
        var binding = new MewPropertyBinding<T>(this, property, source, resolvedMode);
        ActivatePropertyBinding(property.Id, binding);
    }

    /// <summary>
    /// Binds a <see cref="MewProperty{TProp}"/> to an <see cref="ObservableValue{TSource}"/>
    /// with type conversion. Replaces any existing binding for the same property.
    /// </summary>
    public void SetBinding<TProp, TSource>(
        MewProperty<TProp> property,
        ObservableValue<TSource> source,
        Func<TSource, TProp> convert,
        Func<TProp, TSource>? convertBack = null,
        BindingMode? mode = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(convert);
        ThrowIfReadOnly(property);

        PreparePropertyBinding(property.Id);

        var resolvedMode = mode ?? (property.BindsTwoWayByDefault ? BindingMode.TwoWay : BindingMode.OneWay);
        if (resolvedMode == BindingMode.TwoWay && convertBack == null)
        {
            resolvedMode = BindingMode.OneWay;
        }

        var binding = new MewPropertyBinding<TProp, TSource>(
            this, property, source, convert, convertBack, resolvedMode);
        ActivatePropertyBinding(property.Id, binding);
    }

    /// <summary>
    /// Binds a property to a reusable delegate-based path rooted at <paramref name="source"/>.
    /// Replaces any existing binding for the same property.
    /// </summary>
    public void SetBinding<TRoot, T>(
        MewProperty<T> property,
        TRoot source,
        BindingPath<TRoot, T> path,
        BindingMode? mode = null,
        T fallbackValue = default!)
        where TRoot : class
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(path);
        ThrowIfReadOnly(property);

        var resolvedMode = mode ?? (property.BindsTwoWayByDefault
            ? BindingMode.TwoWay
            : BindingMode.OneWay);
        if (resolvedMode == BindingMode.TwoWay && !path.CanWrite)
        {
            throw new ArgumentException(
                "A TwoWay BindingPath must end in a writable ObservableValue or MewProperty.",
                nameof(path));
        }

        PreparePropertyBinding(property.Id);

        var binding = new MewPropertyPathBinding<T, TRoot, T>(
            this,
            property,
            source,
            path,
            static value => value,
            static value => value,
            resolvedMode,
            fallbackValue);
        ActivatePropertyBinding(property.Id, binding);
    }

    /// <summary>
    /// Binds a property to a reusable delegate-based path with type conversion.
    /// Replaces any existing binding for the same property.
    /// </summary>
    public void SetBinding<TProp, TRoot, TSource>(
        MewProperty<TProp> property,
        TRoot source,
        BindingPath<TRoot, TSource> path,
        Func<TSource, TProp> convert,
        Func<TProp, TSource>? convertBack = null,
        BindingMode? mode = null,
        TProp fallbackValue = default!)
        where TRoot : class
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(convert);
        ThrowIfReadOnly(property);

        var resolvedMode = mode ?? (property.BindsTwoWayByDefault
            ? BindingMode.TwoWay
            : BindingMode.OneWay);
        if (resolvedMode == BindingMode.TwoWay && convertBack == null)
        {
            throw new ArgumentException(
                "A converted TwoWay BindingPath requires convertBack.",
                nameof(convertBack));
        }

        if (resolvedMode == BindingMode.TwoWay && !path.CanWrite)
        {
            throw new ArgumentException(
                "A TwoWay BindingPath must end in a writable ObservableValue or MewProperty.",
                nameof(path));
        }

        PreparePropertyBinding(property.Id);

        var binding = new MewPropertyPathBinding<TProp, TRoot, TSource>(
            this,
            property,
            source,
            path,
            convert,
            convertBack,
            resolvedMode,
            fallbackValue);
        ActivatePropertyBinding(property.Id, binding);
    }

    /// <summary>
    /// Binds a property to a single notifying property of <paramref name="source"/>. Omitting
    /// <paramref name="setter"/> makes the binding OneWay. Replaces any existing binding for the
    /// same property.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="getter"/> is not a single member access such as
    /// <c>x =&gt; x.Name</c>.
    /// </exception>
    public void SetBinding<TSource, T>(
        MewProperty<T> property,
        TSource source,
        Func<TSource, T> getter,
        Action<TSource, T>? setter = null,
        BindingMode? mode = null,
        [CallerArgumentExpression(nameof(getter))] string? getterExpression = null)
        where TSource : class, INotifyPropertyChanged
        => SetNotifyingBinding(property, source, getter, setter, mode, getterExpression, default!);

    /// <summary>
    /// Binds a property to a notifying property of <paramref name="source"/> and shows
    /// <paramref name="fallbackValue"/> while a null intermediate breaks the path. Omitting
    /// <paramref name="setter"/> makes the binding OneWay. Replaces any existing binding for the
    /// same property.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="getter"/> is not a single member access such as
    /// <c>x =&gt; x.Name</c> and the binding path generator did not rewrite it.
    /// </exception>
    public void SetBinding<TSource, T>(
        MewProperty<T> property,
        TSource source,
        Func<TSource, T> getter,
        T fallbackValue,
        Action<TSource, T>? setter = null,
        BindingMode? mode = null,
        [CallerArgumentExpression(nameof(getter))] string? getterExpression = null)
        where TSource : class, INotifyPropertyChanged
        => SetNotifyingBinding(
            property, source, getter, setter, mode, getterExpression, fallbackValue);

    private void SetNotifyingBinding<TSource, T>(
        MewProperty<T> property,
        TSource source,
        Func<TSource, T> getter,
        Action<TSource, T>? setter,
        BindingMode? mode,
        string? getterExpression,
        T fallbackValue)
        where TSource : class, INotifyPropertyChanged
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(source);

        var path = BindingPath.From<TSource>().ThenNotifying(getter, setter, getterExpression);

        var resolvedMode = mode ?? (property.BindsTwoWayByDefault
            ? BindingMode.TwoWay
            : BindingMode.OneWay);
        if (resolvedMode == BindingMode.TwoWay && setter == null)
        {
            throw new ArgumentException(BuildMissingSetterMessage(property), nameof(setter));
        }

        SetBinding(property, source, path, resolvedMode, fallbackValue);
    }

    /// <summary>
    /// Binds a property to a single notifying property of <paramref name="source"/> with type
    /// conversion. The binding is TwoWay only when both <paramref name="setter"/> and
    /// <paramref name="convertBack"/> are supplied.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="getter"/> is not a single member access such as
    /// <c>x =&gt; x.Name</c>.
    /// </exception>
    public void SetBinding<TProp, TSource, TValue>(
        MewProperty<TProp> property,
        TSource source,
        Func<TSource, TValue> getter,
        Func<TValue, TProp> convert,
        Action<TSource, TValue>? setter = null,
        Func<TProp, TValue>? convertBack = null,
        BindingMode? mode = null,
        [CallerArgumentExpression(nameof(getter))] string? getterExpression = null)
        where TSource : class, INotifyPropertyChanged
        => SetConvertedNotifyingBinding(
            property,
            source,
            getter,
            convert,
            setter,
            convertBack,
            mode,
            getterExpression,
            default!);

    /// <summary>
    /// Binds a property to a converted notifying property of <paramref name="source"/> and shows
    /// <paramref name="fallbackValue"/> while a null intermediate breaks the path. The binding is
    /// TwoWay only when both <paramref name="setter"/> and <paramref name="convertBack"/> are
    /// supplied.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="getter"/> is not a single member access such as
    /// <c>x =&gt; x.Name</c> and the binding path generator did not rewrite it.
    /// </exception>
    public void SetBinding<TProp, TSource, TValue>(
        MewProperty<TProp> property,
        TSource source,
        Func<TSource, TValue> getter,
        Func<TValue, TProp> convert,
        TProp fallbackValue,
        Action<TSource, TValue>? setter = null,
        Func<TProp, TValue>? convertBack = null,
        BindingMode? mode = null,
        [CallerArgumentExpression(nameof(getter))] string? getterExpression = null)
        where TSource : class, INotifyPropertyChanged
        => SetConvertedNotifyingBinding(
            property,
            source,
            getter,
            convert,
            setter,
            convertBack,
            mode,
            getterExpression,
            fallbackValue);

    private void SetConvertedNotifyingBinding<TProp, TSource, TValue>(
        MewProperty<TProp> property,
        TSource source,
        Func<TSource, TValue> getter,
        Func<TValue, TProp> convert,
        Action<TSource, TValue>? setter,
        Func<TProp, TValue>? convertBack,
        BindingMode? mode,
        string? getterExpression,
        TProp fallbackValue)
        where TSource : class, INotifyPropertyChanged
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(convert);

        var path = BindingPath.From<TSource>().ThenNotifying(getter, setter, getterExpression);

        var resolvedMode = mode ?? (property.BindsTwoWayByDefault
            ? BindingMode.TwoWay
            : BindingMode.OneWay);
        if (resolvedMode == BindingMode.TwoWay && setter == null)
        {
            throw new ArgumentException(BuildMissingSetterMessage(property), nameof(setter));
        }

        if (resolvedMode == BindingMode.TwoWay && convertBack == null)
        {
            resolvedMode = BindingMode.OneWay;
        }

        SetBinding(property, source, path, convert, convertBack, resolvedMode, fallbackValue);
    }

    /// <summary>
    /// Binds a property to an <see cref="ObservableValue{T}"/> reached through
    /// <paramref name="source"/>. The wrapper supplies the change notification, so
    /// <paramref name="source"/> need not raise property change events.
    /// </summary>
    public void SetBinding<TSource, T>(
        MewProperty<T> property,
        TSource source,
        Func<TSource, ObservableValue<T>> selector,
        BindingMode? mode = null)
        where TSource : class
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(selector);

        SetBinding(
            property,
            source,
            BindingPath.From<TSource>().Then(selector),
            mode,
            fallbackValue: default!);
    }

    private static string BuildMissingSetterMessage(MewProperty property)
        => $"A TwoWay binding to '{property.Name}' needs a way to write back. Pass a setter, "
            + "bind with BindingMode.OneWay, or build with an SDK new enough to run the MewUI "
            + "binding path generator, which writes the setter for you.";

    /// <summary>
    /// Removes the binding and its target value from the specified property, revealing the next
    /// lower value source.
    /// </summary>
    public void ClearBinding<T>(MewProperty<T> property)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (HasPropertyBinding(property.Id) || HasBindingTargetValue(property.Id))
        {
            BindingDiagnostics.ReportBindingClear(this, property);
        }

        var oldSource = PropertyStore.GetSource(property.Id);
        DisposeExistingBinding(property.Id);
        PropertyStore.ClearSource(property.Id, ValueSource.Binding);
        NotifyIfValueSourceChanged(property, oldSource);
    }

    /// <summary>
    /// Attaches a binding a control template made for one of its parts. Unlike an application binding it
    /// leaves the part's local value in place, which keeps winning over the bound value.
    /// </summary>
    internal void SetTemplateBinding(MewProperty property, IPropertyBinding binding)
    {
        ThrowIfReadOnly(property);
        DisposeExistingBinding(property.Id);
        ActivatePropertyBinding(property.Id, binding, keepsLocal: true);
    }

    /// <summary>
    /// Releases a binding attached by <see cref="SetTemplateBinding"/> and the value it supplied, unless
    /// another binding has replaced it since.
    /// </summary>
    internal void ClearTemplateBinding(MewProperty property, IPropertyBinding binding)
    {
        if (_propertyBindings != null &&
            _propertyBindings.TryGetValue(property.Id, out var current) &&
            ReferenceEquals(current, binding))
        {
            var oldSource = PropertyStore.GetSource(property.Id);
            DisposeExistingBinding(property.Id);
            PropertyStore.ClearSource(property.Id, ValueSource.Binding);
            NotifyIfValueSourceChanged(property, oldSource);
        }
        else
        {
            binding.Dispose();
        }
    }

    private static void ThrowIfReadOnly(MewProperty property)
    {
        if (property.IsReadOnly)
        {
            throw new InvalidOperationException(
                $"'{property.Name}' is a read-only property and cannot be bound externally.");
        }
    }

    internal bool HasPropertyBinding(int propertyId)
        => _propertyBindings?.ContainsKey(propertyId) == true;

    internal bool HasBindingTargetValue(int propertyId)
        => _propertyStore?.HasValue(propertyId, ValueSource.Binding) == true;

    internal BindingStateSnapshot? GetBindingState(int propertyId)
    {
        if (_bindingStates == null || !_bindingStates.TryGetValue(propertyId, out var state))
        {
            return null;
        }

        return new BindingStateSnapshot(
            state.HasCurrentCandidate,
            state.CurrentCandidate.Boxed,
            state.HasLastSuccessfulTargetValue,
            state.LastSuccessfulTargetValue.Boxed,
            state.Error);
    }

    internal PropertyValueTrace GetPropertyValueTrace(MewProperty property)
    {
        ArgumentNullException.ThrowIfNull(property);

        // Resolve inherited values through the same context path as GetValue before taking the
        // slot snapshot. This materializes the current Inherited candidate when one exists.
        _ = GetBindingValue(property);
        return PropertyStore.GetValueTrace(property, GetBindingState(property.Id));
    }

    internal void AddBindingErrorChangedCallback(int propertyId, Action<BindingError?> callback)
    {
        _bindingErrorChangedCallbacks ??= new Dictionary<int, Action<BindingError?>>(capacity: 2);
        if (_bindingErrorChangedCallbacks.TryGetValue(propertyId, out var existing))
            _bindingErrorChangedCallbacks[propertyId] = existing + callback;
        else
            _bindingErrorChangedCallbacks[propertyId] = callback;
    }

    internal void RemoveBindingErrorChangedCallback(int propertyId, Action<BindingError?> callback)
    {
        if (_bindingErrorChangedCallbacks?.TryGetValue(propertyId, out var existing) != true)
        {
            return;
        }

        var updated = existing - callback;
        if (updated == null)
            _bindingErrorChangedCallbacks.Remove(propertyId);
        else
            _bindingErrorChangedCallbacks[propertyId] = updated;
    }

    internal void ReportBindingError<T>(
        MewProperty<T> property,
        object? candidate,
        BindingStatus status,
        BindingErrorStage stage,
        Exception exception)
        => ReportBindingError(
            property.Id,
            candidate,
            new BindingError(status, stage, exception.Message, exception));

    internal void ReportBindingError(
        MewProperty property,
        object? candidate,
        BindingStatus status,
        BindingErrorStage stage,
        Exception exception)
        => ReportBindingError(
            property.Id,
            candidate,
            new BindingError(status, stage, exception.Message, exception));

    private void ReportBindingError(int propertyId, object? candidate, BindingError error)
    {
        if (_propertyBindings?.ContainsKey(propertyId) != true)
        {
            return;
        }

        var state = GetOrCreateBindingState(propertyId);
        state.HasCurrentCandidate = true;
        state.CurrentCandidate.Write(candidate);
        state.Error = error;
        NotifyBindingErrorChanged(propertyId, error);
    }

    private void RecordBindingCandidate<T>(int propertyId, T candidate)
    {
        if (_propertyBindings?.ContainsKey(propertyId) != true)
        {
            return;
        }

        var state = GetOrCreateBindingState(propertyId);
        state.HasCurrentCandidate = true;
        state.CurrentCandidate.Write(candidate);
    }

    private void RecordBindingSuccess<T>(int propertyId, T value)
    {
        if (_propertyBindings?.ContainsKey(propertyId) != true)
        {
            return;
        }

        var state = GetOrCreateBindingState(propertyId);
        bool hadError = state.Error != null;
        state.HasCurrentCandidate = true;
        state.CurrentCandidate.Write(value);
        state.HasLastSuccessfulTargetValue = true;
        state.LastSuccessfulTargetValue.Write(value);
        state.Error = null;
        if (hadError)
        {
            NotifyBindingErrorChanged(propertyId, null);
        }
    }

    private void RecordAppliedBindingValue<T>(MewProperty<T> property)
    {
        if (PropertyStore.HasValue(property.Id, ValueSource.Binding))
        {
            RecordBindingSuccess(property.Id, PropertyStore.GetTypedSourceValue(property, ValueSource.Binding));
        }
    }

    private void RecordAppliedBindingValue(MewProperty property)
    {
        // A change handler can replace the binding while its value is being applied.
        if (PropertyStore.HasValue(property.Id, ValueSource.Binding))
        {
            RecordBindingSuccess(property.Id, PropertyStore.GetSourceValue(property, ValueSource.Binding));
        }
    }

    private BindingRuntimeState GetOrCreateBindingState(int propertyId)
    {
        _bindingStates ??= new Dictionary<int, BindingRuntimeState>(capacity: 2);
        if (!_bindingStates.TryGetValue(propertyId, out var state))
        {
            state = new BindingRuntimeState();
            _bindingStates[propertyId] = state;
        }

        return state;
    }

    private void ClearBindingState(int propertyId)
    {
        if (_bindingStates?.Remove(propertyId, out var state) == true && state.Error != null)
        {
            NotifyBindingErrorChanged(propertyId, null);
        }
    }

    private void NotifyBindingErrorChanged(int propertyId, BindingError? error)
    {
        OnBindingErrorChanged(propertyId, error);

        if (_bindingErrorChangedCallbacks?.TryGetValue(propertyId, out var callback) == true)
        {
            callback(error);
        }
    }

    /// <summary>
    /// Allows framework types to project per-property binding failures into a higher-level state.
    /// </summary>
    internal virtual void OnBindingErrorChanged(int propertyId, BindingError? error)
    { }

    private void DisposeExistingBinding(int propertyId)
    {
        if (_propertyBindings?.TryGetValue(propertyId, out var old) == true)
        {
            _propertyBindings.Remove(propertyId);
            try { old.Dispose(); }
            catch { /* best-effort */ }
        }

        ClearBindingState(propertyId);
    }

    private void StorePropertyBinding(int propertyId, IPropertyBinding binding)
    {
        _propertyBindings ??= new Dictionary<int, IPropertyBinding>(capacity: 2);
        _propertyBindings[propertyId] = binding;
        GetOrCreateBindingState(propertyId);
    }

    private void RevealBindingValue(int propertyId)
    {
        var outerWrite = _write;
        _write = new PropertyWrite(MewPropertyRegistry.GetProperty(propertyId), isFromBinding: true, isWithinSupply: true);
        try
        {
            ClearSourceWithTransition(propertyId, ValueSource.Local);
        }
        finally
        {
            _write = outerWrite;
        }
    }

    private void ActivatePropertyBinding(int propertyId, IPropertyBinding binding, bool keepsLocal = false)
    {
        var oldSource = PropertyStore.GetSource(propertyId);
        StorePropertyBinding(propertyId, binding);
        try
        {
            binding.Initialize();
            if (!keepsLocal)
            {
                // Cleared after the binding has a value, so observers see one change and no default in between.
                RevealBindingValue(propertyId);
            }
        }
        catch
        {
            DisposeExistingBinding(propertyId);
            if (!keepsLocal)
            {
                PropertyStore.ClearSource(propertyId, ValueSource.Local);
            }

            PropertyStore.ClearSource(propertyId, ValueSource.Binding);
            throw;
        }

        if (MewPropertyRegistry.GetProperty(propertyId) is MewProperty property)
        {
            NotifyIfValueSourceChanged(property, oldSource);
        }
    }

    private void PreparePropertyBinding(int propertyId)
    {
        var property = MewPropertyRegistry.GetProperty(propertyId);
        if (property != null)
        {
            if (HasPropertyBinding(propertyId))
            {
                BindingDiagnostics.ReportBindingReplacement(this, property);
            }

            if (PropertyStore.HasValue(propertyId, ValueSource.Local))
            {
                BindingDiagnostics.ReportLocalReplacement(this, property);
            }
        }

        DisposeExistingBinding(propertyId);
    }

    /// <summary>
    /// Calls <paramref name="changed"/> with the new value whenever the effective value of a property changes, from any
    /// source: a direct set, a style, a binding, an animation, or an inherited value. It is not called on registration.
    /// </summary>
    /// <param name="property">The property to observe; a read-only one can be observed too.</param>
    /// <param name="changed">Receives the new effective value on the UI thread.</param>
    /// <returns>Ends the observation when disposed; disposing it again does nothing.</returns>
    /// <remarks>
    /// This object holds the callback, as it does an event handler, and the returned registration does not keep this
    /// object alive. A value that only follows another element's is better written as a property-to-property binding.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The call is not on the UI thread of a running application.</exception>
    public IDisposable ObserveProperty<T>(MewProperty<T> property, Action<T> changed)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(changed);
        ThrowIfNotOnUIThread();

        // Inherited changes reach only an object that has a store.
        _ = PropertyStore;
        Action callback = () => changed(GetValue(property));
        AddPropertyBindingCallback(property.Id, callback);
        return new PropertyObservation(this, property.Id, callback);
    }

    private static void ThrowIfNotOnUIThread()
    {
        var dispatcher = Application.IsRunning ? Application.Current.Dispatcher : null;
        if (dispatcher != null && !dispatcher.IsOnUIThread)
        {
            throw new InvalidOperationException("Properties can be observed on the UI thread only.");
        }
    }

    private sealed class PropertyObservation(MewObject owner, int propertyId, Action callback) : IDisposable
    {
        private readonly WeakReference<MewObject> _owner = new(owner);

        // Weak as well: the callback reads the owner, which holds it.
        private readonly WeakReference<Action> _callback = new(callback);
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            ThrowIfNotOnUIThread();
            _disposed = true;
            if (_owner.TryGetTarget(out var target) && _callback.TryGetTarget(out var registered))
            {
                target.RemovePropertyBindingCallback(propertyId, registered);
            }
        }
    }

    internal void AddPropertyBindingCallback(int propertyId, Action callback)
    {
        _propertyBindingCallbacks ??= new Dictionary<int, Action>(capacity: 2);
        if (_propertyBindingCallbacks.TryGetValue(propertyId, out var existing))
            _propertyBindingCallbacks[propertyId] = existing + callback;
        else
            _propertyBindingCallbacks[propertyId] = callback;
    }

    internal void RemovePropertyBindingCallback(int propertyId, Action callback)
    {
        if (_propertyBindingCallbacks != null && _propertyBindingCallbacks.TryGetValue(propertyId, out var existing))
        {
            var updated = existing - callback;
            if (updated == null)
                _propertyBindingCallbacks.Remove(propertyId);
            else
                _propertyBindingCallbacks[propertyId] = updated;
        }
    }

    // Returns the created entry so the caller can remove exactly this forward later,
    // even if another forward is later added for the same source property.
    internal PropertyForwardEntry AddPropertyForward(
        int sourcePropertyId,
        MewObject target,
        MewProperty targetProperty,
        ValueSource targetSource = ValueSource.Binding,
        Func<object?, object?>? convert = null)
    {
        _propertyForwards ??= new(capacity: 2);
        var entry = new PropertyForwardEntry(target, targetProperty, targetSource, convert);
        if (_propertyForwards.TryGetValue(sourcePropertyId, out var existing))
        {
            if (existing is List<PropertyForwardEntry> list)
                list.Add(entry);
            else
                _propertyForwards[sourcePropertyId] = new List<PropertyForwardEntry> { (PropertyForwardEntry)existing, entry };
        }
        else
        {
            _propertyForwards[sourcePropertyId] = entry;
        }

        return entry;
    }

    // Removes only the given entry, leaving any other forward registered for the same
    // source property id intact.
    internal void RemovePropertyForward(int sourcePropertyId, PropertyForwardEntry entry)
    {
        if (_propertyForwards == null || !_propertyForwards.TryGetValue(sourcePropertyId, out var existing))
            return;

        if (existing is List<PropertyForwardEntry> list)
        {
            list.Remove(entry);
            if (list.Count == 0)
                _propertyForwards.Remove(sourcePropertyId);
            else if (list.Count == 1)
                _propertyForwards[sourcePropertyId] = list[0];
        }
        else if (ReferenceEquals(existing, entry))
        {
            _propertyForwards.Remove(sourcePropertyId);
        }
    }

    /// <summary>
    /// Binds a <see cref="MewProperty{T}"/> on this object to a <see cref="MewProperty{T}"/> on a source object.
    /// When the source property changes, this object's binding value is updated without replacing
    /// a local value. Replaces any existing binding for the same property.
    /// </summary>
    /// <remarks>
    /// The default mode of <paramref name="property"/> applies; a read-only <paramref name="sourceProperty"/> is only
    /// read.
    /// </remarks>
    public void SetBinding<T>(MewProperty<T> property, MewObject source, MewProperty<T> sourceProperty)
        => SetBinding(property, source, sourceProperty, mode: null);

    /// <summary>
    /// Binds a <see cref="MewProperty{T}"/> on this object to a <see cref="MewProperty{T}"/> on a source object in the
    /// given mode. Replaces any existing binding for the same property.
    /// </summary>
    /// <param name="property">The property of this object to bind.</param>
    /// <param name="source">The object to follow.</param>
    /// <param name="sourceProperty">The property of <paramref name="source"/> to follow.</param>
    /// <param name="mode">
    /// Whether what the user enters here is written to <paramref name="source"/>. When null,
    /// <paramref name="property"/> decides, and a read-only <paramref name="sourceProperty"/> is only read.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="mode"/> is <see cref="BindingMode.TwoWay"/> and <paramref name="sourceProperty"/> is read-only.
    /// </exception>
    public void SetBinding<T>(
        MewProperty<T> property,
        MewObject source,
        MewProperty<T> sourceProperty,
        BindingMode? mode)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sourceProperty);
        ThrowIfReadOnly(property);
        var resolvedMode = ResolveObjectBindingMode(property, sourceProperty, mode);

        PreparePropertyBinding(property.Id);

        var binding = new MewObjectPropertyBinding<T>(this, property, source, sourceProperty, resolvedMode);
        ActivatePropertyBinding(property.Id, binding);
    }

    /// <summary>
    /// Binds a <see cref="MewProperty{TProp}"/> on this object to a <see cref="MewProperty{TSource}"/> on a source object
    /// with type conversion. Replaces any existing binding for the same property.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="mode"/> is <see cref="BindingMode.TwoWay"/> and <paramref name="sourceProperty"/> is read-only.
    /// </exception>
    public void SetBinding<TProp, TSource>(
        MewProperty<TProp> property,
        MewObject source,
        MewProperty<TSource> sourceProperty,
        Func<TSource, TProp> convert,
        Func<TProp, TSource>? convertBack = null,
        BindingMode? mode = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sourceProperty);
        ArgumentNullException.ThrowIfNull(convert);
        ThrowIfReadOnly(property);
        var resolvedMode = convertBack == null
            ? BindingMode.OneWay
            : ResolveObjectBindingMode(property, sourceProperty, mode);

        PreparePropertyBinding(property.Id);

        var binding = new MewObjectPropertyBinding<TProp, TSource>(
            this, property, source, sourceProperty, convert, convertBack, resolvedMode);
        ActivatePropertyBinding(property.Id, binding);
    }

    private static BindingMode ResolveObjectBindingMode(
        MewProperty property,
        MewProperty sourceProperty,
        BindingMode? mode)
    {
        if (mode == BindingMode.TwoWay && sourceProperty.IsReadOnly)
        {
            throw new ArgumentException(
                $"A TwoWay binding writes to its source, and '{sourceProperty.Name}' is a read-only property.",
                nameof(sourceProperty));
        }

        return mode ?? (property.BindsTwoWayByDefault && !sourceProperty.IsReadOnly
            ? BindingMode.TwoWay
            : BindingMode.OneWay);
    }

    /// <summary>
    /// Disposes all property bindings and forwards, as element disposal does.
    /// </summary>
    protected void DisposePropertyBindings()
    {
        if (_propertyBindings != null)
        {
            foreach (var kvp in _propertyBindings)
            {
                try { kvp.Value.Dispose(); }
                catch { /* best-effort */ }
            }

            _propertyBindings.Clear();
            _propertyBindings = null;
        }

        _bindingStates?.Clear();
        _bindingStates = null;

        _bindingErrorChangedCallbacks?.Clear();
        _bindingErrorChangedCallbacks = null;

        _propertyBindingCallbacks?.Clear();
        _propertyBindingCallbacks = null;

        _propertyForwards?.Clear();
        _propertyForwards = null;
    }

    /// <summary>
    /// The property being written, or null for a current value; whether its binding supplies the value; and whether
    /// all of it happens while a binding of the same object supplies one.
    /// </summary>
    private readonly struct PropertyWrite(MewProperty? property, bool isFromBinding, bool isWithinSupply)
    {
        public MewProperty? Property { get; } = property;

        public bool IsFromBinding { get; } = isFromBinding;

        public bool IsWithinSupply { get; } = isWithinSupply;

        /// <summary>A write that input, an assignment or a current value makes during this one.</summary>
        public PropertyWrite Then(MewProperty? property) => new(property, isFromBinding: false, IsWithinSupply);
    }

    private sealed class BindingRuntimeState
    {
        public bool HasCurrentCandidate;
        internal PropertyValueStorage CurrentCandidate;
        public bool HasLastSuccessfulTargetValue;
        internal PropertyValueStorage LastSuccessfulTargetValue;
        public BindingError? Error;
    }

    /// <summary>Commits a value an automation client set, the way the control commits a user's change.</summary>
    internal void CommitFromAutomation<T>(MewProperty<T> property, T value) => CommitTargetValue(property, value);

    /// <summary>
    /// Commits a value a binding on another object carried back, the way this object commits a user's change: a binding
    /// on the property stays and passes the value on.
    /// </summary>
    internal void CommitFromBinding<T>(MewProperty<T> property, T value) => CommitTargetValue(property, value);
}

/// <summary>
/// Stores the target of a MewProperty-to-MewProperty binding forward.
/// </summary>
internal sealed class PropertyForwardEntry
{
    private readonly WeakReference<MewObject> _target;
    private readonly Func<object?, object?>? _convert;

    public PropertyForwardEntry(
        MewObject target,
        MewProperty targetProperty,
        ValueSource targetSource,
        Func<object?, object?>? convert = null)
    {
        _target = new WeakReference<MewObject>(target);
        TargetProperty = targetProperty;
        TargetSource = targetSource;
        _convert = convert;
    }

    public MewProperty TargetProperty { get; }

    public ValueSource TargetSource { get; }

    public bool TryGetTarget(out MewObject target) => _target.TryGetTarget(out target!);

    internal void UpdateTarget<T>(MewObject target, T value)
    {
        if (_convert == null && TargetSource == ValueSource.Binding && TargetProperty is MewProperty<T> typed)
            target.ApplyBindingTargetValue(typed, value);
        else
            UpdateBoxedTarget(target, value);
    }

    private void UpdateBoxedTarget(MewObject target, object? value)
    {
        if (_convert != null)
        {
            value = _convert(value);
        }

        if (TargetSource == ValueSource.Binding)
            target.ApplyBindingTargetValue(TargetProperty, value);
        else
            target.PropertyStore.SetValue(TargetProperty, value, TargetSource);
    }
}
