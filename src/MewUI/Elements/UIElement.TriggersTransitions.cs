using System.Diagnostics;

namespace Aprillz.MewUI.Controls;

// Element triggers and transitions: conditional values and animated changes owned by the element
// instance, independent of the Style system, so they work on elements that are not controls
// (Image, TextBlock, shapes).
public abstract partial class UIElement
{
    // Declarations are snapshotted on assignment: in-place mutation of the caller's collection is
    // never observed, so validation and observer wiring happen in exactly one place (the setter).
    private Transition[]? _elementTransitions;
    private ElementTrigger[]? _elementTriggers;
    // Ids of the properties the conditions and the setters read; the evaluation callback is registered on them, for symmetric removal.
    private List<int>? _observedTriggerPropertyIds;
    private Dictionary<int, ResolvedElementTriggerValue>? _appliedTriggerValues;
    private Dictionary<int, ResolvedElementTriggerValue>? _nextTriggerValues;
    private Action? _evaluateTriggersCallback;
    private bool _evaluatingElementTriggers;
    private bool _elementTriggerReevalPending;
    // The window's completed pass count when this element entered the window or was given another item to show.
    private uint _transitionsHeldAt;

    /// <summary>
    /// Gets or sets the transitions owned by this element; the list is snapshotted on assignment,
    /// so assign a new list to change the set.
    /// </summary>
    /// <remarks>
    /// A registered property animates on every external value change (a direct set, a binding push,
    /// or an element trigger) made after the element was first laid out in its window, unlike a style
    /// transition, which only animates style-resolved changes. Later entries win for the same property.
    /// </remarks>
    [FluentExcluded("Configured through the Transition builder")]
    public IReadOnlyList<Transition>? Transitions
    {
        get => _elementTransitions;
        set
        {
            _elementTransitions = value == null ? null : [.. value];
            if (value != null)
            {
                // The hook stays installed once set: with no registered transition it declines
                // every write, so an emptied list costs one lookup per set, not a stale animation.
                PropertyStore.AnimateSetCallback ??= TryAnimateExternalSet;
            }
        }
    }

    /// <summary>
    /// Gets or sets the conditional values owned by this element; the list is snapshotted and
    /// validated on assignment, so assign a new list to change the set.
    /// </summary>
    /// <remarks>
    /// While a trigger's condition property equals its value, its setters apply above style values;
    /// leaving the condition removes them, revealing whatever is underneath. Later triggers win for
    /// the same target property. Style state triggers remain in the Style slot, so these values
    /// keep their independent, higher-priority ElementTrigger slot on controls as well as
    /// non-control elements.
    /// </remarks>
    [FluentExcluded("Configured through the trigger builders")]
    public IReadOnlyList<ElementTrigger>? Triggers
    {
        get => _elementTriggers;
        set
        {
            ElementTrigger[]? snapshot = value == null ? null : [.. value];
            ValidateElementTriggers(snapshot);
            DetachTriggerObservers();
            _elementTriggers = snapshot;
            if (snapshot != null)
            {
                PropertyStore.AnimateSetCallback ??= TryAnimateExternalSet;
                AttachTriggerObservers();
            }
            EvaluateElementTriggers();
        }
    }

    private void ValidateElementTriggers(ElementTrigger[]? triggers)
    {
        if (triggers == null)
        {
            return;
        }

        List<SetterBase>? readers = null;
        for (int i = 0; i < triggers.Length; i++)
        {
            var trigger = triggers[i];

            if (!IsAssignableToProperty(trigger.Property, trigger.Value))
            {
                throw new ArgumentException(
                    $"Element trigger condition value for '{trigger.Property.Name}' is not compatible with {trigger.Property.ValueType.Name}.");
            }

            for (int j = 0; j < trigger.Setters.Count; j++)
            {
                var setter = trigger.Setters[j];
                if (setter is UnsetSetter)
                {
                    throw new ArgumentException(
                        $"Element triggers cannot contain {setter.GetType().Name}: there is no style candidate to unset.");
                }

                if (setter is Setter { TargetName: not null })
                {
                    throw new ArgumentException(
                        "Element triggers cannot contain a setter with a target name: only a style reaches the elements of a template.");
                }

                if (setter.Property.IsReadOnly)
                {
                    throw new ArgumentException(
                        $"Element trigger setters cannot target read-only property '{setter.Property.Name}'.");
                }

                if (setter.SourceProperty != null)
                {
                    (readers ??= new()).Add(setter);
                }
                else if (setter.ThemeResolver == null && !IsAssignableToProperty(setter.Property, setter.Value))
                {
                    throw new ArgumentException(
                        $"Element trigger setter value for '{setter.Property.Name}' is not compatible with {setter.Property.ValueType.Name}.");
                }

                // A setter whose target is also some trigger's condition would re-enter evaluation:
                // self and mutual references oscillate, chains hide ordering. All are declarable
                // without the indirection (condition the later trigger on the original cause).
                for (int k = 0; k < triggers.Length; k++)
                {
                    if (triggers[k].Property.Id == setter.Property.Id)
                    {
                        throw new ArgumentException(
                            $"Element trigger setter targets '{setter.Property.Name}', which another trigger in the same list uses as its condition. Condition the dependent trigger on the original cause instead.");
                    }
                }

                if (HasPropertyBinding(setter.Property.Id))
                {
                    // Well-defined by tier priority (the trigger value hides the bound one, which stays
                    // preserved underneath), but usually not what the author meant.
                    Debug.WriteLine(
                        $"MewUI: '{setter.Property.Name}' on {GetType().Name} has both a binding and an element trigger; the trigger value hides the bound one while its condition holds.");
                }
            }
        }

        var circular = readers == null ? null : SetterSources.FindCircle(readers);
        if (circular != null)
        {
            throw new ArgumentException(
                $"The setters of the element triggers read each other in a circle through '{circular.Name}'.");
        }
    }

