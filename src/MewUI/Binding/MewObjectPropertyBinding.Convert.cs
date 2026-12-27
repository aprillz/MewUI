using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

/// <summary>
/// Bridges a <see cref="MewProperty{TProp}"/> on a target <see cref="MewObject"/>
/// to a <see cref="MewProperty{TSource}"/> on a source <see cref="MewObject"/>
/// with type conversion via convert/convertBack functions.
/// </summary>
internal sealed class MewObjectPropertyBinding<TProp, TSource> : IPropertyBinding
{
    private readonly MewObject _target;
    private readonly MewProperty<TProp> _targetProperty;
    private readonly MewObject _source;
    private readonly MewProperty<TSource> _sourceProperty;
    private readonly Func<TSource, TProp> _convert;
    private readonly Func<TProp, TSource>? _convertBack;
    private readonly BindingCapabilities _capabilities;
    private readonly WeakEventKey<MewObject, Action> _sourceChangedEvent;
    private bool _committing;

    // What the target commits while the source takes an earlier value: a change handler can set another.
    private bool _hasLaterValue;
    private TProp _laterValue = default!;

    public BindingCapabilities Capabilities => _capabilities;

    public MewObjectPropertyBinding(
        MewObject target,
        MewProperty<TProp> targetProperty,
        MewObject source,
        MewProperty<TSource> sourceProperty,
        Func<TSource, TProp> convert,
        Func<TProp, TSource>? convertBack,
        BindingMode mode)
    {
        _target = target;
        _targetProperty = targetProperty;
        _source = source;
        _sourceProperty = sourceProperty;
        _convert = convert;
        _convertBack = convertBack;
        _capabilities = BindingCapabilities.FromMode(mode);
        // Source → Target
        _sourceChangedEvent = new WeakEventKey<MewObject, Action>(
            (owner, handler) => owner.AddPropertyBindingCallback(sourceProperty.Id, handler),
            (owner, handler) => owner.RemovePropertyBindingCallback(sourceProperty.Id, handler),
            requireStaticAccessors: false);

        if (_capabilities.ObservesSourceChanges)
        {
            WeakEventManager.AddHandler(
                _sourceChangedEvent,
                source,
                this,
                static binding => binding.OnSourceChanged());
        }

    }

    public void Initialize()
    {
        if (_capabilities.ProvidesTargetValue)
        {
            OnSourceChanged();
        }
    }

    private void OnSourceChanged()
    {
        // What is being written is read back afterwards.
        if (_committing)
        {
            return;
        }

        TSource sourceValue = default!;
        TProp converted;
        try
        {
            sourceValue = _source.GetBindingValue(_sourceProperty);
        }
        catch (Exception ex)
        {
            _target.ReportBindingError(
                _targetProperty,
                sourceValue,
                BindingStatus.BindingError,
                BindingErrorStage.SourceReadBack,
                ex);
            return;
        }

        try
        {
            converted = _convert(sourceValue);
        }
        catch (Exception ex)
        {
            _target.ReportBindingError(
                _targetProperty,
                sourceValue,
                BindingStatus.BindingError,
                BindingErrorStage.Convert,
                ex);
            return;
        }

        _target.ApplyBindingTargetValue(_targetProperty, converted);
    }

    public void UpdateTargetFromSource() => OnSourceChanged();

    public void UpdateTargetValue(object? value)
    {
        _target.UpdateBindingTarget(_targetProperty, (TProp)value!);
    }

    public BindingCommitResult CommitTargetValue(object? value)
    {
        if (_convertBack == null)
        {
            return BindingCommitResult.Success(value);
        }

        // Two objects bound to each other would hand a commit back and forth, so a later one waits for its turn.
        if (_committing)
        {
            _hasLaterValue = true;
            _laterValue = (TProp)value!;
            return BindingCommitResult.Success(value);
        }

        _committing = true;
        _hasLaterValue = false;
        try
        {
            var result = WriteToSource((TProp)value!, _convertBack);
            return result.Succeeded && _hasLaterValue && !Equals(_laterValue, result.Value)
                ? WriteToSource(_laterValue, _convertBack)
                : result;
        }
        finally
        {
            _committing = false;
            _laterValue = default!;
        }
    }

    private BindingCommitResult WriteToSource(TProp candidate, Func<TProp, TSource> convertBack)
    {
        TSource sourceCandidate;
        try
        {
            sourceCandidate = convertBack(candidate);
        }
        catch (Exception ex)
        {
            return BindingCommitResult.Failure(
                BindingStatus.ValidationError,
                BindingErrorStage.ConvertBack,
                ex);
        }

        try
        {
            _source.PropertyStore.ValidateValueCandidate(_sourceProperty, sourceCandidate);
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
            _source.CommitFromBinding(_sourceProperty, sourceCandidate);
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
            return BindingCommitResult.Success(_convert(_source.GetBindingValue(_sourceProperty)));
        }
        catch (Exception ex)
        {
            return BindingCommitResult.Failure(
                BindingStatus.BindingError,
                BindingErrorStage.Consistency,
                ex);
        }
    }

    public void Dispose()
    {
        if (_capabilities.ObservesSourceChanges)
        {
            WeakEventManager.RemoveHandler(_sourceChangedEvent, _source, this);
        }
    }
}
