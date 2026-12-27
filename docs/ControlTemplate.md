# Control Templates (ControlTemplate)

## Overview

- A `ControlTemplate` **separates a control's visual tree into a replaceable definition**.
- The control keeps its public properties (logical state: `Content`, `Header`, ...) while the
  template owns the tree that is actually drawn and laid out (visual).
- **Templates are opt-in.** With `Template` null (the default) a control uses its own rendering
  path unchanged, with the same performance characteristics. Only controls with a template set
  run on the template path.
- However, some composite controls (`NumericUpDown`, `DropDownButton`, `SplitButton`, `ComboBox`,
  `DatePicker`, `ColorPicker`, and `Expander`) are **default-template**
  controls whose theme default style supplies a template. They always run on the template path
  even without a local `Template` (see "Default templates" below).

```csharp
// Definition: a blueprint for the visual tree. Reusable across control instances.
var template = new DelegateControlTemplate<ContentControl>((owner, ctx) =>
{
    var presenter = new ContentPresenter();
    var chrome = new Border { Child = presenter };
    ctx.Bind(chrome, Control.BackgroundProperty);
    return chrome;                       // the return value is the visual root
});

host.Template = template;                // apply; the build happens lazily on the next measure
```

---

## Details

### <a id="model"></a>Definition and instance

- A `ControlTemplate` (the definition) is a stateless blueprint. Applying one definition to a
  hundred controls calls `Build` a hundred times, producing **a hundred independent trees**.
- The build output (visual root, part registry) is owned by the control instance. Storing
  elements on the definition object is forbidden - multiple controls would end up sharing one
  element.
- As an exception, a template used by a single window may capture field elements in the
  delegate - the **instance-only template** pattern (see the custom chrome example below). Such
  a definition cannot be reused on another control.

### <a id="lifecycle"></a>Application lifecycle

1. **Parts exist from `OnApplyTemplate` on.** Assigning `Template` only schedules the build
   (lazy, on the next measure); `GetTemplateChild` returns null in the constructor or right
   after the assignment.
2. **`Build` runs after the control is attached to the tree and its style is resolved.** Theme
   and DPI values can be read inside `Build`, but the tree is **kept** when the theme or the DPI
   changes, so a value read there stays as built. Let colors and metrics reach the parts through
   styles and `ctx.Bind` instead. A template whose build has to compute them into the tree asks
   for a rebuild: `new DelegateControlTemplate<T>(Build) { RebuildOnThemeChange = true,
   RebuildOnDpiChange = true }`.
3. **Replacement and a requested rebuild are tree-death events.** The previous tree detaches
   (focus inside it is released safely) and a new tree builds on the next measure. Transient
   part state (in-progress text, scroll position, ...) is lost at that point, so **state that
   must survive belongs on control properties (logical), not on parts.**

Once applied, measure, arrange, render, hit testing and tree traversal all flow through **the
single template root**; the control's own visual implementation does not run.

### <a id="parts"></a>Named parts

Name parts during the build with `ctx.Register(name, element)`; the control implementation
caches them in `OnApplyTemplate`.

```csharp
public class Badge : Control
{
    private TextBlock? _label;

    protected override void OnApplyTemplate()
    {
        _label = GetTemplateChild<TextBlock>("Label");   // null when the template omits it
    }
}
```

- `ctx.Get<T>(name)` is for template authors (throws when missing); `GetTemplateChild<T>` is
  for controls (returns null - a template is allowed to omit the part).
- Registering the same name twice throws at build time.
- Controls declare their parts with `[TemplatePart(name, type, IsRequired = ...)]`. A control reads a part it cannot work without through `GetRequiredTemplateChild<T>`, which throws when the template omits it. Registering a part with a type other than the declared one throws in both `GetTemplateChild<T>` and `GetRequiredTemplateChild<T>`.

#### State properties and the look of parts

