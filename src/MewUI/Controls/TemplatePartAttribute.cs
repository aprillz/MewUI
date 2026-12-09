namespace Aprillz.MewUI.Controls;

/// <summary>
/// Declares a named part a control looks up in its template and the type it expects there.
/// </summary>
/// <param name="name">The name the template registers the part with.</param>
/// <param name="type">The type the control needs the part to be.</param>
/// <remarks>
/// The declaration is read by documentation, analyzers and tests; the control itself does not read it.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class TemplatePartAttribute(string name, Type type) : Attribute
{
    /// <summary>Gets the name the template registers the part with.</summary>
    public string Name { get; } = name;

    /// <summary>Gets the type the control needs the part to be.</summary>
    public Type Type { get; } = type;

    /// <summary>Gets whether applying a template without the part fails.</summary>
    public bool IsRequired { get; init; }
}
