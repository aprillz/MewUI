using System.Reflection;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// Interaction coverage for menus through the production input router. NOTE: these run against the
/// in-surface popup host (headless has no OS windows), so they cannot exercise the native-window
/// activation/deactivation close path.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class MenuInteractionTests
{
    private static int PopupCount(Window window)
    {
        var pm = typeof(Window).GetField("_popupManager", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        var count = pm.GetType().GetProperty("Count", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(pm);
        return (int)count!;
    }

    [TestMethod]
    public void HoveringSubMenuItem_OpensSubMenuAndKeepsParentOpen()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        var owner = new Border
        {
            Width = 50,
            Height = 50,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        window.Content = owner;
        window.PerformLayout();

        var subMenu = new Menu().Item("Sub A").Item("Sub B");
        var menu = new ContextMenu();
        menu.AddSubMenu("Parent", subMenu);
        menu.AddItem("Other");
        menu.Show(owner, new Point(100, 100));
        window.PerformLayout();

        Assert.AreEqual(1, PopupCount(window), "context menu opened");

        var bounds = menu.Bounds;
        window.SendMouseMove(new Point(bounds.X + bounds.Width / 2, bounds.Y + 12));
        window.PerformLayout();

        Assert.AreEqual(2, PopupCount(window), "hovering the submenu row opens the nested submenu");
        Assert.AreSame(window, menu.FindVisualRoot(), "parent menu stays open while its submenu opens");

        // Now move the pointer INTO the submenu (second movement) and verify the parent survives.
        var subMenuElement = PopupElementAt(window, 1);
        var sub = subMenuElement.Bounds;
        window.SendMouseMove(new Point(sub.X + sub.Width / 2, sub.Y + 12));
        window.PerformLayout();

        Assert.AreEqual(2, PopupCount(window), "both menus stay open when the pointer enters the submenu");
        Assert.AreSame(window, menu.FindVisualRoot(), "parent menu stays open when the pointer is over the submenu");
    }

    [TestMethod]
    public void RightClickElsewhereOnTheOwner_MovesTheOpenMenuThere()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var (window, _, menu) = CreateOwnerWithMenu(MenuPlacement.Pointer);
        window.SendClick(new Point(20, 20), MouseButton.Right);
        window.PerformLayout();
        Assert.AreEqual(1, PopupCount(window), "the first right click opens the menu");
        var first = menu.Bounds;

        window.SendClick(new Point(260, 200), MouseButton.Right);
        window.PerformLayout();

        Assert.AreEqual(1, PopupCount(window), "a right click elsewhere on the owner left no menu open");
        Assert.AreEqual(first.X + 240, menu.Bounds.X, 1, "the menu did not move to the second press");
        Assert.AreEqual(first.Y + 180, menu.Bounds.Y, 1, "the menu did not move to the second press");
    }

    [TestMethod]
    public void RightClickOnTheOwnerOfAnAnchoredMenu_ClosesIt()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var (window, _, _) = CreateOwnerWithMenu(MenuPlacement.Below);
        window.SendClick(new Point(20, 20), MouseButton.Right);
        window.PerformLayout();
        Assert.AreEqual(1, PopupCount(window), "the first right click opens the menu");

        window.SendClick(new Point(60, 60), MouseButton.Right);
        window.PerformLayout();

        Assert.AreEqual(0, PopupCount(window), "a menu anchored to its owner toggles closed");
    }

    [TestMethod]
    public void LeftPressOnTheOwner_ClosesTheMenuAndGoesNoFurther()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var (window, owner, menu) = CreateOwnerWithMenu(MenuPlacement.Pointer);
        int pressesSeen = 0;
        owner.MouseDown += _ => pressesSeen++;
        menu.Show(owner, new Point(20, 20));
        window.PerformLayout();

        window.SendMouseDown(new Point(260, 200), MouseButton.Left);
        window.SendMouseUp(new Point(260, 200), MouseButton.Left);
        window.PerformLayout();

        Assert.AreEqual(0, PopupCount(window), "a left press on the owner closes the menu");
        Assert.AreEqual(0, pressesSeen, "the press that closed the menu also reached its trigger");
    }

    [TestMethod]
    public void BackgroundFromAStyle_OutranksTheMaterialTint()
    {
        var (window, owner, themed) = CreateOwnerWithMenu(MenuPlacement.Pointer);
        themed.SystemBackdrop = SystemBackdrop.Acrylic;
        themed.Show(owner, new Point(20, 20));
        window.PerformLayout();
        themed.ResolveVisualStateInternal(snap: true);
        var tint = ThemeColors.MaterialTint(window.ThemeInternal, window.ThemeInternal.Palette.ControlBackground);
        Assert.AreEqual(tint, themed.Background, "the default style tints a menu on a material");
        themed.Close();
        window.PerformLayout();

        var sheet = new StyleSheet();
        sheet.Define<ContextMenu>(Style.DeriveFromDefault<ContextMenu>(
            [Setter.Create(Control.BackgroundProperty, Color.FromRgb(240, 240, 240))]));
        window.StyleSheet = sheet;
        var styled = new ContextMenu { SystemBackdrop = SystemBackdrop.Acrylic };
        styled.AddItem("First");
        styled.Show(owner, new Point(20, 20));
        window.PerformLayout();
        styled.ResolveVisualStateInternal(snap: true);
        Assert.AreEqual(Color.FromRgb(240, 240, 240), styled.Background, "a fill from a style is the author's");
    }

    private static (Window Window, Border Owner, ContextMenu Menu) CreateOwnerWithMenu(MenuPlacement placement)
    {
        var window = HeadlessWindow.Create();
        var menu = new ContextMenu { Placement = placement };
        menu.AddItem("First");
        menu.AddItem("Second");
        var owner = new Border
        {
            Width = 400,
            Height = 300,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Background = Color.FromRgb(40, 60, 90),
            ContextMenu = menu,
        };
        window.Content = owner;
        window.PerformLayout();
        return (window, owner, menu);
    }

    private static UIElement PopupElementAt(Window window, int index)
    {
        var pm = typeof(Window).GetField("_popupManager", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        var method = pm.GetType().GetMethod("ElementAt", BindingFlags.NonPublic | BindingFlags.Instance)!;
        return (UIElement)method.Invoke(pm, [index])!;
    }
}
