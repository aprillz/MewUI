using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Fluent binding extension methods that preserve the concrete element type for chaining.
/// </summary>
public static partial class BindingExtensions
{
    /// <summary>
    /// Binds a <see cref="MewProperty{T}"/> to an <see cref="ObservableValue{T}"/> and returns the
    /// element for chaining.
    /// </summary>
    /// <typeparam name="TElement">Target object type.</typeparam>
    /// <typeparam name="T">Property value type.</typeparam>
    /// <param name="element">Target object.</param>
    /// <param name="property">Target property.</param>
    /// <param name="source">Observable source.</param>
    /// <param name="mode">Optional binding mode.</param>
    /// <returns>The target object for chaining.</returns>
    public static TElement Bind<TElement, T>(this TElement element,
        MewProperty<T> property, ObservableValue<T> source,
        BindingMode? mode = null)
        where TElement : MewObject
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(property, source, mode);
        return element;
    }

    /// <summary>
    /// Binds a <see cref="MewProperty{T}"/> to another <see cref="MewObject"/>'s <see cref="MewProperty{T}"/>
    /// and returns the element for chaining.
    /// </summary>
    /// <typeparam name="TElement">Target object type.</typeparam>
    /// <typeparam name="T">Property value type.</typeparam>
    /// <param name="element">Target object.</param>
    /// <param name="property">Target property.</param>
    /// <param name="source">Source object.</param>
    /// <param name="sourceProperty">Source property.</param>
    /// <returns>The target object for chaining.</returns>
    public static TElement Bind<TElement, T>(this TElement element,
        MewProperty<T> property, MewObject source, MewProperty<T> sourceProperty)
        where TElement : MewObject
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(property, source, sourceProperty);
        return element;
    }

    /// <summary>
    /// Binds a <see cref="MewProperty{T}"/> to another <see cref="MewObject"/>'s <see cref="MewProperty{T}"/>
    /// in the given mode and returns the element for chaining.
    /// </summary>
    /// <typeparam name="TElement">Target object type.</typeparam>
    /// <typeparam name="T">Property value type.</typeparam>
    /// <param name="element">Target object.</param>
    /// <param name="property">Target property.</param>
    /// <param name="source">Source object.</param>
    /// <param name="sourceProperty">Source property.</param>
    /// <param name="mode">Binding mode; null for the default mode of the target property.</param>
    /// <returns>The target object for chaining.</returns>
    public static TElement Bind<TElement, T>(this TElement element,
        MewProperty<T> property, MewObject source, MewProperty<T> sourceProperty,
        BindingMode? mode)
        where TElement : MewObject
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(property, source, sourceProperty, mode);
        return element;
    }

    /// <summary>
    /// Binds a <see cref="MewProperty{TProp}"/> to a converted <see cref="ObservableValue{TSource}"/> and
    /// returns the element for chaining.
    /// </summary>
    /// <typeparam name="TElement">Target object type.</typeparam>
    /// <typeparam name="TProp">Target property value type.</typeparam>
    /// <typeparam name="TSource">Source value type.</typeparam>
    /// <param name="element">Target object.</param>
    /// <param name="property">Target property.</param>
    /// <param name="source">Observable source.</param>
    /// <param name="convert">Source-to-target converter.</param>
    /// <param name="convertBack">Optional target-to-source converter.</param>
    /// <param name="mode">Optional binding mode.</param>
    /// <returns>The target object for chaining.</returns>
    public static TElement Bind<TElement, TProp, TSource>(this TElement element,
        MewProperty<TProp> property,
        ObservableValue<TSource> source,
        Func<TSource, TProp> convert,
        Func<TProp, TSource>? convertBack = null,
        BindingMode? mode = null)
        where TElement : MewObject
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(property, source, convert, convertBack, mode);
        return element;
    }

    /// <summary>
    /// Binds a <see cref="MewProperty{TProp}"/> to another <see cref="MewObject"/>'s converted
    /// <see cref="MewProperty{TSource}"/> and returns the element for chaining.
    /// </summary>
    /// <typeparam name="TElement">Target object type.</typeparam>
    /// <typeparam name="TProp">Target property value type.</typeparam>
    /// <typeparam name="TSource">Source property value type.</typeparam>
    /// <param name="element">Target object.</param>
    /// <param name="property">Target property.</param>
    /// <param name="source">Source object.</param>
    /// <param name="sourceProperty">Source property.</param>
    /// <param name="convert">Source-to-target converter.</param>
    /// <param name="convertBack">Optional target-to-source converter.</param>
    /// <param name="mode">Optional binding mode.</param>
    /// <returns>The target object for chaining.</returns>
    public static TElement Bind<TElement, TProp, TSource>(this TElement element,
        MewProperty<TProp> property,
        MewObject source, MewProperty<TSource> sourceProperty,
        Func<TSource, TProp> convert,
        Func<TProp, TSource>? convertBack = null,
        BindingMode? mode = null)
        where TElement : MewObject
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(property, source, sourceProperty, convert, convertBack, mode);
        return element;
    }

    /// <summary>
    /// Binds a property to a reusable delegate-based path and returns the element for chaining.
    /// </summary>
    public static TElement Bind<TElement, TRoot, T>(
        this TElement element,
        MewProperty<T> property,
        TRoot source,
        BindingPath<TRoot, T> path,
        BindingMode? mode = null,
        T fallbackValue = default!)
        where TElement : MewObject
        where TRoot : class
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(property, source, path, mode, fallbackValue);
        return element;
    }

    /// <summary>
    /// Binds a property to a converted reusable delegate-based path and returns the element for
    /// chaining.
    /// </summary>
    public static TElement Bind<TElement, TProp, TRoot, TSource>(
        this TElement element,
        MewProperty<TProp> property,
        TRoot source,
        BindingPath<TRoot, TSource> path,
        Func<TSource, TProp> convert,
        Func<TProp, TSource>? convertBack = null,
        BindingMode? mode = null,
        TProp fallbackValue = default!)
        where TElement : MewObject
        where TRoot : class
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(property, source, path, convert, convertBack, mode, fallbackValue);
        return element;
    }

    /// <summary>
    /// Binds a property to a single notifying property of <paramref name="source"/> and returns the
    /// element for chaining; omitting <paramref name="setter"/> makes the binding
    /// <see cref="BindingMode.OneWay"/>.
    /// </summary>
    public static TElement Bind<TElement, TSource, T>(
        this TElement element,
        MewProperty<T> property,
        TSource source,
        Func<TSource, T> getter,
        Action<TSource, T>? setter = null,
        BindingMode? mode = null,
        [CallerArgumentExpression(nameof(getter))] string? getterExpression = null)
        where TElement : MewObject
        where TSource : class, INotifyPropertyChanged
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(property, source, getter, setter, mode, getterExpression);
        return element;
    }

    /// <summary>
    /// Binds a property to a notifying property of <paramref name="source"/>, showing
    /// <paramref name="fallbackValue"/> while a null intermediate breaks the path, and returns the
    /// element for chaining; omitting <paramref name="setter"/> makes the binding
    /// <see cref="BindingMode.OneWay"/>.
    /// </summary>
    public static TElement Bind<TElement, TSource, T>(
        this TElement element,
        MewProperty<T> property,
        TSource source,
        Func<TSource, T> getter,
        T fallbackValue,
        Action<TSource, T>? setter = null,
        BindingMode? mode = null,
        [CallerArgumentExpression(nameof(getter))] string? getterExpression = null)
        where TElement : MewObject
        where TSource : class, INotifyPropertyChanged
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(property, source, getter, fallbackValue, setter, mode, getterExpression);
        return element;
    }

    /// <summary>
    /// Binds a property to a converted single notifying property of <paramref name="source"/> and
    /// returns the element for chaining.
    /// </summary>
    public static TElement Bind<TElement, TProp, TSource, TValue>(
        this TElement element,
        MewProperty<TProp> property,
        TSource source,
        Func<TSource, TValue> getter,
        Func<TValue, TProp> convert,
        Action<TSource, TValue>? setter = null,
        Func<TProp, TValue>? convertBack = null,
        BindingMode? mode = null,
        [CallerArgumentExpression(nameof(getter))] string? getterExpression = null)
        where TElement : MewObject
        where TSource : class, INotifyPropertyChanged
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(
            property, source, getter, convert, setter, convertBack, mode, getterExpression);
        return element;
    }

    /// <summary>
    /// Binds a property to a converted notifying property of <paramref name="source"/>, showing
    /// <paramref name="fallbackValue"/> while a null intermediate breaks the path, and returns the
    /// element for chaining.
    /// </summary>
    public static TElement Bind<TElement, TProp, TSource, TValue>(
        this TElement element,
        MewProperty<TProp> property,
        TSource source,
        Func<TSource, TValue> getter,
        Func<TValue, TProp> convert,
        TProp fallbackValue,
        Action<TSource, TValue>? setter = null,
        Func<TProp, TValue>? convertBack = null,
        BindingMode? mode = null,
        [CallerArgumentExpression(nameof(getter))] string? getterExpression = null)
        where TElement : MewObject
        where TSource : class, INotifyPropertyChanged
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(
            property,
            source,
            getter,
            convert,
            fallbackValue,
            setter,
            convertBack,
            mode,
            getterExpression);
        return element;
    }

    /// <summary>
    /// Binds a property to an <see cref="ObservableValue{T}"/> reached through
    /// <paramref name="source"/> and returns the element for chaining.
    /// </summary>
    public static TElement Bind<TElement, TSource, T>(
        this TElement element,
        MewProperty<T> property,
        TSource source,
        Func<TSource, ObservableValue<T>> selector,
        BindingMode? mode = null)
        where TElement : MewObject
        where TSource : class
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetBinding(property, source, selector, mode);
        return element;
    }
}
