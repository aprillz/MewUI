# Styling

This document describes MewUI's styling system — a code-first, AOT-friendly approach to reusable, state-aware visual customization.

---

## 1. Overview

MewUI's styling system is built around the following principles:

- **Code-first**: styles are C# objects with typed setters, not XML or CSS
- **AOT-friendly**: no reflection — generic interfaces, typed delegates, and static lambdas
- **Declarative**: state-based visuals are defined via `StateTrigger`, not imperative event handlers
- **Composable**: styles extend other styles via `BasedOn`; containers propagate styles via `StyleSheet`

### Value resolution order

```
Animated value (transition in progress)
  ↓  if the effective source is not being animated
Local value (control.Background = ...)
  ↓  if not set
ElementTrigger value
  ↓  if no element trigger supplies the property
TemplateTrigger value (TargetName setter of the templated parent's style)
  ↓  if no owner style targets this template part
Binding value
  ↓  if no binding supplies the property
Style value (matching StateTrigger, then base setter)
  ↓  if neither style layer supplies the property
Inherited value (parent chain)
  ↓  if not inherited
Default value
```

### Style resolution order

```
Application style (highest priority):
  StyleName set   → nearest named style
  StyleName unset → nearest type-based rule
  (the two selectors are mutually exclusive)
    ↓ values not supplied by the application style
Nearest framework DefaultStyle for the control's runtime type
    ↓ values not supplied by either style layer
Inherited or property default value
```

The framework default and the selected application style form two layers in the same `Style` value-source tier. Their declarations apply in the order below, and for one property a later declaration replaces an earlier one.

1. Setters of the framework default style.
2. Triggers of the framework default style that depend only on a property condition or on `OnBackdrop`.
3. Setters of the application style.
4. State triggers of the framework default style (`Hot`, `Pressed`, `Selected`, the disabled state and so on).
5. Triggers of the application style.

An application style that sets only `Background` therefore keeps the hover, pressed and disabled looks of the default style, and its setter still wins over a default that depends on a property such as an orientation. To change the value of a state, declare a trigger for that state. Within one layer a matching trigger always wins over a setter. Transitions are looked up in the application style first, then in the framework default.

---

## 2. Style

A `Style` defines base property values, state-conditional triggers, and transitions for a control type.

### 2.1 Basic style

```csharp
var flatButtonStyle = new Style(typeof(Button))
{
    Setters =
    [
        Setter.Create(Control.BackgroundProperty, Color.Transparent),
        Setter.Create(Control.BorderThicknessProperty, 0.0),
    ],
};
```

### 2.2 Theme-aware setters

Setters can use `Func<Theme, T>` to resolve values dynamically based on the current theme. The style instance is created once and shared — no recreation needed on theme change.

```csharp
var accentButton = new Style(typeof(Button))
{
    Setters =
    [
        Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent),
        Setter.Create(TextElement.ForegroundProperty, (Theme t) => t.Palette.AccentText),
        Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.Accent),
    ],
};
```

### 2.3 StateTrigger

Triggers conditionally apply setters when the control's visual state matches. They override base setters for the same property, and a state trigger of the framework default style also overrides a base setter of an application style (see Style resolution order).

The three common cases look like this.

```csharp
// 1. Change one value. Hover, pressed and disabled keep the default look.
var tinted = new Style(typeof(Button))
{
    Setters = [Setter.Create(Control.BackgroundProperty, Color.FromRgb(232, 240, 255))],
};

// 2. Change the value of a state too: declare a trigger for it.
// Hot also matches while the button is pressed, so this value shows then as well unless a Pressed trigger follows it.
var tintedHot = new Style(typeof(Button))
{
    Setters = [Setter.Create(Control.BackgroundProperty, Color.FromRgb(232, 240, 255))],
    Triggers =
    [
        new StateTrigger
        {
            Match = VisualStateFlags.Hot,
            Setters = [Setter.Create(Control.BackgroundProperty, Color.FromRgb(210, 225, 255))],
        },
    ],
};

// 3. Hold a value in every state: a trigger with no condition always matches.
var fixedBackground = new Style(typeof(Button))
{
    Triggers =
    [
        new StateTrigger { Setters = [Setter.Create(Control.BackgroundProperty, Color.Transparent)] },
    ],
};
```

