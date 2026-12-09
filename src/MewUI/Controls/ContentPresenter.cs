namespace Aprillz.MewUI.Controls;

/// <summary>
/// The place inside a control template where content is shown: a slot of the templated parent, or data of
/// its own that a template turns into a view.
/// </summary>
/// <remarks>
/// A presenter shows a slot when <see cref="ContentSource"/> is set or the templated parent has a default
/// slot. Otherwise it shows <see cref="Content"/>.
/// </remarks>
public sealed class ContentPresenter : FrameworkElement, IVisualTreeHost
{
    public static readonly MewProperty<object?> ContentProperty =
        MewProperty<object?>.Register<ContentPresenter>(nameof(Content), null,
            MewPropertyOptions.None,
            static (self, _, _) => self.UpdateProjection());

    public static readonly MewProperty<IDataTemplate?> ContentTemplateProperty =
        MewProperty<IDataTemplate?>.Register<ContentPresenter>(nameof(ContentTemplate), null,
            MewPropertyOptions.None,
            static (self, _, _) => self.OnContentTemplateChanged());

    private Element? _projected;
    private MewProperty<Element?>? _contentSource;
    private FrameworkElement? _dataView;
    private TemplateContext? _dataContext;
    private IDataTemplate? _dataViewTemplate;
    private bool _dataViewBuilt;

    /// <summary>
    /// Gets or sets which slot of the templated parent to show; null shows the parent's default slot, or
    /// <see cref="Content"/> when the parent has none.
    /// </summary>
    /// <remarks>
    /// Set it to another element-typed slot (e.g. Header) inside the template build.
    /// </remarks>
    [FluentExcluded("Template wiring")]
    public MewProperty<Element?>? ContentSource
    {
        get => _contentSource;
        set
        {
            if (ReferenceEquals(_contentSource, value))
            {
                return;
            }

            _contentSource = value;
            UpdateProjection();
        }
    }

    /// <summary>
    /// Gets or sets the data to show when no slot is shown. An element is shown as it is; any other value
    /// goes through <see cref="ContentTemplate"/>, or is shown as its text without one.
    /// </summary>
    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    /// <summary>
    /// Gets or sets the template that builds the view for <see cref="Content"/>. The view is built once and
    /// bound again when the data changes.
    /// </summary>
    public IDataTemplate? ContentTemplate
    {
        get => GetValue(ContentTemplateProperty);
        set => SetValue(ContentTemplateProperty, value);
    }

    // An unset ContentSource follows the owner's slot, so a bare presenter works in any template
    // without the author knowing which property that control displays.
    internal MewProperty<Element?>? ResolvedContentSource
        => _contentSource ?? ProjectionOwner?.ResolveDefaultContentSource();

    // The control whose slot this presenter projects while its template is applied.
    internal Control? ProjectionOwner { get; private set; }

    // A duplicate presenter for the same slot loses ownership to the last writer; a projection
    // counts only while the content is still parented here, so the loser degrades to empty.
    private Element? ActiveProjection
    {
        get
        {
            var projected = _projected;
            return projected != null && projected.Parent == this ? projected : null;
        }
    }

    internal void AttachToTemplatedParent(Control owner)
    {
        ProjectionOwner = owner;
        UpdateProjection();
    }

    internal void DetachFromTemplatedParent()
    {
        ProjectionOwner = null;
        UpdateProjection();
    }

    internal void UpdateProjection()
    {
        Element? content;
        var source = ResolvedContentSource;
        if (source != null)
        {
            UnbindDataView();
            content = ProjectionOwner?.PropertyStore.GetValue(source);
        }
        else
        {
            content = ResolveDataContent();
        }

        if (ReferenceEquals(_projected, content))
        {
            return;
        }

        if (_projected != null && _projected.Parent == this)
        {
            _projected.Parent = null;
        }

        _projected = content;
        if (content != null)
        {
            // The Parent setter normalizes reassignment, so the content moves here even when
            // it is still visually attached to the control (pre-template compatibility path).
            content.Parent = this;
        }

        InvalidateMeasure();
    }

    private Element? ResolveDataContent()
    {
        object? data = Content;
        if (data is Element element)
        {
            UnbindDataView();
            return element;
        }

        if (data == null)
        {
            // The view is kept for the next value; only its binding to the previous one is released.
            UnbindDataView();
            return null;
        }

        var template = ContentTemplate;
        if (!_dataViewBuilt || !ReferenceEquals(_dataViewTemplate, template))
        {
            ReleaseDataView();
            _dataContext = new TemplateContext();
            _dataView = template == null ? new TextBlock() : template.Build(_dataContext);
            _dataViewTemplate = template;
            _dataViewBuilt = true;
        }

        if (template == null)
        {
            ((TextBlock)_dataView!).Text = data.ToString() ?? string.Empty;
        }
        else
        {
            _dataContext!.BindTemplate(_dataView!, template, data, index: -1);
        }

        return _dataView;
    }

    private void UnbindDataView()
    {
        if (_dataView != null && _dataViewTemplate != null)
        {
            _dataContext!.UnbindTemplate(_dataView);
        }
    }

    private void ReleaseDataView()
    {
        UnbindDataView();
        _dataContext?.Dispose();
        _dataContext = null;
        _dataView = null;
        _dataViewTemplate = null;
        _dataViewBuilt = false;
    }

    private void OnContentTemplateChanged()
    {
        if (ResolvedContentSource == null)
        {
            UpdateProjection();
        }
    }

    protected override Size MeasureContent(Size availableSize)
    {
        var projected = ActiveProjection;
        if (projected == null)
        {
            return Size.Empty;
        }

        // Left until now: a view built during the template build precedes the presenter's own owner.
        if (ReferenceEquals(projected, _dataView) && _dataView.TemplatedParent == null)
        {
            RecordTemplatedParent(_dataView, TemplatedParent ?? this);
        }

        projected.Measure(availableSize);
        return projected.DesiredSize;
    }

    protected override void ArrangeContent(Rect bounds)
    {
        var projected = ActiveProjection;
        projected?.Arrange(bounds);
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
    {
        var projected = ActiveProjection;
        return projected == null || visitor(projected);
    }
}