    private static bool IsAssignableToProperty(MewProperty property, object? value)
    {
        if (value == null)
        {
            // Null is a value only for reference types and Nullable<T>.
            return !property.ValueType.IsValueType || Nullable.GetUnderlyingType(property.ValueType) != null;
        }

        return property.ValueType.IsInstanceOfType(value);
    }

    private void AttachTriggerObservers()
    {
        var triggers = _elementTriggers;
        if (triggers == null)
        {
            return;
        }

        _evaluateTriggersCallback ??= EvaluateElementTriggers;
        _observedTriggerPropertyIds ??= new List<int>(capacity: 2);
        for (int i = 0; i < triggers.Length; i++)
        {
            ObserveTriggerProperty(triggers[i].Property.Id, _observedTriggerPropertyIds, _evaluateTriggersCallback);
            var setters = triggers[i].Setters;
            for (int j = 0; j < setters.Count; j++)
            {
                if (setters[j].SourceProperty is MewProperty source)
                {
                    ObserveTriggerProperty(source.Id, _observedTriggerPropertyIds, _evaluateTriggersCallback);
                }
            }
        }
    }

    private void ObserveTriggerProperty(int propertyId, List<int> observed, Action callback)
    {
        if (!observed.Contains(propertyId))
        {
            observed.Add(propertyId);
            AddPropertyBindingCallback(propertyId, callback);
        }
    }

    private void DetachTriggerObservers()
    {
        if (_observedTriggerPropertyIds == null || _evaluateTriggersCallback == null)
        {
            return;
        }

        for (int i = 0; i < _observedTriggerPropertyIds.Count; i++)
        {
            RemovePropertyBindingCallback(_observedTriggerPropertyIds[i], _evaluateTriggersCallback);
        }
        _observedTriggerPropertyIds.Clear();
    }

    /// <summary>
    /// Re-applies the trigger set from current condition values. Runs when a condition property
    /// changes and when the theme changes (theme-resolver setters resolve against the new theme).
    /// In-list feedback is a configuration error (validated at assignment); reentry through
    /// external feedback (an observer of a setter property writing a condition property back) is
    /// merged into one extra pass, with a small cap as a runaway stop.
    /// </summary>
    internal void EvaluateElementTriggers()
    {
        if (_evaluatingElementTriggers)
        {
            _elementTriggerReevalPending = true;
            return;
        }

        _evaluatingElementTriggers = true;
        try
        {
            const int MAX_MERGED_PASSES = 4;
            int pass = 0;
            do
            {
                _elementTriggerReevalPending = false;
                EvaluateElementTriggersCore();
            }
            while (_elementTriggerReevalPending && ++pass < MAX_MERGED_PASSES);

            if (_elementTriggerReevalPending)
            {
                Debug.WriteLine(
                    $"MewUI: element trigger evaluation on {GetType().Name} did not settle after {MAX_MERGED_PASSES} passes; external feedback keeps rewriting a condition property.");
            }
        }
        finally
        {
            _evaluatingElementTriggers = false;
            _elementTriggerReevalPending = false;
        }
    }

