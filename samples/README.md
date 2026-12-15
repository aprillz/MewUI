[![한국어](https://img.shields.io/badge/README.md-한국어-green.svg)](README.ko.md)

# MewUI samples

This folder holds example apps that show MewUI's controls, extension packages, and platform features. Every sample except FBASample references the repository source as projects, so you can build and run it straight from a clone.

## Running a sample

Run a sample with `dotnet run` from the repository root. All samples need the .NET 10 SDK.

```powershell
dotnet run --project samples/MewUI.Gallery
```

Put options for the sample after `--`.

```powershell
dotnet run --project samples/MewUI.Gallery -- --vg
```

### Choosing a graphics backend

On Windows, most samples draw with Direct2D, and the options below switch the backend. **On macOS and Linux, samples draw with MewVG (Metal on macOS, OpenGL on Linux) and take no backend option.**

| Option | Windows backend |
|---|---|
| (none) | Direct2D |
| `--gdi` | GDI |
| `--vg` | MewVG (OpenGL) |

Samples reference different backends, so some options may not exist for a given sample. Sample-specific options are listed in the descriptions below.

## Sample list

| Category | Sample | Package / platform | Description |
|---|---|---|---|
| Start here | [MewUI.Gallery](MewUI.Gallery) |  | A gallery that shows every built-in control and feature, page by page. If you are new to MewUI, run this one first. |
| Start here | [MewUI.Sample](MewUI.Sample) |  | A small demo of binding, commands, input validation, tooltips, and context menus in one window. |
| Start here | [FBASample](FBASample) |  | A file-based app that runs from a single `.cs` file without a project file. It references the NuGet packages. |
| Extension packages | [MewUI.Markdown.Sample](MewUI.Markdown.Sample) | `MewUI.Markdown`, `MewUI.Markdown.Math` | Shows Markdown source and the rendered result side by side. GFM, HTML, and math rendering can be turned on and off. |
| Extension packages | [MewUI.Svg.Sample](MewUI.Svg.Sample) | `MewUI.Svg` | Draws SVG files and icon sets (Fluent Icons, Simple Icons) as vectors and compares them with PNG reference images. Supports zoom and pan. |
| Extension packages | [MewUI.Skia.Sample](MewUI.Skia.Sample) | `MewUI.Skia` | Hosts an area drawn with SkiaSharp inside a MewUI view. On Windows, `--gdigl` also selects GDI with OpenGL Skia. |
| Extension packages | [MewUI.MewCharts.Sample](MewUI.MewCharts.Sample) | `MewUI.MewCharts` | Shows chart types such as line, bar, pie, scatter, polar, and stacked charts, along with axes, events, and design options. |
| Extension packages | [MewUI.MewDock.Sample](MewUI.MewDock.Sample) | `MewUI.MewDock` | A docking layout where document tabs and tool panes can be dragged into place. The initial layout is defined in JSON. |
| Extension packages | [MewUI.MewvalonEdit.Sample](MewUI.MewvalonEdit.Sample) | `MewUI.MewvalonEdit` | A code editor with syntax highlighting, completion, and control character display. It opens example files in several languages. |
| Extension packages | [MewUI.Terminal.Sample](MewUI.Terminal.Sample) | `MewUI.Terminal` | A terminal app that runs a shell in each tab. `--shell` sets the shell to run and `--font-size` sets the text size. |
| Extension packages | [MewUI.Geometry.Sample](MewUI.Geometry.Sample) | `MewUI.Geometry` | Shows the inputs and results of geometry operations such as union, containment and intersection tests, area, flattening, and outlines. |
| Extension packages | [MewUI.WebView2.Win32.Sample](MewUI.WebView2.Win32.Sample) | `MewUI.WebView2.Win32` | A tabbed browser that shows web pages inside a MewUI window. Windows only. |
| Graphics and rendering | [MewUI.LiquidGlass.Sample](MewUI.LiquidGlass.Sample) |  | A glass effect that refracts the background behind it, using a pixel shader you write (`ShaderFilter`) as an element backdrop. The shader is included in HLSL, GLSL, and Metal, and refraction, blur, and gloss can be adjusted on screen. |
| Graphics and rendering | [MewUI.Weather.Sample](MewUI.Weather.Sample) |  | A weather card app that shows a moving sky blurred through `BackdropFilter`. The weather data is fixed inside the sample. On Windows it uses MewVG by default and `--d2d` selects Direct2D. `--city` sets the first city shown and `--fullscreen` starts in full screen. |
| Graphics and rendering | [MewUI.WriteableBitmapSample](MewUI.WriteableBitmapSample) |  | Custom controls built by writing pixels directly into a `WriteableBitmap`: a canvas you draw on with the mouse, gradients, a real-time plasma effect, and a chart. |
| Graphics and rendering | [MewUI.Video.Sample](MewUI.Video.Sample) |  | Decodes and plays video with FFmpeg, using hardware decoding and direct GPU presentation on each platform. It needs the FFmpeg libraries; see the sample's README for setup. |
| Platform integration | [MewUI.Gallery.Browser](MewUI.Gallery.Browser) | Browser | Runs the Gallery in the browser with WebAssembly and WebGL. It shares the Gallery source files as is. |
| Platform integration | [MewUI.Windowless.Sample](MewUI.Windowless.Sample) | Windows, macOS, Linux | Starts without a window and shows one only when the global hotkey (`Ctrl+Alt+Space`) is pressed. On Windows and macOS it also shows a system tray icon (`TrayIcon`). |
| Platform integration | [MewUI.WinFormsHost.Win32.Sample](MewUI.WinFormsHost.Win32.Sample) | Windows | Shows how to place Windows Forms controls inside a MewUI layout. The host code lives in the sample rather than in a package, so it can be copied into your app. |
| App examples | [MewUI.TaskManager.Sample](MewUI.TaskManager.Sample) |  | A task manager that shows the process list and usage graphs for CPU, memory, disk, network, and GPU. It reads each operating system's information on Windows, macOS, and Linux. |

## Gallery options

The Gallery runs on Windows, macOS, and Linux (X11). On Linux it can also run on the framebuffer platform, which draws to the screen directly without X11.

| Option | Description |
|---|---|
| `--gdi`, `--vg` | Select the Windows backend |
| `--framebuffer` | Run on the framebuffer platform on Linux (development builds only) |
| `--fbdev` | On the framebuffer platform, use the CPU (fbdev) path instead of the GPU (DRM/KMS) |
| `--no-cursor` | On the framebuffer platform, do not draw the mouse cursor |

When you publish with Native AOT, a Linux executable contains a single platform. X11 is the default; build the framebuffer variant separately with `-p:MewUIPlatform=Framebuffer`.

```powershell
dotnet publish samples/MewUI.Gallery -c Release -r linux-arm64 -p:PublishAot=true -p:MewUIPlatform=Framebuffer
```

Publish Linux executables on a Linux machine.
