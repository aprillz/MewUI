using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

/// <summary>
/// Built-in default styles for framework controls.
/// </summary>
public static class DefaultStyles
{
    // Style resolution can run on multiple UI threads (per-window loops, parallel tests);
    // the cache must not be mutated concurrently.
    private static readonly object _stylesLock = new();
    // Replaced rather than cleared, so a style built for the old one is not published to the new one.
    private static Dictionary<Type, Style> _styles = [];
    private static readonly Dictionary<Type, Func<Style>> _styleFactories = [];
    // Types whose static constructor this class forced to its end, so a type without a style costs one runtime call.
    private static readonly HashSet<Type> _classConstructorRun = [];
    // The default style each concrete type resolves through its base chain, null included.
    private static readonly Dictionary<Type, Style?> _typeChainStyles = [];
    private static int _typeChainVersion;
    private static volatile bool _nonControlStylesExist;

    // Whether a default style targets a type that is not a control; until one does, such elements skip the lookup.
    internal static bool NonControlStylesExist => _nonControlStylesExist;

    private static Transition[] ColorTransitions =>
        field ??=
        [
            Transition.Create(Control.BackgroundProperty),
            Transition.Create(Control.BorderBrushProperty),
            Transition.Create(TextElement.ForegroundProperty),
        ];

    private static Transition[] SliderColorTransitions =>
        field ??=
        [
            ..ColorTransitions,
            Transition.Create(Slider.FillProperty),
            Transition.Create(Slider.ThumbBrushProperty),
            Transition.Create(Slider.ThumbBorderBrushProperty),
        ];

    private static Transition[] ToggleSwitchColorTransitions =>
        field ??=
        [
            ..ColorTransitions,
            Transition.Create(ToggleSwitch.ThumbBrushProperty),
        ];

