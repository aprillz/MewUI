using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Styling;

/// <summary>
/// <see cref="Application.InvalidateStyles"/> re-runs theme resolvers that read a value from outside
/// the theme, without replacing the theme.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class StyleInvalidationTests
{
    private static readonly Color First = Color.FromRgb(10, 20, 30);
    private static readonly Color Second = Color.FromRgb(40, 50, 60);

    private static Color _externalValue;

    [TestMethod]
    public void InvalidateStyles_ReresolvesResolversAndKeepsTheTheme()
    {
        TestPlatformHosts.EnsureRegistered();

        _externalValue = First;
        var control = new ExternalValueControl();
        var window = new Window { Content = control };
        window.AttachBackend(new HeadlessWindowBackend());
        window.SetClientSizeDip(400, 300);

        Color before = default, after = default;
        Theme? themeBefore = null, themeAfter = null;
        int notificationsBefore = 0, notificationsAfter = 0;
        int applicationEvents = 0;

        TestPlatformHosts.Queue.Enqueue(new InvalidationHost(onRun: (app, mainWindow) =>
        {
            mainWindow.PerformLayout();
            before = control.Background;
            themeBefore = app.Theme;
            notificationsBefore = control.ThemeChangeCount;
            app.ThemeChanged += (oldTheme, newTheme) =>
            {
                if (ReferenceEquals(oldTheme, newTheme))
                {
                    applicationEvents++;
                }
            };

            _externalValue = Second;
            app.InvalidateStyles();

            after = control.Background;
            themeAfter = app.Theme;
            notificationsAfter = control.ThemeChangeCount;
        }));

        Application.Run(window);

        Assert.AreEqual(First, before);
        Assert.AreEqual(Second, after);
        Assert.AreSame(themeBefore, themeAfter);
        Assert.AreEqual(notificationsBefore + 1, notificationsAfter);
        Assert.AreEqual(1, applicationEvents);
    }

    private sealed class ExternalValueControl : Control
    {
        private static readonly bool _registered = DefaultStyles.Register<ExternalValueControl>(static () =>
            new Style(typeof(ExternalValueControl))
            {
                Setters = [Setter.Create(BackgroundProperty, static (Theme theme) => _externalValue)],
            });

        static ExternalValueControl() { }

        public int ThemeChangeCount { get; private set; }

        protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
        {
            base.OnThemeChanged(oldTheme, newTheme);
            ThemeChangeCount++;
        }
    }

    private sealed class InvalidationHost(Action<Application, Window>? onRun = null) : IPlatformHost
    {
        public IMessageBoxService MessageBox => null!;
        public IFileDialogService FileDialog => null!;
        public IClipboardService Clipboard => null!;
        public string DefaultFontFamily => "Arial";
        public IReadOnlyList<string> DefaultFontFallbacks => [];
        public IWindowBackend CreateWindowBackend(Window window) => throw new NotSupportedException();
        public IDispatcher CreateDispatcher(nint windowHandle) => throw new NotSupportedException();
        public uint GetSystemDpi() => 96;
        public ThemeVariant GetSystemThemeVariant() => ThemeVariant.Light;
        public uint GetDpiForWindow(nint windowHandle) => 96;
        public bool EnablePerMonitorDpiAwareness() => false;
        public int GetSystemMetricsForDpi(int nIndex, uint dpi) => 0;
        public void Run(Application app, Window? mainWindow) => onRun?.Invoke(app, mainWindow!);
        public void Quit(Application app) { }
        public void DoEvents() { }
        public void Dispose() { }
    }
}
