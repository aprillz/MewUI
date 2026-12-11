# Backdrop

## Element backdrop

`BackdropFilter` runs a filter over what is drawn behind an element, inside the element's layout box. The element's own background and content are drawn on top, so a translucent `Background` tints the result, as with frosted glass.

```csharp
new Border()
    .CornerRadius(12)
    .Padding(12)
    .Background(Color.FromArgb(70, 255, 255, 255))
    .BackdropFilter(new BlurFilter(12, 12))
    .Child(new TextBlock().Text("Frosted glass"));
```

The filter's source input is the pixels behind the element; a `BlurFilter` with no input blurs them. Set `BackdropFilter` to `null` to remove the backdrop.

### What the backdrop reads

- Only the element's layout box. The blur takes the pixels at the edge of the box for whatever lies beyond it, so nothing outside the box shows in the backdrop, and a change beside the box does not redraw it.
- What is drawn behind the element in the same window, including other backdrops behind it. It is not what is behind the window; for that, see [System backdrop](#system-backdrop).
- Inside a faded element (`Opacity` below 1) or an element with a `CacheMode`, what that element has drawn so far, not the window behind it.

The backdrop is cut to the element's `CornerRadius` and to any rounded clip the element is drawn in.

An element that itself has `Opacity` below 1 reads what is behind it and fades together with its backdrop.

### When the backdrop cannot be read

Some places cannot read what is behind the element. `BackdropFallbackBrush` fills the backdrop there instead; without one, nothing is drawn in its place and only the element's own background shows.

```csharp
border.BackdropFallbackBrush = new SolidColorBrush(Color.FromArgb(220, 40, 40, 48));
```

Give the fallback a color that reads well under the element's content on its own, since nothing behind shows through it.

### Shader filter

`ShaderFilter` runs your own pixel shader over its input, such as a lens that bends the backdrop at the element's rim. A `ShaderFilterProgram` holds one module per shader format, and each backend runs the module in the format it accepts:

| Backend | Accepted formats |
|---|---|
| Direct2D | `HlslBytecode` |
| MewVG on OpenGL (Windows, X11) | `GlslSource` |
| MewVG on Metal (macOS) | `MetalLibrary`, `MetalSource` |
| GDI, OpenGL ES, browser | none |

Where the backend has no module for its format, or rejects the module, the backdrop draws its `BackdropFallbackBrush`. The backend does not compile HLSL; compile it to bytecode yourself (for example with `D3DCompile` from `d3dcompiler_47.dll`, or `fxc` at build time).

```csharp
var program = new ShaderFilterProgram(
[
    new ShaderModuleDescriptor(ShaderModuleFormat.GlslSource, "main", glslBytes),
    new ShaderModuleDescriptor(ShaderModuleFormat.HlslBytecode, "main", hlslBytecode),
    new ShaderModuleDescriptor(ShaderModuleFormat.MetalSource, "lens", metalBytes),
], parameterCount: 2);

border.BackdropFilter = new ShaderFilter(program, [strength, width], input: new BlurFilter(6));
```

Filters are immutable: to change a parameter, assign a new `ShaderFilter` with the same program. Each device builds the program once, so keep the program and make new filters from it.

A program can read up to four inputs. Give the count when you make the program, and the same number of inputs to each filter; `null` or `SourceFilter.Instance` stands for the backdrop as read. A lens that refracts the blurred backdrop inside its shape and shows the backdrop as it is outside takes two:

```csharp
var program = new ShaderFilterProgram(modules, parameterCount: 2, inputCount: 2);
border.BackdropFilter = new ShaderFilter(program, [strength, width], [new BlurFilter(6), SourceFilter.Instance]);
```

The output takes the size and place of the first input. Where the window has transparency, the backdrop clears the element's box before it draws the filter's output, so whatever the shader leaves transparent shows what is behind the window. A shader that draws only part of the box should return the unfiltered input in the rest, as the two-input lens above does.

Every module reads the same constant block, in 16-byte vectors:

| Vector | Contents |
|---|---|
| 0 | output width and height in pixels, pixels per DIP, input count |
| 1 | the element's box in output pixels: left, top, right, bottom |
| 2 | the box's corner radii in pixels: top left, top right, bottom right, bottom left |
| 3 + 2i | input i: where its pixels start in output pixels (x, y), and its width and height in pixels |
| 4 + 2i | input i: input pixel position to texture coordinate, `uv = x * xy + zw` (zero for HLSL) |
| 11 and on | the parameters, four to a vector, the unused tail zero |

The vectors of inputs the program does not read are zero, and the parameters start at vector 11 for any input count. Positions are pixels from the top-left corner, and colors are premultiplied. The box can reach past the input when the element is partly outside the window. To read input i at output position `p`, take the input pixel `x = clamp(p - start, 0.5, size - 0.5)`; a clamped sample repeats the edge pixel, as the blur does.

How each format binds:

| Format | Stage | Position | Inputs | Constant block |
|---|---|---|---|---|
| `GlslSource` | fragment shader, `#version 140` or later | `in vec2 mew_position` | `uniform sampler2D mew_input0` to `mew_input3` | `uniform vec4 mew_constants[N]` |
| `HlslBytecode` | pixel shader, `ps_4_0` or later, input signature `SV_POSITION`, `SCENE_POSITION`, then `TEXCOORD0` to `TEXCOORD(n-1)` for n inputs | `SCENE_POSITION.xy` | `t0` to `t3` with `s0` to `s3`; the coordinate of input pixel `x` is `TEXCOORDi.xy + (x - SCENE_POSITION.xy) * TEXCOORDi.zw` | `cbuffer : register(b0)` |
| `MetalSource`, `MetalLibrary` | fragment function named by the entry point | `float2 mew_position [[user(mew_position)]]` in the stage input | `texture(0)` to `texture(3)`, `sampler(0)` | `buffer(0)` |

The `MewUI.LiquidGlass.Sample` project has a two-input lens written in all three formats.

### Cost

A frame redraws the backdrop only where something under its box changed, and only as far as the blur reaches from the change. Inside a faded element or a cached element the backdrop is read and filtered whole whenever anything in its box is redrawn. A larger box and a larger blur radius cost more. A shader filter may read any pixel of its input, so its backdrop is read and filtered whole whenever anything under its box changes.

## System backdrop

A window, a part of it, or a popup can ask the platform to fill its transparent parts with a material: what is behind the window, blurred, or the blurred desktop wallpaper. The content draws on top, so a translucent `Background` tints the material.

```csharp
new Window()
    .AllowsTransparency()
    .Background(Color.FromArgb(96, 32, 32, 32))
    .SystemBackdrop(SystemBackdrop.Acrylic)
    .BackdropFallbackBrush(Color.FromRgb(32, 32, 32));
```

On a window, `SystemBackdrop` applies only while `AllowsTransparency` is set; an opaque window covers whatever a material would show. It can change at any time, before or after the window is shown, and `SystemBackdrop.None` removes it.

| Value | What shows behind the content |
|---|---|
| `None` | Nothing: transparent parts show what is behind as it is |
| `Blur` | What is behind, blurred |
| `Acrylic` | What is behind, blurred more heavily and saturated |
| `Mica` | The blurred desktop wallpaper, which stays still when the window moves over other windows |

### What each platform shows

A platform that cannot show the material asked for lowers it to the nearest one it can.

| Platform | Blur | Acrylic | Mica |
|---|---|---|---|
| Windows 11, Direct2D backend | Blur | Acrylic | Mica |
| Windows, MewVG backend | None | None | None |
| macOS | Blur | Acrylic | Acrylic |
| Linux, KDE Plasma (X11) | Blur | Blur | Blur |
| Other Linux desktops, browser, framebuffer | None | None | None |

Earlier Windows versions show what their system compositor offers, lowering `Mica` first. With the MewVG backend a transparent window hands Windows its pixels as a layered bitmap, which the compositor's material would hide rather than show through, so it shows none. Mica is a Windows 11 material; macOS has no counterpart and shows the acrylic. On macOS the materials are system materials that follow the light and dark appearance (popover and HUD window). On KDE Plasma the material appears only while the desktop's Blur effect is enabled.

### When there is no material

`BackdropFallbackBrush` is the one fallback for both kinds of backdrop. Where the material cannot be shown, it fills the window under the `Background`, so a translucent tint still reads:

```csharp
window.SystemBackdrop = SystemBackdrop.Mica;
window.BackdropFallbackBrush = Color.FromRgb(32, 32, 32);
```

Without a fallback brush, nothing is drawn in the material's place.

### In part of a window

`SystemBackdropElement` shows the material only in its own box, cut to its `CornerRadius`, and draws its child over it. The rest of the window stays as drawn, so a custom chrome keeps its rounded corners and its shadow outside the material.

```csharp
new Window()
    .AllowsTransparency()
    .Content(
        new SystemBackdropElement()
            .SystemBackdrop(SystemBackdrop.Acrylic)
            .CornerRadius(new CornerRadius(8))
            .BackdropFallbackBrush(Color.FromRgb(32, 32, 32))
            .Child(new Border().Background(Color.FromArgb(96, 32, 32, 32))));
```

The element clears what was drawn under it in its box, so the material behind the window shows there. The window's own `SystemBackdrop` comes first: while it is set, the elements show that material. With several elements the window takes the first one's material over one area that covers all their boxes, without corners, so it also shows between them wherever nothing is drawn there.

The fallback brush fills the box instead where:

- the platform shows no material (see the table above), or `AllowsTransparency` is off;
- the element is inside a faded element (`Opacity` below 1) or a cached element, which draws into a surface of its own;
- with the Direct2D backend, the element is inside a clip with rounded corners or a path clip.

### Popups

Menus, drop-down lists, calendars, color pickers and tooltips can show a material too. Each popup takes the first value that is set:

1. Its own value: `ContextMenu.SystemBackdrop`, `ToolTip.SystemBackdrop`, `Popup.SystemBackdrop`, or `PopupSystemBackdrop` on the control that opens it (`ComboBox`, `DatePicker`, `ColorPicker`, `DropDownButton`, `SplitButton`, `MenuBar`, `ToolBar`).
2. The material of the popup it opens from, so a submenu follows its menu and a `ComboBox` inside a popup follows that popup.
3. The window's `PopupSystemBackdrop`.
4. The theme's `ThemeMetrics.PreferredPopupBackdrop`, `None` unless set.

`null` passes the decision on to the next one, and `None` shows no material. A `NavigationView` pane that overlays the content takes the last two, the window's and then the theme's, while it overlays.

```csharp
// Every popup of the application, also while it runs
Application.Current.SetMetrics(Application.Current.Theme.Metrics with { PreferredPopupBackdrop = SystemBackdrop.Acrylic });

window.PopupSystemBackdrop = SystemBackdrop.Acrylic;

new ContextMenu()
    .SystemBackdrop(SystemBackdrop.Blur)
    .Item("Cut")
    .Item("Copy");

new ComboBox()
    .PopupSystemBackdrop(SystemBackdrop.None)
    .Items("One", "Two");
```

A custom template passes the value to its `Popup` part:

```csharp
ctx.Bind(popup, Popup.SystemBackdropProperty, PopupOwnerBase.PopupSystemBackdropProperty);
```

Where the popup is hosted decides how the material is made:

- A popup in its own window gets the platform's material as in the table above, on the content's box and cut to its corners. Its shadow stays outside the material.
- A popup drawn inside its owner's surface, as in the browser, gets the same look from what that surface holds: `Blur` is a blur, and `Acrylic` a heavier blur with more saturation. `Mica` shows as `Acrylic` there, since a surface cannot read the wallpaper.

While a material is set, the theme's opaque popup background becomes a translucent tint so the material shows through it. The tint is a style trigger on the `OnBackdrop` state, so a template that passes `Background` to its chrome gets it too. A `Background` set on the popup's content or in a style is used as given. Where the platform cannot show the material, the content's `BackdropFallbackBrush` is drawn in its place, and without one the theme background.

### Cost

The system compositor redraws the material whenever what is behind the window changes, and a larger window costs more. While nothing behind the window changes, the material costs nothing. A popup drawn inside its owner's surface costs what an element backdrop of its size costs. A `SystemBackdropElement` adds one fill of its box to each frame that redraws it.