The template decides the visibility, opacity, enabled state and placement of its parts. The control publishes the state behind them as read-only properties, and the template binds its parts to those. A missing binding throws nothing; the part just does not follow the state.

| Control | State property | Bind it to |
|---|---|---|
| `TextBox`, `PasswordBox`, `MultiLineTextBox` | `TextBase.IsPlaceholderVisible` | `IsVisible` of `PART_PLACEHOLDER` |
| `ComboBox`, `DatePicker` | `DropDownBase.IsPlaceholderVisible` | `IsVisible` of the placeholder element the template makes |
| `NumericUpDown` | `IsEditing` | `IsVisible` of `PART_TEXT_BOX`; `Opacity` or `IsVisible` of the display element |
| `SplitButton` | `IsPrimaryEnabled` | `IsEnabled` of `PART_PRIMARY_BUTTON` |
| `NavigationView` | `PaneHostWidth`, `PaneHostMargin` | `Width` and `Margin` of `PART_PANE_HOST` |
| `NavigationView` | `ContentHostMargin` | `Margin` of `PART_CONTENT_HOST` |
| `NavigationView` | `IsPaneToggleButtonVisible` | `IsVisible` of `PART_PANE_TOGGLE` |

A value set directly on a part wins over a binding, so give a bound property no initial value.

#### Part properties the control writes

The control writes the values that are the part's role itself. A value or binding the template puts on the same property does not last.

| Part | Properties the control writes |
|---|---|
| `NumericUpDown.PART_TEXT_BOX` | `Text` |
| Scroll bar parts of `ScrollViewer` | Range, value, viewport size, step sizes, visibility |
| Input parts of `ColorEditor` | Color, alpha, range, value, text |
| `PopupOwnerBase.PART_POPUP` | `PlacementTarget`, `SizesToContent`, `CustomPlacement` |
| `Calendar.PART_HEADER_BUTTON` | `Content` |
| `PART_*_HOST` host parts | `Child` |

#### Part interaction contracts (PART_*)

Beyond simple lookup, there are contracts where the control **wires its own behavior onto a
part registered under a well-known name**. The first case is `NumericUpDown.PART_TEXT_BOX`:
when a template registers a TextBox under this name, the control hands over the entire edit
pipeline - value <-> text synchronization, Enter/Escape commit/cancel, entering edit mode when
the part gains focus, committing when focus leaves.

```csharp
nud.Template = new DelegateControlTemplate<NumericUpDown>((owner, ctx) =>
{
    var editBox = new TextBox();
    ctx.Register(NumericUpDown.PART_TEXT_BOX, editBox);   // hands over the edit pipeline

    var display = new TextBlock();
    ctx.Bind(display, TextBlock.TextProperty, NumericUpDown.DisplayTextProperty);
    ctx.Bind(editBox, TextBox.IsVisibleProperty, NumericUpDown.IsEditingProperty);
    // ...layout omitted...
});
```

- The non-editing display binds the read-only `DisplayText` property (the formatted value
  string).
- Parts that need a reverse data flow (part -> control) are what this contract is for. For
  one-way visual reflection, `ctx.Bind` is enough and no contract is needed.
- When the part is not registered, the feature is simply disabled - no exception
  (`BeginEdit` becomes a no-op, for example).

`Expander.PART_HEADER_TOGGLE` is the same kind of contract: register a `ToggleButton` under this name and its `IsChecked` and the expander's `IsExpanded` follow each other in both directions. The default template's header row is this part. Without the part, a custom template changes `IsExpanded` only from code or the keyboard.

`ProgressBar.PART_TRACK` and `ProgressBar.PART_INDICATOR` let a template keep the bar's value logic: after the template arranges its tree, the control arranges the indicator again to the horizontal span of the value (or of the indeterminate sweep) within the track's width, keeping the vertical placement the template gave it. Leave the indicator's horizontal alignment at `Stretch` and its `Width` unset so that span applies; the template only puts the indicator inside the track and gives it a color. The fill color is the bar's `Fill`, so a template usually binds the indicator's `Background` to it with `ctx.Bind(indicator, Control.BackgroundProperty, ProgressBar.FillProperty)`.

