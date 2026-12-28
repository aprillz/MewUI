using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Base class for all controls.
/// </summary>
public abstract partial class Control : TextElement
    , IVisualTreeHost
{
    static Control() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<Control>(DefaultStyles.CreateControlBaseStyle);

    #region MewProperty Declarations

    /// <summary>The background color.</summary>
    public static readonly MewProperty<Color> BackgroundProperty =
        MewProperty<Color>.Register<Control>(nameof(Background), Color.Transparent, MewPropertyOptions.AffectsRender);

    /// <summary>The border color.</summary>
    public static readonly MewProperty<Color> BorderBrushProperty =
        MewProperty<Color>.Register<Control>(nameof(BorderBrush), Color.Transparent, MewPropertyOptions.AffectsRender);

    /// <summary>The template whose built tree replaces the control's own visuals.</summary>
    public static readonly MewProperty<ControlTemplate?> TemplateProperty =
        MewProperty<ControlTemplate?>.Register<Control>(nameof(Template), null,
            MewPropertyOptions.AffectsLayout,
            static (self, oldValue, newValue) => self.OnTemplateChanged());

    /// <summary>Corner radius for background/border rendering.</summary>
    public static readonly MewProperty<double> CornerRadiusProperty =
        MewProperty<double>.Register<Control>(nameof(CornerRadius), 0.0, MewPropertyOptions.AffectsRender);

    /// <summary>The border thickness.</summary>
    public static readonly MewProperty<double> BorderThicknessProperty =
        MewProperty<double>.Register<Control>(nameof(BorderThickness), 0.0,
            MewPropertyOptions.AffectsLayout | MewPropertyOptions.AffectsRender);

    /// <summary>The inner padding.</summary>
    public static readonly MewProperty<Thickness> PaddingProperty =
        MewProperty<Thickness>.Register<Control>(nameof(Padding), default, MewPropertyOptions.AffectsLayout);

    private static readonly MewPropertyKey<bool> IsPressedPropertyKey =
        MewProperty<bool>.RegisterReadOnly<Control>(nameof(IsPressed), false,
            MewPropertyOptions.AffectsRender | MewPropertyOptions.AffectsVisualState);

    /// <summary>
    /// Whether this control is currently in the pressed state. Read-only; set internally via
    /// <see cref="SetPressed"/>. Participates in style triggers.
    /// </summary>
    public static readonly MewProperty<bool> IsPressedProperty = IsPressedPropertyKey.Property;

    private static readonly IReadOnlyList<ValidationError> EMPTY_VALIDATION_ERRORS =
        Array.Empty<ValidationError>();

    private static readonly MewPropertyKey<bool> HasValidationErrorPropertyKey =
        MewProperty<bool>.RegisterReadOnly<Control>(nameof(HasValidationError), false,
            MewPropertyOptions.AffectsVisualState);

    /// <summary>
    /// Gets whether any binding on this control currently has a validation error.
    /// </summary>
    public static readonly MewProperty<bool> HasValidationErrorProperty =
        HasValidationErrorPropertyKey.Property;

    private static readonly MewPropertyKey<IReadOnlyList<ValidationError>> ValidationErrorsPropertyKey =
        MewProperty<IReadOnlyList<ValidationError>>.RegisterReadOnly<Control>(
            nameof(ValidationErrors),
            EMPTY_VALIDATION_ERRORS);

    /// <summary>
    /// Gets an immutable snapshot of the current per-property binding validation errors on this control.
    /// </summary>
    public static readonly MewProperty<IReadOnlyList<ValidationError>> ValidationErrorsProperty =
        ValidationErrorsPropertyKey.Property;

    #endregion

    // VisualState system fields
    private VisualState _visualState;

    private Dictionary<int, ValidationError>? _validationErrors;

    private PathGeometry? _sharedOuterPath;
    private PathGeometry? _sharedInnerPath;

    /// <summary>
    /// Gets or sets the background color.
    /// </summary>
    public Color Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    /// <summary>
    /// Whether drawing this control starts by filling its bounds with an opaque color, which lets the text
    /// drawn over it use subpixel antialiasing on a surface that carries per-pixel alpha.
    /// </summary>
    internal virtual bool FillsBoundsOpaquely => Background.A == 255;

    /// <summary>
    /// Whether drawing this control opens an opaque backdrop scope. Not over an element that clears its box for the
    /// window's material or reads what is drawn behind it: a backend may hold the scope in a layer, where the cleared
    /// pixels would clear nothing and the drawing so far cannot be read.
    /// </summary>
    internal bool OpensOpaqueBackdropScope => FillsBoundsOpaquely && !HasSystemBackdropHoleBelow() && !HasBackdropBelow();

    internal override CornerRadius BackdropCornerRadius
    {
        get
        {
            if (TemplateVisualRoot is Control root)
            {
                // A clear square root shows no box of its own, so it says nothing about the shape.
                var corners = root.BackdropCornerRadius;
                if (corners != default || root.Background.A != 0)
                {
                    return corners;
                }
            }

            return new(CornerRadius);
        }
    }

    /// <summary>
    /// Gets or sets the border color.
    /// </summary>
    public Color BorderBrush
    {
        get => GetValue(BorderBrushProperty);
        set => SetValue(BorderBrushProperty, value);
    }

    /// <summary>
    /// Gets or sets the corner radius for background/border rendering.
    /// </summary>
    public double CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    /// <summary>
    /// Gets or sets the border thickness.
    /// </summary>
    public double BorderThickness
    {
        get => GetValue(BorderThicknessProperty);
        set => SetValue(BorderThicknessProperty, value);
    }

    /// <summary>
    /// Gets or sets the inner padding.
    /// </summary>
    public Thickness Padding
    {
        get => GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    /// <summary>
    /// Gets the content bounds (bounds minus padding).
    /// </summary>
    protected Rect ContentBounds => Bounds.Deflate(Padding);

    /// <summary>
    /// Takes focus when the control can hold it. A control that runs something on its access key says so
    /// by overriding this; for the rest, taking focus is the whole of what the key can do, and letting it
    /// bubble past a control that can be focused loses it.
    /// </summary>
    internal override void OnAccessKey()
    {
        if (Focusable && IsEffectivelyEnabled)
        {
            Focus();
            return;
        }

        base.OnAccessKey();
    }

    #region VisualState System

    /// <summary>
    /// Gets the current visual state. Updated automatically before each OnRender.
    /// </summary>
    protected VisualState CurrentVisualState => _visualState;

    /// <summary>
    /// Gets whether the control is currently pressed.
    /// </summary>
    public bool IsPressed => GetValue(IsPressedProperty);

    /// <summary>
    /// Gets whether any binding on this control currently has an error.
    /// </summary>
    public bool HasValidationError => GetValue(HasValidationErrorProperty);

    /// <summary>
    /// Gets an immutable snapshot of the current per-property binding errors on this control.
    /// </summary>
    public IReadOnlyList<ValidationError> ValidationErrors => GetValue(ValidationErrorsProperty);

    /// <summary>
    /// Sets the pressed state. Change notification drives <see cref="UIElement.InvalidateVisualState"/>
    /// and <see cref="Element.InvalidateVisual"/> via the property's AffectsVisualState/AffectsRender flags.
    /// </summary>
    protected void SetPressed(bool pressed) => SetValue(IsPressedPropertyKey, pressed);

    /// <summary>
    /// Computes the current visual state. Override to include control-specific state: add the type's own
    /// bits to the base result's <see cref="VisualState.CustomFlags"/> without clearing the bits already there.
    /// Called once per render frame before OnRender.
    /// </summary>
    protected virtual VisualState ComputeVisualState()
    {
        var flags = ComputeElementStateFlags();
        if (HasValidationError)
        {
            flags |= VisualStateFlags.Invalid;
        }

        if ((flags & VisualStateFlags.Enabled) != 0 && IsPressed)
        {
            flags |= VisualStateFlags.Pressed;
        }

        return new VisualState { Flags = flags };
    }

    internal sealed override bool StylesByDefault => true;

    internal sealed override void ComputeStyleStateBits(out VisualStateFlags flags, out uint customFlags)
    {
        var state = ComputeVisualState();
        flags = state.Flags;
        customFlags = state.CustomFlags;
    }

    internal sealed override void OnStyleStateBitsChanging(VisualStateFlags flags, uint customFlags)
        => _visualState = new VisualState { Flags = flags, CustomFlags = customFlags };

    internal sealed override void OnStyleStateBitsChanged(
        VisualStateFlags oldFlags,
        uint oldCustomFlags,
        VisualStateFlags newFlags,
        uint newCustomFlags)
        => OnVisualStateChanged(
            new VisualState { Flags = oldFlags, CustomFlags = oldCustomFlags },
            new VisualState { Flags = newFlags, CustomFlags = newCustomFlags });

    internal override void OnBindingErrorChanged(int propertyId, BindingError? error)
    {
        bool changed;
        if (error?.Status != BindingStatus.ValidationError)
        {
            changed = _validationErrors?.Remove(propertyId) == true;
        }
        else
        {
            var property = MewPropertyRegistry.GetProperty(propertyId);
            if (property == null)
            {
                return;
            }

            var validationError = new ValidationError(property, error.Message);
            _validationErrors ??= new Dictionary<int, ValidationError>(capacity: 2);
            changed = !_validationErrors.TryGetValue(propertyId, out var previous) ||
                previous != validationError;
            _validationErrors[propertyId] = validationError;
        }

        if (!changed)
        {
            return;
        }

        IReadOnlyList<ValidationError> snapshot;
        if (_validationErrors == null || _validationErrors.Count == 0)
        {
            snapshot = EMPTY_VALIDATION_ERRORS;
        }
        else
        {
            var entries = new KeyValuePair<int, ValidationError>[_validationErrors.Count];
            ((ICollection<KeyValuePair<int, ValidationError>>)_validationErrors).CopyTo(entries, 0);
            Array.Sort(entries, static (left, right) => left.Key.CompareTo(right.Key));
            var errors = new ValidationError[entries.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                errors[i] = entries[i].Value;
            }
            snapshot = Array.AsReadOnly(errors);
        }

        SetValue(ValidationErrorsPropertyKey, snapshot);
        SetValue(HasValidationErrorPropertyKey, snapshot.Count != 0);
    }

    /// <summary>
    /// Called when the visual state changes.
    /// Most controls do NOT need to override this - Style + StateTrigger handles state-based values automatically.
    /// </summary>
    protected virtual void OnVisualStateChanged(VisualState oldState, VisualState newState)
    { }

    protected override Size MeasureOverride(Size availableSize)
    {
        ApplyTemplate();

        return base.MeasureOverride(availableSize);
    }

    private ControlTemplateInstance? _templateInstance;
    private bool _templateStale;

    /// <summary>
    /// Gets or sets the template that provides this control's visual tree; null keeps the control's
    /// own drawn visuals.
    /// </summary>
    public ControlTemplate? Template
    {
        get => GetValue(TemplateProperty);
        set => SetValue(TemplateProperty, value);
    }

    /// <summary>
    /// Builds and attaches the current template if it is not applied yet.
    /// Returns true when a new instance was built.
    /// </summary>
    protected bool ApplyTemplate()
    {
        if (_templateStale)
        {
            _templateStale = false;
            DetachTemplateInstance();
        }

        var template = Template;
        if (template == null || _templateInstance != null)
        {
            return false;
        }

        ApplyTemplateCore(template);
        return true;
    }

    private void ApplyTemplateCore(ControlTemplate template)
    {
        var context = new ControlTemplateContext(this);
        Element? attachingRoot = null;
        bool applyStarted = false;
        try
        {
            var root = template.Build(this, context)
                ?? throw new InvalidOperationException("The template build returned no visual root.");
            if (ReferenceEquals(root, this))
            {
                throw new InvalidOperationException("The template visual root cannot be the control itself.");
            }
            if (root.Parent != null)
            {
                throw new InvalidOperationException("The template visual root already has a visual parent.");
            }

            // The parent setter can throw after linking the root. Only a validated root is ours to detach.
            RecordTemplatedParent(root, this);
            attachingRoot = root;
            root.Parent = this;
            var instance = new ControlTemplateInstance { VisualRoot = root, Context = context };
            _templateInstance = instance;
            attachingRoot = null;

            // Projected content inherits from the attached presenter.
            WirePresenters(root, instance);
            ApplyTargetStyleValuesToNewTemplate();
            ReleaseSlotVisuals();
            applyStarted = true;
            OnApplyTemplate();
        }
        catch
        {
            RollbackTemplate(context, attachingRoot, applyStarted);
            throw;
        }
    }

    private void RollbackTemplate(ControlTemplateContext context, Element? attachingRoot, bool applyStarted)
    {
        try
        {
            // A callback may already have replaced this template.
            if (ReferenceEquals(_templateInstance?.Context, context))
            {
                DetachTemplateInstance(notifyControl: applyStarted, rollback: true);
            }
            else
            {
                context.ReleaseBindings(rollback: true);
                if (attachingRoot?.Parent == this)
                {
                    attachingRoot.Parent = null;
                }
            }
        }
        catch (Exception cleanupError)
        {
            // Keep the original build or application exception visible to the caller.
            System.Diagnostics.Debug.WriteLine($"Template rollback failed: {cleanupError}");
        }
    }

    private void WirePresenters(Element root, ControlTemplateInstance instance)
    {
        // Kept out of ApplyTemplate: a capturing lambda there allocates its closure on every call, built or not.
        VisualTree.Visit(root, element =>
        {
            if (element is ContentPresenter presenter && presenter.ProjectionOwner == null)
            {
                instance.Presenters.Add(presenter);
                presenter.AttachToTemplatedParent(this);
            }
        });
    }

    /// <summary>
    /// Runs before <see cref="OnApplyTemplate"/>: a slot the template did not take over gives up its
    /// visual position under the control here, so a derived hook already sees the final tree.
    /// </summary>
    private protected virtual void ReleaseSlotVisuals() { }

    /// <summary>
    /// Runs before <see cref="OnTemplateDetached"/>: slots return to their visual position under the control.
    /// </summary>
    private protected virtual void RestoreSlotVisuals() { }

    internal Element? TemplateVisualRoot => _templateInstance?.VisualRoot;

    internal sealed override Element? FindStyleTarget(string name) => _templateInstance?.Context.Find(name);

    /// <summary>Gets whether a template's visual tree is built and attached.</summary>
    protected internal bool IsTemplateApplied => _templateInstance != null;

    /// <summary>
    /// Gets the part registry of the applied template, through which the control binds its properties
    /// to parts; null while no template is applied.
    /// </summary>
    protected internal ControlTemplateContext? AppliedTemplateContext => _templateInstance?.Context;

    /// <summary>
    /// Gets the slot a <see cref="ContentPresenter"/> shows when its ContentSource is not set; null leaves
    /// such a presenter to show its own content.
    /// </summary>
    protected virtual MewProperty<Element?>? DefaultContentSource => null;

    internal MewProperty<Element?>? ResolveDefaultContentSource() => DefaultContentSource;

    internal void RefreshTemplatePresenters(MewProperty property)
    {
        var instance = _templateInstance;
        if (instance == null)
        {
            return;
        }

        for (int i = 0; i < instance.Presenters.Count; i++)
        {
            if (instance.Presenters[i].ResolvedContentSource == property)
            {
                instance.Presenters[i].UpdateProjection();
            }
        }
    }

    /// <summary>
    /// Called after the template's visual tree is built and attached. Look up named parts and connect them here.
    /// </summary>
    protected virtual void OnApplyTemplate() { }

    /// <summary>
    /// Called after the template's visual tree is detached, on a template change or a rebuild. Release
    /// what <see cref="OnApplyTemplate"/> connected; the parts are discarded afterwards.
    /// </summary>
    protected virtual void OnTemplateDetached() { }

    /// <summary>
    /// Returns the named template part, or null when no template is applied or the part is missing.
    /// </summary>
    /// <param name="name">The part name registered during the template build.</param>
    /// <exception cref="InvalidOperationException">The part is registered with another type.</exception>
    protected T? GetTemplateChild<T>(string name) where T : Element
    {
        var part = _templateInstance?.Context.Find(name);
        if (part == null)
        {
            return null;
        }

        if (part is T typed)
        {
            return typed;
        }

        throw new InvalidOperationException(
            $"The {GetType().Name} template registered '{name}' as {part.GetType().Name}; the control needs {typeof(T).Name}.");
    }

    /// <summary>
    /// Returns the named template part the control cannot work without.
    /// </summary>
    /// <param name="name">The part name registered during the template build.</param>
    /// <exception cref="InvalidOperationException">The part is missing or registered with another type.</exception>
    protected T GetRequiredTemplateChild<T>(string name) where T : Element
        => GetTemplateChild<T>(name)
            ?? throw new InvalidOperationException(
                $"The {GetType().Name} template must register a {typeof(T).Name} part named '{name}'.");

    private void OnTemplateChanged()
    {
        // Tear down eagerly so focus inside the old tree unwinds via OnDetaching;
        // the replacement builds lazily on the next measure.
        DetachTemplateInstance();
    }

    private void DetachTemplateInstance(bool notifyControl = true, bool rollback = false)
    {
        var instance = _templateInstance;
        if (instance != null)
        {
            _templateInstance = null;

            // Release projected content first so it is not discarded with the template tree.
            for (int i = 0; i < instance.Presenters.Count; i++)
            {
                instance.Presenters[i].DetachFromTemplatedParent();
            }

            instance.Context.ReleaseBindings(rollback);

            if (instance.VisualRoot.Parent == this)
            {
                instance.VisualRoot.Parent = null;
            }

            RestoreSlotVisuals();
            if (notifyControl)
            {
                OnTemplateDetached();
            }
        }
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
        => _templateInstance == null || visitor(_templateInstance.VisualRoot);

    protected override Size MeasureContent(Size availableSize)
    {
        if (_templateInstance != null)
        {
            var root = _templateInstance.VisualRoot;
            root.Measure(availableSize);
            return root.DesiredSize;
        }

        return base.MeasureContent(availableSize);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        if (_templateInstance != null)
        {
            _templateInstance.VisualRoot.Arrange(bounds);
        }
        else
        {
            base.ArrangeContent(bounds);
        }
    }

    protected override void OnRender(IGraphicsContext context)
    {
        base.OnRender(context);

        // A template owns the control's entire visuals; drawing the built-in chrome
        // underneath it would double-render and defeat re-templating.
        if (_templateInstance != null)
        {
            return;
        }

        var bg = GetValue(BackgroundProperty);
        var border = GetValue(BorderBrushProperty);

        if (bg.A == 0 && (BorderThickness <= 0 || border.A == 0))
        {
            return;
        }

        DrawBackgroundAndBorder(context, Bounds, bg, border, BorderThickness, CornerRadius);
    }

    protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        base.OnThemeChanged(oldTheme, newTheme);

        if (Template?.RebuildOnThemeChange == true)
        {
            // Deferring the detach keeps the theme broadcast walk from mutating the tree it is traversing.
            InvalidateTemplateInstance();
        }
    }

    /// <summary>Marks the applied template instance for a lazy rebuild.</summary>
    private void InvalidateTemplateInstance()
    {
        if (_templateInstance == null)
        {
            return;
        }

        _templateStale = true;
        InvalidateMeasure();
    }

    #endregion

    /// <summary>
    /// Notifies controls when an inherited font property changes on an ancestor.
    /// Called by the inheritance propagation system.
    /// </summary>
    internal void InvalidateFontCache(MewProperty property)
    {
        if (property.Id == FontFamilyProperty.Id ||
            property.Id == FontSizeProperty.Id ||
            property.Id == FontWeightProperty.Id ||
            property.Id == FontStyleProperty.Id ||
            property.Id == LineHeightProperty.Id ||
            property.Id == LetterSpacingProperty.Id)
        {
            OnFontCacheInvalidated(property);
        }
    }

    protected virtual void OnFontCacheInvalidated(MewProperty property)
    {
    }

    /// <summary>
    /// Returns this control's inherited font properties in text-engine form. The style folds to the
    /// engine's italic flag here: two states are all a font backend can tell apart today.
    /// </summary>
    protected TextRunStyle GetTextRunStyle()
        => new(FontFamily, FontSize, FontWeight, FontStyle == FontStyle.Italic);

    protected Size MeasureEngineText(
        ReadOnlySpan<char> text,
        double maxWidth = double.PositiveInfinity,
        TextWrapping wrapping = TextWrapping.NoWrap,
        bool transient = false)
    {
        if (text.IsEmpty)
        {
            return Size.Empty;
        }

        var style = GetTextRunStyle();
        return TextLayoutOperations.Measure(
            GetGraphicsFactory(), text.ToString(), GetDpi(), in style, maxWidth, wrapping, transient,
            LetterSpacing, ResolvedLineHeight);
    }

    protected void DrawEngineText(
        IGraphicsContext context,
        ReadOnlySpan<char> text,
        Rect bounds,
        Color color,
        TextAlignment horizontalAlignment = TextAlignment.Left,
        TextAlignment verticalAlignment = TextAlignment.Top,
        TextWrapping wrapping = TextWrapping.NoWrap,
        TextTrimming trimming = TextTrimming.None,
        object? owner = null,
        bool transient = false)
    {
        if (text.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var style = GetTextRunStyle();
        var layout = TextLayoutOperations.GetOrCreate(
            GetGraphicsFactory(),
            text.ToString(),
            GetDpi(),
            in style,
            bounds.Width,
            bounds.Height,
            wrapping,
            trimming,
            horizontalAlignment,
            transient: transient,
            letterSpacing: LetterSpacing,
            lineHeight: ResolvedLineHeight);
        TextLayoutOperations.DrawInBounds(
            context, layout, bounds, color, verticalAlignment, owner ?? this, transient: transient);
    }

    protected override void OnDpiChanged(uint oldDpi, uint newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);

        if (Template?.RebuildOnDpiChange == true)
        {
            InvalidateTemplateInstance();
        }
    }

    protected Color PickAccentBorder(Theme theme, Color baseBorder, in VisualState state, double hoverMix = 0.6)
    {
        if (!state.IsEnabled)
        {
            return baseBorder;
        }

        var accent = theme.Palette.Accent;

        if (state.IsFocused || state.IsActive || state.IsPressed)
        {
            // If the control uses the standard border color, keep the strong accent border.
            // If a custom border was supplied, tint it toward the accent instead of hard-replacing it.
            // This avoids "jumping" to a ButtonFace/ControlBorder-based accent when Background/BorderBrush is customized.
            return baseBorder == theme.Palette.ControlBorder
                ? accent
                : Color.Composite(baseBorder, theme.Palette.AccentBorderActiveOverlay);
        }

        if (state.IsHot)
        {
            var overlay = hoverMix == 0.6
                ? theme.Palette.AccentBorderHotOverlay
                : accent.WithAlpha((byte)Math.Clamp(Math.Round(hoverMix * 255.0), 0, 255));

            return Color.Composite(baseBorder, overlay);
        }

        return baseBorder;
    }

    protected Color PickButtonBackground(in VisualState state, Color? normalBackground = null)
    {
        var baseBg = normalBackground ?? Background;

        if (!state.IsEnabled)
        {
            return Theme.Palette.ButtonDisabledBackground;
        }

        if (state.IsPressed || state.IsActive)
        {
            return Color.Composite(baseBg, Theme.Palette.AccentPressedOverlay);
        }

        if (state.IsHot)
        {
            return Color.Composite(baseBg, Theme.Palette.AccentHoverOverlay);
        }

        return baseBg;
    }

    protected Color PickControlBackground(in VisualState state, Color? normalBackground = null)
    {
        return state.IsEnabled ? (normalBackground ?? Background) : Theme.Palette.DisabledControlBackground;
    }

    protected Color PickControlBackground(in VisualState state, Color normalBackground)
    {
        return state.IsEnabled ? normalBackground : Theme.Palette.DisabledControlBackground;
    }

    protected double GetBorderVisualInset()
    {
        if (BorderThickness <= 0)
        {
            return 0;
        }

        var dpiScale = GetDpi() / 96.0;
        return LayoutRounding.SnapThicknessToPixels(BorderThickness, dpiScale, 1);
    }

    internal BorderRenderMetrics GetBorderRenderMetrics(Rect bounds, double borderThicknessDip, double cornerRadiusDip, bool snapBounds = true)
    {
        var dpiScale = GetDpi() / 96.0;
        var borderThickness = borderThicknessDip <= 0 ? 0 : LayoutRounding.SnapThicknessToPixels(borderThicknessDip, dpiScale, 1);
        var radius = cornerRadiusDip <= 0 ? 0 : LayoutRounding.RoundToPixel(cornerRadiusDip, dpiScale);

        if (snapBounds)
            bounds = LayoutRounding.SnapBoundsRectToPixels(bounds, dpiScale);

        return new BorderRenderMetrics(bounds, dpiScale, new Thickness(borderThickness), new CornerRadius(radius));
    }

    protected void DrawBackgroundAndBorder(
        IGraphicsContext context,
        Rect bounds,
        Color background,
        Color borderBrush,
        double borderThicknessDip,
        double cornerRadiusDip)
    {
        if (background.A == 0 && (borderThicknessDip <= 0 || borderBrush.A == 0))
        {
            return;
        }

        var metrics = GetBorderRenderMetrics(bounds, borderThicknessDip, cornerRadiusDip);

        if (metrics.IsSimple)
        {
            DrawBackgroundAndBorderSimple(context, in metrics, background, borderBrush);
        }
        else
        {
            DrawBackgroundAndBorderComplex(context, in metrics, background, borderBrush);
        }
    }

    /// <summary>
    /// Creates DPI-snapped border render metrics from non-uniform thickness and corner radius.
    /// </summary>
    internal static BorderRenderMetrics CreateBorderRenderMetrics(
        Rect bounds, double dpiScale, Thickness borderThickness, CornerRadius cornerRadius)
    {
        bounds = LayoutRounding.SnapBoundsRectToPixels(bounds, dpiScale);

        var bt = new Thickness(
            borderThickness.Left <= 0 ? 0 : LayoutRounding.SnapThicknessToPixels(borderThickness.Left, dpiScale, 1),
            borderThickness.Top <= 0 ? 0 : LayoutRounding.SnapThicknessToPixels(borderThickness.Top, dpiScale, 1),
            borderThickness.Right <= 0 ? 0 : LayoutRounding.SnapThicknessToPixels(borderThickness.Right, dpiScale, 1),
            borderThickness.Bottom <= 0 ? 0 : LayoutRounding.SnapThicknessToPixels(borderThickness.Bottom, dpiScale, 1));

        var cr = new CornerRadius(
            cornerRadius.TopLeft <= 0 ? 0 : LayoutRounding.RoundToPixel(cornerRadius.TopLeft, dpiScale),
            cornerRadius.TopRight <= 0 ? 0 : LayoutRounding.RoundToPixel(cornerRadius.TopRight, dpiScale),
            cornerRadius.BottomRight <= 0 ? 0 : LayoutRounding.RoundToPixel(cornerRadius.BottomRight, dpiScale),
            cornerRadius.BottomLeft <= 0 ? 0 : LayoutRounding.RoundToPixel(cornerRadius.BottomLeft, dpiScale));

        cr = BorderGeometry.ClampRadii(bounds, cr);

        return new BorderRenderMetrics(bounds, dpiScale, bt, cr);
    }

    /// <summary>
    /// Draws background and border with per-side thickness and per-corner radius.
    /// Falls back to the optimized uniform path when both are uniform.
    /// </summary>
    protected void DrawBackgroundAndBorder(
        IGraphicsContext context,
        Rect bounds,
        Color background,
        Color borderBrush,
        Thickness borderThickness,
        CornerRadius cornerRadius)
    {
        if (background.A == 0 && (borderThickness == Thickness.Zero || borderBrush.A == 0))
        {
            return;
        }

        var metrics = CreateBorderRenderMetrics(bounds, GetDpi() / 96.0, borderThickness, cornerRadius);

        if (metrics.IsSimple)
        {
            DrawBackgroundAndBorderSimple(context, in metrics, background, borderBrush);
        }
        else
        {
            DrawBackgroundAndBorderComplex(context, in metrics, background, borderBrush);
        }
    }

    private static void DrawBackgroundAndBorderSimple(
        IGraphicsContext context,
        in BorderRenderMetrics metrics,
        Color background,
        Color borderBrush)
    {
        var bounds = metrics.Bounds;
        var borderThickness = metrics.UniformThickness;
        var radius = metrics.UniformRadius;

        if (background.A > 0)
        {
            // The background stops at the stroke's centre line, the way WPF draws its simple
            // border: filled to the outer contour it would sit under the stroke's outer
            // antialiased fringe and bleed past the border.
            var backgroundBounds = bounds;
            double backgroundRadius = radius;
            if (borderThickness > 0 && borderBrush.A > 0)
            {
                double inset = borderThickness / 2;
                backgroundBounds = bounds.Inflate(-inset, -inset);
                backgroundRadius = Math.Max(0, radius - inset);
            }

            if (backgroundBounds.Width > 0 && backgroundBounds.Height > 0)
            {
                if (backgroundRadius > 0)
                {
                    context.FillRoundedRectangle(backgroundBounds, backgroundRadius, backgroundRadius, background);
                }
                else
                {
                    context.FillRectangle(backgroundBounds, background);
                }
            }
        }

        if (borderThickness > 0 && borderBrush.A > 0)
        {
            if (radius > 0)
            {
                context.DrawRoundedRectangle(bounds, radius, radius, borderBrush, borderThickness, strokeInset: true);
            }
            else
            {
                context.DrawRectangle(bounds, borderBrush, borderThickness, strokeInset: true);
            }
        }
    }

    /// <summary>
    /// Fills the background of a frame whose stroke goes over its children: to the stroke's centre line, where
    /// <see cref="GetFrameChildClip"/> stops the children too.
    /// </summary>
    private protected void DrawFrameBackground(IGraphicsContext context)
    {
        var background = Background;
        if (background.A == 0)
        {
            return;
        }

        var metrics = GetBorderRenderMetrics(GetSnappedBorderBounds(Bounds), BorderThickness, CornerRadius);
        GetFrameInterior(in metrics, out var rect, out double radius);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        if (radius > 0)
        {
            context.FillRoundedRectangle(rect, radius, radius, background);
        }
        else
        {
            context.FillRectangle(rect, background);
        }
    }

    /// <summary>
    /// Draws the stroke of a frame over its children, the way <see cref="Border"/> draws its own: the stroke
    /// covers the edge the children were clipped at, which a clip region leaves jagged.
    /// </summary>
    private protected void DrawFrameStroke(IGraphicsContext context)
    {
        var borderBrush = BorderBrush;
        var metrics = GetBorderRenderMetrics(GetSnappedBorderBounds(Bounds), BorderThickness, CornerRadius);
        double thickness = metrics.UniformThickness;
        if (thickness <= 0 || borderBrush.A == 0)
        {
            return;
        }

        double radius = metrics.UniformRadius;
        if (radius > 0)
        {
            context.DrawRoundedRectangle(metrics.Bounds, radius, radius, borderBrush, thickness, strokeInset: true);
        }
        else
        {
            context.DrawRectangle(metrics.Bounds, borderBrush, thickness, strokeInset: true);
        }
    }

    /// <summary>The clip of the children of a frame that draws its stroke over them.</summary>
    private protected ChildClip GetFrameChildClip()
    {
        var metrics = GetBorderRenderMetrics(GetSnappedBorderBounds(Bounds), BorderThickness, CornerRadius);
        GetFrameInterior(in metrics, out var rect, out double radius);
        return ChildClip.Rounded(rect, Math.Min(radius, Math.Max(0, Math.Min(rect.Width, rect.Height) / 2)));
    }

    // A visible stroke shares its centre line with the background and the children; without one they reach
    // the inner contour, which is the outer contour when there is no thickness either.
    private void GetFrameInterior(in BorderRenderMetrics metrics, out Rect rect, out double radius)
    {
        double thickness = metrics.UniformThickness;
        double inset = thickness > 0 && BorderBrush.A > 0 ? thickness / 2 : thickness;
        rect = metrics.Bounds.Inflate(-inset, -inset);
        radius = Math.Max(0, metrics.UniformRadius - inset);
    }

    private void DrawBackgroundAndBorderComplex(
        IGraphicsContext context,
        in BorderRenderMetrics metrics,
        Color background,
        Color borderBrush)
    {
        // Border first: fill entire outer contour with border color.
        // Background then overwrites the inner area - no seam at the boundary.
        // Gate on HasAnyBorder, not UniformThickness (= Left only): a non-uniform border may have Left == 0 while
        // its other sides are non-zero (e.g. a tab/border-tab open on one side), which must still draw a border.
        if (borderBrush.A > 0 && metrics.HasAnyBorder)
        {
            var outerPath = _sharedOuterPath ??= new PathGeometry();
            BorderGeometry.GenerateOuterContour(outerPath, in metrics);
            if (!outerPath.IsEmpty)
            {
                context.FillPath(outerPath, borderBrush);
            }
        }

        if (background.A > 0)
        {
            var innerPath = _sharedInnerPath ??= new PathGeometry();
            BorderGeometry.GenerateBackgroundRegion(innerPath, in metrics);
            if (!innerPath.IsEmpty)
            {
                context.FillPath(innerPath, background);
            }
        }
    }

    /// <summary>
    /// Represents the visual interaction state of a control.
    /// Stored on Control, compared per-frame, drives OnVisualStateChanged.
    /// </summary>
    protected readonly struct VisualState : IEquatable<VisualState>
    {
        /// <summary>Framework-defined state flags.</summary>
        public VisualStateFlags Flags { get; init; }

        /// <summary>
        /// Control-defined state bits, matched by <see cref="StateTrigger.MatchCustom"/> and
        /// <see cref="StateTrigger.ExcludeCustom"/>. The control type chain owns their meaning: a derived
        /// type continues after the bits its base types use.
        /// </summary>
        public uint CustomFlags { get; init; }

        public bool IsEnabled => (Flags & VisualStateFlags.Enabled) != 0;

        public bool IsHot => (Flags & VisualStateFlags.Hot) != 0;

        public bool IsFocused => (Flags & VisualStateFlags.Focused) != 0;

        public bool IsFocusVisible => (Flags & VisualStateFlags.FocusVisible) != 0;

        public bool IsPressed => (Flags & VisualStateFlags.Pressed) != 0;

        public bool IsActive => (Flags & VisualStateFlags.Active) != 0;

        public bool IsChecked => (Flags & VisualStateFlags.Checked) != 0;

        public bool IsIndeterminate => (Flags & VisualStateFlags.Indeterminate) != 0;

        public bool Equals(VisualState other)
            => Flags == other.Flags && CustomFlags == other.CustomFlags;

        public override bool Equals(object? obj) => obj is VisualState o && Equals(o);

        public override int GetHashCode() => HashCode.Combine(Flags, CustomFlags);

        public static bool operator ==(VisualState a, VisualState b) => a.Equals(b);

        public static bool operator !=(VisualState a, VisualState b) => !a.Equals(b);
    }
}
