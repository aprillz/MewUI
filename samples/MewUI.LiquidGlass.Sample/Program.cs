using System.Globalization;
using System.Text;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.LiquidGlass.Sample;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Filters;

Startup();

// Each backend runs the module in the format it accepts: Direct2D the HLSL bytecode, OpenGL the GLSL source, Metal the
// Metal source. A backend that accepts none of them draws the fallback brush instead.
var (program, shaderStatus) = CreateProgram();

Window window = null!;
Border glass = null!;
Grid stage = null!;
Image photo = null!;
TextBlock statusText = null!;

// The defaults are those of the original app (src/LiquidGlass.h). Its quad is 3.5 units of a view 15 units high in a
// 900-pixel window, 210 pixels.
var power = MakeSlider(1.001, 6, 3);
var glassWidth = MakeSlider(20, 600, 210);
var glassHeight = MakeSlider(20, 600, 210);
// The original blurs once at half resolution with radius 2, a Gaussian of about 8 pixels; a BlurFilter radius is
// three of its sigmas.
var blurRadius = MakeSlider(0, 120, InitialBlurRadius());
var noise = MakeSlider(0, 0.3, 0.06);
var refractionPower = MakeSlider(-1.5, 6, 1);
var coefficientA = MakeSlider(0, 5, 0.7);
var coefficientB = MakeSlider(0, 6, 2.3);
var coefficientC = MakeSlider(0, 6, 5.2);
var coefficientD = MakeSlider(0, 10, 6.9);
var glowWeight = MakeSlider(-1, 1, 0.25);
var glowBias = MakeSlider(-1, 1, 0);
var glowEdge0 = MakeSlider(-1, 1, 0.5);
var glowEdge1 = MakeSlider(-1, 1, -0.5);
var original = SourceFilter.Instance;

// A transparent window puts the glass over a target with alpha, which a backdrop erases before it draws: the shader
// passes the backdrop through outside the shape, so the corners of the box keep the photo there too.
string[] windowBackdrops = ["Opaque", "Transparent", "Blur", "Acrylic", "Mica"];
var windowBackdrop = new ComboBox()
    .Items(windowBackdrops)
    .SelectedIndex(InitialBackdrop(windowBackdrops))
    .Width(170);

void ApplyWindowBackdrop()
{
    int index = windowBackdrop.SelectedIndex;
    var background = Application.Current.Theme.Palette.WindowBackground;
    window.AllowsTransparency = index > 0;
    window.Background = index > 0 ? background.WithAlpha(96) : background;
    window.BackdropFallbackBrush = background;
    window.SystemBackdrop = index switch
    {
        2 => SystemBackdrop.Blur,
        3 => SystemBackdrop.Acrylic,
        4 => SystemBackdrop.Mica,
        _ => SystemBackdrop.None,
    };
}

windowBackdrop.OnSelectionChanged(_ => ApplyWindowBackdrop());

// Without the photo the stage shows the translucent window background over the material, which the glass sits on.
var showPhoto = new CheckBox()
    .Content("Photo")
    .IsChecked(!Environment.GetCommandLineArgs().Contains("--no-photo"))
    .OnCheckedChanged(value => photo.IsVisible = value);

// Extending the content into the title bar, as the gallery's native custom window does, puts the material under
// the title bar too.
var extendTitleBar = new CheckBox()
    .Content("Into the title bar")
    .IsChecked(Environment.GetCommandLineArgs().Contains("--extend-title-bar"))
    .OnCheckedChanged(value => window.ExtendClientAreaTitleBarHeight = value ? 28 : 0);

void ApplyTitleBar() => window.ExtendClientAreaTitleBarHeight = extendTitleBar.IsChecked == true ? 28 : 0;

ImageFilter MakeFilter()
{
    ReadOnlySpan<float> parameters =
    [
        (float)power.Value, (float)coefficientA.Value, (float)coefficientB.Value, (float)coefficientC.Value,
        (float)coefficientD.Value, (float)refractionPower.Value, (float)noise.Value, (float)glowWeight.Value,
        (float)glowBias.Value, (float)glowEdge0.Value, (float)glowEdge1.Value,
    ];
    // Input 0 is the blurred backdrop the glass refracts; input 1 the backdrop as it is, shown outside the shape.
    ImageFilter? blurred = blurRadius.Value > 0 ? new BlurFilter(blurRadius.Value) : null;
    return new ShaderFilter(program, parameters, [blurred, original]);
}

void UpdateGlass()
{
    glass.BackdropFilter = MakeFilter();
    glass.Width = glassWidth.Value;
    glass.Height = glassHeight.Value;
}

var sliders = new[]
{
    power, glassWidth, glassHeight, blurRadius, noise, refractionPower, coefficientA, coefficientB, coefficientC,
    coefficientD, glowWeight, glowBias, glowEdge0, glowEdge1,
};
foreach (var slider in sliders)
{
    slider.OnValueChanged(_ => UpdateGlass());
}