    private static StateTrigger CreateValidationBorderTrigger() =>
        new()
        {
            Match = VisualStateFlags.Invalid,
            Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Error)],
        };

    private static StateTrigger[] CreateValidationBorderTriggers(bool include)
        => include ? [CreateValidationBorderTrigger()] : [];

    /// <summary>
    /// Registers the default style of <typeparamref name="TControl"/>, the layer an application's styles sit on.
    /// </summary>
    /// <remarks>
    /// Call it from a static field initializer of the control and declare a static constructor, so the
    /// registration runs before the first instance looks its style up. The factory runs on that first lookup
    /// and must build its values from theme resolvers, since one style instance serves every theme. To start from the
    /// default style of a base type, set <see cref="Style.BasedOn"/> to <see cref="Style.ForType{T}()"/> of that type.
    /// Always returns true, so the call can initialize the field.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// On lookup, when the factory's style does not target the control type or the factory asks for the style it is building.
    /// </exception>
    public static bool Register<TControl>(Func<Style> factory) where TControl : FrameworkElement
    {
        ArgumentNullException.ThrowIfNull(factory);
        lock (_stylesLock)
        {
            _styleFactories[typeof(TControl)] = factory;
            _typeChainStyles.Clear();
            _typeChainVersion++;
            NoteTargetNoLock(typeof(TControl));
        }

        return true;
    }

    internal static void EnsureRegistered<TControl>(Func<Style> factory) where TControl : FrameworkElement
    {
        ArgumentNullException.ThrowIfNull(factory);
        lock (_stylesLock)
        {
            if (_styleFactories.TryAdd(typeof(TControl), factory))
            {
                _typeChainStyles.Clear();
            _typeChainVersion++;
                NoteTargetNoLock(typeof(TControl));
            }
        }
    }

    /// <summary>
    /// The default style an owner lays under the style an element of <paramref name="elementType"/> selects: the look
    /// <paramref name="factory"/> builds, kept in <paramref name="look"/> after the first call, over the default
    /// style of that type.
    /// </summary>
    internal static Style OwnerDefaultStyle(ref Style? look, Func<Style> factory, Type elementType)
        => OwnerStyleBuilder.LayerLook(look ??= factory(), elementType, GetStyleForTypeChain(elementType));

    private static void NoteTargetNoLock(Type targetType)
    {
        if (!typeof(Control).IsAssignableFrom(targetType))
        {
            _nonControlStylesExist = true;
        }
    }

    /// <summary>
    /// Gets the default style of the nearest type in the base chain of <paramref name="elementType"/> that
    /// has one, or null when none has.
    /// </summary>
    internal static Style? GetStyleForTypeChain(Type elementType)
    {
        int version;
        lock (_stylesLock)
        {
            if (_typeChainStyles.TryGetValue(elementType, out var cached))
            {
                return cached;
            }

            version = _typeChainVersion;
        }

        Style? style = null;
        for (Type? type = elementType;
             type != null && typeof(FrameworkElement).IsAssignableFrom(type);
             type = type.BaseType)
        {
            style = GetStyle(type);
            if (style != null)
            {
                break;
            }
        }

        lock (_stylesLock)
        {
            // A registration or reset that ran during the walk may have changed the answer.
            if (version == _typeChainVersion)
            {
                _typeChainStyles[elementType] = style;
            }
        }

        return style;
    }

    /// <summary>
    /// Gets the default style for the specified control type, or null if none registered.
    /// </summary>
    public static Style? GetStyle(Type controlType)
    {
        if (TryGetStyle(controlType, out var style))
        {
            return style;
        }

        lock (_stylesLock)
        {
            if (_classConstructorRun.Contains(controlType))
            {
                return null;
            }
        }

        // Controls register their default style in their static constructor, and a live instance does not
        // prove it has run on every runtime (Mono AOT defers it past the base constructor call), so force
        // it outside the lock and look once more.
        RunClassConstructor(controlType);
        TryGetStyle(controlType, out style);
        lock (_stylesLock)
        {
            // Noted only once the constructor has finished: until then another thread has to wait for it as well.
            _classConstructorRun.Add(controlType);
        }

        return style;
    }

    private static bool TryGetStyle(Type controlType, out Style? style)
    {
        while (true)
        {
            Func<Style>? factory;
            Dictionary<Type, Style> styles;
            lock (_stylesLock)
            {
                styles = _styles;
                if (styles.TryGetValue(controlType, out style))
                {
                    return true;
                }

                if (!_styleFactories.TryGetValue(controlType, out factory))
                {
                    style = null;
                    return false;
                }
            }

            var built = StyleFactory.Build(_stylesLock, controlType, factory, DescribeFactoryCycle);
            if (!built.TargetType.IsAssignableFrom(controlType))
            {
                throw new InvalidOperationException(
                    $"The default style registered for '{controlType.FullName}' targets '{built.TargetType.FullName}'.");
            }

            built.MarkAsDefaultStyle();
            lock (_stylesLock)
            {
                // A reset that ran meanwhile asks for a style built again.
                if (ReferenceEquals(styles, _styles))
                {
                    styles.TryAdd(controlType, built);
                    style = styles[controlType];
                    return true;
                }
            }
        }
    }

    private static string DescribeFactoryCycle(Type controlType)
        => $"The default style factory of '{controlType.FullName}' asked for the default style of that type while building it. " +
            $"Start from the default style of a base type instead: new Style(typeof({controlType.Name})) {{ BasedOn = Style.ForType<TBase>() }}.";

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2059",
        Justification = "Callers pass the runtime type chain of a live control; trimming keeps those types together with their static constructor.")]
    private static void RunClassConstructor(Type controlType)
        => RuntimeHelpers.RunClassConstructor(controlType.TypeHandle);

    // Drops instantiated styles so the next lookup re-runs the factory. The factory delegates
    // are method groups whose IL is replaced in place by Hot Reload, so they need no reset.
    internal static void ClearInstantiatedStyles()
    {
        lock (_stylesLock)
        {
            _styles = [];
            _typeChainStyles.Clear();
            _typeChainVersion++;
        }
    }

    internal static Style CreateControlBaseStyle() =>
        new(typeof(Control))
        {
            Setters =
            [
                // Foreground inherited from Window style ??not set here.
                // Disabled Foreground is handled by individual control styles, not here,
                // to avoid propagating DisabledText to child TextBlocks via inheritance.
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
            ],
        };

    private static Style CreateControlBasedStyle(Type targetType, params SetterBase[] extraSetters)
        => CreateControlBasedStyle(targetType, includeValidationBorder: false, extraSetters);

    private static Style CreateValidationControlBasedStyle(Type targetType, params SetterBase[] extraSetters)
        => CreateControlBasedStyle(targetType, includeValidationBorder: true, extraSetters);

    private static Style CreateControlBasedStyle(
        Type targetType,
        bool includeValidationBorder,
        params SetterBase[] extraSetters)
        => CreateControlBasedStyle(targetType, includeValidationBorder, VisualStateFlags.Focused, extraSetters);

    /// <summary>A control that is pressed rather than edited shows its focus only for keyboard navigation.</summary>
    private static Style CreatePressableControlStyle(Type targetType, params SetterBase[] extraSetters)
        => CreateControlBasedStyle(targetType, includeValidationBorder: true, VisualStateFlags.FocusVisible, extraSetters);

    private static Style CreateControlBasedStyle(
        Type targetType,
        bool includeValidationBorder,
        VisualStateFlags focusFlag,
        SetterBase[] extraSetters)
    {
        EnsureRegistered<Control>(CreateControlBaseStyle);
        return new(targetType)
        {
            BasedOn = GetStyle(typeof(Control)),
            Transitions = ColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ControlBackground),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                // Foreground inherited from Window style
                ..extraSetters,
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => ThemeColors.HotBorder(t))],
                },
                new StateTrigger
                {
                    Match = focusFlag,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent)],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.DisabledControlBackground),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                    ],
                },
                ..CreateValidationBorderTriggers(includeValidationBorder),
            ],
        };
    }

    internal static Style CreateCheckBoxStyle()
        => CreatePressableControlStyle(typeof(CheckBox),
            Setter.Create(Control.PaddingProperty, new Thickness(4, 2, 4, 2)));

    internal static Style CreateRadioButtonStyle()
        => CreatePressableControlStyle(typeof(RadioButton),
            Setter.Create(Control.PaddingProperty, new Thickness(4, 2, 4, 2)));

    internal static Style CreateNumericUpDownStyle()
        => CreateValidationControlBasedStyle(typeof(NumericUpDown),
            Setter.Create(Control.PaddingProperty, new Thickness(4, 2, 4, 2)),
            Setter.Create(FrameworkElement.MinHeightProperty, t => t.Metrics.BaseControlHeight),
            Setter.Create(Control.TemplateProperty, (ControlTemplate?)NumericUpDownTemplate.Instance),
            Setter.ForTarget(NumericUpDown.NAME_SPINNER, FrameworkElement.WidthProperty,
                t => t.Metrics.BaseControlHeight - t.Metrics.ControlBorderThickness * 2));

    internal static Style CreateItemsControlStyle()
        => CreateControlBasedStyle(typeof(ItemsControl));

    internal static Style CreateScrollableItemsBaseStyle()
        => CreateControlBasedStyle(typeof(ScrollableItemsBase));

    internal static Style CreateListBoxStyle()
    {
        EnsureRegistered<ScrollableItemsBase>(CreateScrollableItemsBaseStyle);
        return new(typeof(ListBox))
        {
            BasedOn = GetStyle(typeof(ScrollableItemsBase)),
            Setters =
            [
                Setter.Create(Control.PaddingProperty, t => t.Metrics.ItemsContainerPadding),
                Setter.Create(ListBox.ZebraStripingProperty, t => t.Metrics.ZebraStriping),
            ],
            Triggers = [CreateValidationBorderTrigger()],
        };
    }

    internal static Style CreateNavigationListStyle()
    {
        EnsureRegistered<ItemsControl>(CreateItemsControlStyle);
        return new(typeof(NavigationList))
        {
            BasedOn = GetStyle(typeof(ItemsControl)),
            Setters = [Setter.Create(Control.PaddingProperty, t => t.Metrics.ItemsContainerPadding)],
        };
    }

    internal static Style CreateTreeViewStyle()
        => CreateControlBasedStyle(typeof(TreeView),
            Setter.Create(Control.PaddingProperty, t => t.Metrics.ItemsContainerPadding));

    internal static Style CreateGridViewStyle()
        => CreateControlBasedStyle(typeof(GridView),
            Setter.Create(GridView.ZebraStripingProperty, t => t.Metrics.ZebraStriping),
            Setter.Create(GridView.CellPaddingProperty, t => t.Metrics.ItemPadding));

    internal static Style CreateNavigationViewStyle() =>
        new(typeof(NavigationView))
        {
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ControlBackground),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                Setter.Create(Control.BorderThicknessProperty, 0.0),
                Setter.Create(Control.CornerRadiusProperty, 0.0),
                // The rail holds a square row inside the inset its lists give their rows.
                Setter.Create(NavigationView.CompactPaneWidthProperty, t => NavigationView.CompactSlot + t.Metrics.ItemsContainerPadding.HorizontalThickness),
            ],
        };

    internal static Style CreateContextMenuStyle() =>
        new(typeof(ContextMenu))
        {
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ControlBackground),
                Setter.Create<Rendering.Brush?>(UIElement.BackdropFallbackBrushProperty, t => t.Palette.ControlBackground),
                Setter.Create(TextElement.ForegroundProperty, t => t.Palette.WindowText),
                Setter.Create(TextElement.FontFamilyProperty, t => t.Metrics.FontFamily),
                Setter.Create(TextElement.FontSizeProperty, t => t.Metrics.FontSize),
                Setter.Create(TextElement.FontWeightProperty, t => t.Metrics.FontWeight),
                Setter.Create(Control.BorderBrushProperty, t => ThemeColors.AccentTintedBorder(t)),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
                Setter.Create(Control.PaddingProperty, t => t.Metrics.ItemsContainerPadding),
                Setter.Create(ContextMenu.ItemPaddingProperty, t => t.Metrics.ItemPadding),
            ],
            Triggers = [CreateMaterialTintTrigger(t => t.Palette.ControlBackground)],
        };

    /// <summary>The trigger that turns a popup's <paramref name="background"/> into the tint shown over a system material.</summary>
    internal static StateTrigger CreateMaterialTintTrigger(Func<Theme, Color> background)
        => new()
        {
            Match = VisualStateFlags.OnBackdrop,
            Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.MaterialTint(t, background(t)))],
        };

    internal static Style CreateToolTipStyle()
    {
        var style = CreateControlBasedStyle(typeof(ToolTip),
            Setter.Create(Control.PaddingProperty, new Thickness(8, 4, 8, 4)),
            Setter.Create(TextElement.ForegroundProperty, t => t.Palette.WindowText),
            Setter.Create(TextElement.FontFamilyProperty, t => t.Metrics.FontFamily),
            Setter.Create(TextElement.FontSizeProperty, t => t.Metrics.FontSize),
            Setter.Create(TextElement.FontWeightProperty, t => t.Metrics.FontWeight),
            Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
            Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness));
        return new Style(typeof(ToolTip))
        {
            BasedOn = style.BasedOn,
            Transitions = style.Transitions,
            Setters = style.Setters,
            Triggers = [.. style.Triggers, CreateMaterialTintTrigger(t => t.Palette.ControlBackground)],
        };
    }

    internal static Style CreateGroupBoxStyle()
        => CreateContainerStyle(typeof(GroupBox));

    internal static Style CreateCalendarStyle()
        => CreateValidationControlBasedStyle(typeof(Calendar),
            Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
            Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
            Setter.Create(Control.PaddingProperty, t => t.Metrics.ItemsContainerPadding));

    internal static Style CreateBorderStyle() =>
        new(typeof(Border))
        {
            Setters =
            [
                Setter.Create(Control.CornerRadiusProperty, 0.0),
                Setter.Create(Control.BorderThicknessProperty, 0.0),
            ],
        };

    private static Style CreateContainerStyle(Type targetType, params SetterBase[] extraSetters) =>
        new(targetType)
        {
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ContainerBackground),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                Setter.Create(Control.PaddingProperty, t=>t.Metrics.ContainerPadding),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
                ..extraSetters,
            ],
        };

    internal static Style CreateWindowStyle() =>
        new(typeof(Window))
        {
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.WindowBackground),
                Setter.Create(TextElement.ForegroundProperty, t => t.Palette.WindowText),
                Setter.Create(TextElement.FontFamilyProperty, t => t.Metrics.FontFamily),
                Setter.Create(TextElement.FontSizeProperty, t => t.Metrics.FontSize),
                Setter.Create(TextElement.FontWeightProperty, t => t.Metrics.FontWeight),
                Setter.Create(Control.PaddingProperty, t=>t.Metrics.ContainerPadding),
            ],
        };

    internal static Style CreateSplitterThumbStyle() =>
        new(typeof(SplitPanel.SplitterThumb))
        {
            Transitions = ColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, Color.Transparent),
                Setter.Create(Control.BorderBrushProperty, t => ThemeColors.SplitterThumbBorder(t)),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.SplitterThumbHotBackground(t)),
                        Setter.Create(Control.BorderBrushProperty, t => ThemeColors.SplitterThumbHotBorder(t)),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.SplitterThumbPressedBackground(t)),
                        Setter.Create(Control.BorderBrushProperty, t => ThemeColors.SplitterThumbPressedBorder(t)),
                    ],
                },
            ],
        };

    internal static Style CreateScrollBarStyle() =>
        new(typeof(ScrollBar))
        {
            Transitions = ColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ScrollBarThumb),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => t.Palette.ScrollBarThumbHover)],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => t.Palette.ScrollBarThumbActive)],
                },
            ],
        };

    internal static Style CreateToggleSwitchStyle() =>
        new(typeof(ToggleSwitch))
        {
            Transitions = ToggleSwitchColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonFace),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                Setter.Create(ToggleSwitch.ThumbBrushProperty, t => t.Palette.WindowText),
                Setter.Create(Control.PaddingProperty, new Thickness(8, 4, 8, 4)),
                Setter.Create(FrameworkElement.MinHeightProperty, t => t.Metrics.BaseControlHeight),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
            ],
            Triggers =
            [
                // Checked
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.Accent),
                        Setter.Create(ToggleSwitch.ThumbBrushProperty, t => t.Palette.AccentText),
                    ],
                },
                // Hot (unchecked)
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Exclude = VisualStateFlags.Checked,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.ToggleSwitchHotBackground(t)),
                        Setter.Create(Control.BorderBrushProperty, t => ThemeColors.HotBorder(t)),
                    ],
                },
                // Hot + Checked
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot | VisualStateFlags.Checked,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.ToggleSwitchCheckedHotBackground(t))],
                },
                // Pressed (unchecked)
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Exclude = VisualStateFlags.Checked,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.ToggleSwitchPressedBackground(t))],
                },
                // Pressed + Checked
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed | VisualStateFlags.Checked,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.ToggleSwitchCheckedPressedBackground(t))],
                },
                // Focused (unchecked)
                new StateTrigger
                {
                    Match = VisualStateFlags.FocusVisible,
                    Exclude = VisualStateFlags.Checked,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent)],
                },
                // Focused + Checked
                new StateTrigger
                {
                    Match = VisualStateFlags.FocusVisible | VisualStateFlags.Checked,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent)],
                },
                // Disabled
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonDisabledBackground),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                        Setter.Create(ToggleSwitch.ThumbBrushProperty, t => t.Palette.DisabledText),
                    ],
                },
                // Disabled + Checked
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.DisabledAccent),
                        Setter.Create(ToggleSwitch.ThumbBrushProperty, t => t.Palette.DisabledControlBackground),
                    ],
                },
                CreateValidationBorderTrigger(),
            ],
        };

    internal static Style CreateSliderStyle() =>
        new(typeof(Slider))
        {
            Transitions = SliderColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ControlBackground),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                Setter.Create(Slider.FillProperty, t => t.Palette.Accent),
                Setter.Create(Slider.ThumbBrushProperty, t => t.Palette.AccentText),
                Setter.Create(Slider.ThumbBorderBrushProperty, t => t.Palette.ControlBorder),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters = [Setter.Create(Slider.ThumbBorderBrushProperty, t => ThemeColors.HotBorder(t))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.FocusVisible,
                    Setters = [Setter.Create(Slider.ThumbBorderBrushProperty, t => t.Palette.Accent)],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters = [Setter.Create(Slider.ThumbBorderBrushProperty, t => t.Palette.Accent)],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonDisabledBackground),
                        Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                        Setter.Create(Slider.FillProperty, t => t.Palette.DisabledAccent),
                        Setter.Create(Slider.ThumbBrushProperty, t => t.Palette.ButtonDisabledBackground),
                        Setter.Create(Slider.ThumbBorderBrushProperty, t => t.Palette.ControlBorder),
                    ],
                },
                CreateValidationBorderTrigger(),
            ],
        };

    internal static Style CreateThumbStyle() =>
        new(typeof(Thumb))
        {
            Transitions = ColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.AccentText),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => ThemeColors.HotBorder(t))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent)],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonDisabledBackground),
                        Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                    ],
                },
            ],
        };

    internal static Style CreateProgressBarStyle() =>
        new(typeof(ProgressBar))
        {
            Setters =
            [
                Setter.Create(FrameworkElement.HeightProperty, 8.0),
                Setter.Create(Control.CornerRadiusProperty, 8.0 / 2),
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ControlBackground),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
                Setter.Create(ProgressBar.FillProperty, t => t.Palette.Accent),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.Create(ProgressBar.FillProperty, t => t.Palette.DisabledAccent)],
                },
            ],
        };

    internal static Style CreateProgressRingStyle() =>
        new(typeof(ProgressRing))
        {
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => ThemeColors.ProgressRingTrack(t)),
                Setter.Create(ProgressRing.FillProperty, t => t.Palette.Accent),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.Create(ProgressRing.FillProperty, t => t.Palette.DisabledAccent)],
                },
            ],
        };

    internal static Style CreateExpanderStyle() =>
        new(typeof(Expander))
        {
            Setters =
            [
                Setter.Create(Control.TemplateProperty, (ControlTemplate?)ExpanderTemplate.Instance),
                Setter.Create(Control.BackgroundProperty, Color.Transparent),
                Setter.Create(Control.BorderBrushProperty, Color.Transparent),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, 0.0),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.FocusVisible,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent)],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText)],
                },
            ],
        };

    internal static Style CreateTabControlStyle() =>
        new(typeof(TabControl))
        {
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ContainerBackground),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                Setter.Create(Control.PaddingProperty, t=>t.Metrics.ContainerPadding),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Focused,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => ThemeColors.AccentTintedBorder(t))],
                },
            ],
        };

    internal static Style CreateSegmentedControlStyle() =>
        new(typeof(SegmentedControl))
        {
            Transitions = ColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonFace),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                Setter.Create(Control.PaddingProperty, Thickness.Zero),
                // The control owns the height; segments stretch to fill it (segments carry no min-height).
                Setter.Create(FrameworkElement.MinHeightProperty, t => t.Metrics.BaseControlHeight),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
            ],
            Triggers =
            [
                // Focus ring on the container.
                new StateTrigger
                {
                    Match = VisualStateFlags.FocusVisible,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent)],
                },
                CreateValidationBorderTrigger(),
            ],
        };

    internal static Style CreateSegmentedItemStyle() =>
        new(typeof(SegmentedItem))
        {
            Transitions = ColorTransitions,
            Setters =
            [
                // The idle fill carries the hover hue at zero alpha, so the fill does not ramp from white.
                Setter.Create(Control.BackgroundProperty, t => ThemeColors.TransparentHoverBackground(t)),
                // The divider on the leading edge: it takes no space from the content.
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
                Setter.Create(Control.CornerRadiusProperty, 0.0),
                Setter.Create(Control.PaddingProperty, new Thickness(12, 4)),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonHoverBackground)],
                },
                // Selected: accent-tinted face, matching ToggleButton's Checked state
                // (a segmented control is a mutually exclusive toggle group). The foreground does not change.
                new StateTrigger
                {
                    Match = VisualStateFlags.Selected,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.CheckedBackground(t))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Selected | VisualStateFlags.Hot,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.CheckedHotBackground(t))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonDisabledBackground),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Selected,
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.CheckedDisabledBackground(t))],
                },
            ],
        };

    internal static Style CreateButtonGroupButtonStyle()
    {
        EnsureRegistered<Control>(CreateControlBaseStyle);
        EnsureRegistered<Button>(CreateButtonStyle);
        return Style.DeriveFromRegisteredDefault(typeof(Button),
            transitions: [Transition.Create(Control.BackgroundProperty)],
            setters: CreateButtonGroupButtonBaseSetters(),
            triggers: CreateButtonGroupButtonTriggers());
    }

    internal static Style CreateButtonGroupToggleButtonStyle()
    {
        EnsureRegistered<Control>(CreateControlBaseStyle);
        EnsureRegistered<ToggleButton>(CreateToggleButtonStyle);
        return Style.DeriveFromRegisteredDefault(typeof(ToggleButton),
            transitions: [Transition.Create(Control.BackgroundProperty)],
            setters: CreateButtonGroupButtonBaseSetters(),
            triggers:
            [
                .. CreateButtonGroupButtonTriggers(),
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked | VisualStateFlags.Enabled,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.CheckedBackground(t))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked | VisualStateFlags.Hot | VisualStateFlags.Enabled,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.CheckedHotBackground(t))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.CheckedDisabledBackground(t)),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                    ],
                },
            ]);
    }

    // The group draws the frame and its containers the dividers, so a button contributes only its own fill and
    // takes the height of the group.
    private static SetterBase[] CreateButtonGroupButtonBaseSetters() =>
        [
            Setter.Create(Control.BackgroundProperty, t => ThemeColors.TransparentHoverBackground(t)),
            Setter.Create(Control.BorderThicknessProperty, 0.0),
            Setter.Create(Control.CornerRadiusProperty, 0.0),
            Setter.Create(FrameworkElement.MinHeightProperty, 0.0),
            Setter.Create(Control.PaddingProperty, new Thickness(12, 6)),
        ];

    private static StateTrigger[] CreateButtonGroupButtonTriggers() =>
        [
            new StateTrigger
            {
                Match = VisualStateFlags.Hot,
                Setters = [Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonHoverBackground)],
            },
            // Without a border, keyboard focus marks the button with an accent-tinted face.
            new StateTrigger
            {
                Match = VisualStateFlags.FocusVisible,
                Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.SegmentFocusBackground(t))],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.FocusVisible | VisualStateFlags.Hot,
                Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.SegmentFocusHotBackground(t))],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.Pressed,
                Setters = [Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonPressedBackground)],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.None,
                Exclude = VisualStateFlags.Enabled,
                Setters =
                [
                    Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonDisabledBackground),
                    Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                ],
            },
        ];

    internal static Style CreateButtonGroupStyle() =>
        new(typeof(ButtonGroup))
        {
            Transitions = ColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonFace),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                Setter.Create(Control.PaddingProperty, Thickness.Zero),
                Setter.Create(FrameworkElement.MinHeightProperty, t => t.Metrics.BaseControlHeight),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
            ],
            // No container focus trigger: each button is its own Tab stop and marks its own focus
            // (accent-tinted face). A container border ring would double-indicate and hide which
            // button is focused.
        };

    internal static Style CreateMenuBarStyle() =>
        new(typeof(MenuBar))
        {
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonFace),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),

                Setter.Create(Control.PaddingProperty, new Thickness(4, 2, 4, 2)),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
            ],
        };

    internal static Style CreateButtonStyle() =>
        new(typeof(Button))
        {
            Transitions = ColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonFace),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),

                Setter.Create(Control.PaddingProperty, new Thickness(8, 4, 8, 4)),
                Setter.Create(FrameworkElement.MinHeightProperty, t => t.Metrics.BaseControlHeight),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
            ],
            Triggers =
            [
                // Hot
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonHoverBackground),
                        Setter.Create(Control.BorderBrushProperty, t => ThemeColors.HotBorder(t)),
                    ],
                },
                // Focused (border only)
                new StateTrigger
                {
                    Match = VisualStateFlags.FocusVisible,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent)],
                },
                // Pressed
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonPressedBackground),
                        Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent),
                    ],
                },
                // Disabled
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonDisabledBackground),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                    ],
                },
            ],
        };

    // A face lies on the owner's chrome, so it clears the base fill and border; the states are the button's.
    internal static Style CreateDropDownFaceStyle()
    {
        EnsureRegistered<Control>(CreateControlBaseStyle);
        EnsureRegistered<Button>(CreateButtonStyle);
        return new Style(typeof(DropDownFaceButton))
        {
            BasedOn = GetStyle(typeof(Button)),
            Transitions = [Transition.Create(Control.BackgroundProperty)],
            Setters =
            [
                // The hover hue at zero alpha, not Color.Transparent: that constant is white, so the fill
                // would ramp from white and flash bright over dark chrome on the way in and out again.
                Setter.Create(Control.BackgroundProperty, t => ThemeColors.TransparentHoverBackground(t)),
                Setter.Create(Control.BorderThicknessProperty, 0.0),
            ],
            Triggers =
            [
                // On an accent chrome the half under the pointer reacts within the accent instead of
                // reverting to the button face. The owner's style turns this on by naming the face.
                new StateTrigger
                {
                    Conditions = [PropertyCondition.When(DropDownFaceButton.IsOnAccentProperty, true)],
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.AccentHotBackgroundTransparent(t)),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.AccentText),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Conditions = [PropertyCondition.When(DropDownFaceButton.IsOnAccentProperty, true)],
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.AccentHotBackground(t))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Conditions = [PropertyCondition.When(DropDownFaceButton.IsOnAccentProperty, true)],
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.AccentPressedBackground(t))],
                },
            ],
        };
    }

    internal static Style CreateToolBarStyle() =>
        new(typeof(ToolBar))
        {
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ControlBackground),
                Setter.Create(Control.PaddingProperty, new Thickness(4, 2, 4, 2)),
                Setter.Create(Control.BorderThicknessProperty, 0.0),
            ],
        };

    internal static Style CreateToolBarLabelStyle() =>
        new(typeof(Label))
        {
            Transitions = ColorTransitions,
            Setters =
            [
                Setter.Create(Control.BorderThicknessProperty, 0.0),
                Setter.Create(Control.PaddingProperty, new Thickness(0)),

                // A label has no button face to keep it off its neighbours, so the gap is part of its look
                // rather than something the toolbar adds when it builds one.
                Setter.Create(FrameworkElement.MarginProperty, new Thickness(4, 0, 4, 0)),
                Setter.Create(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center),
            ],
            Triggers =
            [
                // A label runs nothing, so it has no disabled state of its own; it dims with the toolbar
                // because a line of ordinary text left bright among dimmed entries reads as still live.
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText)],
                },
            ],
        };

    internal static Style CreateToolBarGroupPlateStyle() =>
        new(typeof(ToolBarGroupPlate))
        {
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ContainerBackground),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, 0.0),
            ],
            // The plate is also the frame of the overflow popup, which may stand on a material.
            Triggers = [CreateMaterialTintTrigger(t => t.Palette.ContainerBackground)],
        };

    internal static Style CreateToolBarDropIndicatorStyle() =>
        new(typeof(ToolBarDropIndicator))
        {
            Setters = [Setter.Create(Control.BackgroundProperty, t => t.Palette.Accent)],
        };

    internal static Style CreateToolBarButtonStyle()
    {
        EnsureRegistered<Control>(CreateControlBaseStyle);
        EnsureRegistered<Button>(CreateButtonStyle);
        return Style.DeriveFromRegisteredDefault(typeof(Button),
            transitions: [Transition.Create(Control.BackgroundProperty)],
            setters: CreateToolBarButtonBaseSetters(),
            triggers: CreateToolBarButtonTriggers());
    }

    internal static Style CreateToolBarOverflowButtonStyle()
    {
        EnsureRegistered<Control>(CreateControlBaseStyle);
        EnsureRegistered<Button>(CreateButtonStyle);
        return Style.DeriveFromRegisteredDefault(typeof(Button),
            transitions: [Transition.Create(Control.BackgroundProperty)],
            setters: CreateToolBarButtonBaseSetters(),
            triggers:
            [
                .. CreateToolBarButtonTriggers(),

                // The same fill a checked toggle entry carries, because the state is the same claim: this
                // face is what the thing on screen belongs to. Both composite over the group's plate.
                new StateTrigger
                {
                    Match = VisualStateFlags.Active | VisualStateFlags.Enabled,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.ToolBarCheckedBackground(t))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Active | VisualStateFlags.Hot | VisualStateFlags.Enabled,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.CheckedHotBackground(t))],
                },
            ]);
    }

    internal static Style CreateToolBarToggleButtonStyle()
    {
        EnsureRegistered<Control>(CreateControlBaseStyle);
        EnsureRegistered<ToggleButton>(CreateToggleButtonStyle);
        return Style.DeriveFromRegisteredDefault(typeof(ToggleButton),
            transitions: [Transition.Create(Control.BackgroundProperty)],
            setters: CreateToolBarButtonBaseSetters(),
            triggers:
            [
                .. CreateToolBarButtonTriggers(),

                // Checked fills are the group's plate tinted, not a button face tinted: an entry sits on
                // ContainerBackground here, so compositing over anything else lands at a different colour
                // than the same tint would elsewhere. Enabled is part of the match rather than left out of
                // it, because triggers apply in order and the last match wins.
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked | VisualStateFlags.Enabled,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.ToolBarCheckedBackground(t))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked | VisualStateFlags.Hot | VisualStateFlags.Enabled,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.CheckedHotBackground(t))],
                },

                // The tint a disabled ToggleButton keeps, over this surface.
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty,
                            t => ThemeColors.ToolBarCheckedDisabledBackground(t)),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                    ],
                },
            ]);
    }

    // The toolbar paints the row, so an entry contributes only its own fill. The idle fill carries the
    // hover hue at zero alpha rather than Color.Transparent, which is white and would make the fill ramp
    // from white and flash bright over a dark toolbar.
    private static SetterBase[] CreateToolBarButtonBaseSetters() =>
        [
            Setter.Create(Control.BackgroundProperty, t => ThemeColors.TransparentHoverBackground(t)),
            Setter.Create(Control.BorderThicknessProperty, 0.0),
            Setter.Create(Control.PaddingProperty, new Thickness(6, 2, 6, 2)),
        ];

    private static StateTrigger[] CreateToolBarButtonTriggers() =>
        [
            new StateTrigger
            {
                Match = VisualStateFlags.Hot,
                Setters = [Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonHoverBackground)],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.Pressed,
                Setters = [Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonPressedBackground)],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.None,
                Exclude = VisualStateFlags.Enabled,
                Setters =
                [
                    // No fill at all, only dimmed content: an entry that cannot run contributes nothing to
                    // the row, and a disabled colour would sit on the group's plate as a solid block.
                    Setter.Create(Control.BackgroundProperty, t => ThemeColors.TransparentHoverBackground(t)),
                    Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                ],
            },
        ];

    internal static Style CreateDropDownButtonStyle() =>
        new(typeof(DropDownButton))
        {
            Transitions = ColorTransitions,
            Setters = CreateDropDownButtonChromeSetters(DropDownButtonTemplate.Instance),
            Triggers = CreateDropDownButtonChromeTriggers(),
        };

    internal static Style CreateSplitButtonStyle() =>
        new(typeof(SplitButton))
        {
            Transitions = ColorTransitions,
            Setters =
            [
                .. CreateDropDownButtonChromeSetters(SplitButtonTemplate.Instance),
                Setter.ForTarget(SplitButton.NAME_SEPARATOR, Control.BackgroundProperty, t => t.Palette.ControlBorder),
            ],
            Triggers = CreateDropDownButtonChromeTriggers(),
        };

    // The owner owns the chrome (the template forwards it to a wrapping Border) and the face parts
    // own their fill, so hover and press read per face while focus and the open state ring the whole
    // control the way a ComboBox does.
    private static SetterBase[] CreateDropDownButtonChromeSetters(ControlTemplate template) =>
        [
            Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonFace),
            Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
            Setter.Create(Control.PaddingProperty, new Thickness(8, 4, 8, 4)),
            Setter.Create(FrameworkElement.MinHeightProperty, t => t.Metrics.BaseControlHeight),
            Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
            Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
            Setter.Create(Control.TemplateProperty, (ControlTemplate?)template),
        ];

    private static StateTrigger[] CreateDropDownButtonChromeTriggers() =>
        [
            new StateTrigger
            {
                Match = VisualStateFlags.Hot,
                Setters =
                [
                    Setter.Create(Control.BorderBrushProperty, t => ThemeColors.HotBorder(t)),
                ],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.FocusVisible,
                Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent)],
            },
            // Focus moves into the menu while it is open, so the open state carries the same accent
            // ring; without it the control would look unfocused for as long as the menu is up.
            new StateTrigger
            {
                Match = VisualStateFlags.Active,
                Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent)],
            },
            new StateTrigger
            {
                Match = VisualStateFlags.None,
                Exclude = VisualStateFlags.Enabled,
                Setters =
                [
                    Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonDisabledBackground),
                    Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                ],
            },
        ];

    internal static Style CreateToggleButtonStyle() =>
        new(typeof(ToggleButton))
        {
            Transitions = ColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonFace),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),

                Setter.Create(Control.PaddingProperty, new Thickness(8, 4, 8, 4)),
                Setter.Create(FrameworkElement.MinHeightProperty, t => t.Metrics.BaseControlHeight),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
            ],
            Triggers =
            [
                // Unchecked states
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonHoverBackground),
                        Setter.Create(Control.BorderBrushProperty, t => ThemeColors.HotBorder(t)),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.FocusVisible,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent)],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonPressedBackground),
                        Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent),
                    ],
                },
                // Checked states
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.CheckedBackground(t))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked | VisualStateFlags.Hot,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.CheckedHotBackground(t)),
                        Setter.Create(Control.BorderBrushProperty, t => ThemeColors.HotBorder(t)),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked | VisualStateFlags.FocusVisible,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent)],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked | VisualStateFlags.Pressed,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.CheckedPressedBackground(t)),
                        Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent),
                    ],
                },
                // Disabled
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonDisabledBackground),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Checked,
                    Exclude = VisualStateFlags.Enabled,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => ThemeColors.CheckedDisabledBackground(t))],
                },
                CreateValidationBorderTrigger(),
            ],
        };

    internal static Style CreateTextBaseStyle()
        => CreateTextInputStyle(typeof(TextBase), TextBase.SelectionBackgroundProperty);

    internal static Style CreateMultiLineTextBoxStyle()
        => CreateTextInputStyle(typeof(MultiLineTextBox), TextBase.SelectionBackgroundProperty);

    internal static Style CreateSyntaxViewerStyle()
        => CreateTextInputStyle(typeof(SyntaxViewer), SyntaxViewer.SelectionBackgroundProperty);

    private static Style CreateTextInputStyle(Type targetType, MewProperty<Color> selectionBackground) =>
        new(targetType)
        {
            Transitions = ColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ControlBackground),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),

                Setter.Create(Control.PaddingProperty, new Thickness(4, 2, 4, 2)),
                Setter.Create(FrameworkElement.MinHeightProperty, t => t.Metrics.BaseControlHeight),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
                // A neutral tint while unfocused keeps the selection visible without reading as the active one.
                Setter.Create(selectionBackground, t => ThemeColors.InactiveSelectionBackground(t)),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => ThemeColors.HotBorder(t))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Focused,
                    Setters =
                    [
                        Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent),
                        Setter.Create(selectionBackground, t => t.Palette.SelectionBackground),
                    ],
                },
                // Disabled
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.DisabledControlBackground),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                    ],
                },
                CreateValidationBorderTrigger(),
            ],
        };

    internal static Style CreateDropDownBaseStyle() =>
        new(typeof(DropDownBase))
        {
            Transitions = ColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonFace),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),

                Setter.Create(Control.PaddingProperty, new Thickness(8, 4, 8, 4)),
                Setter.Create(FrameworkElement.MinHeightProperty, t => t.Metrics.BaseControlHeight),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
                Setter.ForTarget(DropDownBase.NAME_PLACEHOLDER, TextElement.ForegroundProperty, t => t.Palette.PlaceholderText),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonHoverBackground),
                        Setter.Create(Control.BorderBrushProperty, t => ThemeColors.HotBorder(t)),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Focused,
                    Setters =
                    [
                        Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent),
                        // The placeholder gives way while the control has the keyboard.
                        Setter.ForTarget(DropDownBase.NAME_PLACEHOLDER, UIElement.IsVisibleProperty, false),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Active,
                    Setters =
                    [
                        Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent),
                        Setter.ForTarget(DropDownBase.NAME_CHEVRON, GlyphElement.KindProperty, GlyphKind.ChevronUp),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonPressedBackground),
                        Setter.Create(Control.BorderBrushProperty, t => t.Palette.Accent),
                    ],
                },
                // Disabled
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonDisabledBackground),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                    ],
                },
                CreateValidationBorderTrigger(),
            ],
        };

    internal static Style CreateComboBoxStyle()
    {
        var style = CreateDropDownStyle(typeof(ComboBox), DropDownTemplates.ComboBox);
        return new(typeof(ComboBox))
        {
            BasedOn = style.BasedOn,
            Setters = [.. style.Setters, Setter.Create(ComboBox.ZebraStripingProperty, t => t.Metrics.ZebraStriping)],
        };
    }

    internal static Style CreateDatePickerStyle() => CreateDropDownStyle(typeof(DatePicker), DropDownTemplates.DatePicker);

    internal static Style CreateColorPickerStyle() => CreateDropDownStyle(typeof(ColorPicker), DropDownTemplates.ColorPicker);

    private static Style CreateDropDownStyle(Type targetType, ControlTemplate template) =>
        new(targetType)
        {
            BasedOn = GetStyle(typeof(DropDownBase)),
            Setters = [Setter.Create(Control.TemplateProperty, (ControlTemplate?)template)],
        };

    internal static Style CreateTabHeaderButtonStyle() =>
        new(typeof(TabHeaderButton))
        {
            Transitions = ColorTransitions,
            Setters =
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonFace),
                Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),

                Setter.Create(Control.PaddingProperty, new Thickness(8, 4, 8, 4)),
                Setter.Create(FrameworkElement.MinHeightProperty, t => t.Metrics.BaseControlHeight),
                Setter.Create(Control.CornerRadiusProperty, t => t.Metrics.ControlCornerRadius),
                Setter.Create(Control.BorderThicknessProperty, t => t.Metrics.ControlBorderThickness),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonHoverBackground),
                        Setter.Create(Control.BorderBrushProperty, t => ThemeColors.HotBorder(t)),
                    ],
                },
                // Selected
                new StateTrigger
                {
                    Match = VisualStateFlags.Selected,
                    Setters = [Setter.Create(Control.BackgroundProperty, t => t.Palette.ContainerBackground)],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Selected,
                    Exclude = VisualStateFlags.Focused,
                    Setters =
                    [
                        Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),

                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Selected | VisualStateFlags.Focused,
                    Setters =
                    [
                        Setter.Create(Control.BorderBrushProperty, t => ThemeColors.AccentTintedBorder(t)),

                    ],
                },
                // Disabled (non-selected)
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonDisabledBackground),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                    ],
                },
                // Disabled + Selected
                new StateTrigger
                {
                    Match = VisualStateFlags.Selected,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ContainerBackground),
                        Setter.Create(Control.BorderBrushProperty, t => t.Palette.ControlBorder),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                    ],
                },
            ],
        };
}
