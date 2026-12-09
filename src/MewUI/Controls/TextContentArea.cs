using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>A text control that lays out, draws and hit-tests its text inside the content host of a template.</summary>
internal interface ITextContentAreaOwner
{
    /// <summary>Measures the text box without the control's own border.</summary>
    Size MeasureTextArea(Size availableSize);

    /// <summary>Lays the text viewport and its scroll bars out in the area's bounds.</summary>
    void ArrangeTextArea(Rect bounds);

    /// <summary>Draws what the control draws inside its border: the text or the placeholder.</summary>
    void RenderTextArea(IGraphicsContext context);

    UIElement? HitTestTextArea(Point point);

    bool VisitTextAreaChildren(Func<Element, bool> visitor);

    ChildClip? GetTextAreaChildClip(UIElement child);
}

/// <summary>Holds a text control's text in the content host part, doing what the control does inside its border.</summary>
internal sealed class TextContentArea : FrameworkElement, IVisualTreeHost
{
    private readonly ITextContentAreaOwner _owner;

    public TextContentArea(ITextContentAreaOwner owner) => _owner = owner;

    protected override Size MeasureContent(Size availableSize) => _owner.MeasureTextArea(availableSize);

    protected override void ArrangeContent(Rect bounds) => _owner.ArrangeTextArea(bounds);

    protected override void OnRender(IGraphicsContext context) => _owner.RenderTextArea(context);

    protected override UIElement? OnHitTest(Point point)
        => IsVisible && IsHitTestVisible && IsEffectivelyEnabled && Bounds.Contains(point) ? _owner.HitTestTextArea(point) : null;

    protected override ChildClip? GetChildClip(UIElement child) => _owner.GetTextAreaChildClip(child);

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor) => _owner.VisitTextAreaChildren(visitor);
}
