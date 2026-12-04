namespace Aprillz.MewUI.Controls;

/// <summary>
/// Wraps an item template so each item gets an <see cref="ItemContainer"/> around its content, and
/// runs the control's prepare and clear hooks against that container.
/// </summary>
/// <remarks>
/// Every realization engine builds and binds through <see cref="IDataTemplate"/>, so decorating the
/// template reaches all of them without touching container pooling.
/// </remarks>
internal sealed class ItemContainerTemplate : IDataTemplate
{
    private readonly IDataTemplate _inner;
    private readonly Func<int, bool> _isSelected;
    private readonly Func<ItemContainer> _create;
    private readonly Action<ItemContainer, object?, int> _prepareForItem;
    private readonly Action<ItemContainer, object?> _clearForItem;
    private readonly PrepareContainerHandler<ItemContainer, object?>? _prepare;
    private readonly PrepareContainerHandler<ItemContainer, object?>? _clear;

    public ItemContainerTemplate(
        IDataTemplate inner,
        Func<int, bool> isSelected,
        Func<ItemContainer> create,
        Action<ItemContainer, object?, int> prepareForItem,
        Action<ItemContainer, object?> clearForItem,
        PrepareContainerHandler<ItemContainer, object?>? prepare,
        PrepareContainerHandler<ItemContainer, object?>? clear)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(isSelected);
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(prepareForItem);
        ArgumentNullException.ThrowIfNull(clearForItem);

        _inner = inner;
        _isSelected = isSelected;
        _create = create;
        _prepareForItem = prepareForItem;
        _clearForItem = clearForItem;
        _prepare = prepare;
        _clear = clear;
    }

    public IDataTemplate Inner => _inner;

    public FrameworkElement Build(TemplateContext context)
    {
        var container = _create();
        var view = _inner.Build(context);
        FrameworkElement.RecordTemplatedParent(view, container);
        container.Content = view;
        return container;
    }

    public void Bind(FrameworkElement view, object? item, int index, TemplateContext context)
    {
        var container = (ItemContainer)view;
        container.ResetForItem();
        container.SetIndex(index);
        container.SetItem(item);
        container.SetIsSelected(_isSelected(index));
        _prepareForItem(container, item, index);

        _inner.Bind(ContentOf(container), item, index, context);
        if (_prepare != null)
        {
            container.BeginHook();
            try
            {
                _prepare(container, item, index, context);
            }
            finally
            {
                container.EndHook();
            }
        }
    }

    public void Unbind(FrameworkElement view, object? item, int index, TemplateContext context)
    {
        var container = (ItemContainer)view;
        _clear?.Invoke(container, item, index, context);
        _clearForItem(container, item);
        _inner.Unbind(ContentOf(container), item, index, context);
        container.SetIndex(-1);
        container.SetItem(null);
        container.SetIsSelected(false);
    }

    private static FrameworkElement ContentOf(ItemContainer container)
        => (FrameworkElement)container.Content!;
}
