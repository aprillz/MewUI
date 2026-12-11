using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

/// <summary>
/// Provides the names of the built-in styles that <see cref="FrameworkElement.StyleName"/> can reference.
/// </summary>
/// <remarks>
/// These styles are registered in the application-level <see cref="StyleSheet"/> automatically.
/// </remarks>
public static class BuiltInStyles
{
    /// <summary>Gets the style name of a flat (borderless) button.</summary>
    public static string FlatButton
    {
        get
        {
            FrameworkNamedStyles.Register("flat-button", CreateFlatButtonStyle);
            return "flat-button";
        }
    }

    /// <summary>Gets the style name of an accent-colored button.</summary>
    public static string AccentButton
    {
        get
        {
            FrameworkNamedStyles.Register("accent-button", CreateAccentButtonStyle);
            return "accent-button";
        }
    }

    /// <summary>Gets the style name of an accent-colored split button.</summary>
    /// <remarks>
    /// The accent is carried by the chrome the two faces sit on; the hairline between them keeps its own color.
    /// </remarks>
    public static string AccentSplitButton
    {
        get
        {
            FrameworkNamedStyles.Register("accent-split-button", CreateAccentSplitButtonStyle);
            return "accent-split-button";
        }
    }

    /// <summary>Gets the style name of a <see cref="ComboBox"/> drop-down list popup.</summary>
    public static string ComboBoxPopup
    {
        get
        {
            FrameworkNamedStyles.Register("combobox-popup", CreateComboBoxPopupStyle);
            return "combobox-popup";
        }
    }

    /// <summary>Gets the style name of a <see cref="DatePicker"/> calendar popup.</summary>
    public static string DatePickerPopup
    {
        get
        {
            FrameworkNamedStyles.Register("datepicker-popup", CreateDatePickerPopupStyle);
            return "datepicker-popup";
        }
    }

    /// <summary>Gets the style name of a toolbar entry's button.</summary>
    public static string ToolBarButton
    {
        get
        {
            FrameworkNamedStyles.Register("toolbar-button", DefaultStyles.CreateToolBarButtonStyle);
            return "toolbar-button";
        }
    }

    /// <summary>Gets the style name of a toolbar entry's toggle button.</summary>
    public static string ToolBarToggleButton
    {
        get
        {
            FrameworkNamedStyles.Register("toolbar-toggle-button", DefaultStyles.CreateToolBarToggleButtonStyle);
            return "toolbar-toggle-button";
        }
    }

    /// <summary>Gets the style name of a toolbar label entry.</summary>
    public static string ToolBarLabel
    {
        get
        {
            FrameworkNamedStyles.Register("toolbar-label", DefaultStyles.CreateToolBarLabelStyle);
            return "toolbar-label";
        }
    }

    /// <summary>Gets the style name of a button in a <see cref="ButtonGroup"/>.</summary>
    public static string ButtonGroupButton
    {
        get
        {
            FrameworkNamedStyles.Register(ButtonGroup.BUTTON_STYLE_NAME, DefaultStyles.CreateButtonGroupButtonStyle);
            return ButtonGroup.BUTTON_STYLE_NAME;
        }
    }

    /// <summary>Gets the style name of a toggle button in a <see cref="ButtonGroup"/>.</summary>
    public static string ButtonGroupToggleButton
    {
        get
        {
            FrameworkNamedStyles.Register(ButtonGroup.TOGGLE_BUTTON_STYLE_NAME, DefaultStyles.CreateButtonGroupToggleButtonStyle);
            return ButtonGroup.TOGGLE_BUTTON_STYLE_NAME;
        }
    }

    private static readonly (string Name, Func<Style> Factory)[] _all =
    [
        ("flat-button", CreateFlatButtonStyle),
        ("accent-button", CreateAccentButtonStyle),
        ("accent-split-button", CreateAccentSplitButtonStyle),
        ("combobox-popup", CreateComboBoxPopupStyle),
        ("datepicker-popup", CreateDatePickerPopupStyle),
        ("toolbar-button", DefaultStyles.CreateToolBarButtonStyle),
        ("toolbar-toggle-button", DefaultStyles.CreateToolBarToggleButtonStyle),
        ("toolbar-label", DefaultStyles.CreateToolBarLabelStyle),
        (ButtonGroup.BUTTON_STYLE_NAME, DefaultStyles.CreateButtonGroupButtonStyle),
        (ButtonGroup.TOGGLE_BUTTON_STYLE_NAME, DefaultStyles.CreateButtonGroupToggleButtonStyle),
    ];

    internal static void Register(StyleSheet sheet)
    {
        foreach (var (name, factory) in _all)
        {
            sheet.Define(name, factory);
        }
    }