```csharp
var accentButton = new Style(typeof(Button))
{
    Setters =
    [
        Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent),
        Setter.Create(TextElement.ForegroundProperty, (Theme t) => t.Palette.AccentText),
    ],
    Triggers =
    [
        new StateTrigger
        {
            Match = VisualStateFlags.Hot,
            Setters = [Setter.Create(Control.BackgroundProperty,
                (Theme t) => t.Palette.Accent.Lerp(t.Palette.WindowBackground, 0.15))],
        },
        new StateTrigger
        {
            Match = VisualStateFlags.Pressed,
            Setters = [Setter.Create(Control.BackgroundProperty,
                (Theme t) => t.Palette.Accent.Lerp(t.Palette.WindowBackground, 0.25))],
        },
        new StateTrigger
        {
            Match = VisualStateFlags.None,
            Exclude = VisualStateFlags.Enabled,
            Setters = [
                Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ButtonDisabledBackground),
                Setter.Create(TextElement.ForegroundProperty, (Theme t) => t.Palette.DisabledText),
            ],
        },
    ],
};
```

Available flags: `Enabled`, `Hot`, `Focused`, `Pressed`, `Checked`, `Indeterminate`, `Active`, `Selected`, `ReadOnly`.

#### Property conditions

`Conditions` match the control's own property values. A trigger applies only when its flags and every condition match, and it is re-evaluated whenever a condition property changes, whether the change comes from a local value, a binding, a style or inheritance. A condition compares for equality.

```csharp
var slider = new Style(typeof(Slider))
{
    Setters = [Setter.Create(Control.TemplateProperty, (ControlTemplate?)HorizontalSliderTemplate)],
    Triggers =
    [
        new StateTrigger
        {
            Conditions = [PropertyCondition.When(Slider.OrientationProperty, Orientation.Vertical)],
            Setters = [Setter.Create(Control.TemplateProperty, (ControlTemplate?)VerticalSliderTemplate)],
        },
    ],
};
```

The setters of a style may set a property that a trigger compares, and the trigger compares the value they give. A trigger's setters cannot target a property that a trigger in the same style chain compares; the style throws when it is first used. When triggers keep changing each other's conditions through bindings, one update recomputes an element only a limited number of times and leaves it as it is by then. Use flags for state that is not a property, such as the pointer or focus, and conditions for everything a property expresses.

#### Control-defined states

A control can report states of its own beyond `VisualStateFlags`, and a trigger matches them with `MatchCustom` and `ExcludeCustom`. The control names its bits with `[CustomVisualStates(typeof(TStates))]`, a flags enumeration over `uint`. `CalendarCell` uses `CalendarCellStates` (`Today`, `OtherMonth`, `DayOfWeek`):

```csharp
sheet.Define<CalendarCell>(Style.DeriveFromDefault<CalendarCell>(
    triggers:
    [
        new StateTrigger
        {
            MatchCustom = (uint)CalendarCellStates.Today,
            Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Error)],
        },
    ]));
```

### 2.4 Transitions

Transitions animate property changes between states (e.g., hover color fade).

```csharp
var style = new Style(typeof(Button))
{
    Transitions =
    [
        Transition.Create(Control.BackgroundProperty),
        Transition.Create(Control.BorderBrushProperty),
        Transition.Create(TextElement.ForegroundProperty),
    ],
    Setters = [...],
    Triggers = [...],
};
```

A transition runs when a look that is already on screen changes. Values settled between adding an element to a window and the end of the window's next update pass are the element's first look, so they appear at once. When a list row starts showing another item, the values of the new item also appear at once, and only what changes while the row shows the same item animates. Rows compare the items themselves, or their keys when `ItemsView.Create` was given a `keySelector`.

Transitions set on an element's own `Transitions` property follow the same rule. To animate an element as it appears, change the value once the first look is in place, for example in the window's `Loaded` handler.

### 2.5 BasedOn

A style can inherit from another style. The derived style's setters and triggers override the base for the same properties.

```csharp
// Extend a reusable application style
var myButton = new Style(typeof(Button))
{
    BasedOn = sharedButtonStyle,
    Setters =
    [
        // Only override what you need — rest comes from sharedButtonStyle
        Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent),
    ],
};
```

