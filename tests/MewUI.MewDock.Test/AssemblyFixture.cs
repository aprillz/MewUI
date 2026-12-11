using Aprillz.MewUI;

namespace MewUI.MewDock.Test;

[TestClass]
public static class AssemblyFixture
{
    /// <summary>Fixes the theme and registers the process-wide graphics factory once, before any test measures text.</summary>
    [AssemblyInitialize]
    public static void Initialize(TestContext context)
    {
        // The system theme differs between machines, and the style snapshot records resolved colors.
        ThemeManager.Default = ThemeVariant.Light;
        if (OperatingSystem.IsWindows())
        {
            GdiBackend.Register();
        }
    }
}
