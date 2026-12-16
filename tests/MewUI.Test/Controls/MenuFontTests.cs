using System.Reflection;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// The font of a menu: a menu bar's drop-downs take the font of the bar and a submenu that of its menu, while a
/// menu opened on any other element keeps the theme font.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class MenuFontTests
{
    private const double BAR_FONT_SIZE = 18;
    private const double STYLE_FONT_SIZE = 21;

    [TestMethod]
    public void TheDropDownOfAMenuBar_TakesTheFontOfTheBar()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var (window, menuBar) = CreateBar();

        var dropDown = OpenFile(window, menuBar);

        Assert.AreEqual(BAR_FONT_SIZE, dropDown.FontSize, "the drop-down takes the size of the bar");
        Assert.AreEqual(FontWeight.Bold, dropDown.FontWeight, "the drop-down takes the weight of the bar");
        Assert.IsFalse(dropDown.PropertyStore.HasValue(TextElement.FontSizeProperty.Id, ValueSource.Local), "the bar wrote a local font size");
    }

    [TestMethod]
    public void AnApplicationsMenuFont_ReachesTheDropDownOfAMenuBar()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var (window, menuBar) = CreateBar();
        var sheet = new StyleSheet();
        sheet.Define<ContextMenu>(new Style(typeof(ContextMenu)) { Setters = [Setter.Create(TextElement.FontSizeProperty, STYLE_FONT_SIZE)] });
        window.StyleSheet = sheet;
        window.PerformLayout();

        var dropDown = OpenFile(window, menuBar);

        Assert.AreEqual(STYLE_FONT_SIZE, dropDown.FontSize, "the application's menu rule goes over the font of the bar");
    }

    [TestMethod]
    public void ASubmenu_TakesTheFontOfItsMenu()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var (window, menuBar) = CreateBar();
        var dropDown = OpenFile(window, menuBar);

        window.SendKeyDown(Key.Down);
        window.SendKeyDown(Key.Right);
        window.PerformLayout();

        var submenu = (ContextMenu?)typeof(ContextMenu).GetField("_openSubMenu", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(dropDown);
        Assert.IsNotNull(submenu, "right opens the submenu");
        Assert.AreEqual(BAR_FONT_SIZE, submenu.FontSize, "the submenu takes the size of its menu");
        Assert.AreEqual(FontWeight.Bold, submenu.FontWeight, "the submenu takes the weight of its menu");
    }

    [TestMethod]
    public void AContextMenu_KeepsTheThemeFont_WhateverTheFontOfItsTarget()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        var target = new Border { Width = 200, Height = 100, FontSize = 30 };
        window.Content = target;
        window.PerformLayout();

        var menu = new ContextMenu();
        menu.AddItem("A");
        menu.Show(target, new Point(10, 10));
        window.PerformLayout();

        Assert.AreEqual(window.ThemeInternal.Metrics.FontSize, menu.FontSize, "the menu keeps the theme font");
    }

    private static (Window Window, MenuBar MenuBar) CreateBar()
    {
        var window = HeadlessWindow.Create();
        var menuBar = new MenuBar
        {
            FontSize = BAR_FONT_SIZE,
            FontWeight = FontWeight.Bold,
        };
        menuBar.Item("File", new Menu().SubMenu("Recent", new Menu().Item("One")).Item("Close"));
        window.Content = new StackPanel().Children(menuBar);
        window.PerformLayout();
        return (window, menuBar);
    }

    private static ContextMenu OpenFile(Window window, MenuBar menuBar)
    {
        var itemBounds = (List<Rect>)typeof(MenuBar).GetField("_itemBounds", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(menuBar)!;
        var bounds = itemBounds[0];
        window.SendClick(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
        window.PerformLayout();

        var dropDown = (ContextMenu?)typeof(MenuBar).GetField("_openPopup", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(menuBar);
        Assert.IsNotNull(dropDown, "clicking File opens its drop-down");
        return dropDown;
    }
}