`BasedOn` composes styles within one layer. Independently of `BasedOn`, an ordinary named or
type-rule style is automatically layered over the nearest framework default style for the
control's runtime type. Explicit `BasedOn = Style.ForType<T>()` remains supported, but is normally
unnecessary; if it names the same default style that the runtime layer already selected, it is
applied only once.

### 2.6 Replacing the framework default style

Set `OverridesDefaultStyle = true` when an application style intentionally supplies the complete
look and must not inherit any framework default setters, triggers, or transitions. The style's own
`BasedOn` chain is still applied.

Use it for a style that replaces the template and every color of a control: no state value of the default look then shows through, and the style states each value its template draws, including sizes such as `MinHeight` and `Padding`. Create such a style with `new Style(typeof(T))`. A style made by `Style.DeriveFromDefault<T>` is based on the default style, so it still receives the default values.

```csharp
var looklessButton = new Style(typeof(Button))
{
    OverridesDefaultStyle = true,
    Setters =
    [
        Setter.Create(Control.TemplateProperty, (ControlTemplate?)myButtonTemplate),
    ],
};
```

This option belongs on `Style`, not on the control. Consequently it applies consistently whether
the style is selected by `StyleName`, a type rule, or directly by framework code. For a control
whose visuals are supplied by its default template (for example `NumericUpDown`, `DropDownButton`,
or `SplitButton`), a replacement style must provide a `Template` or the control will be lookless.

### 2.7 Unset (reverting style values)

Style layering is additive — a higher style normally overrides lower values but does not remove them. `Setter.Unset(property)` fills that gap: at its declaration point it removes the current Style-tier candidate, so the property reverts to the inherited value (or the type default when nothing is inherited), exactly as if no style layer had set it. This mirrors CSS `unset`.

```csharp
// Keep the base chrome (background, border, ...) but let the font follow the ambient/inherited value
var menuDropDown = new Style(typeof(ContextMenu))
{
    Setters =
    [
        Setter.Unset(TextElement.FontFamilyProperty),
        Setter.Unset(TextElement.FontSizeProperty),
        Setter.Unset(TextElement.ForegroundProperty),
    ],
};
```

Scope:

- Acts on the entire **Style tier** for the named property, including a value inherited from the lower framework-default layer. Higher persistent sources (`Local`, `ElementTrigger`, and `Binding`) are unaffected. A later matching application trigger can set the property again.
- For an inherited property (`Foreground`, `Font*`), Unset reverts to the value inherited from ancestors; if no ancestor provides one, to the type default (including any `OverrideDefaultValue`).
- In a nested `BasedOn` chain, an Unset at a more-derived level wins over base setters below it, and a still-more-derived level can re-set the property.
- `Unset` can appear in base setters or trigger setters. In a trigger it takes effect only while that trigger matches; later active declarations can set the property again.

### 2.8 Setters that follow another property

`Setter.Bind(property, source)` keeps one property of a control at the value of another property of the same control. Pass a conversion as the third argument to use a value computed from the one read.

```csharp
var outlineButton = new Style(typeof(Button))
{
    Setters =
    [
        Setter.Bind(Control.BorderBrushProperty, TextElement.ForegroundProperty, color => color.WithAlpha(128)),
    ],
};
```

The border color of this style follows the text color whether a local value, a trigger, inheritance or the theme changes it. The value is always read from the styled control itself. The style holds no reference to a control, so any number of controls can share it.

- It ranks like `Setter.Create`: a local value, a binding or a matching trigger that sets the same property hides it. It also works in the `Setters` of a trigger. An `ElementTrigger` set on an element directly can use it too.
- It is one-way. Changing the property it sets does not change the property it reads.
- While the source animates, the property moves along with it every frame. When the property has a transition of its own, it animates once, with that transition, to the value the source ends at.
- The source must be a property the style's target type has, or an inherited property.
- Setters of a style that read each other in a circle throw `InvalidOperationException` when the style is first used. The check assumes that the setters of any two triggers can be active together.

