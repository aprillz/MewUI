namespace Aprillz.MewUI;

/// <summary>
/// Names the control-defined state bits a control reports in its visual state, so tools can show and
/// accept them by name instead of by number.
/// </summary>
/// <remarks>
/// A derived control that declares its own enumeration is looked up together with its base types; where a
/// name repeats, the derived one is used.
/// </remarks>
/// <param name="stateType">A flags enumeration whose underlying type is <see cref="uint"/>.</param>
[AttributeUsage(AttributeTargets.Class)]
public sealed class CustomVisualStatesAttribute(Type stateType) : Attribute
{
    /// <summary>Gets the flags enumeration that names the bits.</summary>
    public Type StateType { get; } = stateType;
}
