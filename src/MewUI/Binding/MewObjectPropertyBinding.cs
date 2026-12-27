using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

/// <summary>
/// Bridges a <see cref="MewProperty{T}"/> on a target <see cref="MewObject"/>
/// to a <see cref="MewProperty{T}"/> on a source <see cref="MewObject"/>.
/// When the source property changes, the target's binding value is updated; a two-way binding also
/// carries what the target commits to the source.
/// </summary>
internal sealed class MewObjectPropertyBinding<T> : IPropertyBinding
{
    private readonly MewObject _target;
    private readonly MewProperty<T> _targetProperty;
    private readonly MewObject _source;
    private readonly MewProperty<T> _sourceProperty;
    private readonly PropertyForwardEntry _forwardEntry;
    private bool _committing;

    // What the target commits while the source takes an earlier value: a change handler can set another.
    private bool _hasLaterValue;
    private T _laterValue = default!;

    public BindingCapabilities Capabilities { get; }

    public MewObjectPropertyBinding(
        MewObject target,
        MewProperty<T> targetProperty,
        MewObject source,
        MewProperty<T> sourceProperty,
        BindingMode mode)
    {
        Capabilities = BindingCapabilities.FromMode(mode);
        _target = target;
        _targetProperty = targetProperty;
        _source = source;
        _sourceProperty = sourceProperty;

        // Register forward on source: when source property changes, propagate to target.
        // Keep the returned entry so Dispose removes exactly this forward, not whatever
        // forward currently occupies the source property id (another binding may share it).
        _forwardEntry = source.AddPropertyForward(sourceProperty.Id, target, targetProperty);

    }

    public void Initialize()
    {
        T sourceValue;
        try
        {
            sourceValue = _source.GetBindingValue(_sourceProperty);
        }
        catch (Exception ex)
        {
            _target.ReportBindingError(
                _targetProperty,
                null,
                BindingStatus.BindingError,
                BindingErrorStage.SourceReadBack,
                ex);
            return;
        }

        _target.ApplyBindingTargetValue(
            _targetProperty,
            sourceValue);
    }

    public void Dispose()
    {
        _source.RemovePropertyForward(_sourceProperty.Id, _forwardEntry);
    }

    public void UpdateTargetFromSource() => Initialize();

    public void UpdateTargetValue(object? value)
    {
        _target.UpdateBindingTarget(_targetProperty, (T)value!);
    }

    public BindingCommitResult CommitTargetValue(object? value)
    {
        // Two objects bound to each other would hand a commit back and forth, so a later one waits for its turn.
        if (_committing)
        {
            _hasLaterValue = true;
            _laterValue = (T)value!;
            return BindingCommitResult.Success(value);
        }

        _committing = true;
        _hasLaterValue = false;
        try
        {
            var result = WriteToSource((T)value!);
            return result.Succeeded && _hasLaterValue && !Equals(_laterValue, result.Value)
                ? WriteToSource(_laterValue)
                : result;
        }
        finally
        {
            _committing = false;
            _laterValue = default!;
        }
    }

    private BindingCommitResult WriteToSource(T candidate)
    {
        try
        {
            _source.PropertyStore.ValidateValueCandidate(_sourceProperty, candidate);
        }
        catch (Exception ex)
        {
            return BindingCommitResult.Failure(
                BindingStatus.ValidationError,
                BindingErrorStage.SourceValidation,
                ex);
        }

        try
        {
            _source.CommitFromBinding(_sourceProperty, candidate);
        }
        catch (Exception ex)
        {
            return BindingCommitResult.Failure(
                BindingStatus.BindingError,
                BindingErrorStage.SourceWrite,
                ex);
        }

        try
        {
            return BindingCommitResult.Success(_source.GetBindingValue(_sourceProperty));
        }
        catch (Exception ex)
        {
            return BindingCommitResult.Failure(
                BindingStatus.BindingError,
                BindingErrorStage.Consistency,
                ex);
        }
    }
}
