namespace Aprillz.MewUI.Controls;

/// <summary>
/// The named-part registry for one template application. Template builders register parts
/// during <see cref="ControlTemplate.Build"/>; the owning control looks them up afterwards.
/// </summary>
public sealed class ControlTemplateContext
{
    private readonly Dictionary<string, Element> _parts = new();
    private List<(MewObject Target, MewProperty Property, IPropertyBinding Binding)>? _bindings;

    /// <summary>Gets the control this template application belongs to.</summary>
    public Control Owner { get; }

    internal ControlTemplateContext(Control owner)
    {
        Owner = owner;
    }

    /// <summary>
    /// Keeps the same property of a part in step with <see cref="Owner"/>.
    /// </summary>
    /// <param name="target">The part to update.</param>
    /// <param name="property">The property read from the owner and written to the part.</param>
    /// <param name="mode">Whether a change of the part is written back to the owner.</param>
    /// <exception cref="InvalidOperationException"><paramref name="property"/> is read-only.</exception>
    public void Bind<T>(Element target, MewProperty<T> property, BindingMode mode = BindingMode.OneWay)
        => Bind(target, property, property, mode);

    /// <summary>
    /// Keeps a property of a part in step with a property of <see cref="Owner"/> until the template is released.
    /// </summary>
    /// <param name="target">The part to update.</param>
    /// <param name="targetProperty">The part property to write.</param>
    /// <param name="sourceProperty">The owner property to follow, read as its effective value.</param>
    /// <param name="mode">Whether a change of the part is written back to the owner.</param>
    /// <remarks>
    /// The bound value overrides the part's style and gives way to a value set on the part directly. In a
    /// two-way binding, what the user enters in the part counts as entered in the owner, so a two-way binding
    /// the application put on the owner carries it on to its source. Any other change of the part is written
    /// with <see cref="MewObject.SetCurrentValue{T}"/>. Both keep the application's binding.
    /// </remarks>
    /// <exception cref="InvalidOperationException"><paramref name="targetProperty"/> is read-only.</exception>
    public void Bind<T>(
        Element target,
        MewProperty<T> targetProperty,
        MewProperty<T> sourceProperty,
        BindingMode mode = BindingMode.OneWay)
    {
        if (mode == BindingMode.TwoWay)
        {
            Attach(target, targetProperty, sourceProperty, Identity<T>.Convert, Identity<T>.Convert);
        }
        else
        {
            Attach(target, targetProperty, sourceProperty, Identity<T>.Convert, null);
        }
    }

    /// <summary>
    /// Keeps a property of a part in step with a converted property of <see cref="Owner"/> until the
    /// template is released.
    /// </summary>
    /// <param name="target">The part to update.</param>
    /// <param name="targetProperty">The part property to write.</param>
    /// <param name="sourceProperty">The owner property to follow, read as its effective value.</param>
    /// <param name="convert">Maps the owner value to the part value.</param>
    /// <param name="convertBack">Maps the part value to the owner value; required for a two-way binding.</param>
    /// <param name="mode">Whether a change of the part is written back to the owner.</param>
    /// <exception cref="InvalidOperationException"><paramref name="targetProperty"/> is read-only.</exception>
    public void Bind<TTarget, TSource>(
        Element target,
        MewProperty<TTarget> targetProperty,
        MewProperty<TSource> sourceProperty,
        Func<TSource, TTarget> convert,
        Func<TTarget, TSource>? convertBack = null,
        BindingMode mode = BindingMode.OneWay)
    {
        ArgumentNullException.ThrowIfNull(convert);
        if (mode == BindingMode.TwoWay)
        {
            if (convertBack == null)
            {
                throw new ArgumentException("A two-way binding needs a conversion back to the owner value.", nameof(convertBack));
            }

            Attach(target, targetProperty, sourceProperty, convert, convertBack);
        }
        else
        {
            Attach(target, targetProperty, sourceProperty, convert, null);
        }
    }

    private void Attach<TTarget, TSource>(
        Element target,
        MewProperty<TTarget> targetProperty,
        MewProperty<TSource> sourceProperty,
        Func<TSource, TTarget> convert,
        Func<TTarget, TSource>? convertBack)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(targetProperty);
        ArgumentNullException.ThrowIfNull(sourceProperty);
        if (convertBack != null && sourceProperty.IsReadOnly)
        {
            throw new InvalidOperationException(
                $"'{sourceProperty.Name}' is a read-only property and cannot take a value written back from a part.");
        }

        var binding = new TemplatePropertyBinding<TTarget, TSource>(
            target, targetProperty, Owner, sourceProperty, convert, convertBack);
        target.SetTemplateBinding(targetProperty, binding);
        (_bindings ??= new()).Add((target, targetProperty, binding));
    }

    /// <summary>
    /// Forwards the owner's chrome properties (Background, BorderBrush, BorderThickness,
    /// CornerRadius) to the template part that takes over the suppressed chrome rendering.
    /// </summary>
    /// <param name="target">The template part that draws the chrome.</param>
    public void BindChrome(Element target)
    {
        Bind(target, Control.BackgroundProperty);
        Bind(target, Control.BorderBrushProperty);
        Bind(target, Control.BorderThicknessProperty);
        Bind(target, Control.CornerRadiusProperty);
    }

    internal void ReleaseBindings(bool rollback)
    {
        if (_bindings == null)
        {
            return;
        }

        for (int index = 0; index < _bindings.Count; index++)
        {
            var (target, property, binding) = _bindings[index];
            try
            {
                target.ClearTemplateBinding(property, binding);
            }
            catch (Exception cleanupError) when (rollback)
            {
                // A throwing observer must not strand the remaining bindings on a failed build.
                System.Diagnostics.Debug.WriteLine($"Template binding cleanup failed: {cleanupError}");
            }
        }

        _bindings = null;
    }

    private static class Identity<T>
    {
        public static readonly Func<T, T> Convert = static value => value;
    }

    /// <summary>
    /// Registers a named part. Names are unique within one template application.
    /// </summary>
    /// <param name="name">The part name.</param>
    /// <param name="element">The part element.</param>
    public void Register(string name, Element element)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(element);

        if (!_parts.TryAdd(name, element))
        {
            throw new InvalidOperationException($"A part named '{name}' is already registered.");
        }
    }

    /// <summary>
    /// Returns the registered part with the given name and type; throws when missing or mismatched.
    /// </summary>
    /// <param name="name">The part name.</param>
    public T Get<T>(string name) where T : Element
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        if (_parts.TryGetValue(name, out var element) && element is T typed)
        {
            return typed;
        }

        throw new InvalidOperationException($"No part named '{name}' of type {typeof(T).Name} is registered.");
    }

    internal Element? Find(string name) => _parts.GetValueOrDefault(name);
}