`ScrollBar.PART_TRACK` takes a `Track`: the control pushes its range, value, viewport and orientation into the track, maps the drags of the track's `Thumb` to the value, and pages by `LargeChange` on a press in the track's decrease or increase element (or on their `Click` when they are `RepeatButton`s). The track places its `Thumb`, `DecreaseElement` and `IncreaseElement` and draws nothing itself, so the template gives those elements their look. Without the part, a templated scroll bar still scrolls by the wheel and from code.

`Slider.PART_TRACK` also takes a `Track`. The control pushes its range, value and orientation into the track (a vertical slider sets `IsDirectionReversed`, so the minimum is at the bottom), maps the drags of the track's `Thumb` to the value, and on a press anywhere else on the track moves the value to the point and keeps following the pointer until the release. The fill color is the slider's `Fill`, so a template usually binds the decrease element's `Background` to it with `ctx.Bind(decrease, Control.BackgroundProperty, Slider.FillProperty)`. Without the part, a templated slider still changes by the keys, the wheel and from code.

`SegmentedControl` and `ButtonGroup` are items controls, so they require a `Border` registered as `ItemsControl.PART_ITEMS_HOST` like `ListBox`: the control puts its row of segments into the host's `Child` and keeps building and selecting the segments itself. Applying a template without the part throws, because the row is the control's whole content. Each segment sits in a `SegmentedItem` container, which draws the segment's background and the divider on its leading edge; a style rule or a template for `SegmentedItem` changes or replaces them, and a `BorderThickness` of zero on it leaves the divider out. A segment fills a plain rectangle, so set `ClipToBounds = true` on the host to clip the row to the host's `CornerRadius`, which rounds the end segments; the control clips nothing inside the host.

`TabControl` requires a `Border` registered as `TabControl.PART_HEADERS_HOST`, which receives the row of tab headers and the overflow button; the control keeps measuring, arranging and selecting them. A `ContentPresenter` anywhere in the template shows the selected tab's content without naming a source, and the tabs' contents stay logically owned by the `TabControl`.

#### Host parts

Controls that lay out their own working elements (rows, text, scroll bars, cells) take a `Border` host part. The control puts an area holding those elements into the host's `Child` and keeps measuring, arranging, drawing and hit testing them inside it; the template draws everything around it. The working elements are the same instances with or without a template, so selection, scroll position and edit state survive a template swap. A missing required host part throws when the template is applied.

| Control | Required | Optional |
|---|---|---|
| `ItemsControl`, `SelectingItemsControl`, `ListBox`, `NavigationList`, `TreeView`, `GridView` | `PART_ITEMS_HOST` | |
| `MenuBar`, `ToolBar`, `ContextMenu` | `PART_ITEMS_HOST` | |
| `ScrollViewer` | `PART_CONTENT_HOST` | `PART_VERTICAL_SCROLL_BAR`, `PART_HORIZONTAL_SCROLL_BAR` (`ScrollBar`) |
| `TextBox`, `PasswordBox`, `MultiLineTextBox` | `TextBase.PART_CONTENT_HOST` | `TextBase.PART_PLACEHOLDER` |
| `SyntaxViewer` | `PART_CONTENT_HOST` | |
| `Calendar` | `PART_VIEW_HOST` | `PART_HEADER_BUTTON`, `PART_PREVIOUS_BUTTON`, `PART_NEXT_BUTTON` (`Button`) |
| `NavigationView` | `PART_PANE_HOST`, `PART_CONTENT_HOST` | `PART_PANE_TOGGLE` (`Button`) |

