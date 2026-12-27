using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

/// <summary>
/// Base class for property value setters used in <see cref="Style"/> definitions.
/// </summary>
public abstract class SetterBase
{
    // A theme resolver or a SourceReader, in one field because an application holds many setters.
    private readonly object? _resolver;

    /// <summary>Gets the target property.</summary>
    public MewProperty Property { get; }

    /// <summary>Gets the boxed static value, or null if this setter resolves its value from the theme or from a property.</summary>
    public object? Value { get; }

    /// <summary>Gets the theme resolver function, or null if this setter uses a static value.</summary>
    internal Func<Theme, object>? ThemeResolver => _resolver as Func<Theme, object>;

    /// <summary>Gets the property of the styled element this setter reads, or null if it does not read one.</summary>
    internal MewProperty? SourceProperty => (_resolver as SourceReader)?.Property;

    /// <summary>
    /// Resolves the value from the theme, or for a setter with a <see cref="SourceProperty"/> from what
    /// <paramref name="target"/> holds in it.
    /// </summary>
    /// <param name="theme">The theme of the styled element.</param>
    /// <param name="target">The styled element.</param>
    /// <param name="settled">Whether to read the value a running animation of the source ends at instead of the one it shows now.</param>
    internal object ResolveValue(Theme theme, MewObject target, bool settled = false)
        => _resolver switch
        {
            null => Value!,
            Func<Theme, object> resolve => resolve(theme),
            _ => ((SourceReader)_resolver).Read(target, settled)!,
        };

    private protected SetterBase(MewProperty property, object value)
    {
        Property = property;
        Value = value;
    }

    private protected SetterBase(MewProperty property, Func<Theme, object> themeResolver)
    {
        Property = property;
        _resolver = themeResolver;
    }

    private protected SetterBase(MewProperty property, MewProperty source, Func<object?, object?>? convert)
    {
        Property = property;
        _resolver = new SourceReader(source, convert);
    }

    private protected SetterBase(MewProperty property)
    {
        Property = property;
    }

    private sealed class SourceReader(MewProperty property, Func<object?, object?>? convert)
    {
        public MewProperty Property { get; } = property;

        public object? Read(MewObject target, bool settled)
        {
            object? value = settled ? target.GetSettledValue(Property) : target.GetBindingValue(Property);
            return convert == null ? value : convert(value);
        }
    }
}

/// <summary>
/// Sets a static value, a theme-resolved value or the value of another property on a property of the styled control.
/// </summary>
public sealed class Setter : SetterBase
{
    private Setter(MewProperty property, object value) : base(property, value) { }
    private Setter(MewProperty property, Func<Theme, object> themeResolver) : base(property, themeResolver) { }
    private Setter(MewProperty property, MewProperty source, Func<object?, object?>? convert) : base(property, source, convert) { }

    /// <summary>
    /// Gets the name of the template element this setter writes to; null for a setter of the styled control itself.
    /// </summary>
    public string? TargetName { get; private init; }

