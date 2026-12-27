using Aprillz.MewUI.Controls;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Aprillz.MewUI;

/// <summary>
/// Defines default and state-conditional property values for a control type.
/// </summary>
/// <remarks>
/// All members are init-only, so a style cannot change after construction; it is validated when a
/// sheet or control first uses it live.
/// </remarks>
public sealed class Style
{
    private static readonly object _freezeGate = new();
    private Style? _basedOn;
    private IReadOnlyList<SetterBase> _setters = [];
    private IReadOnlyList<StateTrigger> _triggers = [];
    private IReadOnlyList<Transition> _transitions = [];
    private int[] _conditionPropertyIds = [];
    private int[] _sourcePropertyIds = [];
    private bool _isFrozen;

    /// <summary>The default styles owners built from this style as the look of an element, newest first.</summary>
    internal LayeredLook? LayeredLooks { get; set; }

    /// <summary>
    /// Gets whether this application style completely replaces the framework default style; the style's
    /// own <see cref="BasedOn"/> chain is still applied.
    /// </summary>
    public bool OverridesDefaultStyle { get; init; }

    /// <summary>Gets whether a default style registration produced this style or a style based on it.</summary>
    internal bool IsDefaultStyle { get; private set; }

    /// <summary>Marks this style and the styles it is based on as part of the default look.</summary>
    internal void MarkAsDefaultStyle()
    {
        for (var style = this; style != null && !style.IsDefaultStyle; style = style._basedOn)
        {
            style.IsDefaultStyle = true;
        }
    }

    /// <summary>
    /// Gets the default theme style for a control type known only at run time, or null when none is
    /// registered; throws <see cref="ArgumentException"/> when the type does not derive from <see cref="FrameworkElement"/>.
    /// </summary>
    [RequiresUnreferencedCode(
        "Dynamic style lookup runs the target control's static constructor. Use ForType<T>() when the control type is known statically.")]
    public static Style? ForType(Type controlType)
    {
        ArgumentNullException.ThrowIfNull(controlType);
        if (!typeof(FrameworkElement).IsAssignableFrom(controlType))
        {
            throw new ArgumentException(
                $"Style target type '{controlType.FullName}' must derive from FrameworkElement.",
                nameof(controlType));
        }

        RuntimeHelpers.RunClassConstructor(controlType.TypeHandle);
        return DefaultStyles.GetStyle(controlType);
    }

    /// <summary>
    /// Gets the default theme style for <typeparamref name="T"/>, or null when none is registered.
    /// </summary>
    public static Style? ForType<T>()
        where T : FrameworkElement
    {
        EnsureDefaultStyleRegistration<T>();
        return DefaultStyles.GetStyle(typeof(T));
    }

    /// <summary>
    /// Creates a style that explicitly extends the nearest framework default style for <typeparamref name="T"/>.
    /// </summary>
    /// <remarks>
    /// This does not change ordinary <see cref="Style"/> or <see cref="StyleSheet"/> lookup.
    /// </remarks>
    public static Style DeriveFromDefault<
        T>(
        IReadOnlyList<SetterBase>? setters = null,
        IReadOnlyList<StateTrigger>? triggers = null,
        IReadOnlyList<Transition>? transitions = null)
        where T : FrameworkElement
    {
        Type targetType = typeof(T);
        EnsureDefaultStyleRegistration<T>();
        if (typeof(Control).IsAssignableFrom(targetType))
        {
            DefaultStyles.EnsureRegistered<Control>(DefaultStyles.CreateControlBaseStyle);
        }

        return DeriveFromRegisteredDefault(targetType, setters, triggers, transitions);
    }

