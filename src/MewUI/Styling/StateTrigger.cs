using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

/// <summary>
/// Conditionally applies <see cref="SetterBase"/> values when the control's
/// <see cref="VisualStateFlags"/>, control-defined state bits and property conditions all match.
/// </summary>
public sealed class StateTrigger
{
    private IReadOnlyList<SetterBase>? _setters;
    private IReadOnlyList<Transition> _transitions = [];
    private IReadOnlyList<PropertyCondition> _conditions = [];

    /// <summary>
    /// Gets the flags that must all be present for this trigger to match; <see cref="VisualStateFlags.None"/>
    /// when only <see cref="Exclude"/> matters.
    /// </summary>
    public VisualStateFlags Match { get; init; }

    /// <summary>
    /// Gets the flags that must all be absent for this trigger to match (for example <c>Exclude = Enabled</c>
    /// matches the disabled state).
    /// </summary>
    public VisualStateFlags Exclude { get; init; }

    /// <summary>
    /// Gets the control-defined state bits that must all be present for this trigger to match. The bits
    /// belong to the style's target type, which reports them from <c>ComputeVisualState</c>.
    /// </summary>
    public uint MatchCustom { get; init; }

    /// <summary>
    /// Gets the control-defined state bits that must all be absent for this trigger to match.
    /// </summary>
    public uint ExcludeCustom { get; init; }

    /// <summary>
    /// Gets the property conditions that must all hold for this trigger to match.
    /// </summary>
    /// <remarks>
    /// A condition compares the styled element's effective value, so a change from any source re-evaluates the
    /// trigger. The setters of a style may set a condition property; a trigger in the same style chain cannot.
    /// </remarks>
    public IReadOnlyList<PropertyCondition> Conditions
    {
        get => _conditions;
        init => _conditions = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Gets the setters applied while this trigger matches; may contain <see cref="Setter"/> and
    /// <see cref="UnsetSetter"/> declarations.
    /// </summary>
    public required IReadOnlyList<SetterBase> Setters
    {
        get => _setters!;
        init => _setters = value;
    }

    /// <summary>
    /// Gets the transitions used when a property changes to a value this trigger sets, in place of the ones
    /// in <see cref="Style.Transitions"/>.
    /// </summary>
    /// <remarks>
    /// The state being entered decides: a press animates with the pressed trigger's transition, and the release
    /// animates with whatever sets the value then, usually the style itself.
    /// </remarks>
    public IReadOnlyList<Transition> Transitions
    {
        get => _transitions;
        init => _transitions = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Returns whether the given flags and control-defined state bits satisfy this trigger's state criteria;
    /// <see cref="Conditions"/> are not considered.
    /// </summary>
    public bool Matches(VisualStateFlags flags, uint customFlags = 0)
        => (flags & Match) == Match && (flags & Exclude) == 0 &&
            (customFlags & MatchCustom) == MatchCustom && (customFlags & ExcludeCustom) == 0;

    /// <summary>
    /// Gets whether this trigger states the value for a property condition or a surface instead of a state; a
    /// trigger with no condition at all applies in every state and is not one.
    /// </summary>
    internal bool IsConditionalDefault
    {
        get
        {
            var flags = Match | Exclude;
            bool dependsOnState = (flags & ~VisualStateFlags.OnBackdrop) != 0 || MatchCustom != 0 || ExcludeCustom != 0;
            return !dependsOnState && (flags != 0 || _conditions.Count > 0);
        }
    }

    internal bool Matches(VisualStateFlags flags, uint customFlags, MewObject target)
    {
        if (!Matches(flags, customFlags))
        {
            return false;
        }

        var conditions = _conditions;
        for (int i = 0; i < conditions.Count; i++)
        {
            if (!conditions[i].Matches(target))
            {
                return false;
            }
        }

        return true;
    }

    internal PropertyCondition[] SnapshotConditions()
    {
        var snapshot = ArrayCopy.From(_conditions);
        _conditions = snapshot;
        return snapshot;
    }

    internal SetterBase[] SnapshotSetters()
    {
        if (_setters == null)
        {
            throw new InvalidOperationException("StateTrigger.Setters cannot be null.");
        }

        var snapshot = ArrayCopy.From(_setters);
        _setters = snapshot;
        return snapshot;
    }

    internal Transition[] SnapshotTransitions()
    {
        var snapshot = ArrayCopy.From(_transitions);
        _transitions = snapshot;
        return snapshot;
    }

    internal Transition? FindTransition(int propertyId)
    {
        for (int i = _transitions.Count - 1; i >= 0; i--)
        {
            if (_transitions[i].Property.Id == propertyId)
            {
                return _transitions[i];
            }
        }

        return null;
    }
}

/// <summary>
/// Visual state flags that a <see cref="StateTrigger"/> matches against.
/// </summary>
[Flags]
public enum VisualStateFlags : uint
{
    /// <summary>No state.</summary>
    None = 0,

    // Tier 1 - common (all Controls)
    /// <summary>The control is effectively enabled.</summary>
    Enabled = 1 << 0,
    /// <summary>The mouse is over the control or the control has captured it.</summary>
    Hot = 1 << 1,
    /// <summary>The control has focus or contains the focused element.</summary>
    Focused = 1 << 2,
    /// <summary>A mouse button or the activation key is held down.</summary>
    Pressed = 1 << 3,

    // Tier 2 - toggle (ToggleBase family)
    /// <summary>The toggle is in the on (checked) state.</summary>
    Checked = 1 << 4,
    /// <summary>The check box is in the indeterminate (null) state.</summary>
    Indeterminate = 1 << 5,

    // Tier 3 - control-specific opt-in
    /// <summary>A sub-element is open or active (drop-down, expander).</summary>
    Active = 1 << 6,
    /// <summary>The item is selected (tab, list item).</summary>
    Selected = 1 << 7,
    /// <summary>The input is read-only.</summary>
    ReadOnly = 1 << 8,

    // Tier 4 - semantic state projected from framework services
    /// <summary>One or more bindings on the control currently have an error.</summary>
    Invalid = 1 << 9,

    // Tier 5 - input modality
    /// <summary>
    /// The control is <see cref="Focused"/> and the window's last input came from the keyboard, so the focus position
    /// should be shown to the user.
    /// </summary>
    FocusVisible = 1 << 10,

    // Tier 6 - surface
    /// <summary>The control is in a popup whose content shows a system material, which the control's background tints.</summary>
    OnBackdrop = 1 << 11,

    // Bits 12-31: reserved for future framework extension
}
