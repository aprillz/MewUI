namespace Aprillz.MewUI.Controls;

/// <summary>
/// A control with a clickable header that expands/collapses its content.
/// </summary>
/// <remarks>The default template's header row is the <see cref="PART_HEADER_TOGGLE"/> part.</remarks>
[TemplatePart(PART_HEADER_TOGGLE, typeof(ToggleButton))]
public partial class Expander : HeaderedContentControl
{
    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<Expander>(DefaultStyles.CreateExpanderStyle);

    /// <summary>
    /// The optional toggle part of a template; its checked state and <see cref="IsExpanded"/> follow each other.
    /// </summary>
    public const string PART_HEADER_TOGGLE = "PART_HeaderToggle";

    public static readonly MewProperty<bool> IsExpandedProperty =
        MewProperty<bool>.Register<Expander>(nameof(IsExpanded), true,
            MewPropertyOptions.AffectsLayout | MewPropertyOptions.AffectsVisualState | MewPropertyOptions.BindsTwoWayByDefault,
            static (self, oldValue, newValue) => self.OnIsExpandedPropertyChanged(oldValue, newValue));

    private ToggleButton? _headerToggle;

    public static readonly MewProperty<double> GlyphSizeProperty =
        MewProperty<double>.Register<Expander>(nameof(GlyphSize), 4.0, MewPropertyOptions.AffectsRender);

    static Expander()
    {
        FocusableProperty.OverrideDefaultValue<Expander>(true);
    }

    /// <summary>
    /// Gets or sets whether the content is expanded.
    /// </summary>
    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    internal override void OnAccessKey()
    {
        Focus();
        CommitTargetValue(IsExpandedProperty, !IsExpanded);
    }

    protected virtual void OnIsExpandedChanged(bool oldValue, bool newValue)
    {
        if (!HotReload.HotReloadState.IsRestoring(this))
        {
            ExpandedChanged?.Invoke(newValue);
        }
    }

    private void OnIsExpandedPropertyChanged(bool oldValue, bool newValue)
    {
        if (_headerToggle != null && _headerToggle.IsChecked != newValue)
        {
            _headerToggle.CommitIsChecked(newValue);
        }

        OnIsExpandedChanged(oldValue, newValue);
    }

    private void OnHeaderToggleCheckedChanged(bool isChecked)
    {
        if (IsExpanded != isChecked)
        {
            CommitTargetValue(IsExpandedProperty, isChecked);
        }
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        var toggle = GetTemplateChild<ToggleButton>(PART_HEADER_TOGGLE);
        if (toggle == null)
        {
            return;
        }

        _headerToggle = toggle;
        toggle.CommitIsChecked(IsExpanded);
        toggle.CheckedChanged += OnHeaderToggleCheckedChanged;
    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();

        var toggle = _headerToggle;
        if (toggle == null)
        {
            return;
        }

        _headerToggle = null;
        toggle.CheckedChanged -= OnHeaderToggleCheckedChanged;
    }

    /// <summary>
    /// Gets or sets the chevron glyph size.
    /// </summary>
    public double GlyphSize
    {
        get => GetValue(GlyphSizeProperty);
        set => SetValue(GlyphSizeProperty, value);
    }

    /// <summary>
    /// Occurs when the expanded state changes.
    /// </summary>
    public event Action<bool>? ExpandedChanged;

    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        if (IsExpanded)
            return state with { Flags = state.Flags | VisualStateFlags.Checked };
        return state;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);

        if (!IsEffectivelyEnabled)
        {
            return;
        }

        if (e.Key == Key.Space || e.Key == Key.Enter)
        {
            CommitTargetValue(IsExpandedProperty, !IsExpanded);
            e.Handled = true;
        }
    }
}