- Without the scroll bar parts, a templated `ScrollViewer` still scrolls but shows no bars. A bar part gets the viewer's range and value and drives the offset.
- A text box insets its text by its own `Padding` inside the host. Do not bind `Padding` on the host `Border` or on an element around it, or the text is inset twice. The scroll bars of a `MultiLineTextBox` are not inset and stay at the edge of the host. A placeholder part made by the template binds `Padding` to its `Margin` to line up with the text.
- A template shows and hides the placeholder part of a text box by binding its `IsVisible` to `TextBase.IsPlaceholderVisible`, which is `true` while the text is empty and `Placeholder` is set. With the part, the text box no longer draws the placeholder itself.
- The calendar's header button part receives the calendar's title `TextBlock` as its content; the previous and next parts move the displayed month.
- `NavigationView` expects the three parts overlapped at the top-left of one panel, such as a `Grid`. The control publishes the placement it works out from the window width, the open state and the overlay slide as `PaneHostWidth`, `PaneHostMargin` and `ContentHostMargin`. The template binds the pane host's `Width` and `Margin` and the content host's `Margin` to them, and the toggle's `IsVisible` to `IsPaneToggleButtonVisible`. Without the bindings the parts are not placed. The pane separator is drawn by the template.

#### Style names of inner elements

The style name a control gives one of its inner elements is a public `...StyleName` field of that control. Defining a style under the same name in an application style sheet changes that element's look. Where the element is told apart by its type, use a type rule on the public part type instead (see [Styling 3.5](Styling.md)).

| Field | Element | Style target type |
|---|---|---|
| `ComboBox.PopupStyleName` | The drop-down list | `ListBox` |
| `DatePicker.PopupStyleName` | The drop-down calendar | `Calendar` |
| `ToolBar.ButtonStyleName` | A command entry | `Button` |
| `ToolBar.ToggleButtonStyleName` | A toggle entry | `ToggleButton` |
| `ToolBar.LabelStyleName` | A text entry | `Label` |
| `ButtonGroup.ButtonStyleName` | An item button without a style name | `Button` |
| `ButtonGroup.ToggleButtonStyleName` | An item toggle button without a style name | `ToggleButton` |
| `NavigationView.ItemStyleName` | A selectable row of the pane | `ItemContainer` |
| `NavigationList.ItemStyleName` | A selectable row when `ItemContainerStyleName` is not set | `ItemContainer` |

`ButtonGroup` and `ToolBar` do not set the `StyleName` of the controls they hold. A group button or a toolbar entry that names no style takes the style of its place as its default style, so a type rule of the application reaches it and wins for what it states. A style defined under the name of the place, such as `ButtonGroup.ButtonStyleName` or `ToolBar.ButtonStyleName`, is chosen ahead of a type rule and stands in for the framework's style; the `ItemPadding` of a group still applies under it. A control added to a toolbar group with `Items` takes the toolbar style unless it names its own.

```csharp
window.StyleSheet.Define(ComboBox.PopupStyleName, () => Style.DeriveFromDefault<ListBox>(
    setters: [Setter.Create(Control.CornerRadiusProperty, 8.0)]));
```

`ComboBoxPopup`, `DatePickerPopup`, `ToolBarButton`, `ToolBarToggleButton` and `ToolBarLabel` on `BuiltInStyles` return the same strings and are `Obsolete`. The name strings did not change, so a style defined under the string keeps working.

#### Popup parts

`ComboBox`, `DatePicker` and `ColorPicker` require a `Popup` registered as `PopupOwnerBase.PART_POPUP`. The control binds the popup's `IsOpen` to `IsDropDownOpen` in both directions and fills its content when it opens. An optional `Border` registered as `PART_POPUP_HOST` receives the popup content, so the template can frame it; without it the content becomes the popup's `Content`. `ComboBox.PART_CONTENT`, a `ContentPresenter`, shows `SelectionBoxItem` with `SelectionBoxItemTemplate`.