    /// <summary>
    /// Creates a setter for an element the styled control's template registered under <paramref name="targetName"/>.
    /// </summary>
    /// <param name="targetName">The name given to <see cref="ControlTemplateContext.Register"/>.</param>
    /// <param name="property">The property of that element to set.</param>
    /// <param name="value">The value to set.</param>
    /// <remarks>
    /// The value overrides the element's own style and a template binding, and gives way to a value set on the
    /// element directly. A name the applied template does not register is ignored, so replacing the template
    /// does not break the style.
    /// </remarks>
    public static Setter ForTarget<T>(string targetName, MewProperty<T> property, T value)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetName);
        return new(property, value!) { TargetName = targetName };
    }

    /// <summary>
    /// Creates a setter for an element the styled control's template registered under <paramref name="targetName"/>,
    /// resolving its value from the current theme.
    /// </summary>
    /// <param name="targetName">The name given to <see cref="ControlTemplateContext.Register"/>.</param>
    /// <param name="property">The property of that element to set.</param>
    /// <param name="resolve">Reads the value from a theme.</param>
    public static Setter ForTarget<T>(string targetName, MewProperty<T> property, Func<Theme, T> resolve)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetName);
        ArgumentNullException.ThrowIfNull(resolve);
        return new(property, t => resolve(t)!) { TargetName = targetName };
    }

    /// <summary>
    /// Creates a type-safe setter with a static value.
    /// </summary>
    public static Setter Create<T>(MewProperty<T> property, T value)
        => new(property, value!);

    /// <summary>
    /// Creates a type-safe setter that resolves its value from the current theme.
    /// </summary>
    /// <remarks>
    /// Use static lambdas to avoid allocations: <c>(Theme t) => t.Palette.ButtonFace</c>.
    /// </remarks>
    public static Setter Create<T>(MewProperty<T> property, Func<Theme, T> resolve)
        => new(property, t => resolve(t)!);

    /// <summary>
    /// Creates a setter that keeps <paramref name="property"/> of the styled control at the value of another of its properties.
    /// </summary>
    /// <param name="property">The property to set.</param>
    /// <param name="source">The property of the styled control to read; a different one than <paramref name="property"/>.</param>
    /// <remarks>
    /// The value follows every change of <paramref name="source"/>, whatever supplies it, and ranks like the value of
    /// any other setter. While <paramref name="source"/> animates, <paramref name="property"/> moves along with it;
    /// with a transition of its own it animates to the value the source ends at instead.
    /// Setters of a style that read each other in a circle are rejected when the style is first used.
    /// </remarks>
    public static Setter Bind<T>(MewProperty<T> property, MewProperty<T> source)
    {
        ThrowIfReadsItself(property, source);
        return new(property, source, convert: null);
    }

    /// <summary>
    /// Creates a setter that keeps <paramref name="property"/> of the styled control at a value computed from another of
    /// its properties.
    /// </summary>
    /// <param name="property">The property to set.</param>
    /// <param name="source">The property of the styled control to read; a different one than <paramref name="property"/>.</param>
    /// <param name="convert">Computes the value to set from the value read.</param>
    /// <inheritdoc cref="Bind{T}(MewProperty{T}, MewProperty{T})" path="/remarks"/>
    public static Setter Bind<TTarget, TSource>(
        MewProperty<TTarget> property,
        MewProperty<TSource> source,
        Func<TSource, TTarget> convert)
    {
        ThrowIfReadsItself(property, source);
        return new(property, source, BoxConvert(convert));
    }

    /// <summary>
    /// Creates a setter that keeps a property of an element the styled control's template registered under
    /// <paramref name="targetName"/> at the value of a property of the styled control.
    /// </summary>
    /// <param name="targetName">The name given to <see cref="ControlTemplateContext.Register"/>.</param>
    /// <param name="property">The property of that element to set.</param>
    /// <param name="source">The property of the styled control, not of the element, to read.</param>
    /// <remarks>
    /// The value ranks like one from <see cref="ForTarget{T}(string, MewProperty{T}, T)"/> and follows
    /// <paramref name="source"/> like one from <see cref="Bind{T}(MewProperty{T}, MewProperty{T})"/>.
    /// </remarks>
    public static Setter BindTarget<T>(string targetName, MewProperty<T> property, MewProperty<T> source)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetName);
        ArgumentNullException.ThrowIfNull(source);
        return new(property, source, convert: null) { TargetName = targetName };
    }

    /// <summary>
    /// Creates a setter that keeps a property of an element the styled control's template registered under
    /// <paramref name="targetName"/> at a value computed from a property of the styled control.
    /// </summary>
    /// <param name="targetName">The name given to <see cref="ControlTemplateContext.Register"/>.</param>
    /// <param name="property">The property of that element to set.</param>
    /// <param name="source">The property of the styled control, not of the element, to read.</param>
    /// <param name="convert">Computes the value to set from the value read.</param>
    /// <inheritdoc cref="BindTarget{T}(string, MewProperty{T}, MewProperty{T})" path="/remarks"/>
    public static Setter BindTarget<TTarget, TSource>(
        string targetName,
        MewProperty<TTarget> property,
        MewProperty<TSource> source,
        Func<TSource, TTarget> convert)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetName);
        ArgumentNullException.ThrowIfNull(source);
        return new(property, source, BoxConvert(convert)) { TargetName = targetName };
    }

    private static void ThrowIfReadsItself(MewProperty property, MewProperty source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (ReferenceEquals(property, source))
        {
            throw new ArgumentException(
                $"A setter of '{property.OwnerType.Name}.{property.Name}' cannot read the property it sets.",
                nameof(source));
        }
    }

    private static Func<object?, object?> BoxConvert<TSource, TTarget>(Func<TSource, TTarget> convert)
    {
        ArgumentNullException.ThrowIfNull(convert);
        return value => convert((TSource)value!);
    }

    /// <summary>
    /// Creates a setter that unsets <paramref name="property"/> within a derived (<see cref="Style.BasedOn"/>) style,
    /// reverting it to the inherited value, or the type default when nothing is inherited.
    /// </summary>
    /// <remarks>
    /// The result is as if no style in the chain set the property. Higher-priority sources (a local value,
    /// an animation, or a matching trigger) still win.
    /// </remarks>
    public static UnsetSetter Unset(MewProperty property)
        => new(property);
}

/// <summary>
/// Unsets a property within a derived <see cref="Style"/> (<see cref="Style.BasedOn"/>), reverting it to the inherited
/// value (or the type default) instead of a value the base style would provide.
/// </summary>
public sealed class UnsetSetter : SetterBase
{
    internal UnsetSetter(MewProperty property) : base(property) { }
}