    internal static Style CreateFlatButtonStyle()
    {
        DefaultStyles.EnsureRegistered<Control>(DefaultStyles.CreateControlBaseStyle);
        DefaultStyles.EnsureRegistered<Button>(DefaultStyles.CreateButtonStyle);
        return Style.DeriveFromRegisteredDefault(typeof(Button),
            transitions:
            [
                Transition.Create(Control.BackgroundProperty),
                Transition.Create(TextElement.ForegroundProperty),
            ],
            setters:
            [
                Setter.Create(Control.BackgroundProperty, t => ThemeColors.TransparentHoverBackground(t)),
                Setter.Create(Control.BorderThicknessProperty, 0.0),
            ],
            triggers:
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.FlatHotBackground(t)),
                    ],
                },
                // Keyboard focus: a flat button has no chrome, so an accent-tinted face is its focus signal.
                new StateTrigger
                {
                    Match = VisualStateFlags.FocusVisible,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.FlatFocusBackground(t)),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.FocusVisible | VisualStateFlags.Hot,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.FlatFocusHotBackground(t)),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => t.Palette.ButtonPressedBackground),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.None,
                    Exclude = VisualStateFlags.Enabled,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.FlatDisabledBackground(t)),
                        Setter.Create(TextElement.ForegroundProperty, t => t.Palette.DisabledText),
                    ],
                },
            ]);
    }

    internal static Style CreateComboBoxPopupStyle()
    {
        DefaultStyles.EnsureRegistered<Control>(DefaultStyles.CreateControlBaseStyle);
        DefaultStyles.EnsureRegistered<ScrollableItemsBase>(DefaultStyles.CreateScrollableItemsBaseStyle);
        DefaultStyles.EnsureRegistered<ListBox>(DefaultStyles.CreateListBoxStyle);
        return Style.DeriveFromRegisteredDefault(typeof(ListBox),
            triggers:
            [
                // No condition: the popup border keeps this color in every state of the control it frames.
                new StateTrigger
                {
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => ThemeColors.AccentTintedBorder(t))],
                },
                DefaultStyles.CreateMaterialTintTrigger(t => t.Palette.ControlBackground),
            ]);
    }

    internal static Style CreateDatePickerPopupStyle()
    {
        DefaultStyles.EnsureRegistered<Control>(DefaultStyles.CreateControlBaseStyle);
        DefaultStyles.EnsureRegistered<Calendar>(DefaultStyles.CreateCalendarStyle);
        return Style.DeriveFromRegisteredDefault(typeof(Calendar),
            triggers:
            [
                // No condition: the popup border keeps this color in every state of the control it frames.
                new StateTrigger
                {
                    Setters = [Setter.Create(Control.BorderBrushProperty, t => ThemeColors.AccentTintedBorder(t))],
                },
                DefaultStyles.CreateMaterialTintTrigger(t => t.Palette.ControlBackground),
            ]);
    }

    internal static Style CreateAccentSplitButtonStyle()
    {
        DefaultStyles.EnsureRegistered<Control>(DefaultStyles.CreateControlBaseStyle);
        DefaultStyles.EnsureRegistered<SplitButton>(DefaultStyles.CreateSplitButtonStyle);
        return Style.DeriveFromRegisteredDefault(typeof(SplitButton),
            transitions:
            [
                Transition.Create(Control.BackgroundProperty),
                Transition.Create(TextElement.ForegroundProperty),
            ],
            setters:
            [
                // The chrome, not the faces: the faces are transparent at rest, so this is what shows.
                Setter.Create(Control.BackgroundProperty, t => t.Palette.Accent),
                Setter.Create(TextElement.ForegroundProperty, t => t.Palette.AccentText),
                Setter.Create(Control.BorderThicknessProperty, 0.0),

                // The two faces are controls of their own; naming them is how the chrome color reaches their
                // hover and press, which their own style keeps within the accent.
                Setter.ForTarget(SplitButton.PART_PRIMARY_BUTTON, DropDownFaceButton.IsOnAccentProperty, true),
                Setter.ForTarget(SplitButton.PART_DROP_DOWN_BUTTON, DropDownFaceButton.IsOnAccentProperty, true),
                Setter.ForTarget(SplitButton.NAME_SEPARATOR, Control.BackgroundProperty, t => ThemeColors.AccentSplitLine(t)),
            ],
            triggers:
            [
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
            ]);
    }

    internal static Style CreateAccentButtonStyle()
    {
        DefaultStyles.EnsureRegistered<Control>(DefaultStyles.CreateControlBaseStyle);
        DefaultStyles.EnsureRegistered<Button>(DefaultStyles.CreateButtonStyle);
        return Style.DeriveFromRegisteredDefault(typeof(Button),
            transitions:
            [
                Transition.Create(Control.BackgroundProperty),
                Transition.Create(TextElement.ForegroundProperty),
            ],
            setters:
            [
                Setter.Create(Control.BackgroundProperty, t => t.Palette.Accent),
                Setter.Create(TextElement.ForegroundProperty, t => t.Palette.AccentText),
                Setter.Create(Control.BorderThicknessProperty, 0.0),
            ],
            triggers:
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.AccentHotBackground(t)),
                    ],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Pressed,
                    Setters =
                    [
                        Setter.Create(Control.BackgroundProperty, t => ThemeColors.AccentPressedBackground(t)),
                    ],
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
            ]);
    }
}