```csharp
combo.Template = new DelegateControlTemplate<ComboBox>((owner, ctx) =>
{
    var popup = new Popup { Placement = PopupAnchorSide.Below };
    ctx.Register(PopupOwnerBase.PART_POPUP, popup);
    var content = new ContentPresenter { IsHitTestVisible = false };   // clicks open the drop-down
    ctx.Register(ComboBox.PART_CONTENT, content);
    var chrome = new Border { Child = new Grid().Children(content, popup) };
    ctx.BindChrome(chrome);
    return chrome;
});
```

`ToolBar` has no popup part. Each group and each band has its own overflow popup, and its open state lives on the model: `ToolBarGroup.IsOverflowOpen` and `ToolBarBand.IsOverflowOpen` open and close it, and the toolbar writes false back when the popup closes, so a two-way binding to them keeps its source in step. Styles and templates read the state from the elements: `ToolBarGroupPlate.IsOverflowOpen` is true on the plate of a group whose popup is open, `ToolBarGroupPlate.IsOverflowFrame` is true on the plate that frames an overflow popup, and `ToolBarOverflowButton.IsOverflowOpen` is true on the button while its popup is open (the button also reports `Active`). The layout and position of the entries inside the popup are the toolbar's.

```csharp
group.SetBinding(ToolBarGroup.IsOverflowOpenProperty, viewModel.EditOverflowOpen);

new Style(typeof(ToolBarGroupPlate))
{
    Triggers =
    [
        new StateTrigger
        {
            Conditions = [PropertyCondition.When(ToolBarGroupPlate.IsOverflowOpenProperty, true)],
            Setters = [Setter.Create(Control.BorderBrushProperty, accent)],
        },
    ],
};
```

### <a id="presenter"></a>ContentPresenter: projecting logical slots

A `ContentPresenter` marks the spot inside a template tree where "the control's content
appears here".

```csharp
new DelegateControlTemplate<ContentControl>((owner, ctx) =>
    new Border { Child = new ContentPresenter() });
```

- The control's `Content` stays **logically owned by the control**; the presenter provides
  the element's visual location. `host.Content` always answers with the real user content
  regardless of the template.
- **Without a presenter in the template, the content does not appear on screen.** The
  framework does not attach content to an arbitrary spot on its own. Logical ownership is
  still kept, so swapping in a template that has a presenter brings the content back.

#### The slot mapping mechanism

Presenters and control properties are connected in this order:

```text
1. The tree returned by the template build is attached to the control.
2. The framework walks that subtree and connects every not-yet-wired ContentPresenter to the
   owning control (based on "presenters created by this build", not name matching).
3. Each presenter reads the owner property its ContentSource points at and attaches the value
   as its visual child (pull).
```

`ContentSource` is not a string name but a **property descriptor reference
(`MewProperty<Element?>`)**. It formally states which slot to project.

```csharp
var headerPresenter  = new ContentPresenter { ContentSource = HeaderedContentControl.HeaderProperty };
var contentPresenter = new ContentPresenter();   // default: ContentControl.ContentProperty
```

Afterwards, when an owner slot property changes (`host.Content = other`, ...), the control
re-projects only the presenters whose `ContentSource` is that property. A Header change does
not touch the Content presenter.

- Multiple presenters with different slots are a normal composition (Header + Content, ...).
  **Two presenters pointing at the same slot are not supported** - an element can only exist
  in one place.
- Alignment of projected content follows MewUI's general rules: the content element's own
  `HorizontalAlignment`/`VerticalAlignment` apply within the presenter slot, and a template
  author directs alignment by setting it on the presenter itself.

#### Data mode

A presenter with no `ContentSource`, in a template whose owner has no default content slot, shows its own `Content` instead of a slot. An element is shown as is; any other value is shown through `ContentTemplate`, whose view is built once and rebound when the value changes, or as a `TextBlock` with `ToString()` when there is no template. Bind `Content` to an owner property with `ctx.Bind` to show data the control exposes.

