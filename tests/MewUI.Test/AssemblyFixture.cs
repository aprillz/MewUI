using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;

namespace MewUI.Test;

[TestClass]
public static class AssemblyFixture
{
    // The factory every test starts from; null where the fixture registers none.
    private static IGraphicsFactory? _sharedFactory;

    /// <summary>
    /// Registers the process-wide graphics factory before any test runs. A test that needs another factory
    /// swaps it through <see cref="Infrastructure.DefaultGraphicsFactoryScope"/>, which puts this one back.
    /// </summary>
    [AssemblyInitialize]
    public static void Initialize(TestContext context)
    {
        // Headless tests exercise the in-surface popup path (no real OS windows to host native popups).
        PopupManager.PreferNativePopups = false;

        if (OperatingSystem.IsWindows())
        {
            _sharedFactory = new GdiGraphicsFactory();
            Application.DefaultGraphicsFactory = _sharedFactory;
        }
    }

    /// <summary>Fails a test that leaves another factory as the process-wide default.</summary>
    [GlobalTestCleanup]
    public static void TheDefaultFactoryIsPutBack(TestContext context)
    {
        if (_sharedFactory == null || ReferenceEquals(Application.DefaultGraphicsFactory, _sharedFactory))
        {
            return;
        }

        // Put back here as well, so the tests that follow do not fail for what this one left behind.
        Application.DefaultGraphicsFactory = _sharedFactory;
        Assert.Fail(
            "The test left its own factory as Application.DefaultGraphicsFactory. " +
            "Swap the factory through DefaultGraphicsFactoryScope so the shared one is put back.");
    }
}