To make a part of a control template follow a property of the control, use `Setter.BindTarget`. See [Styling template parts by name](ControlTemplate.md#target-name).

---

## 3. StyleSheet

`StyleSheet` is a style registry supporting both named styles and type-based rules. Attach it to any `FrameworkElement` (typically a `Window`). It serves two purposes:

1. **Named styles**: Controls with `StyleName` resolve their style from the nearest `StyleSheet` up the element tree.
2. **Type-based rules**: All descendant controls of a given type receive the style automatically, without setting `StyleName` on each one.

### 3.1 Named styles

```csharp
// Define on a window (named styles take a factory, created lazily on first lookup)
window.StyleSheet = new StyleSheet();
window.StyleSheet.Define("accent-button", () => accentButton);
window.StyleSheet.Define("flat-button", () => flatButtonStyle);

// Apply to a control
var btn = new Button { StyleName = "accent-button" };
btn.Content("Save");
```

When `StyleName` is set, MewUI walks from the control itself up the parent chain, looking up the name in each `FrameworkElement`'s `StyleSheet`. If no parent `StyleSheet` contains the name, `Application.StyleSheet` is checked last. A name that is still unresolved does **not** fall back to a type rule: once the control is attached and all scopes are known, it produces an error identifying the missing name and searched scopes.

### 3.2 Type-based rules

```csharp
var toolbar = new StackPanel().Horizontal().Spacing(4);
toolbar.StyleSheet = new StyleSheet();
toolbar.StyleSheet.Define<Button>(flatButtonStyle);

// All Buttons inside toolbar get flatButtonStyle automatically
toolbar.Add(new Button().Content("Cut"));
toolbar.Add(new Button().Content("Copy"));
toolbar.Add(new Button().Content("Paste"));
toolbar.Add(new CheckBox().Content("Bold")); // unaffected — only Button is matched
```

Type matching checks exact type first, then base types. `Define<Button>(style)` applies to `Button` and its subclasses.

A type rule is considered only when `StyleName` is not set. A named style and a type rule therefore
never merge implicitly. Use `BasedOn` when the named style should deliberately extend another
application style.

### 3.3 Nested StyleSheets

Inner StyleSheets override outer ones for the same type. Different types bubble independently.

```csharp
// Outer: all Buttons are flat
outerPanel.StyleSheet = new StyleSheet();
outerPanel.StyleSheet.Define<Button>(flatButtonStyle);

// Inner: Buttons here are accent instead
innerPanel.StyleSheet = new StyleSheet();
innerPanel.StyleSheet.Define<Button>(accentButtonStyle);

// Result:
// outerPanel > Button → flat
// innerPanel > Button → accent
// outerPanel > CheckBox → unaffected (no type rule)
```

### 3.4 Style targets

Any `FrameworkElement` takes a style, a `StyleName` and type rules; `Template` stays on `Control`. A `TextBlock`, `Image`, shape, panel or `GlyphElement` follows the same named-style, type-rule, trigger, transition and theme rules as a control.

```csharp
window.StyleSheet.Define<TextBlock>(new Style(typeof(TextBlock))
{
    Setters = [Setter.Create(TextElement.FontSizeProperty, 13.0)],
});
```

- A setter may target a property of the element's type chain or any inherited property, so a panel or a `GlyphElement` can take `TextElement.ForegroundProperty`.
- An element that is not a `Control` reports only `Enabled`, `Hot`, `Focused` and `FocusVisible`; a trigger on other flags or on custom states never matches it.
- A style's `Foreground` beats the inherited one, as in WPF: a `TextBlock` rule overrides the color a container passes down to the text blocks it reaches.

#### Where type rules reach

An element a control created (from its template, an item template, a data template, a string content, or as a child it builds itself) records that control as its `TemplatedParent`. Type rules for such an element are looked up only from the element up to its `TemplatedParent`, including the owner's `StyleSheet`; application and window `StyleSheet`s are not consulted. Elements the application wrote, which have no `TemplatedParent`, see every scope as before.

| Element | Type rules searched | Named styles searched |
|---|---|---|
| `Control` | up to the application | application and framework |
| Not a `Control`, no `TemplatedParent` | up to the application | application and framework |
| Not a `Control`, with a `TemplatedParent` | the element up to its `TemplatedParent` | application and framework |

So an application `TextBlock` rule does not change a button's caption, list item text or tooltip text, and the colors that a selected row or a disabled control passes down by inheritance are kept. To change such text, use a `StyleName` or a `StyleSheet` inside the template, a `TargetName` setter on the owner's style (see [Control templates](ControlTemplate.md#target-name)), or an inherited property for the whole application. A child that an application or extension control builds in code without a template is not recorded, so type rules reach it.

### 3.5 Styling the parts of built-in controls

These part types are public so that type rules and named styles can reach them: `TabHeaderButton`, `MenuRow`, `MenuBarRow`, `CalendarCell`, `GridViewColumnHeader`, `ToolBarGroupPlate`, `ToolBarOverflowButton` and `ToolBarDropIndicator`. They are created by their owners (their constructors are internal) and expose read-only state such as `TabHeaderButton.IsSelected` and `GridViewColumnHeader.SortDirection`. `ToolBarGroupPlate` draws behind each tool bar group and around the overflow popup, and the grip dots use its `BorderBrush`; its read-only `IsOverflowOpen` and `IsOverflowFrame` tell a group whose overflow is open and the popup frame apart for property conditions. `ToolBarOverflowButton` is the button a group or band shows for what it cut, and reports `Active` while its popup is open. `ToolBarDropIndicator` is the mark where a dragged tool bar group would land; its `Background` and `CornerRadius` set the color and corners. `GridViewColumn.HeaderTemplate` replaces a column header's content. `SegmentedItem` is the item container of `SegmentedControl` and `ButtonGroup`: a type rule for it sets a segment's background and its divider (`BorderBrush`, `BorderThickness`). The buttons a `ButtonGroup` builds take the named styles `ButtonGroup.ButtonStyleName` and `ButtonGroup.ToggleButtonStyleName`. The full list of style names controls give their inner elements is under "Style names of inner elements" in [Control Templates](ControlTemplate.md).

```csharp
grid.StyleSheet = new StyleSheet();
grid.StyleSheet.Define<GridViewColumnHeader>(Style.DeriveFromDefault<GridViewColumnHeader>(
    setters: [Setter.Create(Control.BackgroundProperty, t => t.Palette.ContainerBackground)]));
```

### 3.6 Attached layout values

`Grid.RowProperty`, `ColumnProperty`, `RowSpanProperty`, `ColumnSpanProperty`, `DockPanel.DockProperty` and the `Canvas` position properties are attached `MewProperty` values, so setters, triggers and bindings can place an element, and the panel arranges again when they change.

```csharp
window.StyleSheet.Define("side-panel", () => new Style(typeof(Border))
{
    Setters = [Setter.Create(Grid.ColumnProperty, 1), Setter.Create(Grid.RowSpanProperty, 2)],
});
```

---

## 4. Property value sources

Each property value has a source that determines its priority:

| Source | Priority | Description |
|--------|----------|-------------|
| `Local` | Highest | Directly set on the element (e.g., `button.Background = Color.Red`) |
| `ElementTrigger` | Higher | Set by a matching trigger declared directly on the element |
| `Binding` | High | Current value supplied by a binding |
| `Style` | Medium | Final candidate from application/default setters and matching `StateTrigger`s |
| `Inherited` | Low | Inherited from parent (e.g., `Foreground` from `Window`) |
| `Default` | Lowest | Property's default value |

An animation temporarily presents a value over whichever source is currently effective; it is an
overlay rather than another persistent candidate in the table.

### Local values and triggers

When a property has a `Local` value, element trigger and style candidates are retained but shadowed for that property. `ClearLocalValue` removes the local value and reveals the next candidate.

Bindings follow a different rule. A binding and a local value do not coexist on one property. Assigning to a property with a TwoWay binding (`SetValue` and the CLR property setter) writes the value to the source and keeps the binding. That value belongs to `Binding` and not to `Local`, so an element trigger that sets the same property hides it. Assigning to a property with a OneWay binding removes the binding and sets the local value. `SetBinding` removes the local value. `ClearLocalValue` does not bring a removed binding back; call `SetBinding` again to restore it.

```csharp
var btn = new Button().Content("Red Button");
btn.Background = Color.Red; // Local value — hover trigger won't change this
```

### Foreground and font inheritance

`Foreground`, `FontFamily`, `FontSize`, and `FontWeight` are declared on `TextElement` (the base class for text-bearing elements, above `Control`) with the `Inherits` flag. The `Window` default style sets them, and all descendants inherit them down the tree. Individual controls do **not** set these in their base style. Disabled triggers on specific controls (Button, TextBox, etc.) override `Foreground` with `DisabledText` when needed.

---

## 5. Theme integration

Styles use `Func<Theme, T>` setters to react to theme changes automatically:

```csharp
// This style works in both Light and Dark themes without recreation
Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ButtonFace)
```

When the theme changes:
1. `ResolveAndApplyStyle()` re-runs on each control
2. Same `Style` instance is reused (styles are static/shared)
3. `ResolveValue(newTheme)` produces new colors from the new palette
4. Transitions animate the color change smoothly

A theme change reaches, once each, every element inside the overlays, open popups and adorners a window shows, along with the window's content.

### Style.ForType

Since styles are shared globally (not per-theme), you can reference them statically:

```csharp
// No Theme instance needed
var baseStyle = Style.ForType<Button>();
```

Use this API when the actual default-style object is needed for explicit composition or inspection;
ordinary partial application styles inherit the runtime default automatically.

## 6. Migration from replacement semantics

Named styles and type rules now preserve unspecified framework defaults. For `Control` itself the
newly inherited surface is currently limited to `CornerRadius` and `BorderThickness`; richer
control defaults can also contribute templates, padding, colors, triggers, and transitions. If an
existing style was intended to erase all of those values, add `OverridesDefaultStyle = true` and
provide every required value, especially `Template` for default-template controls. In DEBUG builds,
the property inspector labels style candidates as `Framework default` or `Application` and marks
framework values that are newly inherited through this cascade.

A state trigger of the framework default style now wins over a base setter of an application style. A style that used a base setter to hide a default state value (for example a transparent `Background` meant to stay transparent while disabled) shows the default state value again. Declare a trigger for that state, put the setter in a trigger with no condition to hold the value in every state, or set `OverridesDefaultStyle = true` when the style replaces the whole look.

---

## 7. Complete example

```csharp
// Define styles (static, shared, theme-aware)
var flatButton = new Style(typeof(Button))
{
    Setters =
    [
        Setter.Create(Control.BackgroundProperty,
            (Theme t) => t.Palette.ButtonHoverBackground.WithAlpha(0)),
        Setter.Create(Control.BorderBrushProperty, Color.Transparent),
        Setter.Create(Control.BorderThicknessProperty, 0.0),
    ],
    Triggers =
    [
        new StateTrigger
        {
            Match = VisualStateFlags.Hot,
            Setters = [Setter.Create(Control.BackgroundProperty,
                (Theme t) => t.Palette.ButtonHoverBackground)],
        },
    ],
};

var accentButton = new Style(typeof(Button))
{
    Setters =
    [
        Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent),
        Setter.Create(TextElement.ForegroundProperty, (Theme t) => t.Palette.AccentText),
        Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.Accent),
    ],
    Triggers =
    [
        new StateTrigger
        {
            Match = VisualStateFlags.Hot,
            Setters = [
                Setter.Create(Control.BackgroundProperty,
                    (Theme t) => t.Palette.Accent.Lerp(t.Palette.WindowBackground, 0.15)),
            ],
        },
        new StateTrigger
        {
            Match = VisualStateFlags.Pressed,
            Setters = [
                Setter.Create(Control.BackgroundProperty,
                    (Theme t) => t.Palette.Accent.Lerp(t.Palette.WindowBackground, 0.25)),
            ],
        },
    ],
};

// Register in StyleSheet
window.StyleSheet = new StyleSheet();
window.StyleSheet.Define("accent", () => accentButton);

// Apply via StyleSheet type rule (container-level)
var toolbar = new StackPanel().Horizontal().Spacing(4);
toolbar.StyleSheet = new StyleSheet();
toolbar.StyleSheet.Define<Button>(flatButton);
toolbar.Add(new Button().Content("Cut"));
toolbar.Add(new Button().Content("Copy"));

// Apply via StyleName (per-element)
var saveBtn = new Button { StyleName = "accent" };
saveBtn.Content("Save");
toolbar.Add(saveBtn);

// Local override — ignores all style triggers
var customBtn = new Button().Content("Custom");
customBtn.Background = Color.FromRgb(200, 60, 60);
toolbar.Add(customBtn);
```
