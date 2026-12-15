# Installation & Packages

This document covers the MewUI NuGet package structure, installation, and backend selection at publish time.

---

## 1. Package Structure

MewUI is organized into **metapackages** (convenience bundles) and **individual packages** (fine-grained composition).

```
Aprillz.MewUI                  ← All-in-one metapackage (desktop platforms + their backends)
├─ Aprillz.MewUI.Core          ← Core (controls, layout, markup, binding)
├─ Aprillz.MewUI.Platform.*    ← Platform hosts
│   ├─ .Platform.Win32
│   ├─ .Platform.X11
│   └─ .Platform.MacOS
└─ Aprillz.MewUI.Backend.*     ← Rendering backends
    ├─ .Backend.Direct2D        (Windows)
    ├─ .Backend.Gdi             (Windows)
    ├─ .Backend.MewVG.Win32     (Windows, NanoVG/OpenGL)
    ├─ .Backend.MewVG.X11       (Linux, NanoVG/OpenGL)
    └─ .Backend.MewVG.MacOS     (macOS, NanoVG/Metal)
```

Separately managed packages (not included in the metapackages):
- `Aprillz.MewUI.Svg` - SVG parsing/rendering
- `Aprillz.MewUI.MewDock` - Visual Studio style docking
- `Aprillz.MewUI.MewCharts` - cartesian, pie and polar charts
- `Aprillz.MewUI.WebView2.Win32` - WebView2 integration (Windows only)
- `Aprillz.MewUI.Skia` - SkiaCanvasView, with a GPU interop package per backend (`.Skia.Interop.Direct2D`, `.Skia.Interop.Gdi`, `.Skia.Interop.MewVG.Win32`, `.Skia.Interop.MewVG.X11`, `.Skia.Interop.MewVG.MacOS`) and the metapackages `.Skia.Windows`, `.Skia.Linux`, `.Skia.MacOS`, `.Skia.All`
- `Aprillz.MewUI.Platform.Browser` - browser platform host (WebAssembly, net10.0 only)
- `Aprillz.MewUI.Backend.MewVG.Browser` - WebGL 2 rendering backend for the browser host
- `Aprillz.MewUI.Templates` - `dotnet new` templates for desktop and browser apps (section 2.4)
- `Aprillz.MewUI.Platform.Framebuffer` - Linux framebuffer platform host (DRM/KMS or fbdev, libinput), bundled only by the `Aprillz.MewUI.Framebuffer` metapackage
- `Aprillz.MewUI.Backend.MewVG.Framebuffer` - MewVG rendering backend for the framebuffer host (OpenGL ES through EGL)
- `Aprillz.MewUI.Markdown` - native Markdown viewer
- `Aprillz.MewUI.Markdown.Math` - LaTeX math for the Markdown controls
- `Aprillz.MewUI.MewvalonEdit` - code editor following AvalonEdit's API
- `Aprillz.MewUI.Terminal` - terminal emulator control
- `Aprillz.MewUI.Geometry` - geometry operations (bounds, hit testing, widening, Boolean path operations)
- `Aprillz.MewUI.Headless` - display-less window host for unit and integration tests ([Headless Testing](Headless.md))

---

## 2. Installation

### 2.1 Quick Start — Metapackages

In most cases, just add a single platform metapackage.

| Target Platform | Package | Includes |
|----------------|---------|----------|
| **Windows** | `Aprillz.MewUI.Windows` | Core + Win32 + Direct2D + GDI + MewVG |
| **Linux** | `Aprillz.MewUI.Linux` | Core + X11 + MewVG |
| **macOS** | `Aprillz.MewUI.MacOS` | Core + MacOS + MewVG |
| **Linux framebuffer** | `Aprillz.MewUI.Framebuffer` | Core + Framebuffer + MewVG (EGL) |
| **Cross-platform** | `Aprillz.MewUI` | Windows, Linux/X11 and macOS platforms + their backends |

```bash
# Windows app
dotnet add package Aprillz.MewUI.Windows

# Cross-platform app
dotnet add package Aprillz.MewUI
```

Installing a package is not enough to run: the app registers a platform host and a rendering backend before `Application.Run`, and a missing registration throws `InvalidOperationException` at the first control that measures text. On macOS that is:

```csharp
MacOSPlatform.Register();
MewVGMacOSBackend.Register();
```

See [Application Lifecycle](ApplicationLifecycle.md) for the Windows, Linux and browser equivalents and for the builder chain.

### 2.2 Individual Packages

Instead of a metapackage, you can reference only the packages you need.

```xml
<ItemGroup>
  <PackageReference Include="Aprillz.MewUI.Core" Version="0.21.1" />
  <PackageReference Include="Aprillz.MewUI.Platform.Win32" Version="0.21.1" />
  <PackageReference Include="Aprillz.MewUI.Backend.Gdi" Version="0.21.1" />
</ItemGroup>
```

### 2.3 Additional Packages

