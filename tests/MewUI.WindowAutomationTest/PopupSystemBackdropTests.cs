using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace MewUI.WindowAutomationTest;

/// <summary>
/// Every kind of popup takes the theme's preferred material: with it set, what shows inside the popup follows a
/// change of colour behind it; without it, or where the material cannot be shown, the popup stays opaque. Runs each
/// kind hosted in its own window and drawn in the owner's surface, in light and dark.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PopupSystemBackdropTests
{
    private const int OWNER_WIDTH_DIP = 640;
    private const int OWNER_HEIGHT_DIP = 520;
    private const int INSET_DIP = 10;
    // Summed over three channels: red against blue behind a material moves the mean far more than this.
    private const double FOLLOWS_THRESHOLD = 40;
    private const double STILL_THRESHOLD = 12;
    private static readonly Color BehindFirst = Color.FromRgb(225, 40, 40);
    private static readonly Color BehindSecond = Color.FromRgb(40, 90, 225);

    public TestContext TestContext { get; set; } = null!;

    // The surface that sits behind the popup when the owner background is covered, as under a NavigationView pane.
    private static Border? _behindSurface;

    [TestMethod]
    [DataRow("ContextMenu")]
    [DataRow("SubMenu")]
    [DataRow("ComboBox")]
    [DataRow("DatePicker")]
    [DataRow("ColorPicker")]
    [DataRow("DropDownButton")]
    [DataRow("SplitButton")]
    [DataRow("MenuBar")]
    [DataRow("ToolBarOverflow")]
    [DataRow("ToolTip")]
    [DataRow("Popup")]
    [DataRow("NavigationViewPane")]
    public async Task APopup_TakesThePreferredMaterial(string kind)
    {
        if (!RealAppSession.IsAvailable || !OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Reads the screen through the Windows capture.");
            return;
        }

        var failures = new List<string>();
        var log = new StringBuilder();
        await RealAppSession.RunAsync(async () =>
        {
            var app = Application.Current;
            var metrics = app.Theme.Metrics;
            bool preferredNative = PopupManager.PreferNativePopups;
            try
            {
                foreach (bool native in new[] { true, false })
                {
                    // The pane is not a popup; how popups are hosted does not reach it.
                    if (!native && kind == "NavigationViewPane")
                    {
                        continue;
                    }

                    PopupManager.PreferNativePopups = native;
                    foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                    {
                        app.SetTheme(variant);
                        foreach (var material in new[] { SystemBackdrop.None, SystemBackdrop.Acrylic })
                        {
                            app.SetMetrics(app.Theme.Metrics with { PreferredPopupBackdrop = material });
                            await MeasureAsync(kind, native, variant, material, failures, log);
                        }
                    }
                }
            }
            finally
            {
                PopupManager.PreferNativePopups = preferredNative;
                app.SetTheme(ThemeVariant.Light);
                app.SetMetrics(metrics);
            }
        });

        TestContext.WriteLine(log.ToString());
        if (failures.Count > 0)
        {
            Assert.Fail(string.Join(Environment.NewLine, failures));
        }
    }

    private async Task MeasureAsync(string kind, bool native, ThemeVariant variant, SystemBackdrop material, List<string> failures, StringBuilder log)
    {
        _behindSurface = null;
        var owner = new Window
        {
            Title = "PopupSystemBackdrop",
            StartupLocation = WindowStartupLocation.Manual,
            Background = BehindFirst,
            Padding = new Thickness(0),
            WindowSize = WindowSize.Fixed(OWNER_WIDTH_DIP, OWNER_HEIGHT_DIP),
        };

        string label = $"{kind} {(native ? "native" : "overlay")} {variant} {material}";
        try
        {
            var open = Build(kind, owner);
            owner.Show();
            owner.MoveTo(80, 80);
            owner.Activate();
            await Task.Delay(500);
            owner.PerformLayout();
            var region = await open();
            await Task.Delay(700);

            var first = Capture(region);
            owner.Background = BehindSecond;
            if (_behindSurface != null)
            {
                _behindSurface.Background = BehindSecond;
            }
            await Task.Delay(700);
            var second = Capture(region);
            double moved = Distance(Mean(first), Mean(second));

            string backend = owner.GraphicsFactory.Backend;
            bool layered = !backend.StartsWith("Direct2D", StringComparison.Ordinal);
            // A layered native popup window cannot stand on a material; it falls back to an opaque fill.
            bool expectsMaterial = material != SystemBackdrop.None && !(native && layered && kind != "NavigationViewPane");
            log.AppendLine($"{backend} {label}: moved {moved:F1} (expects {(expectsMaterial ? "material" : "opaque")})");
            SaveCapture(first, $"{backend}-{kind}-{(native ? "native" : "overlay")}-{variant}-{material}");
            if (expectsMaterial && moved < FOLLOWS_THRESHOLD)
            {
                failures.Add($"{backend} {label}: the popup moved {moved:F1} when the colour behind changed; no material shows");
            }
            // A bare popup's content is the caller's and clear; without a material it shows what is behind.
            else if (!expectsMaterial && moved > STILL_THRESHOLD && !(kind == "Popup" && material == SystemBackdrop.None))
            {
                failures.Add($"{backend} {label}: the popup moved {moved:F1} when the colour behind changed; it should be opaque");
            }
        }
        catch (Exception failure)
        {
            failures.Add($"{label}: {failure.GetType().Name}: {failure.Message}");
        }
        finally
        {
            owner.CloseAllPopups();
            owner.Close();
            await Task.Delay(200);
        }
    }

    /// <summary>Puts the control for <paramref name="kind"/> into the owner and returns how to open it and where it shows, in device pixels.</summary>
    private static Func<Task<Rect>> Build(string kind, Window owner)
    {
        var root = new StackPanel { Margin = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Left };
        owner.Content = root;
        switch (kind)
        {
            case "ContextMenu":
            case "SubMenu":
            {
                var target = new Border { Width = 40, Height = 20 };
                root.Add(target);
                return async () =>
                {
                    var menu = new ContextMenu { Width = 220 };
                    var sub = new Menu();
                    sub.Items.Add(new MenuItem("Sub one"));
                    sub.Items.Add(new MenuItem("Sub two"));
                    sub.Items.Add(new MenuItem("Sub three"));
                    menu.AddSubMenu("More", sub);
                    menu.AddItem("Second");
                    menu.AddItem("Third");
                    menu.AddItem("Fourth");
                    menu.Show(target, new Point(30, 60));
                    await Task.Delay(300);
                    if (kind == "SubMenu")
                    {
                        typeof(ContextMenu).GetMethod("TryEnterSubMenuFromKeyboard", BindingFlags.NonPublic | BindingFlags.Instance)!
                            .Invoke(menu, [0]);
                        await Task.Delay(300);
                    }

                    return NewestPopup(owner);
                };
            }

            case "ComboBox":
            {
                var combo = new ComboBox { Width = 200 };
                combo.Items(Enumerable.Range(1, 8).Select(index => $"Item {index}").ToArray());
                root.Add(combo);
                return async () =>
                {
                    combo.IsDropDownOpen = true;
                    await Task.Delay(300);
                    return NewestPopup(owner);
                };
            }

            case "DatePicker":
            {
                var picker = new DatePicker { Width = 200 };
                root.Add(picker);
                return async () =>
                {
                    picker.IsDropDownOpen = true;
                    await Task.Delay(300);
                    return NewestPopup(owner);
                };
            }

            case "ColorPicker":
            {
                var picker = new ColorPicker { Width = 200 };
                root.Add(picker);
                return async () =>
                {
                    picker.IsDropDownOpen = true;
                    await Task.Delay(300);
                    return NewestPopup(owner);
                };
            }

            case "DropDownButton":
            {
                var button = new DropDownButton { Content = new TextBlock { Text = "Drop" }, DropDownMenu = SampleMenu() };
                root.Add(button);
                return async () =>
                {
                    button.IsDropDownOpen = true;
                    await Task.Delay(300);
                    return NewestPopup(owner);
                };
            }

            case "SplitButton":
            {
                var button = new SplitButton { Content = new TextBlock { Text = "Split" }, DropDownMenu = SampleMenu() };
                root.Add(button);
                return async () =>
                {
                    button.IsDropDownOpen = true;
                    await Task.Delay(300);
                    return NewestPopup(owner);
                };
            }

            case "MenuBar":
            {
                var bar = new MenuBar();
                bar.Items.Add(new MenuItem("File") { SubMenu = SampleMenu() });
                bar.Items.Add(new MenuItem("Edit") { SubMenu = SampleMenu() });
                root.Add(bar);
                return async () =>
                {
                    var openMenu = typeof(MenuBar).GetMethod("OpenMenu", BindingFlags.NonPublic | BindingFlags.Instance)!;
                    openMenu.Invoke(bar, [0, openMenu.GetParameters()[1].DefaultValue]);
                    await Task.Delay(300);
                    return NewestPopup(owner);
                };
            }

            case "ToolBarOverflow":
            {
                var items = Enumerable.Range(1, 8)
                    .Select(index => (Element)new Button { Width = 70, Content = new TextBlock { Text = $"Tool {index}" } })
                    .ToArray();
                var bar = new ToolBar { Width = 400, HorizontalAlignment = HorizontalAlignment.Left };
                bar.Bands.Add(new ToolBarBand(new ToolBarGroup().Items(items)));
                root.Add(bar);
                return async () =>
                {
                    owner.PerformLayout();
                    var group = bar.VisualsInternal[0].Groups[0];
                    bar.Width = ((UIElement)group.Entries[1]).Bounds.X - bar.Bounds.X;
                    owner.PerformLayout();
                    group.ToggleOverflow();
                    await Task.Delay(300);
                    return NewestPopup(owner);
                };
            }

            case "ToolTip":
            {
                var target = new Button { Width = 120, Content = new TextBlock { Text = "Hover" } };
                root.Add(target);
                return async () =>
                {
                    var tip = new TextBlock { Text = "A tooltip with a longer line of text in it" };
                    owner.ShowToolTip(target, tip, new Size(400, 300), size => new Rect(40, 120, Math.Max(size.Width, 260), Math.Max(size.Height, 60)));
                    await Task.Delay(300);
                    return NewestPopup(owner);
                };
            }

            case "Popup":
            {
                var target = new Border { Width = 40, Height = 20 };
                var popup = new Popup
                {
                    PlacementTarget = target,
                    Content = new Border
                    {
                        Width = 240,
                        Height = 140,
                        Padding = new Thickness(12),
                        Child = new TextBlock { Text = "Popup content" },
                    },
                };
                root.Add(target);
                root.Add(popup);
                return async () =>
                {
                    popup.IsOpen = true;
                    await Task.Delay(300);
                    return NewestPopup(owner);
                };
            }

            case "NavigationViewPane":
            {
                var navigation = new NavigationView
                {
                    PaneDisplayMode = PaneDisplayMode.Overlay,
                    Width = 560,
                    Height = 420,
                };
                navigation.Items(
                    new[] { "Page 1", "Page 2", "Page 3", "Page 4" },
                    page => page,
                    content: page => _behindSurface = new Border { Background = BehindFirst });
                navigation.SelectedIndex = 0;

                root.Add(navigation);
                return async () =>
                {
                    navigation.IsPaneOpen = true;
                    await Task.Delay(500);
                    owner.PerformLayout();
                    double paneWidth = navigation.PaneWidth;
                    return ToScreen(navigation, new Rect(INSET_DIP, 220, paneWidth - INSET_DIP * 2, 120));
                };
            }
        }

        throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
    }

    private static Menu SampleMenu()
    {
        var menu = new Menu();
        menu.Items.Add(new MenuItem("First"));
        menu.Items.Add(new MenuItem("Second"));
        menu.Items.Add(new MenuItem("Third"));
        menu.Items.Add(new MenuItem("Fourth"));
        return menu;
    }

    /// <summary>The inside of the popup opened last, past its shadow, in screen device pixels.</summary>
    private static Rect NewestPopup(Window owner)
    {
        var manager = (PopupManager)typeof(Window).GetField("_popupManager", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;
        Assert.IsGreaterThan(0, manager.Count, "no popup opened");
        var element = manager.ElementAt(manager.Count - 1);
        var padding = element is PopupChrome ? PopupChrome.ShadowPadding : new Thickness(0);
        var size = element.RenderSize;
        return ToScreen(element, new Rect(
            padding.Left + INSET_DIP,
            padding.Top + INSET_DIP,
            size.Width - padding.Left - padding.Right - INSET_DIP * 2,
            size.Height - padding.Top - padding.Bottom - INSET_DIP * 2));
    }

    private static Rect ToScreen(UIElement element, Rect local)
    {
        var topLeft = element.PointToScreen(new Point(local.X, local.Y));
        var bottomRight = element.PointToScreen(new Point(local.Right, local.Bottom));
        return new Rect(topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
    }

    private static ScreenCapture Capture(Rect region)
        => ScreenCapture.OfScreen((int)region.X, (int)region.Y, Math.Max(1, (int)region.Width), Math.Max(1, (int)region.Height));

    private static (double Red, double Green, double Blue) Mean(ScreenCapture shot)
    {
        double red = 0, green = 0, blue = 0;
        int count = shot.Width * shot.Height;
        for (int index = 0; index < count; index++)
        {
            blue += shot.Bgra[index * 4];
            green += shot.Bgra[index * 4 + 1];
            red += shot.Bgra[index * 4 + 2];
        }

        return (red / count, green / count, blue / count);
    }

    private static double Distance((double Red, double Green, double Blue) first, (double Red, double Green, double Blue) second)
        => Math.Abs(first.Red - second.Red) + Math.Abs(first.Green - second.Green) + Math.Abs(first.Blue - second.Blue);

    /// <summary>Writes the capture as a bitmap next to the runner, for looking at the text over each material.</summary>
    private static void SaveCapture(ScreenCapture shot, string name)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "popup-captures");
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name + ".bmp"));
        using var writer = new BinaryWriter(file);
        int stride = shot.Width * 4;
        writer.Write((ushort)0x4D42);
        writer.Write(54 + stride * shot.Height);
        writer.Write(0);
        writer.Write(54);
        writer.Write(40);
        writer.Write(shot.Width);
        writer.Write(-shot.Height);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0);
        writer.Write(stride * shot.Height);
        writer.Write(2835);
        writer.Write(2835);
        writer.Write(0);
        writer.Write(0);
        writer.Write(shot.Bgra, 0, stride * shot.Height);
    }
}
