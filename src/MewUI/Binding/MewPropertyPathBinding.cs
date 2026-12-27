using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

internal sealed class MewPropertyPathBinding<TProp, TRoot, TSource> : IPropertyBinding
    where TRoot : class
{
    private readonly MewObject _target;
    private readonly MewProperty<TProp> _targetProperty;
    private readonly BindingPathObserver<TRoot, TSource> _observer;
    private readonly Func<TSource, TProp> _convert;
    private readonly Func<TProp, TSource>? _convertBack;
    private readonly TProp _fallbackValue;
    private readonly BindingCapabilities _capabilities;
    private bool _committing;

    // What the target commits while the source takes an earlier value: a change handler can set another.
    private bool _hasLaterValue;
    private TProp _laterValue = default!;

    private bool _disposed;

    public BindingCapabilities Capabilities => _capabilities;

    public bool LeadsToCurrentSource => _observer.IsCurrent();

    internal MewPropertyPathBinding(
        MewObject target,
        MewProperty<TProp> targetProperty,
        TRoot root,
        BindingPath<TRoot, TSource> path,
        Func<TSource, TProp> convert,
        Func<TProp, TSource>? convertBack,
        BindingMode mode,
        TProp fallbackValue)
    {
        _target = target;
        _targetProperty = targetProperty;
        _convert = convert;
        _convertBack = convertBack;
        _fallbackValue = fallbackValue;
        _capabilities = BindingCapabilities.FromMode(mode);
        _observer = path.Attach(root);

        try
        {
            if (_capabilities.ObservesSourceChanges)
            {
                _observer.Changed += OnSourceChanged;
            }

        }
        catch
        {
            Dispose();
            throw;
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
        if (_committing || _disposed)
        {
            return;
        }

        if (_observer.Error is { } observerError)
        {
            _target.ReportBindingError(
                _targetProperty,
                null,
                BindingStatus.BindingError,
                BindingErrorStage.SourceReadBack,
                observerError);
            return;
        }

        TProp value;
        try
        {
            value = _observer.IsAvailable
                ? _convert(_observer.CurrentValue)
                : _fallbackValue;
        }
        catch (Exception ex)
        {
            _target.ReportBindingError(
                _targetProperty,
                _observer.IsAvailable ? _observer.CurrentValue : default,
                BindingStatus.BindingError,
                BindingErrorStage.Convert,
                ex);
            return;
        }

        _target.ApplyBindingTargetValue(_targetProperty, value);
    }

    public void UpdateTargetFromSource() => OnSourceChanged();

    public void UpdateTargetValue(object? value)
    {
        if (_disposed)
        {
            return;
        }

        _target.UpdateBindingTarget(_targetProperty, (TProp)value!);
    }

    public BindingCommitResult CommitTargetValue(object? value)
    {
        if (_disposed)
        {
            return BindingCommitResult.Failure(
                BindingStatus.BindingError,
                BindingErrorStage.SourceWrite,
                "The binding path has been disposed.");
        }

        if (!_observer.IsAvailable)
        {
            return BindingCommitResult.Failure(
                BindingStatus.BindingError,
                BindingErrorStage.SourceWrite,
                "The binding path is not currently available.");
        }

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
            _observer.ValidateWrite(sourceCandidate);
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
            _observer.Write(sourceCandidate);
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
            return BindingCommitResult.Success(_convert(_observer.CurrentValue));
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
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_capabilities.ObservesSourceChanges)
        {
            _observer.Changed -= OnSourceChanged;
        }
        _observer.Dispose();

    }
}
