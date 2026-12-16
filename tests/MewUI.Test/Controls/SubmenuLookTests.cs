using System.Reflection;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// What a submenu takes from its menu: the foreground by inheritance and the item metrics from the default look the
/// menu gives it, below the metrics of its own model and any local value.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SubmenuLookTests
{
    private static readonly Thickness MenuPadding = new(20, 3, 20, 3);
    private static readonly Thickness ModelPadding = new(9, 1, 9, 1);

    [TestMethod]
    public void ASubmenu_TakesTheItemMetricsOfItsMenu_WithoutLocalValues()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var (window, menu) = Open(new Menu().Item("One"));
        menu.ItemPadding = MenuPadding;
        menu.MaxMenuHeight = 300;

        var submenu = OpenSubmenu(window, menu);

        Assert.AreEqual(MenuPadding, submenu.ItemPadding, "the submenu takes the item padding of its menu");
        Assert.AreEqual(300, submenu.MaxMenuHeight, "the submenu takes the height bound of its menu");
        Assert.AreEqual(menu.Foreground, submenu.Foreground, "the submenu takes the foreground of its menu");
        Assert.IsFalse(submenu.PropertyStore.HasValue(ContextMenu.ItemPaddingProperty.Id, ValueSource.Local), "the menu wrote a local item padding");
        Assert.IsFalse(submenu.PropertyStore.HasValue(TextElement.ForegroundProperty.Id, ValueSource.Local), "the menu wrote a local foreground");
    }

    [TestMethod]
    public void TheMetricsOfASubmenusModel_GoOverThoseOfItsMenu()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var (window, menu) = Open(new Menu { ItemPadding = ModelPadding }.Item("One"));
        menu.ItemPadding = MenuPadding;

        var submenu = OpenSubmenu(window, menu);

        Assert.AreEqual(ModelPadding, submenu.ItemPadding, "the submenu's model states its own item padding");
    }

    [TestMethod]
    public void ChangingTheMetricsOfAMenu_ReachesItsOpenSubmenu()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var (window, menu) = Open(new Menu().Item("One"));
        var submenu = OpenSubmenu(window, menu);

        menu.ItemPadding = MenuPadding;

        Assert.AreEqual(MenuPadding, submenu.ItemPadding, "the open submenu follows the item padding of its menu");
    }

    private static (Window Window, ContextMenu Menu) Open(Menu subMenu)
    {
        var window = HeadlessWindow.Create();
        var target = new Border { Width = 300, Height = 200 };
        window.Content = target;
        window.PerformLayout();

        var menu = new ContextMenu(new Menu().SubMenu("More", subMenu).Item("Close"));
        menu.Show(target, new Point(10, 10));
        window.PerformLayout();
        return (window, menu);
    }

    private static ContextMenu OpenSubmenu(Window window, ContextMenu menu)
    {
        window.SendKeyDown(Key.Down);
        window.SendKeyDown(Key.Right);
        window.PerformLayout();

        var submenu = (ContextMenu?)typeof(ContextMenu).GetField("_openSubMenu", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(menu);
        Assert.IsNotNull(submenu, "right opens the submenu");
        return submenu;
    }
}