```csharp
var selected = new ContentPresenter { ContentTemplate = itemTemplate };
ctx.Bind(selected, ContentPresenter.ContentProperty, ComboBox.SelectionBoxItemProperty);
```

### <a id="template-binding"></a>Template binding (ctx.Bind)

Template parts usually need to **visually reflect** properties of the owning control.
`ctx.Bind` is that connection: a one-way binding where the part's property follows the owner's
property - the counterpart of WPF's `TemplateBinding`.

```csharp
ctx.Bind(part, targetProperty, sourceProperty);   // the source is always the template's owner
ctx.Bind(part, property);                         // shorthand when both sides are the same property
ctx.Bind(part, targetProperty, sourceProperty, value => /* ... */);   // the part takes a converted value
```

- Applies the current value immediately at connection time and keeps forwarding changes.
- One-way (owner -> part) by default. The semantics are "the part reflects state the owner
  exposes"; a part whose reverse flow needs control logic (an edit text box, for example) is
  wired by the control in `OnApplyTemplate` instead.
- The converting overload lets one owner property drive parts differently, for example an
  `IsEditing` flag that shows one part and fades another.
- Released automatically when the template is torn down.
- Reads the owner's effective value, including inherited and styled values, and writes at the binding level: the bound value overrides the part's own style, and a value the template sets on the part directly wins. That value is gone once the user enters one in the part.
- `BindingMode.TwoWay` also writes part changes back to the owner. What the user enters in the part, and what code assigns to it, counts as entered in the owner, so it reaches the view model when the application bound the owner two-way. A part value changed by a style or by `SetCurrentValue` only changes the current value of the owner. In every case the binding the application put on the owner stays. A popup's `IsOpen` bound to `IsDropDownOpen` is the typical case. The converting overload takes a `convertBack` for this.
- Style triggers and transitions keep working: triggers write to the owner's properties, and
  the binding forwards every animation tick to the part, so color transitions stay smooth.

The typical use is chrome. A templated control **does not draw its default Background/Border**
(re-templating only works if the template owns the whole visual), so background and border are
drawn by a template part bound to the control's properties. The four-property bundle
(Background, BorderBrush, BorderThickness, CornerRadius) is declared with a single
`ctx.BindChrome` call - meaning "this part takes over the suppressed chrome":

```csharp
_pathHost.Template = new DelegateControlTemplate<ContentControl>((host, ctx) =>
{
    var chrome = new Border { Child = /* ... */ };
    ctx.BindChrome(chrome);
    return chrome;
});
```

### <a id="default-template"></a>Default templates: templates supplied by a style

`Template` is an ordinary property, so **a theme default style's setter can supply it** too.
Composite controls whose parts own real interactions use this. Examples include the editable and
spinner parts of `NumericUpDown`, the popup trigger of `DropDownButton`, and the separate primary
and drop-down actions of `SplitButton`.

```csharp
// inside the theme default style (framework internal)
Setter.Create(Control.TemplateProperty, (ControlTemplate?)NumericUpDownTemplate.Instance)
```

- **Precedence follows the value-store rules as-is**: a local `Template` beats the style
  template. An app can replace the default look wholesale with a single local assignment.
- **An explicit local `Template = null` means "reject the style template".** A
  default-template control has no drawing path of its own, so it becomes an empty control
  (standard lookless-control semantics).
- Styles carrying templates can also be supplied through `StyleName` or subtree `StyleSheet`
  type rules, so app- or screen-level look variations work within the style system.
- A partial named or type-rule style is layered over the runtime type's framework default, so an
  unspecified default `Template` is preserved. Set `OverridesDefaultStyle = true` on the style only
  for a complete replacement; that replacement must provide its own `Template` for these controls.
