using System.Runtime.CompilerServices;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Keeps the one <see cref="TemplateContext"/> each built container owns, for a realization engine
/// that builds, binds and recycles containers through an <see cref="IDataTemplate"/>.
/// </summary>
internal sealed class TemplateContextTable
{
    // Weak, so a container dropped from the pool takes its context with it.
    private readonly ConditionalWeakTable<FrameworkElement, TemplateContext> _contexts = new();

    public FrameworkElement Build(IDataTemplate template)
    {
        var context = new TemplateContext();
        var view = template.Build(context);
        _contexts.Add(view, context);
        return view;
    }

    /// <summary>
    /// Binds the view to an item. A <paramref name="key"/> other than the one it was bound under means the view
    /// shows another item now, which must not appear as a change from the look of the previous one.
    /// </summary>
    public void Bind(FrameworkElement view, IDataTemplate template, object? item, int index, object? key)
    {
        var context = _contexts.GetValue(view, static _ => new TemplateContext());

        // A view that entered the window for this item is held already, which is every row that scrolls in.
        if (view.FindVisualRoot() is Window window && !view.HoldsTransitionsSince(window, window.CompletedPassCount) &&
            (!context.IsBound || !Equals(context.BoundKey, key)))
        {
            UIElement.HoldTransitionsUnder(view);
        }

        context.BoundKey = key;
        context.BindTemplate(view, template, item, index);
    }

    public void Unbind(FrameworkElement view)
    {
        if (_contexts.TryGetValue(view, out var context))
        {
            context.BoundKey = null;
            context.UnbindTemplate(view);
        }
    }
}