// Dragging moves the glass by its margin inside the stage.
bool dragging = false;
Point dragStart = default;
Thickness marginAtStart = default;

var root = new Window()
    .Resizable(1180, 800)
    .Build(builder => builder
        .Ref(out window)
        .Title("Aprillz.MewUI Liquid Glass Sample")
        .Content(
            // The glass sits over the whole window, so it can be dragged across the panel too, where a transparent
            // window shows its backdrop material.
            new Grid()
                .Ref(out stage)
                .ClipToBounds(true)
                .Children(
                    new DockPanel().Children(
                        new StackPanel()
                            .Vertical()
                            .Spacing(4)
                            .Width(360)
                            .Margin(16)
                            .DockRight()
                            .Children(
                                new TextBlock().Text("Liquid glass").FontSize(20).Bold(),
                                new TextBlock()
                                    .Text("OverShifted/LiquidGlass (MIT) ported to a ShaderFilter over a blurred backdrop. Drag the glass around the window.")
                                    .TextWrapping(TextWrapping.Wrap),
                                Header("Shape"),
                                Row("Power", power),
                                Row("Width", glassWidth),
                                Row("Height", glassHeight),
                                Header("Blur & noise"),
                                Row("Blur radius", blurRadius),
                                Row("Noise", noise),
                                Header("Refraction: f(x) = 1 - b (ce)^(-dx-a)"),
                                Row("f(x) power", refractionPower),
                                Row("a", coefficientA),
                                Row("b", coefficientB),
                                Row("c", coefficientC),
                                Row("d", coefficientD),
                                Header("Glow"),
                                Row("Glow weight", glowWeight),
                                Row("Glow bias", glowBias),
                                Row("Glow edge 0", glowEdge0),
                                Row("Glow edge 1", glowEdge1),
                                Header("Window"),
                                new StackPanel().Horizontal().Spacing(8).Children(
                                    new TextBlock().Text("Backdrop").Width(100).CenterVertical(),
                                    windowBackdrop),
                                new StackPanel().Horizontal().Spacing(8).Children(
                                    new TextBlock().Text("Stage").Width(100).CenterVertical(),
                                    showPhoto),
                                new StackPanel().Horizontal().Spacing(8).Children(
                                    new TextBlock().Text("Content").Width(100).CenterVertical(),
                                    extendTitleBar),
                                new TextBlock()
                                    .Ref(out statusText)
                                    .Margin(0, 8, 0, 0)
                                    .TextWrapping(TextWrapping.Wrap)),
                        new Grid()
                            .ClipToBounds(true)
                            .Children(
                                new Image()
                                    .Ref(out photo)
                                    .IsVisible(showPhoto.IsChecked == true)
                                    .Source(ImageSource.FromResource(typeof(HlslCompiler).Assembly, "background.jpg"))
                                    .ImageScaleQuality(ImageScaleQuality.HighQuality)
                                    .StretchMode(Stretch.UniformToFill))),
                    // The shader cuts the superellipse itself, so the box keeps square corners; where no shader
                    // runs, the fallback brush fills the whole box.
                    new Border()
                        .Ref(out glass)
                        .Left()
                        .Top()
                        .Margin(InitialGlassMargin())
                        .BackdropFallbackBrush(new SolidColorBrush(Color.FromArgb(170, 200, 205, 225)))
                        .OnMouseDown(mouse =>
                        {
                            if (mouse.Button != MouseButton.Left)
                            {
                                return;
                            }

                            dragging = true;
                            dragStart = mouse.GetPosition(stage);
                            marginAtStart = glass.Margin;
                            window.CaptureMouse(glass);
                            mouse.Handled = true;
                        })
                        .OnMouseMove(mouse =>
                        {
                            if (!dragging)
                            {
                                return;
                            }

                            var position = mouse.GetPosition(stage);
                            glass.Margin = new Thickness(
                                marginAtStart.Left + position.X - dragStart.X,
                                marginAtStart.Top + position.Y - dragStart.Y,
                                0,
                                0);
                        })
                        .OnMouseUp(_ =>
                        {
                            if (!dragging)
                            {
                                return;
                            }

                            dragging = false;
                            window.ReleaseMouseCapture();
                        })))
        .OnLoaded(() =>
        {
            statusText.Text = $"Backend: {window.GraphicsFactory.Backend}\n{shaderStatus}";
            ApplyWindowBackdrop();
            ApplyTitleBar();
        }));

UpdateGlass();
Application.Run(root);

static Slider MakeSlider(double minimum, double maximum, double value)
    => new Slider().Range(minimum, maximum).Value(value).Width(170);

static TextBlock Header(string text)
    => new TextBlock().Text(text).Bold().Margin(0, 8, 0, 0);