    internal static Style DeriveFromRegisteredDefault(
        Type targetType,
        IReadOnlyList<SetterBase>? setters = null,
        IReadOnlyList<StateTrigger>? triggers = null,
        IReadOnlyList<Transition>? transitions = null)
    {
        Style? defaultStyle = null;
        for (Type? candidate = targetType;
             candidate != null && typeof(FrameworkElement).IsAssignableFrom(candidate);
             candidate = candidate.BaseType)
        {
            defaultStyle = DefaultStyles.GetStyle(candidate);
            if (defaultStyle != null)
            {
                break;
            }
        }

        if (defaultStyle == null)
        {
            throw new InvalidOperationException(
                $"No framework default style is available for control type '{targetType.FullName}'.");
        }

        return new Style(targetType)
        {
            BasedOn = defaultStyle,
            Setters = setters ?? [],
            Triggers = triggers ?? [],
            Transitions = transitions ?? [],
        };
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2059",
        Justification = "The generic control type is statically reachable and owns its default-style registration in its static constructor.")]
    private static void EnsureDefaultStyleRegistration<T>() where T : FrameworkElement
        => RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);

    /// <summary>
    /// Gets the target control type this style applies to.
    /// </summary>
    public Type TargetType { get; }

    /// <summary>
    /// Gets the parent style that properties not defined in this style fall through to.
    /// </summary>
    public Style? BasedOn
    {
        get => _basedOn;
        init => _basedOn = value;
    }

    /// <summary>
    /// Gets the base setters, which a matching trigger of this style or a matching state trigger of the default style replaces.
    /// </summary>
    public IReadOnlyList<SetterBase> Setters
    {
        get => _setters;
        init => _setters = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Gets the state-conditional triggers, evaluated in declaration order so that for each property the
    /// last matching declaration wins.
    /// </summary>
    public IReadOnlyList<StateTrigger> Triggers
    {
        get => _triggers;
        init => _triggers = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Gets the transitions that animate property changes from this style's setters and triggers.
    /// </summary>
    /// <remarks>
    /// Looked up through <see cref="FindTransition"/>, which walks the <see cref="BasedOn"/> chain.
    /// </remarks>
    public IReadOnlyList<Transition> Transitions
    {
        get => _transitions;
        init => _transitions = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Creates a style for <paramref name="targetType"/>; throws <see cref="ArgumentException"/> when the
    /// type does not derive from <see cref="FrameworkElement"/>.
    /// </summary>
    public Style(Type targetType)
    {
        ArgumentNullException.ThrowIfNull(targetType);
        if (!typeof(FrameworkElement).IsAssignableFrom(targetType))
        {
            throw new ArgumentException(
                $"Style target type '{targetType.FullName}' must derive from FrameworkElement.",
                nameof(targetType));
        }

        TargetType = targetType;
    }

    /// <summary>
    /// Finds the transition for the property with the given <see cref="MewProperty.Id"/>, walking the
    /// <see cref="BasedOn"/> chain; null when none.
    /// </summary>
    public Transition? FindTransition(int propertyId)
    {
        for (int i = Transitions.Count - 1; i >= 0; i--)
        {
            if (Transitions[i].Property.Id == propertyId)
                return Transitions[i];
        }

        return BasedOn?.FindTransition(propertyId);
    }

    internal void Freeze()
    {
        if (_isFrozen)
        {
            return;
        }

        lock (_freezeGate)
        {
            if (_isFrozen)
            {
                return;
            }

            FreezeCore(new HashSet<Style>());
        }
    }

    private void FreezeCore(HashSet<Style> visiting)
    {
        if (_isFrozen)
        {
            return;
        }

        if (!visiting.Add(this))
        {
            throw new InvalidOperationException(
                $"A BasedOn cycle was found while freezing the style targeting '{TargetType.FullName}'.");
        }

        try
        {
            if (_basedOn != null)
            {
                if (!_basedOn.TargetType.IsAssignableFrom(TargetType))
                {
                    throw new InvalidOperationException(
                        $"Style targeting '{TargetType.FullName}' cannot be based on a style targeting " +
                        $"'{_basedOn.TargetType.FullName}'.");
                }

                _basedOn.FreezeCore(visiting);
            }

            var setters = ArrayCopy.From(_setters);
            var triggers = ArrayCopy.From(_triggers);
            var transitions = ArrayCopy.From(_transitions);

            ValidateSetters(setters, "Style.Setters");

            const VisualStateFlags definedFlags =
                VisualStateFlags.Enabled |
                VisualStateFlags.Hot |
                VisualStateFlags.Focused |
                VisualStateFlags.Pressed |
                VisualStateFlags.Checked |
                VisualStateFlags.Indeterminate |
                VisualStateFlags.Active |
                VisualStateFlags.Selected |
                VisualStateFlags.ReadOnly |
                VisualStateFlags.Invalid |
                VisualStateFlags.FocusVisible |
                VisualStateFlags.OnBackdrop;

            for (int i = 0; i < triggers.Length; i++)
            {
                var trigger = triggers[i] ?? throw new InvalidOperationException(
                    $"Style.Triggers[{i}] cannot be null.");
                var usedFlags = trigger.Match | trigger.Exclude;
                if ((usedFlags & ~definedFlags) != 0)
                {
                    throw new InvalidOperationException(
                        $"Style.Triggers[{i}] uses undefined VisualStateFlags bits: " +
                        $"0x{(uint)(usedFlags & ~definedFlags):X8}.");
                }

                if ((trigger.Match & trigger.Exclude) != 0)
                {
                    throw new InvalidOperationException(
                        $"Style.Triggers[{i}] requires and excludes the same visual state flags.");
                }

                if ((trigger.MatchCustom & trigger.ExcludeCustom) != 0)
                {
                    throw new InvalidOperationException(
                        $"Style.Triggers[{i}] requires and excludes the same control-defined state bits: " +
                        $"0x{trigger.MatchCustom & trigger.ExcludeCustom:X8}.");
                }

                ValidateSetters(trigger.SnapshotSetters(), $"Style.Triggers[{i}].Setters");
                ValidateTransitions(trigger.SnapshotTransitions(), $"Style.Triggers[{i}].Transitions");
                ValidateConditions(trigger.SnapshotConditions(), $"Style.Triggers[{i}].Conditions");
            }

            ValidateTransitions(transitions, "Style.Transitions");

            var conditionPropertyIds = CollectConditionPropertyIds(triggers, _basedOn);
            var sourcePropertyIds = CollectSourcePropertyIds(setters, triggers, _basedOn);
            if (sourcePropertyIds.Length == 0)
            {
                ValidateConditionTargets(conditionPropertyIds, triggers);
            }
            else
            {
                var boundSetters = CollectBoundSetters(setters, _basedOn);
                ValidateConditionTargets(AddSourcesOfConditions(conditionPropertyIds, boundSetters), triggers);
                ValidateSourceCircles(boundSetters, triggers);
            }

            _setters = setters;
            _triggers = triggers;
            _transitions = transitions;
            _conditionPropertyIds = conditionPropertyIds;
            _sourcePropertyIds = sourcePropertyIds;
            _isFrozen = true;
        }
        finally
        {
            visiting.Remove(this);
        }
    }

    /// <summary>The ids of the properties the triggers of this style and its <see cref="BasedOn"/> chain compare.</summary>
    internal int[] ConditionPropertyIds => _conditionPropertyIds;

    /// <summary>The ids of the properties the setters of this style and its <see cref="BasedOn"/> chain read.</summary>
    internal int[] SourcePropertyIds => _sourcePropertyIds;

    private void ValidateConditions(PropertyCondition[] conditions, string location)
    {
        for (int i = 0; i < conditions.Length; i++)
        {
            var condition = conditions[i] ?? throw new InvalidOperationException(
                $"{location}[{i}] cannot be null.");
            ValidatePropertyOwner(condition.Property, $"{location}[{i}]");
            if (!IsCompatibleValue(condition.Property.ValueType, condition.Value))
            {
                throw new InvalidOperationException(
                    $"{location}[{i}] compares a value incompatible with property " +
                    $"'{condition.Property.OwnerType.FullName}.{condition.Property.Name}' " +
                    $"({condition.Property.ValueType.FullName}).");
            }
        }
    }

    private static int[] CollectConditionPropertyIds(StateTrigger[] triggers, Style? basedOn)
    {
        var ids = new List<int>(basedOn?._conditionPropertyIds ?? []);
        for (int i = 0; i < triggers.Length; i++)
        {
            var conditions = triggers[i].Conditions;
            for (int j = 0; j < conditions.Count; j++)
            {
                if (!ids.Contains(conditions[j].Property.Id))
                {
                    ids.Add(conditions[j].Property.Id);
                }
            }
        }

        return ids.Count == 0 ? [] : ids.ToArray();
    }

    private static int[] CollectSourcePropertyIds(SetterBase[] setters, StateTrigger[] triggers, Style? basedOn)
    {
        List<int>? ids = null;
        AddSourcePropertyIds(setters, ref ids);
        for (int i = 0; i < triggers.Length; i++)
        {
            AddSourcePropertyIds(triggers[i].Setters, ref ids);
        }

        int[] inherited = basedOn?._sourcePropertyIds ?? [];
        if (ids == null)
        {
            return inherited;
        }

        for (int i = 0; i < inherited.Length; i++)
        {
            if (!ids.Contains(inherited[i]))
            {
                ids.Add(inherited[i]);
            }
        }

        return ids.ToArray();
    }

    private static void AddSourcePropertyIds(IReadOnlyList<SetterBase> setters, ref List<int>? ids)
    {
        for (int i = 0; i < setters.Count; i++)
        {
            var source = setters[i].SourceProperty;
            if (source != null && ids?.Contains(source.Id) != true)
            {
                (ids ??= new()).Add(source.Id);
            }
        }
    }

    /// <summary>
    /// The setters outside triggers that read a property for the styled element itself, without those a derived style
    /// replaces or unsets.
    /// </summary>
    private static List<SetterBase> CollectBoundSetters(SetterBase[] setters, Style? basedOn)
    {
        var bound = new List<SetterBase>();
        var decided = new HashSet<int>();
        IReadOnlyList<SetterBase>? current = setters;
        for (var next = basedOn; current != null; current = next?._setters, next = next?._basedOn)
        {
            for (int i = current.Count - 1; i >= 0; i--)
            {
                if (current[i] is not Setter { TargetName: not null } && decided.Add(current[i].Property.Id) &&
                    current[i].SourceProperty != null)
                {
                    bound.Add(current[i]);
                }
            }
        }

        return bound;
    }

    /// <summary>A condition on a property a setter keeps at the value of another one depends on that one as well.</summary>
    private static int[] AddSourcesOfConditions(int[] conditionPropertyIds, List<SetterBase> boundSetters)
    {
        if (conditionPropertyIds.Length == 0 || boundSetters.Count == 0)
        {
            return conditionPropertyIds;
        }

        var ids = new List<int>(conditionPropertyIds);
        for (int i = 0; i < ids.Count; i++)
        {
            for (int j = 0; j < boundSetters.Count; j++)
            {
                if (boundSetters[j].Property.Id == ids[i] && !ids.Contains(boundSetters[j].SourceProperty!.Id))
                {
                    ids.Add(boundSetters[j].SourceProperty!.Id);
                }
            }
        }

        return ids.ToArray();
    }

    /// <summary>
    /// Throws when setters of the chain read each other in a circle. Any trigger may match together with any other.
    /// </summary>
    private void ValidateSourceCircles(List<SetterBase> boundSetters, StateTrigger[] triggers)
    {
        var bound = new List<SetterBase>(boundSetters);
        for (var style = this; style != null; style = style._basedOn)
        {
            var styleTriggers = ReferenceEquals(style, this) ? triggers : (IReadOnlyList<StateTrigger>)style._triggers;
            for (int i = 0; i < styleTriggers.Count; i++)
            {
                SetterSources.AddReaders(styleTriggers[i].Setters, bound);
            }
        }

        var circular = SetterSources.FindCircle(bound);
        if (circular != null)
        {
            throw new InvalidOperationException(
                $"The setters of the style targeting '{TargetType.FullName}' read each other in a circle through " +
                $"'{circular.OwnerType.FullName}.{circular.Name}'.");
        }
    }

    /// <summary>Throws when a trigger sets a property that a trigger of this style or its <see cref="BasedOn"/> chain compares.</summary>
    private void ValidateConditionTargets(int[] conditionPropertyIds, StateTrigger[] triggers)
    {
        if (conditionPropertyIds.Length == 0)
        {
            return;
        }

        // A setter of the style itself always gives the same value; only one that comes and goes with a trigger can
        // turn the condition that brought it.
        for (var style = this; style != null; style = style._basedOn)
        {
            var styleTriggers = ReferenceEquals(style, this) ? triggers : (IReadOnlyList<StateTrigger>)style._triggers;
            for (int i = 0; i < styleTriggers.Count; i++)
            {
                ThrowIfSetsCondition(conditionPropertyIds, styleTriggers[i].Setters, style);
            }
        }
    }

    private static void ThrowIfSetsCondition(int[] conditionPropertyIds, IReadOnlyList<SetterBase> setters, Style style)
    {
        for (int i = 0; i < setters.Count; i++)
        {
            if (setters[i] is not Setter { TargetName: not null } &&
                Array.IndexOf(conditionPropertyIds, setters[i].Property.Id) >= 0)
            {
                throw new InvalidOperationException(
                    $"A trigger of the style targeting '{style.TargetType.FullName}' sets " +
                    $"'{setters[i].Property.OwnerType.FullName}.{setters[i].Property.Name}', which a trigger in its " +
                    "chain compares as a condition.");
            }
        }
    }

    private void ValidateTransitions(Transition[] transitions, string location)
    {
        for (int i = 0; i < transitions.Length; i++)
        {
            var transition = transitions[i] ?? throw new InvalidOperationException(
                $"{location}[{i}] cannot be null.");
            ValidatePropertyOwner(transition.Property, $"{location}[{i}]");
            if (transition.Duration <= TimeSpan.Zero)
            {
                throw new InvalidOperationException(
                    $"{location}[{i}] must have a duration greater than zero.");
            }
        }
    }

    private void ValidateSetters(SetterBase[] setters, string location)
    {
        for (int i = 0; i < setters.Length; i++)
        {
            var setter = setters[i] ?? throw new InvalidOperationException(
                $"{location}[{i}] cannot be null.");

            // A named template element is of a type known only once a template is applied.
            if (setter is not Setter { TargetName: not null })
            {
                ValidatePropertyOwner(setter.Property, $"{location}[{i}]");
            }

            if (setter.Property.IsReadOnly)
            {
                throw new InvalidOperationException(
                    $"{location}[{i}] cannot set read-only property " +
                    $"'{setter.Property.OwnerType.FullName}.{setter.Property.Name}'.");
            }

            if (setter.SourceProperty != null)
            {
                ValidatePropertyOwner(setter.SourceProperty, $"{location}[{i}]");
            }
            else if (setter is Setter && setter.ThemeResolver == null &&
                !IsCompatibleValue(setter.Property.ValueType, setter.Value))
            {
                throw new InvalidOperationException(
                    $"{location}[{i}] provides a value incompatible with property " +
                    $"'{setter.Property.OwnerType.FullName}.{setter.Property.Name}' " +
                    $"({setter.Property.ValueType.FullName}).");
            }
        }
    }

    private void ValidatePropertyOwner(MewProperty property, string location)
    {
        // An inherited property is meaningful on any element: the value flows to the descendants that read it.
        if (!property.Inherits && !property.OwnerType.IsAssignableFrom(TargetType))
        {
            throw new InvalidOperationException(
                $"{location} uses property '{property.OwnerType.FullName}.{property.Name}', which cannot " +
                $"be applied to style target '{TargetType.FullName}'.");
        }
    }

    private static bool IsCompatibleValue(Type valueType, object? value)
        => value != null
            ? valueType.IsInstanceOfType(value)
            : !valueType.IsValueType || Nullable.GetUnderlyingType(valueType) != null;
}
