using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Styling;

/// <summary>
/// What a window tells its elements reaches every one it shows, whichever surface it is on, and reaches it once.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ThemeDeliveryTests
{
    private static readonly Color First = Color.FromRgb(10, 20, 30);
    private static readonly Color Second = Color.FromRgb(40, 50, 60);

    private static Color _externalValue;

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AThemeChange_ReachesEverySurface(bool nativePopups)
    {
        Run(nativePopups, (app, scene) =>
        {
            app.SetTheme(ThemeVariant.Dark);
            scene.Window.PerformLayout();

            var expectedFace = scene.Content.Button.Background;
            var expectedText = scene.Content.Label.Foreground;
            AssertEveryPart(scene, "button face", part => part.Button.Background, expectedFace);
            AssertEveryPart(scene, "inherited text color", part => part.Label.Foreground, expectedText);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AThemeChange_NotifiesEachElementOnce(bool nativePopups)
    {
        Run(nativePopups, (app, scene) =>
        {
            scene.ResetCounts();
            app.SetTheme(ThemeVariant.Dark);

            AssertEveryPart(scene, "theme notifications", part => part.Probe.ThemeChangeCount, 1);
            Assert.AreEqual(1, scene.Window.ThemeChangeCount, "window");
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AWindowCanRequestAnotherThemeChangeDuringDelivery(bool nativePopups)
    {
        Run(nativePopups, (app, scene) =>
        {
            var delivered = new List<Theme>();
            bool requested = false;
            scene.Window.WithTheme((theme, _) =>
            {
                if (theme.IsDark && !requested)
                {
                    requested = true;
                    app.SetAccent(Accent.Red);
                    app.SetMetrics(theme.Metrics with { BaseControlHeight = 40 });
                }
            });
            app.ThemeChanged += (_, current) =>
            {
                Assert.AreSame(current, app.Theme);
                delivered.Add(current);
            };

            app.SetTheme(ThemeVariant.Dark);
            scene.Window.PerformLayout();

            Assert.HasCount(3, delivered);
            Assert.AreEqual(Accent.Red.GetAccentColor(true), delivered[1].Palette.Accent);
            Assert.AreEqual(40, app.Theme.Metrics.BaseControlHeight);
            Assert.AreSame(app.Theme, delivered[^1]);
            Assert.AreSame(app.Theme, scene.Window.ThemeInternal);
            AssertEveryPart(scene, "final theme", part => part.Button.ThemeInternal, app.Theme);
        });
    }

    [TestMethod]
    public void RefreshAndModeCallbacks_FinishBeforeTheirRequestsRun()
    {
        Run(nativePopups: false, (app, scene) =>
        {
            var order = new List<string>();
            app.ThemeChanged += (previous, current) =>
            {
                if (app.IsInvalidatingStyles)
                {
                    Assert.AreSame(previous, current);
                    app.SetThemeMode(ThemeVariant.Dark);
                    order.Add("refresh");
                }
                else
                {
                    order.Add("theme");
                }
            };
            app.ThemeModeChanged += () =>
            {
                app.SetAccent(First);
                order.Add("mode");
            };

            app.InvalidateStyles();

            CollectionAssert.AreEqual(new[] { "refresh", "theme", "mode", "theme" }, order);
            Assert.IsFalse(app.IsInvalidatingStyles);
            AssertEveryPart(scene, "last accent", part => part.Button.ThemeInternal.Palette.Accent, First);
        });
    }

    [TestMethod]
    public void AFeedbackLoopStopsWithTheLastDeliveredTheme()
    {
        Run(nativePopups: false, (app, scene) =>
        {
            int attempts = 0;
            void Alternate(Theme previous, Theme current)
            {
                if (++attempts < 100)
                {
                    app.SetTheme(current.IsDark ? ThemeVariant.Light : ThemeVariant.Dark);
                }
            }

            app.ThemeChanged += Alternate;
            app.SetTheme(ThemeVariant.Dark);
            app.ThemeChanged -= Alternate;

            Assert.IsGreaterThan(1, attempts);
            Assert.IsLessThan(100, attempts);
            AssertEveryPart(scene, "last delivered theme", part => part.Button.ThemeInternal, app.Theme);
            app.SetAccent(First);
            AssertEveryPart(scene, "next request", part => part.Button.ThemeInternal.Palette.Accent, First);
        });
    }

    [TestMethod]
    public void AFailedCallback_DoesNotLeavePendingRequests()
    {
        Run(nativePopups: false, (app, scene) =>
        {
            void Fail(Theme previous, Theme current)
            {
                app.SetTheme(ThemeVariant.Light);
                throw new InvalidOperationException();
            }

            app.ThemeChanged += Fail;
            Assert.ThrowsExactly<InvalidOperationException>(() => app.SetTheme(ThemeVariant.Dark));
            app.ThemeChanged -= Fail;
            app.SetAccent(First);

            Assert.AreEqual(ThemeVariant.Dark, app.ThemeMode);
            AssertEveryPart(scene, "next request", part => part.Button.ThemeInternal.Palette.Accent, First);
        });
    }

    [TestMethod]
    public void RepeatingTheSameSettings_DoesNotRevisitTheTree()
    {
        Run(nativePopups: false, (app, scene) =>
        {
            app.SetAccent(Accent.Red, First);
            app.SetMetrics(app.Theme.Metrics with { BaseControlHeight = 40 });
            var before = app.Theme;
            scene.ResetCounts();
            int changes = 0;
            app.ThemeChanged += (_, _) => changes++;

            app.SetAccent(Accent.Red, First);
            app.SetMetrics(before.Metrics with { });

            Assert.AreSame(before, app.Theme);
            Assert.AreEqual(0, changes);
            AssertEveryPart(scene, "duplicate settings", part => part.Probe.ThemeChangeCount, 0);

            app.SetAccent(Second);
            app.SetAccent(Second);
            Assert.AreEqual(1, changes);
            app.SetAccent(Second, First);
            Assert.AreEqual(2, changes);
            Assert.AreEqual(First, app.Theme.Palette.AccentText);
        });
    }

    [TestMethod]
    public void AMatchingColorCanSwitchBetweenFixedAndModeDependent()
    {
        Run(nativePopups: false, (app, _) =>
        {
            app.SetAccent(Accent.Red);
            var light = app.Theme;
            app.SetAccent(light.Palette.Accent);
            Assert.AreSame(light, app.Theme);
            app.SetTheme(ThemeVariant.Dark);
            Assert.AreEqual(light.Palette.Accent, app.Theme.Palette.Accent);

            app.SetTheme(ThemeVariant.Light);
            app.SetAccent(Accent.Red);
            app.SetTheme(ThemeVariant.Dark);
            Assert.AreEqual(Accent.Red.GetAccentColor(true), app.Theme.Palette.Accent);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void MatchingSettingsStillLeaveACustomTheme(bool setMetrics)
    {
        Run(nativePopups: false, (app, _) =>
        {
            var original = app.Theme;
            app.SetTheme(original with { Name = "Custom" });
            if (setMetrics)
            {
                app.SetMetrics(original.Metrics);
            }
            else
            {
                app.SetAccent(original.Palette.Accent);
            }

            Assert.AreEqual(original.Name, app.Theme.Name);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void InvalidateStyles_ReachesEverySurface(bool nativePopups)
    {
        _externalValue = First;
        Run(nativePopups, (app, scene) =>
        {
            AssertEveryPart(scene, "before", part => part.Probe.Background, First);

            _externalValue = Second;
            app.InvalidateStyles();

            AssertEveryPart(scene, "after", part => part.Probe.Background, Second);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ADpiChange_NotifiesEachElementOnce(bool nativePopups)
    {
        Run(nativePopups, (_, scene) =>
        {
            scene.ResetCounts();
            scene.Window.SetDpi(144);

            AssertEveryPart(scene, "DPI", part => part.Probe.GetDpi(), 144u);
            AssertEveryPart(scene, "DPI notifications", part => part.Probe.DpiChangeCount, 1);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AnInheritedValueChange_ReachesWhatResolvesThroughTheElement(bool nativePopups)
    {
        Run(nativePopups, (_, scene) =>
        {
            foreach (var part in scene.Parts)
            {
                Assert.AreNotEqual(First, part.Label.Foreground, part.Name);
            }

            scene.Root.Foreground = First;

            // The popup and the adorner take their values from an element under the root, the overlay from the window.
            Assert.AreEqual(First, scene.Content.Label.Foreground, "content");
            Assert.AreEqual(First, scene.Popup.Label.Foreground, "popup");
            Assert.AreEqual(First, scene.Adorner.Label.Foreground, "adorner");
            Assert.AreNotEqual(First, scene.Overlay.Label.Foreground, "overlay");

            scene.Holder.Foreground = Second;
            scene.Root.Foreground = Color.FromRgb(1, 2, 3);
            Assert.AreEqual(Second, scene.Popup.Label.Foreground, "a nearer value was passed over");
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DisablingTheWindow_DisablesEverySurface(bool nativePopups)
    {
        Run(nativePopups, (_, scene) =>
        {
            scene.Window.IsEnabled = false;
            AssertEveryPart(scene, "enabled", part => part.Button.IsEffectivelyEnabled, false);
            scene.Window.IsEnabled = true;
            AssertEveryPart(scene, "enabled again", part => part.Button.IsEffectivelyEnabled, true);
        });
    }

    [TestMethod]
    public void AnAdorner_FollowsItsElementIntoAnotherContext()
    {
        Run(nativePopups: false, (_, scene) =>
        {
            scene.Holder.Foreground = First;
            Assert.AreEqual(First, scene.Adorner.Label.Foreground, "before");

            scene.Holder.Child = null;
            var sheet = new StyleSheet();
            sheet.Define<Button>(new Style(typeof(Button)) { Setters = [Setter.Create(Control.BackgroundProperty, Second)] });
            scene.Root.Child = new Border { Foreground = Second, StyleSheet = sheet, Child = scene.Content.Root };
            scene.Window.PerformLayout();

            Assert.AreEqual(Second, scene.Content.Label.Foreground, "content");
            Assert.AreEqual(Second, scene.Adorner.Label.Foreground, "adorner");
            Assert.AreEqual(Second, scene.Content.Button.Background, "content style");
            Assert.AreEqual(Second, scene.Adorner.Button.Background, "adorner style");
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ContentOutOfTheTree_IsBroughtToTheThemeOnce(bool nativePopups)
    {
        Run(nativePopups, (app, scene) =>
        {
            var hidden = new Part("unselected tab");
            var tabs = new TabControl();
            tabs.AddTab(new TabItem { Header = new TextBlock { Text = "A" }, Content = new Border() });
            tabs.AddTab(new TabItem { Header = new TextBlock { Text = "B" }, Content = hidden.Root });
            var closed = new Part("closed popup");
            var popup = new Popup { Content = closed.Root, StaysOpen = true };
            scene.Root.Child = new StackPanel().Children(tabs, popup);
            var free = new Part("content attached later");
            free.Root.Measure(new Size(100, 100));
            scene.Window.PerformLayout();
            popup.PlacementTarget = tabs;
            popup.IsOpen = true;
            scene.Window.PerformLayout();
            popup.IsOpen = false;
            scene.Window.PerformLayout();
            Part[] parts = [hidden, closed, free];
            foreach (var part in parts)
            {
                part.Probe.ThemeChangeCount = 0;
            }

            app.SetTheme(ThemeVariant.Dark);
            scene.Window.PerformLayout();
            tabs.SelectedIndex = 1;
            popup.IsOpen = true;
            var later = new Popup { Content = free.Root, PlacementTarget = tabs, StaysOpen = true };
            later.IsOpen = true;
            scene.Window.PerformLayout();

            var counts = string.Join(", ", parts.Select(part => $"{part.Name}={part.Probe.ThemeChangeCount}"));
            Assert.IsTrue(parts.All(part => part.Probe.ThemeChangeCount == 1), counts);
            Assert.IsTrue(parts.All(part => part.Button.Background == parts[0].Button.Background), "button face");
        });
    }

    [TestMethod]
    public void RecycledGridRows_AreBroughtToTheThemeOnce()
    {
        Run(nativePopups: false, (app, scene) =>
        {
            var probes = new List<Probe>();
            var grid = new GridView { Height = 120 };
            grid.SetColumns(new GridViewColumn
            {
                Header = "Column",
                Width = GridLength.Pixels(100),
                CellTemplate = new DelegateTemplate<string>(
                    build: _ =>
                    {
                        var probe = new Probe();
                        probes.Add(probe);
                        return probe;
                    },
                    bind: (_, _, _, _) => { }),
            });
            grid.ItemsSource = ItemsView.Create(Enumerable.Range(0, 200).Select(index => index.ToString()).ToArray());
            scene.Root.Child = grid;
            scene.Window.PerformLayout();
            grid.ScrollIntoView(150);
            scene.Window.PerformLayout();
            probes.ForEach(probe => probe.ThemeChangeCount = 0);

            app.SetTheme(ThemeVariant.Dark);
            scene.Window.PerformLayout();
            grid.ScrollIntoView(0);
            scene.Window.PerformLayout();
            grid.ScrollIntoView(80);
            scene.Window.PerformLayout();

            Assert.IsGreaterThan(0, probes.Count);
            Assert.IsLessThanOrEqualTo(1, probes.Max(probe => probe.ThemeChangeCount));
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AClosedSurface_IsNoLongerReachedThroughItsOwner(bool nativePopups)
    {
        Run(nativePopups, (_, scene) =>
        {
            // The overlay and the adorner of the scene, and its popup.
            Assert.AreEqual(3, CountSurfaces(scene.Window));

            for (int round = 0; round < 3; round++)
            {
                var popup = new Popup { Content = new Border(), PlacementTarget = scene.Content.Button, StaysOpen = true };
                popup.IsOpen = true;
                scene.Window.PerformLayout();
                Assert.AreEqual(4, CountSurfaces(scene.Window), "open");

                popup.IsOpen = false;
                Assert.AreEqual(3, CountSurfaces(scene.Window), "closed");
            }

            scene.Window.OverlayLayer.Remove(scene.Overlay.Root);
            Assert.AreEqual(2, CountSurfaces(scene.Window), "overlay removed");
        });
    }

    private static int CountSurfaces(Window window)
    {
        int count = 0;
        void Count(Element element)
            => element.VisitContextChildren(child =>
            {
                if (child.ContextParentOverride != null)
                {
                    count++;
                }

                return true;
            });

        Count(window);
        window.VisitRootedElements(Count);
        return count;
    }

    [TestMethod]
    public void AnInSurfaceDialog_IsNotifiedOnce()
    {
        bool preferredNative = Window.PreferNativeDialogWindows;
        Window.PreferNativeDialogWindows = false;
        try
        {
            Run(nativePopups: false, (app, scene) =>
            {
                var part = new Part("dialog");
                var dialog = new ProbeWindow { Content = part.Root };
                _ = dialog.ShowDialogAsync(scene.Window);
                scene.Window.PerformLayout();
                part.Probe.ThemeChangeCount = 0;
                dialog.ThemeChangeCount = 0;

                app.SetTheme(ThemeVariant.Dark);

                Assert.AreEqual(1, part.Probe.ThemeChangeCount, "content");
                Assert.AreEqual(1, dialog.ThemeChangeCount, "dialog");
                Assert.AreEqual(scene.Content.Button.Background, part.Button.Background, "button face");

                var frame = part.Root.Parent;
                while (frame is not Border { ClipToBounds: true })
                {
                    frame = frame!.Parent;
                }

                Assert.AreEqual(app.Theme.Palette.WindowBackground, ((Border)frame).Background, "dialog frame");
            });
        }
        finally
        {
            Window.PreferNativeDialogWindows = preferredNative;
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RequerySuggested_ReachesEverySurface(bool nativePopups)
    {
        Run(nativePopups, (_, scene) =>
        {
            bool allowed = true;
            foreach (var part in scene.Parts)
            {
                part.Button.CanClick = () => allowed;
            }

            AssertEveryPart(scene, "before", part => part.Button.IsEffectivelyEnabled, true);
            allowed = false;
            scene.Window.RequerySuggested();
            AssertEveryPart(scene, "after", part => part.Button.IsEffectivelyEnabled, false);
        });
    }

    [TestMethod]
    public void RequerySuggested_OnAnInSurfaceDialog_ReachesItsContent()
    {
        bool preferredNative = Window.PreferNativeDialogWindows;
        Window.PreferNativeDialogWindows = false;
        try
        {
            Run(nativePopups: false, (app, scene) =>
            {
                bool allowed = true;
                var part = new Part("dialog");
                part.Button.CanClick = () => allowed;
                var dialog = new Window { Content = part.Root };
                _ = dialog.ShowDialogAsync(scene.Window);
                scene.Window.PerformLayout();
                Assert.IsTrue(part.Button.IsEffectivelyEnabled);

                allowed = false;
                dialog.RequerySuggested();

                Assert.IsFalse(part.Button.IsEffectivelyEnabled);
            });
        }
        finally
        {
            Window.PreferNativeDialogWindows = preferredNative;
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ClosingTheWindow_EndsTheBindingsOfEverySurface(bool nativePopups)
    {
        Run(nativePopups, (_, scene) =>
        {
            var source = new ObservableValue<string>("shown");
            foreach (var part in scene.Parts)
            {
                part.Label.BindText(source);
            }

            AssertEveryPart(scene, "before", part => part.Label.Text, "shown");
            scene.Window.DisposeVisualTree();
            source.Value = "closed";
            AssertEveryPart(scene, "after", part => part.Label.Text, "shown");
        });
    }

    [TestMethod]
    public void AWindowShownLater_BringsItsOverlaysToTheRunningTheme()
    {
        var content = new Part("content");
        var overlay = new Part("overlay");
        var window = new Window { Content = content.Root };
        window.OverlayLayer.Add(overlay.Root);
        _ = content.Button.Background;
        _ = overlay.Button.Background;

        Run(nativePopups: false, (app, _) =>
        {
            app.SetTheme(ThemeVariant.Dark);
            window.Show();
            window.PerformLayout();
            Assert.AreEqual(content.Button.Background, overlay.Button.Background);
        });
    }

    [TestMethod]
    public void ClosingAnInSurfaceDialog_EndsTheBindingsOfItsContent()
    {
        bool preferredNative = Window.PreferNativeDialogWindows;
        Window.PreferNativeDialogWindows = false;
        try
        {
            Run(nativePopups: false, (app, scene) =>
            {
                var source = new ObservableValue<string>("shown");
                var part = new Part("dialog");
                part.Label.BindText(source);
                var dialog = new Window { Content = part.Root };
                _ = dialog.ShowDialogAsync(scene.Window);
                scene.Window.PerformLayout();
                var host = part.Root.Parent;
                while (host is not InSurfaceDialogHost)
                {
                    host = host!.Parent;
                }

                dialog.Close();
                ((InSurfaceDialogHost)host).Detach();
                source.Value = "closed";

                Assert.AreEqual("shown", part.Label.Text);
            });
        }
        finally
        {
            Window.PreferNativeDialogWindows = preferredNative;
        }
    }

    private static void AssertEveryPart<T>(Scene scene, string what, Func<Part, T> read, T expected)
    {
        var actual = string.Join(", ", scene.Parts.Select(part => $"{part.Name}={read(part)}"));
        Assert.IsTrue(
            scene.Parts.All(part => EqualityComparer<T>.Default.Equals(read(part), expected)),
            $"{what}: expected {expected} everywhere, got {actual}");
    }

    private static void Run(bool nativePopups, Action<Application, Scene> body)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The GDI backend is Windows-only.");
            return;
        }

        TestPlatformHosts.EnsureRegistered();
        var scene = new Scene();
        TestPlatformHosts.Queue.Enqueue(new RunHost((app, _) =>
        {
            app.SetTheme(ThemeVariant.Light);
            scene.Open();
            body(app, scene);
        }));

        bool preferredNative = PopupManager.PreferNativePopups;
        PopupManager.PreferNativePopups = nativePopups;
        try
        {
            Application.Run(scene.Window);
        }
        finally
        {
            PopupManager.PreferNativePopups = preferredNative;
        }
    }

    private sealed class Part
    {
        internal Part(string name)
        {
            Name = name;
            Root = new Border { Child = new StackPanel().Children(Button, Label, Probe) };
        }

        internal string Name { get; }
        internal Button Button { get; } = new Button().Content("Button");
        internal TextBlock Label { get; } = new() { Text = "text" };
        internal Probe Probe { get; } = new();
        internal Border Root { get; }
    }

    private sealed class Scene
    {
        internal Scene()
        {
            Holder = new Border { Child = Content.Root };
            Root = new Border { Child = Holder };
            Window = new ProbeWindow { Content = Root };
            Window.AttachBackend(new HeadlessWindowBackend());
            Window.SetClientSizeDip(400, 400);
        }

        internal ProbeWindow Window { get; }
        internal Border Root { get; }
        internal Border Holder { get; }
        internal Part Content { get; } = new("content");
        internal Part Overlay { get; } = new("overlay");
        internal Part Popup { get; } = new("popup");
        internal Part Adorner { get; } = new("adorner");
        internal Part[] Parts => [Content, Overlay, Popup, Adorner];

        internal void Open()
        {
            Window.PerformLayout();
            Window.OverlayLayer.Add(Overlay.Root);
            AdornerLayer.GetAdornerLayer(Content.Root)!.Add(new Adorner(Content.Root, Adorner.Root));
            var popup = new Popup { Content = Popup.Root, PlacementTarget = Content.Button, StaysOpen = true };
            popup.IsOpen = true;
            Window.PerformLayout();
            Assert.IsNotNull(Popup.Root.FindVisualRoot(), "the popup did not open");
        }

        internal void ResetCounts()
        {
            Window.ThemeChangeCount = 0;
            foreach (var part in Parts)
            {
                part.Probe.ThemeChangeCount = 0;
                part.Probe.DpiChangeCount = 0;
            }
        }
    }

    private sealed class ProbeWindow : Window
    {
        public int ThemeChangeCount { get; set; }

        protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
        {
            base.OnThemeChanged(oldTheme, newTheme);
            ThemeChangeCount++;
        }
    }

    private sealed class Probe : Control
    {
        private static readonly bool _registered = DefaultStyles.Register<Probe>(static () =>
            new Style(typeof(Probe))
            {
                Setters = [Setter.Create(BackgroundProperty, static (Theme theme) => _externalValue)],
            });

        static Probe() { }

        public int ThemeChangeCount { get; set; }

        public int DpiChangeCount { get; set; }

        protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
        {
            base.OnThemeChanged(oldTheme, newTheme);
            ThemeChangeCount++;
        }

        protected override void OnDpiChanged(uint oldDpi, uint newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            DpiChangeCount++;
        }
    }

    private sealed class RunHost(Action<Application, Window> onRun) : IPlatformHost
    {
        public IMessageBoxService MessageBox => null!;
        public IFileDialogService FileDialog => null!;
        public IClipboardService Clipboard => null!;
        public string DefaultFontFamily => "Arial";
        public IReadOnlyList<string> DefaultFontFallbacks => [];
        public IWindowBackend CreateWindowBackend(Window window) => new HeadlessWindowBackend();
        public IDispatcher CreateDispatcher(nint windowHandle) => throw new NotSupportedException();
        public uint GetSystemDpi() => 96;
        public ThemeVariant GetSystemThemeVariant() => ThemeVariant.Light;
        public uint GetDpiForWindow(nint windowHandle) => 96;
        public bool EnablePerMonitorDpiAwareness() => false;
        public int GetSystemMetricsForDpi(int nIndex, uint dpi) => 0;
        public void Run(Application app, Window? mainWindow) => onRun(app, mainWindow!);
        public void Quit(Application app) { }
        public void DoEvents() { }
        public void Dispose() { }
    }
}