- [Reference templates](ReferenceTemplates.md) rebuild the default templates of `DropDownButton`, `SplitButton` and `NumericUpDown`, and the look of `CheckBox` and `RadioButton`, from the public API alone, as a starting point for a replacement.
- The criterion for which controls draw by default and which get default templates: **does the
  interaction only work when the part exists as a real control?** Primitives (TextBox, Button,
  CheckBox, ...) are drawing by nature and get no default template.

### <a id="target-name"></a>Styling template parts by name (TargetName setters)

A style of the owning control can set properties of the elements its template registered, by name. `Setter.ForTarget(name, property, value)` writes to the element registered under `name`, and a trigger of the owner's style can use it, so a part follows the owner's states without its own style.

```csharp
new Style(typeof(SplitButton))
{
    Setters = [Setter.ForTarget(SplitButton.NAME_SEPARATOR, Control.BackgroundProperty, t => t.Palette.ControlBorder)],
    Triggers =
    [
        new StateTrigger
        {
            Match = VisualStateFlags.None,
            Exclude = VisualStateFlags.Enabled,
            Setters = [Setter.ForTarget(SplitButton.NAME_SEPARATOR, Control.BackgroundProperty, t => t.Palette.DisabledText)],
        },
    ],
};
```

`Setter.BindTarget(name, property, source)` keeps a property of the part at the value of a property of the owning control. Unlike `ctx.Bind` it is declared in a style rather than in the template, so it can be added without changing the template, and a state can make the part read another property. `source` is a property of the owning control, not of the part. How the value follows it is described in [Setters that follow another property](Styling.md#28-setters-that-follow-another-property).

```csharp
Setter.BindTarget(SplitButton.NAME_SEPARATOR, Control.BackgroundProperty, TextElement.ForegroundProperty, color => color.WithAlpha(128))
```

- The value sits at the template trigger level: above the part's own style and template bindings, below the part's element triggers and values set on the part directly.
- A name the current template did not register is skipped, so one style serves templates with and without that part. A property the registered element does not have throws.
- Transitions are looked up in the target element's style.
- Element triggers cannot carry `TargetName` setters.

### <a id="state-parts"></a>The state-part pattern: switching presentation states

A control that must show different trees per state expresses this **by toggling template part
visibility, not by swapping content**. The file dialog's address bar (breadcrumb <-> path
input) is a real example.

```csharp
// Both states live as template parts; a state flag only toggles visibility.
_pathHost.Template = new DelegateControlTemplate<ContentControl>((host, ctx) =>
{
    var chrome = new Border
    {
        Child = new Grid().Children(_breadcrumb.CenterVertical(), _pathBox),
    };
    // ...chrome bindings omitted...
    return chrome;
});

// Enter: _breadcrumb.IsVisible = false; _pathBox.IsVisible = true; _pathBox.Focus();
// Exit: toggle back + move focus (hiding does not release focus, so move it explicitly)
```

Benefits of this pattern:

- Switching causes no detach, so part state (text, caret, ...) survives round trips.
- Presentation state (machinery) does not occupy the `Content` slot. `Content` is the place
  for user content injected from outside, not for the control's own presentation.

Caution: hiding (`IsVisible = false`) does not release focus. When hiding a focused part,
always move or clear focus explicitly.

### <a id="window"></a>Window templates: custom chrome

`Window` is a ContentControl, so it takes templates the same way. A window drawing its own
title bar is the representative case: the chrome (title bar, border) is owned by the template
and the app content projects into a `ContentPresenter` slot.

```csharp
public class ChromeWindow : Window
{
    public ChromeWindow()
    {
        Template = new DelegateControlTemplate<ChromeWindow>((window, ctx) =>
        {
            var titleText = new TextBlock().CenterVertical().Margin(8, 0);
            titleText.SetBinding(TextBlock.TextProperty, window, TitleProperty);

            var titleBar = new Border { MinHeight = 32, Child = titleText };
            titleBar.OnMouseDown(e =>
            {
                if (e.Button == MouseButton.Left)
                {
                    window.DragMove();
                    e.Handled = true;
                }
            });

            var chrome = new Border
            {
                BorderThickness = 1,
                Child = new DockPanel().Children(
                    titleBar.DockTop(),
                    new ContentPresenter()),
            };
            ctx.Bind(chrome, Control.BorderBrushProperty);
            return chrome;
        });
    }
}

// Callers use it like any window: Content is the app content's place, independent of chrome.
var window = new ChromeWindow { Content = appRoot };
```

