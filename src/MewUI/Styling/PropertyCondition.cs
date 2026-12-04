using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

/// <summary>
/// A condition of a <see cref="StateTrigger"/> that holds while a property of the styled element equals
/// <see cref="Value"/>.
/// </summary>
public sealed class PropertyCondition
{
    private PropertyCondition(MewProperty property, object? value)
    {
        Property = property;
        Value = value;
    }

    /// <summary>Gets the property whose effective value is compared.</summary>
    public MewProperty Property { get; }

    /// <summary>Gets the value the property must equal for the condition to hold.</summary>
    public object? Value { get; }

    /// <summary>Creates a condition that holds while <paramref name="property"/> equals <paramref name="value"/>.</summary>
    public static PropertyCondition When<T>(MewProperty<T> property, T value)
    {
        ArgumentNullException.ThrowIfNull(property);
        return new PropertyCondition(property, value);
    }

    internal bool Matches(MewObject target) => Equals(target.GetBindingValue(Property), Value);
}
