using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

/// <summary>
/// Bridges a <see cref="MewProperty{T}"/> on a <see cref="MewObject"/> to an <see cref="ObservableValue{T}"/>.
/// Handles cycle prevention automatically via a re-entrancy guard.
/// </summary>
internal sealed class MewPropertyBinding<T> : IPropertyBinding
{
    private readonly MewObject _owner;
    private readonly MewProperty<T> _property;
    private readonly ObservableValue<T> _source;
    private readonly BindingCapabilities _capabilities;
    private bool _committing;

    public BindingCapabilities Capabilities => _capabilities;

    public MewPropertyBinding(
        MewObject owner,
        MewProperty<T> property,
        ObservableValue<T> source,
        BindingMode mode)
    {
        _owner = owner;
        _property = property;
        _source = source;
        _capabilities = BindingCapabilities.FromMode(mode);

        if (_capabilities.ObservesSourceChanges)
        {
            WeakEventManager.AddHandler(
                ObservableValueWeakEvents<T>.Changed,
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

        var value = _source.Value;
        _owner.ApplyBindingTargetValue(_property, value);
    }

    public void UpdateTargetFromSource() => OnSourceChanged();

    public void UpdateTargetValue(object? value)
    {
        _owner.UpdateBindingTarget(_property, (T)value!);
    }

    public BindingCommitResult CommitTargetValue(object? value)
    {
        bool wasCommitting = _committing;
        _committing = true;
        try
        {
            try
            {
                _source.Value = (T)value!;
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
                return BindingCommitResult.Success(_source.Value);
            }
            catch (Exception ex)
            {
                return BindingCommitResult.Failure(
                    BindingStatus.BindingError,
                    BindingErrorStage.Consistency,
                    ex);
            }
        }
        finally
        {
            _committing = wasCommitting;
        }
    }

    public void Dispose()
    {
        if (_capabilities.ObservesSourceChanges)
        {
            WeakEventManager.RemoveHandler(ObservableValueWeakEvents<T>.Changed, _source, this);
        }

    }
}