- `Window.Content` is **always the app content** under any chrome. There is no need to push a
  chrome tree into Content and detour the real content through another property.
- For parts the window code must touch before layout (minimize/maximize buttons, ...), create
  the parts as constructor fields and let the delegate capture them - the instance-only
  template pattern (see "Definition and instance").
- A window without a template (the default) keeps the native frame. Same picture as WPF:
  standard windows use OS chrome, and only custom-chrome windows have a template own the
  visuals.

### <a id="logical-visual"></a>Logical and visual: what stays where

| Relationship | No template | Template applied |
|---|---|---|
| `content.LogicalParent` | the control | the control (unchanged) |
| `content.Parent` (visual) | the control | the `ContentPresenter` inside the template |
| chrome (background, border) | drawn by the control | owned by template parts |

- The developer tools (`Ctrl/Cmd+Shift+T`) Logical Tree mode shows only user-owned structure;
  the visual mode marks elements without a logical owner (template parts, presenters -
  machinery) as `[TypeName]`.

### <a id="pitfalls"></a>Pitfalls

- **Do not store elements on the definition.** `Build` must produce a fresh tree every time.
  (The instance-only template is the exception pattern and trades away reusability.)
- **Do not put machinery into `Content`.** The control's own presentation (chrome, per-state
  trees) belongs to the template. `Content` is the place for user content injected from
  outside.
- **Remember chrome suppression.** If the background/border disappeared after attaching a
  template, that is the signal to move those visuals into a template part and connect it with
  `ctx.Bind`.
- **Part lookup is only valid from `OnApplyTemplate` on.** The build is lazy, so there are no
  parts at constructor time.
- **There is one visual root.** Do not build implementations that draw or traverse elements
  outside the template through a separate path.

### <a id="migration"></a>Changes from earlier versions

| Before | Now |
|---|---|
| `ctx.Bind` wrote a local value read from the owner's stored value | Reads the owner's effective value (inherited and styled values included) and writes at the binding level, so the part's style applies until bound and a value set on the part directly wins |
| `Popup.ShowAt`, `Popup.MoveTo` | Removed. Set `PlacementTarget`, `Placement`, `PlacementRect` and `IsOpen`; the placed rectangle is `PlacedBounds` |
| `Popup.IsOpen` read-only | Writable and two-way by default. A popup opened before its window exists opens when attached |
| `Popup.Content` as a visual child | Logical child only; the popup takes no room and its content shows in the popup surface while open |
| `ContextMenu.ShowAt` | Removed. Use `Show`, or `PlacementTarget` with `IsOpen` |
| `IPopupOwner` | Removed. Listen to `Popup.Closed` or `ContextMenu.Closed` |
| `ContextMenu.SystemBackdrop` of type `SystemBackdrop` | `SystemBackdrop?`; null follows the enclosing popup or the window's `PopupSystemBackdrop` |
| Custom templates of `ComboBox`, `DatePicker`, `ColorPicker` without a popup | `PART_POPUP` is required |
| `DropDownBase.MeasureHeader`, `RenderHeaderContent`, `ArrowForeground` and similar header hooks | Removed. The header is the default template; replace the template to change it |
| Templates of host-part controls (items controls, `ScrollViewer`, text boxes, `Calendar`, `NavigationView`, menus, `ToolBar`) were built but not used | The template is used and its host part is required |
| `Expander` drew its header itself | Default template; the header row is `PART_HEADER_TOGGLE`, and `Template = null` leaves the base header and content layout without the chevron |