static FrameworkElement Row(string label, Slider slider)
{
    var valueText = new TextBlock().Text(Format(slider.Value)).Width(56).CenterVertical();
    slider.OnValueChanged(value => valueText.Text = Format(value));
    return new StackPanel().Horizontal().Spacing(8).Children(
        new TextBlock().Text(label).Width(100).CenterVertical(),
        slider,
        valueText);
}

static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

// --blur=<radius> sets the starting blur radius, for captures.
static double InitialBlurRadius()
{
    foreach (var arg in Environment.GetCommandLineArgs())
    {
        if (arg.StartsWith("--blur=", StringComparison.OrdinalIgnoreCase) &&
            double.TryParse(arg["--blur=".Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out double radius))
        {
            return radius;
        }
    }

    return 24;
}

// --backdrop=<name> picks the window backdrop at startup, for captures.
static int InitialBackdrop(string[] names)
{
    foreach (var arg in Environment.GetCommandLineArgs())
    {
        if (arg.StartsWith("--backdrop=", StringComparison.OrdinalIgnoreCase))
        {
            int index = Array.FindIndex(names, name => name.Equals(arg["--backdrop=".Length..], StringComparison.OrdinalIgnoreCase));
            return Math.Max(index, 0);
        }
    }

    return 0;
}


// --glass-at=<x>,<y> places the glass at startup, for captures.
static Thickness InitialGlassMargin()
{
    foreach (var arg in Environment.GetCommandLineArgs())
    {
        if (arg.StartsWith("--glass-at=", StringComparison.OrdinalIgnoreCase))
        {
            var parts = arg["--glass-at=".Length..].Split(',');
            if (parts.Length == 2 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double left) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double top))
            {
                return new Thickness(left, top, 0, 0);
            }
        }
    }

    return new Thickness(160, 140, 0, 0);
}
static (ShaderFilterProgram Program, string Status) CreateProgram()
{
    var modules = new List<ShaderModuleDescriptor>
    {
        new(ShaderModuleFormat.GlslSource, "main", Encoding.UTF8.GetBytes(ReadShader("LiquidGlass.glsl")), "LiquidGlass.glsl"),
        new(ShaderModuleFormat.MetalSource, "liquid_glass", Encoding.UTF8.GetBytes(ReadShader("LiquidGlass.metal")), "LiquidGlass.metal"),
    };

    string status = "Modules: GLSL, Metal source";
    if (OperatingSystem.IsWindows())
    {
        // Direct2D runs compiled bytecode only, so the sample compiles the HLSL itself.
        var bytecode = HlslCompiler.TryCompile(ReadShader("LiquidGlass.hlsl"), "main", "ps_4_0", out string? error);
        if (bytecode != null)
        {
            modules.Add(new(ShaderModuleFormat.HlslBytecode, "main", bytecode, "LiquidGlass.hlsl", "ps_4_0"));
            status += ", HLSL bytecode";
        }
        else
        {
            status += $"\nHLSL did not compile: {error}";
        }
    }

    // 11 parameters: superellipse power, a, b, c, d, f(x) power, noise, glow weight, bias, edge 0 and edge 1.
    return (new ShaderFilterProgram(modules, parameterCount: 11, inputCount: 2), status);
}

static string ReadShader(string name)
{
    using var stream = typeof(HlslCompiler).Assembly.GetManifestResourceStream(name)
        ?? throw new InvalidOperationException($"Missing shader resource {name}.");
    using var reader = new StreamReader(stream);
    return reader.ReadToEnd();
}

static void Startup()
{
    var args = Environment.GetCommandLineArgs();

#if MEWUI_GALLERY_WIN
#pragma warning disable CA1416
    Win32Platform.Register();

    if (args.Any(arg => arg is "--gdi"))
    {
        GdiBackend.Register();
    }
    else if (args.Any(arg => arg is "--vg"))
    {
        MewVGWin32Backend.Register();
    }
    else
    {
        Direct2DBackend.Register();
    }
#pragma warning restore CA1416
#elif MEWUI_GALLERY_OSX
    MacOSPlatform.Register();
    MewVGMacOSBackend.Register();
#elif MEWUI_GALLERY_LINUX
    X11Platform.Register();
    MewVGX11Backend.Register();
#else
    if (OperatingSystem.IsWindows())
    {
        Win32Platform.Register();

        if (args.Any(arg => arg is "--gdi"))
        {
            GdiBackend.Register();
        }
        else if (args.Any(arg => arg is "--vg"))
        {
            MewVGWin32Backend.Register();
        }
        else
        {
            Direct2DBackend.Register();
        }
    }
    else if (OperatingSystem.IsMacOS())
    {
        MacOSPlatform.Register();
        MewVGMacOSBackend.Register();
    }
    else if (OperatingSystem.IsLinux())
    {
        X11Platform.Register();
        MewVGX11Backend.Register();
    }
#endif
}
