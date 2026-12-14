using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

using Aprillz.MewUI.Weather.Sample;

RegisterPlatformAndBackend(args);

// --city <name> opens on the first city whose name starts with it; --fps writes the frame rate to stderr every two seconds;
// --fullscreen fills the screen, for a kiosk or a small panel.
int cityArgument = Array.FindIndex(args, arg => arg.Equals("--city", StringComparison.OrdinalIgnoreCase));
string? startCity = cityArgument >= 0 && cityArgument + 1 < args.Length ? args[cityArgument + 1] : null;
bool logFrameRate = args.Any(arg => arg.Equals("--fps", StringComparison.OrdinalIgnoreCase));
bool fullScreen = args.Any(arg => arg.Equals("--fullscreen", StringComparison.OrdinalIgnoreCase));

Application
    .Create()
    .UseTheme(ThemeVariant.Dark)
    .BuildMainWindow(() => new WeatherWindow(startCity, logFrameRate, fullScreen)
        .Resizable(WeatherWindow.PREFERRED_WIDTH, WeatherWindow.PREFERRED_HEIGHT, minWidth: WeatherWindow.MIN_WIDTH, minHeight: WeatherWindow.MIN_HEIGHT)
        .StartCenterScreen())
    .Run();

static void RegisterPlatformAndBackend(string[] args)
{
    // Windows draws with MewVG by default; --d2d picks Direct2D and --gdi picks GDI.
    bool useDirect2D = args.Any(arg => arg.Equals("--d2d", StringComparison.OrdinalIgnoreCase));
    bool useGdi = args.Any(arg => arg.Equals("--gdi", StringComparison.OrdinalIgnoreCase));
#if MEWWEATHER_WIN
#pragma warning disable CA1416
    Win32Platform.Register();
    if (useGdi)
    {
        GdiBackend.Register();
    }
    else if (useDirect2D)
    {
        Direct2DBackend.Register();
    }
    else
    {
        MewVGWin32Backend.Register();
    }
#pragma warning restore CA1416
#elif MEWWEATHER_LINUX
    X11Platform.Register();
    MewVGX11Backend.Register();
#elif MEWWEATHER_OSX
    MacOSPlatform.Register();
    MewVGMacOSBackend.Register();
#else
    if (OperatingSystem.IsWindows())
    {
        Win32Platform.Register();
        if (useGdi)
        {
            GdiBackend.Register();
        }
        else if (useDirect2D)
        {
            Direct2DBackend.Register();
        }
        else
        {
            MewVGWin32Backend.Register();
        }
    }
    else if (OperatingSystem.IsLinux())
    {
        X11Platform.Register();
        MewVGX11Backend.Register();
    }
    else if (OperatingSystem.IsMacOS())
    {
        MacOSPlatform.Register();
        MewVGMacOSBackend.Register();
    }
    else
    {
        throw new PlatformNotSupportedException();
    }
#endif
}
