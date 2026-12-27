using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

/// <summary>
/// Connects a property of a template part to a property of the control the template was built for.
/// The part receives the value at the binding tier, and a two-way binding writes a change of the part
/// back to the control as a current value.
/// </summary>
internal sealed class TemplatePropertyBinding<TTarget, TSource> : IPropertyBinding
{
    private readonly MewObject _target;
    private readonly MewProperty<TTarget> _targetProperty;
    private readonly MewObject _owner;
    private readonly MewProperty<TSource> _sourceProperty;
    private readonly Func<TSource, TTarget> _convert;
    private readonly Func<TTarget, TSource>? _convertBack;
    private readonly Action _sourceChanged;
    private readonly Action? _targetChanged;
    private bool _updating;

    public TemplatePropertyBinding(
        MewObject target,
        MewProperty<TTarget> targetProperty,
        MewObject owner,
        MewProperty<TSource> sourceProperty,
        Func<TSource, TTarget> convert,
        Func<TTarget, TSource>? convertBack)
    {
        _target = target;
        _targetProperty = targetProperty;
        _owner = owner;
        _sourceProperty = sourceProperty;
        _convert = convert;
        _convertBack = convertBack;
        _sourceChanged = OnSourceChanged;
        if (convertBack == null)
        {
            Capabilities = BindingCapabilities.FromMode(BindingMode.OneWay);
        }
        else
        {
            Capabilities = BindingCapabilities.FromMode(BindingMode.TwoWay);
            _targetChanged = OnTargetChanged;
        }
    }

    public BindingCapabilities Capabilities { get; }

    public MewObject Target => _target;

    public MewProperty TargetProperty => _targetProperty;

    public void Initialize()
    {
        _owner.AddPropertyBindingCallback(_sourceProperty.Id, _sourceChanged);
        if (_targetChanged != null)
        {
            _target.AddPropertyBindingCallback(_targetProperty.Id, _targetChanged);
        }

        OnSourceChanged();
    }

    private void OnSourceChanged()
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        try
        {
            PushSource();
        }
        finally
        {
            _updating = false;
        }
    }

    private void PushSource()
        => _target.ApplyBindingTargetValue(_targetProperty, _convert(_owner.GetBindingValue(_sourceProperty)));

    private void OnTargetChanged()
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        try
        {
            _owner.SetCurrentValue(_sourceProperty, _convertBack!(_target.GetBindingValue(_targetProperty)));

            // The control may have coerced the value it was given; the part follows what it kept.
            PushSource();
        }
        finally
        {
            _updating = false;
        }
    }

    public void UpdateTargetFromSource() => OnSourceChanged();

    public void UpdateTargetValue(object? value)
        => _target.UpdateBindingTarget(_targetProperty, (TTarget)value!);

    public BindingCommitResult CommitTargetValue(object? value)
        => BindingCommitResult.Success(value);

    public void Dispose()
    {
        _owner.RemovePropertyBindingCallback(_sourceProperty.Id, _sourceChanged);
        if (_targetChanged != null)
        {
            _target.RemovePropertyBindingCallback(_targetProperty.Id, _targetChanged);
        }
    }
}
