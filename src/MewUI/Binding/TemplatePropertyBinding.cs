using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

/// <summary>
/// Connects a property of a template part to a property of the control the template was built for.
/// The part receives the value at the binding tier. A two-way binding commits what the part commits to the
/// control, and writes any other change of the part back as a current value.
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
    // While the part follows the control, and while the control takes what the part has.
    private bool _updating;
    private bool _writing;
    private bool _committing;

    // What the part commits while the control takes an earlier value: a change handler can set another.
    private bool _hasLaterValue;
    private TTarget _laterValue = default!;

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
        // The part is given what the control kept once the write is done.
        if (_writing)
        {
            return;
        }

        bool wasUpdating = _updating;
        _updating = true;
        try
        {
            PushSource();
        }
        finally
        {
            _updating = wasUpdating;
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

        // A transition of the part reports every step on the way to a value the control already has.
        var value = (TTarget)_target.GetSettledValue(_targetProperty)!;
        if (EqualityComparer<TTarget>.Default.Equals(value, _convert(_owner.GetBindingValue(_sourceProperty))))
        {
            return;
        }

        _updating = true;
        try
        {
            _writing = true;
            try
            {
                _owner.SetCurrentValue(_sourceProperty, _convertBack!(value));
            }
            finally
            {
                _writing = false;
            }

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
    {
        if (_convertBack == null)
        {
            return BindingCommitResult.Success(value);
        }

        // A control bound to its own part would hand the commit back, so a later one waits for its turn.
        if (_committing)
        {
            _hasLaterValue = true;
            _laterValue = (TTarget)value!;
            return BindingCommitResult.Success(value);
        }

        // A part can commit while it is being given a value, as a popup does when its opening is cancelled.
        bool wasUpdating = _updating;
        _committing = true;
        _updating = true;
        _hasLaterValue = false;
        try
        {
            var result = CommitToOwner((TTarget)value!, _convertBack);
            if (!result.Succeeded)
            {
                return KeepOnPart((TTarget)value!, result);
            }

            return _hasLaterValue && !Equals(_laterValue, result.Value)
                ? CommitToOwner(_laterValue, _convertBack)
                : result;
        }
        finally
        {
            _updating = wasUpdating;
            _committing = false;
            _laterValue = default!;
        }
    }

    /// <summary>Leaves the part with an input the control could not take, for the user to correct.</summary>
    private BindingCommitResult KeepOnPart(TTarget candidate, BindingCommitResult failure)
    {
        try
        {
            _target.UpdateBindingTarget(_targetProperty, candidate);
            return failure;
        }
        catch (Exception ex)
        {
            return BindingCommitResult.Failure(BindingStatus.ValidationError, BindingErrorStage.TargetValidation, ex);
        }
    }

    private BindingCommitResult CommitToOwner(TTarget candidate, Func<TTarget, TSource> convertBack)
    {
        TSource sourceCandidate;
        try
        {
            sourceCandidate = convertBack(candidate);
        }
        catch (Exception ex)
        {
            return BindingCommitResult.Failure(BindingStatus.ValidationError, BindingErrorStage.ConvertBack, ex);
        }

        try
        {
            _owner.PropertyStore.ValidateValueCandidate(_sourceProperty, sourceCandidate);
        }
        catch (Exception ex)
        {
            return BindingCommitResult.Failure(BindingStatus.ValidationError, BindingErrorStage.SourceValidation, ex);
        }

        bool wasWriting = _writing;
        _writing = true;
        try
        {
            _owner.CommitFromBinding(_sourceProperty, sourceCandidate);
        }
        catch (Exception ex)
        {
            return BindingCommitResult.Failure(BindingStatus.BindingError, BindingErrorStage.SourceWrite, ex);
        }
        finally
        {
            _writing = wasWriting;
        }

        try
        {
            var kept = _convert(_owner.GetBindingValue(_sourceProperty));
            if (!Equals(kept, candidate))
            {
                // The part shows the value it committed; the one the control kept reaches it as a change back.
                _target.UpdateBindingTarget(_targetProperty, candidate);
            }

            PushSource();
            return BindingCommitResult.Success(_convert(_owner.GetBindingValue(_sourceProperty)));
        }
        catch (Exception ex)
        {
            return BindingCommitResult.Failure(BindingStatus.BindingError, BindingErrorStage.Consistency, ex);
        }
    }

    public void Dispose()
    {
        _owner.RemovePropertyBindingCallback(_sourceProperty.Id, _sourceChanged);
        if (_targetChanged != null)
        {
            _target.RemovePropertyBindingCallback(_targetProperty.Id, _targetChanged);
        }
    }
}
