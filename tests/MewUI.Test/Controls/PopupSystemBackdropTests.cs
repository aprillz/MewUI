using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using System.Reflection;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// Which system material an open popup's surface gets: its own value, then the enclosing popup's,
/// then the window's <see cref="Window.PopupSystemBackdrop"/>, then the theme's <see cref="ThemeMetrics.PreferredPopupBackdrop"/>,
/// and the tint the default styles put on it.
/// </summary>
[TestClass]
public sealed class PopupSystemBackdropTests
{
    [TestMethod]
    public void Material_FollowsThePopupThenTheWindow()
    {
        var (window, owner) = CreateWindow();
        var popup = CreatePopup();
        Open(window, popup, owner);
        Assert.AreEqual(SystemBackdrop.None, MaterialOf(popup), "no value anywhere means no material");

        window.PopupSystemBackdrop = SystemBackdrop.Acrylic;
        Assert.AreEqual(SystemBackdrop.Acrylic, MaterialOf(popup), "the open popup did not follow the window");

        popup.SystemBackdrop = SystemBackdrop.None;
        Assert.AreEqual(SystemBackdrop.None, MaterialOf(popup), "an explicit None did not override the window");

        popup.SystemBackdrop = SystemBackdrop.Blur;
        Assert.AreEqual(SystemBackdrop.Blur, MaterialOf(popup));

        popup.SystemBackdrop = null;
        Assert.AreEqual(SystemBackdrop.Acrylic, MaterialOf(popup), "clearing the popup's value did not fall back to the window");
    }

    [TestMethod]
    public void Material_FallsBackToTheThemeAndFollowsAThemeChange()
    {
        var (window, owner) = CreateWindow();
        var popup = CreatePopup();
        Open(window, popup, owner);
        var theme = window.ThemeInternal;

        window.BroadcastThemeChanged(theme, theme with { Metrics = theme.Metrics with { PreferredPopupBackdrop = SystemBackdrop.Acrylic } });
        Assert.AreEqual(SystemBackdrop.Acrylic, MaterialOf(popup), "the open popup did not take the theme's preferred material");

        window.PopupSystemBackdrop = SystemBackdrop.None;
        Assert.AreEqual(SystemBackdrop.None, MaterialOf(popup), "the window's None did not override the theme");

        window.PopupSystemBackdrop = null;
        Assert.AreEqual(SystemBackdrop.Acrylic, MaterialOf(popup), "clearing the window's value did not fall back to the theme");
    }

    [TestMethod]
    public void Material_ReopenKeepsTheResolvedValue()
    {
        var (window, owner) = CreateWindow();
        window.PopupSystemBackdrop = SystemBackdrop.Mica;
        var popup = CreatePopup();
        Open(window, popup, owner);
        popup.IsOpen = false;
        window.PerformLayout();
        popup.IsOpen = true;
        window.PerformLayout();

        Assert.AreEqual(SystemBackdrop.Mica, MaterialOf(popup));
    }

    [TestMethod]
    public void NestedPopup_FollowsTheEnclosingPopup()
    {
        var (window, owner) = CreateWindow();
        var inner = new Border { Width = 40, Height = 20 };
        var outer = new Popup { Content = new Border { Padding = new Thickness(4), Child = inner }, SystemBackdrop = SystemBackdrop.Blur };
        Open(window, outer, owner);
        var nested = CreatePopup();
        Open(window, nested, inner);

        Assert.AreEqual(SystemBackdrop.Blur, MaterialOf(nested), "a popup opened from a popup did not take its material");

        outer.SystemBackdrop = SystemBackdrop.Acrylic;
        Assert.AreEqual(SystemBackdrop.Acrylic, MaterialOf(nested), "the nested popup did not follow a change of the enclosing one");

        nested.SystemBackdrop = SystemBackdrop.None;
        Assert.AreEqual(SystemBackdrop.None, MaterialOf(nested), "the nested popup's own value did not win");
    }

    [TestMethod]
    public void ComboBox_PassesItsValueAndTintsTheList()
    {
        var (window, owner) = CreateWindow();
        var comboBox = new ComboBox { Width = 120, PopupSystemBackdrop = SystemBackdrop.Acrylic };
        comboBox.Items("One", "Two");
        window.Content = comboBox;
        window.PerformLayout();
        comboBox.IsDropDownOpen = true;
        window.PerformLayout();

        var host = (Border)PopupElementAt(window, 0);
        var list = (ListBox)host.Child!;
        Assert.AreEqual(SystemBackdrop.Acrylic, ((PopupChrome)host.Parent!).Material);
        var tint = ThemeColors.MaterialTint(window.ThemeInternal, window.ThemeInternal.Palette.ControlBackground);
        Assert.AreEqual(tint, list.Background, "the drop-down list on a material did not take the tint at once");

        comboBox.PopupSystemBackdrop = SystemBackdrop.None;
        Assert.AreEqual(window.ThemeInternal.Palette.ControlBackground, list.Background, "the tint stayed after the material was removed");
    }

    [TestMethod]
    public void ContextMenu_LocalBackgroundOutranksTheTint()
    {
        var (window, owner) = CreateWindow();
        var menu = new ContextMenu { SystemBackdrop = SystemBackdrop.Acrylic, Background = Color.FromRgb(10, 20, 30) };
        menu.AddItem("First");
        menu.Show(owner, new Point(10, 10));
        window.PerformLayout();
        menu.ResolveVisualStateInternal(snap: true);

        Assert.AreEqual(Color.FromRgb(10, 20, 30), menu.Background);
        Assert.AreEqual(SystemBackdrop.Acrylic, ((PopupChrome)menu.Parent!).Material);
    }

    [TestMethod]
    public void NoMaterial_LeavesTheContentOpaqueAndUnfiltered()
    {
        var (window, owner) = CreateWindow();
        var menu = new ContextMenu();
        menu.AddItem("First");
        menu.Show(owner, new Point(10, 10));
        window.PerformLayout();
        menu.ResolveVisualStateInternal(snap: true);
        var chrome = (PopupChrome)menu.Parent!;

        Assert.AreEqual(SystemBackdrop.None, chrome.Material);
        Assert.IsNull(chrome.OverlayFilter);
        Assert.IsNull(menu.EffectiveBackdropFilter);
        Assert.AreEqual(window.ThemeInternal.Palette.ControlBackground, menu.Background, "the default fill changed without a material");
    }

    private static SystemBackdrop MaterialOf(Popup popup)
        => ((PopupChrome)popup.Content!.Parent!).Material;

    private static void Open(Window window, Popup popup, UIElement target)
    {
        popup.PlacementTarget = target;
        popup.PlacementRect = new Rect(0, 0, 20, 20);
        popup.IsOpen = true;
        window.PerformLayout();
    }

    private static UIElement PopupElementAt(Window window, int index)
    {
        var manager = typeof(Window).GetField("_popupManager", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        var method = manager.GetType().GetMethod("ElementAt", BindingFlags.NonPublic | BindingFlags.Instance)!;
        return (UIElement)method.Invoke(manager, [index])!;
    }

    private static (Window window, Border owner) CreateWindow()
    {
        var window = HeadlessWindow.Create(800, 600);
        var owner = new Border();
        window.Content = owner;
        window.PerformLayout();
        return (window, owner);
    }

    private static Popup CreatePopup()
        => new() { Content = new Border { Width = 60, Height = 30 } };
}