    private void EvaluateElementTriggersCore()
    {
        var triggers = _elementTriggers;
        if (triggers == null && _appliedTriggerValues == null)
        {
            return;
        }

        _nextTriggerValues ??= new Dictionary<int, ResolvedElementTriggerValue>(capacity: 2);
        _nextTriggerValues.Clear();
        var theme = (this as FrameworkElement)?.ThemeInternal;
        List<Setter>? readers = null;

        // Later matching triggers overwrite earlier ones per property: declaration order, no specificity.
        if (triggers != null)
        {
            for (int i = 0; i < triggers.Length; i++)
            {
                var trigger = triggers[i];
                if (!trigger.Matches(GetBindingValue(trigger.Property)))
                {
                    continue;
                }

                for (int j = 0; j < trigger.Setters.Count; j++)
                {
                    var setter = trigger.Setters[j];
                    if (setter.ThemeResolver != null && theme == null)
                    {
                        continue;
                    }

                    if (setter is Setter declared && (readers != null || setter.SourceProperty != null))
                    {
                        SetterSources.Declare(readers ??= new(), declared);
                    }

                    object value = setter.SourceProperty == null
                        ? setter.ResolveValue(theme!, this)
                        : SetterSources.Unresolved;
                    _nextTriggerValues[setter.Property.Id] = new ResolvedElementTriggerValue(setter.Property, value);
                }
            }
        }

        if (_appliedTriggerValues != null)
        {
            foreach (var pair in _appliedTriggerValues)
            {
                if (!_nextTriggerValues.ContainsKey(pair.Key))
                {
                    ClearSourceWithTransition(pair.Key, ValueSource.ElementTrigger);
                }
            }
        }

        foreach (var pair in _nextTriggerValues)
        {
            if (!ReferenceEquals(pair.Value.Value, SetterSources.Unresolved))
            {
                ApplyTriggerValue(pair.Value);
            }
        }

        if (readers != null)
        {
            SetterSources.Order(readers);
            for (int i = 0; i < readers.Count; i++)
            {
                var property = readers[i].Property;
                bool animates = FindElementTransition(property.Id) != null;
                var resolved = new ResolvedElementTriggerValue(
                    property, readers[i].ResolveValue(theme!, this, settled: animates));
                _nextTriggerValues[property.Id] = resolved;
                ApplyTriggerValue(resolved);
            }
        }

        (_appliedTriggerValues, _nextTriggerValues) =
            (_nextTriggerValues, _appliedTriggerValues);
    }

    private readonly record struct ResolvedElementTriggerValue(MewProperty Property, object Value)
    {
        public override string ToString() => nameof(ResolvedElementTriggerValue);
    }

    private void ApplyTriggerValue(ResolvedElementTriggerValue next)
    {
        if (_appliedTriggerValues != null &&
            _appliedTriggerValues.TryGetValue(next.Property.Id, out var applied) &&
            Equals(applied.Value, next.Value))
        {
            return;
        }

        if (!TryAnimateExternalSet(next.Property, next.Value, ValueSource.ElementTrigger))
        {
            PropertyStore.SetElementTrigger(next.Property, next.Value);
        }
    }

    private protected override void ClearSourceWithTransition(int propertyId, ValueSource source)
    {
        var property = MewPropertyRegistry.GetProperty(propertyId);
        var transition = FindElementTransition(propertyId);
        if (property == null || transition == null)
        {
            base.ClearSourceWithTransition(propertyId, source);
            return;
        }

        object? from = PropertyStore.GetCurrentVisualValue(propertyId) ?? GetBindingValue(property);
        var mutation = PropertyStore.ClearSource(propertyId, source);
        if (mutation.IsEffectiveChange && from != null && mutation.NewValue != null)
        {
            StartTransition(property, from, mutation.NewValue, transition);
        }
    }

    private bool TryAnimateExternalSet(MewProperty property, object value, ValueSource source)
    {
        var transition = FindElementTransition(property.Id);
        if (transition == null)
        {
            return false;
        }

        object? from = PropertyStore.GetCurrentVisualValue(property.Id) ?? GetBindingValue(property);
        var mutation = PropertyStore.SetValue(property, value, source);
        if (!mutation.IsEffectiveChange)
        {
            return true;
        }

        if (from != null && mutation.NewValue != null)
        {
            StartTransition(property, from, mutation.NewValue, transition);
        }
        return true;
    }

    /// <summary>
    /// Shows a value that already took effect moving from the old one. Until the window completes an update pass
    /// with the element in it, or with the item it was given last, there is no shown look to move from and the
    /// value appears at once.
    /// </summary>
    private protected void StartTransition(MewProperty property, object from, object to, Transition transition)
    {
        if (FindVisualRoot() is Window window && window.CompletedPassCount != _transitionsHeldAt)
        {
            Animator.AnimateFromTo(property, from, to, transition);
        }
    }

    /// <summary>
    /// Ends the transitions under <paramref name="root"/> and starts none there until its window completes the next
    /// update pass; called when the tree enters the window or is about to show another item.
    /// </summary>
    internal static void HoldTransitionsUnder(Element root)
    {
        if (root.FindVisualRoot() is Window)
        {
            // Rows are given other items on every scroll step, so nothing is captured here.
            VisualTree.Visit(root, static element => (element as UIElement)?.HoldTransitions());
        }
    }

    /// <summary>
    /// Whether this element, and with it everything under it, has been held since the window completed that many passes.
    /// </summary>
    internal bool HoldsTransitionsSince(Window window, uint completedPassCount)
        => _transitionsHeldAt == completedPassCount && FindVisualRoot() == window;

    private void HoldTransitions()
    {
        // Held first: ending an animation tells the observers of the value, which would start the next one.
        if (FindVisualRoot() is Window window)
        {
            _transitionsHeldAt = window.CompletedPassCount;
        }

        StopAllPropertyAnimations();
    }

    private Transition? FindElementTransition(int propertyId)
    {
        var transitions = _elementTransitions;
        if (transitions == null)
        {
            return null;
        }

        for (int i = transitions.Length - 1; i >= 0; i--)
        {
            if (transitions[i].Property.Id == propertyId)
            {
                return transitions[i];
            }
        }

        return null;
    }
}