Add SVG or WebView2 support separately.

```bash
dotnet add package Aprillz.MewUI.Svg
dotnet add package Aprillz.MewUI.WebView2.Win32
```

### 2.4 Project Templates

`Aprillz.MewUI.Templates` creates a project that already references the packages and registers the platform host and backend.

```bash
dotnet new install Aprillz.MewUI.Templates

# Desktop app for Windows, Linux and macOS, on Aprillz.MewUI (-f net8.0 for .NET 8)
dotnet new mewui -o MyApp

# Browser app on WebAssembly
dotnet new mewui-browser -o MyBrowserApp
```

The created project references the MewUI packages of the same version as the template package.

### 2.5 Browser Apps

A browser app references `Aprillz.MewUI.Platform.Browser` and `Aprillz.MewUI.Backend.MewVG.Browser` instead of a metapackage; the all-in-one `Aprillz.MewUI` does not include them. Building one needs the WebAssembly build tools (`dotnet workload install wasm-tools`), and the app owns its page files. See [Browser Bootstrap](BrowserBootstrap.md) for the project setup and what the template creates.

---

## 3. Backend Selection at Publish

### 3.1 Overview

Metapackages include all backends for the target platform.
At publish time, use the `MewUIBackend` property to keep only one backend.
If not specified, all backends are included in the publish output.

### 3.2 CLI

```bash
# Direct2D only
dotnet publish -r win-x64 -p:MewUIBackend=Direct2D

# GDI only (lightweight)
dotnet publish -r win-x64 -p:MewUIBackend=Gdi

# MewVG only
dotnet publish -r win-x64 -p:MewUIBackend=MewVG
```

### 3.3 In csproj

```xml
<PropertyGroup>
  <MewUIBackend>Direct2D</MewUIBackend>
</PropertyGroup>
```

### 3.4 In a Publish Profile

```xml
<!-- Properties/PublishProfiles/Win-Direct2D.pubxml -->
<Project>
  <PropertyGroup>
    <RuntimeIdentifier>win-x64</RuntimeIdentifier>
    <MewUIBackend>Direct2D</MewUIBackend>
  </PropertyGroup>
</Project>
```

```bash
dotnet publish -p:PublishProfile=Win-Direct2D
```

### 3.5 MewUIBackend Values

| Value | Kept | Removed |
|-------|------|---------|
| `Direct2D` | Backend.Direct2D | Backend.Gdi, Backend.MewVG.Win32 |
| `Gdi` | Backend.Gdi | Backend.Direct2D, Backend.MewVG.Win32 |
| `MewVG` | Backend.MewVG.* | Backend.Direct2D, Backend.Gdi |
| *(not set)* | All | — |

> Linux and macOS include only the MewVG backend, so `MewUIBackend` is not needed.

---

## 4. Cross-Platform Publish (Aprillz.MewUI)

The all-in-one package (`Aprillz.MewUI`) includes assemblies for every platform,
but `dotnet publish -r <rid>` **automatically excludes non-target platform assemblies**.

| RID | Kept | Auto-removed |
|-----|------|-------------|
| `win-x64` | Core, Win32, Direct2D, Gdi, MewVG.Win32 | X11, MacOS, MewVG.X11, MewVG.MacOS |
| `linux-x64` | Core, X11, MewVG.X11 | Win32, MacOS, Direct2D, Gdi, MewVG.Win32, MewVG.MacOS |
| `osx-arm64` | Core, MacOS, MewVG.MacOS | Win32, X11, Direct2D, Gdi, MewVG.Win32, MewVG.X11 |

RID filtering and `MewUIBackend` filtering can be combined.

```bash
# Windows + Direct2D only
dotnet publish -r win-x64 -p:MewUIBackend=Direct2D
```

---

## 5. Rendering Backend Guide

| Backend | Platform | Notes |
|---------|----------|-------|
| **Direct2D** | Windows | GPU-accelerated, high-quality text rendering. Recommended default for Windows |
| **GDI** | Windows | CPU-based, ultra-lightweight, minimal dependencies |
| **MewVG** | Windows, Linux, Linux framebuffer, macOS | Managed port of NanoVG. Uses OpenGL (Win32/X11), OpenGL ES through EGL (framebuffer) or Metal (macOS) |

See [Application Lifecycle](ApplicationLifecycle.md) for backend registration in app code.

---

## 6. File-Based Apps (.NET 10+)

In .NET 10 file-based apps, reference packages with the `#:package` directive.

```csharp
#:sdk Microsoft.NET.Sdk
#:property OutputType=Exe
#:property TargetFramework=net10.0

#:package Aprillz.MewUI@0.21.1

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

// ...
Application.Run(window);
```

---

## 7. Version Compatibility

- All MewUI packages (Core, Platform.*, Backend.*, metapackages) are published with the **same version**.
- Referencing a single metapackage automatically aligns all dependency versions.
- When composing individual packages, ensure **all packages use the same version**.
