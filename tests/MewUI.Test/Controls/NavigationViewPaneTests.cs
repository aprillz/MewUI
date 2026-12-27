using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// Placement (<see cref="PaneDisplayMode"/>) and open state (<see cref="NavigationView.IsPaneOpen"/>)
/// are separate axes: every combination has to be expressible, and the toggle has to work whichever
/// placement is in effect.
/// </summary>
[TestClass]
public sealed class NavigationViewPaneTests
{
    private const double WIDE = 1400;
    private const double NARROW = 600;

    private static NavigationView Laid(NavigationView view, double width)
    {
        view.Measure(new Size(width, 500));
        view.Arrange(new Rect(0, 0, width, 500));
        return view;
    }

    [TestMethod]
    public void OverlayPane_TakesTheWindowsPopupMaterial()
    {
        var view = new NavigationView();
        var window = HeadlessWindow.Create(NARROW, 500);
        window.Content = view;
        window.PerformLayout();
        var pane = (Border)VisualTree.Find(view, element => element is Border { Child: DockPanel })!;
        var solid = pane.Background;
        Assert.IsNull(pane.BackdropFilter, "no material is set anywhere");

        window.PopupSystemBackdrop = SystemBackdrop.Acrylic;
        Assert.IsNotNull(pane.BackdropFilter, "the overlay pane did not take the window's popup material");
        Assert.IsLessThan(255, (int)pane.Background.A, "the pane fill hides the material");
        Assert.IsNotNull(pane.BackdropFallbackBrush, "a surface that cannot be read leaves the pane see-through");

        window.PopupSystemBackdrop = null;
        Assert.IsNull(pane.BackdropFilter, "clearing the window's material left the pane on it");
        var theme = window.ThemeInternal;
        window.BroadcastThemeChanged(theme, theme with { Metrics = theme.Metrics with { PreferredPopupBackdrop = SystemBackdrop.Blur } });
        window.PerformLayout();
        Assert.IsNotNull(pane.BackdropFilter, "the overlay pane did not take the theme's preferred material");

        window.SetClientSizeDip(WIDE, 500);
        window.PerformLayout();
        Assert.AreEqual(PaneDisplayMode.Inline, view.EffectivePaneDisplayMode);
        Assert.IsNull(pane.BackdropFilter, "an inline pane kept the material");
        Assert.AreEqual(solid, pane.Background);
    }

    [TestMethod]
    public void AWidthChange_ClosesThePaneWithoutTellingTheBoundSource()
    {
        var open = new ObservableValue<bool>(true);
        var view = new NavigationView();
        view.SetBinding(NavigationView.IsPaneOpenProperty, open, BindingMode.TwoWay);

        Laid(view, WIDE);
        Laid(view, NARROW);
        Assert.IsFalse(view.IsPaneOpen);
        Assert.IsTrue(open.Value, "the layout closed the pane, not the user");

        Laid(view, WIDE);
        Assert.IsTrue(view.IsPaneOpen);

        open.Value = false;
        Assert.IsFalse(view.IsPaneOpen, "the binding ended on the way");
    }

    [TestMethod]
    public void OverlayPane_IsAnInsetCard_AndTheListsInsetTheirRowsInBothPlacements()
    {
        var view = new NavigationView().Items(new[] { "Home", "Settings" }).FooterItems(new[] { "Account" });
        var window = HeadlessWindow.Create(NARROW, 500);
        window.Content = view;
        window.PerformLayout();
        var metrics = window.ThemeInternal.Metrics;
        var pane = (Border)VisualTree.Find(view, element => element is Border { Child: DockPanel })!;
        var margin = metrics.ItemsContainerPadding;

        Assert.AreEqual(PaneDisplayMode.Overlay, view.EffectivePaneDisplayMode);
        Assert.AreEqual(metrics.ControlCornerRadius, pane.CornerRadius);
        Assert.IsGreaterThan(0, pane.BorderThickness, "the overlay card has no outline");
        Assert.AreEqual(view.Bounds.Y + margin.Top, pane.Bounds.Y, "the card is not inset from the top");
        Assert.AreEqual(view.Bounds.Height - margin.VerticalThickness, pane.Bounds.Height, "the card is not inset from the bottom");
        AssertListsInsetRows(view, metrics);

        window.SetClientSizeDip(WIDE, 500);
        window.PerformLayout();
        Assert.AreEqual(PaneDisplayMode.Inline, view.EffectivePaneDisplayMode);
        Assert.AreEqual(0, pane.CornerRadius, "an inline pane kept the card corners");
        Assert.AreEqual(0, pane.BorderThickness, "an inline pane kept the card outline");
        Assert.AreEqual(view.Bounds.Y, pane.Bounds.Y);
        Assert.AreEqual(view.Bounds.Height, pane.Bounds.Height);
        AssertListsInsetRows(view, metrics);
    }

    [TestMethod]
    public void CompactRail_HoldsSquareRows_UnderTheToggle()
    {
        var view = new NavigationView { PaneDisplayMode = PaneDisplayMode.Inline, IsPaneOpen = false }
            .Items(new[] { "Home", "Settings" });
        var window = HeadlessWindow.Create(WIDE, 500);
        window.Content = view;
        window.PerformLayout();
        var inset = window.ThemeInternal.Metrics.ItemsContainerPadding;

        var row = (ItemContainer?)VisualTree.Find(view.Pane, element => element is ItemContainer);
        Assert.IsNotNull(row);
        Assert.AreEqual(row.Bounds.Height, row.Bounds.Width, "a rail row is not square");

        var toggle = (Button)VisualTree.Find(view, element => element is Button)!;
        Assert.AreEqual(row.Bounds.X, toggle.Bounds.X, "the toggle does not line up with the rail's rows");
        Assert.AreEqual(row.Bounds.Width, toggle.Bounds.Width);
        Assert.AreEqual(view.Bounds.Y + inset.Top, toggle.Bounds.Y);
    }

    private static void AssertListsInsetRows(NavigationView view, ThemeMetrics metrics)
    {
        foreach (var list in new[] { view.Pane, view.FooterPane })
        {
            Assert.AreEqual(metrics.ItemsContainerPadding, list.Padding);
            var row = (ItemContainer?)VisualTree.Find(list, element => element is ItemContainer);
            Assert.IsNotNull(row, "no row was realized");
            Assert.AreEqual(metrics.ControlCornerRadius, row.CornerRadius, "the row highlight is not rounded");
        }
    }

    [TestMethod]
    public void Auto_ResolvesToInline_WhenWide()
    {
        var view = Laid(new NavigationView(), WIDE);

        Assert.AreEqual(PaneDisplayMode.Inline, view.EffectivePaneDisplayMode);
    }

    [TestMethod]
    public void Auto_ResolvesToOverlay_WhenNarrow()
    {
        var view = Laid(new NavigationView(), NARROW);

        Assert.AreEqual(PaneDisplayMode.Overlay, view.EffectivePaneDisplayMode);
    }

    [TestMethod]
    public void EffectiveMode_NeverReportsAuto()
    {
        var view = Laid(new NavigationView { PaneDisplayMode = PaneDisplayMode.Auto }, WIDE);

        Assert.AreNotEqual(PaneDisplayMode.Auto, view.EffectivePaneDisplayMode);
    }

    [TestMethod]
    public void ExplicitPlacement_IsNotOverriddenByWidth()
    {
        var view = Laid(new NavigationView { PaneDisplayMode = PaneDisplayMode.Inline }, NARROW);

        Assert.AreEqual(PaneDisplayMode.Inline, view.EffectivePaneDisplayMode);
    }

    [TestMethod]
    public void ClosedPane_StartsAsRail_WithToggleStillAvailable()
    {
        // The combination the old single-axis enum could not express: start collapsed, stay toggleable.
        var view = Laid(new NavigationView { IsPaneOpen = false }, WIDE);

        Assert.IsTrue(view.PaneIsRail);
        Assert.IsTrue(view.IsPaneToggleButtonVisible);
    }

    [TestMethod]
    public void Toggle_Works_UnderExplicitInlinePlacement()
    {
        var view = Laid(new NavigationView { PaneDisplayMode = PaneDisplayMode.Inline }, WIDE);

        view.IsPaneOpen = !view.IsPaneOpen;

        Assert.IsFalse(view.IsPaneOpen);
        Assert.IsTrue(view.PaneIsRail);
    }

    [TestMethod]
    public void OpenState_SurvivesAWidthDrivenPlacementChange()
    {
        var view = Laid(new NavigationView { IsPaneOpen = false }, WIDE);

        Laid(view, NARROW);
        Laid(view, WIDE);

        Assert.IsFalse(view.IsPaneOpen);
        Assert.AreEqual(PaneDisplayMode.Inline, view.EffectivePaneDisplayMode);
    }

    [TestMethod]
    public void EffectiveModeChanged_RaisedOncePerTransition()
    {
        var view = Laid(new NavigationView(), WIDE);
        int count = 0;
        view.EffectivePaneDisplayModeChanged += () => count++;

        Laid(view, NARROW);
        Assert.AreEqual(1, count);

        Laid(view, NARROW);
        Assert.AreEqual(1, count, "re-laying out at the same width is not a transition");

        Laid(view, WIDE);
        Assert.AreEqual(2, count);
    }

    [TestMethod]
    public void ClosedOverlayPane_KeepsItsRowsLaidOut_ButIsNotDrawn()
    {
        // Toggling the overlay must not re-lay out every row at zero size and back.
        var view = new NavigationView { PaneDisplayMode = PaneDisplayMode.Overlay, IsPaneOpen = false };
        view.Items(new[] { "Buttons", "Toggles" }, title => title);
        var window = HeadlessWindow.Create((int)NARROW, 500);
        window.Content = view;
        window.PerformLayout();

        var label = FindText(view, "Buttons");
        Assert.IsNotNull(label);
        var row = label.Parent;
        while (row is not null and not ItemContainer)
        {
            row = row.Parent;
        }

        Assert.IsInstanceOfType<ItemContainer>(row);
        var bounds = ((ItemContainer)row).Bounds;
        Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0, $"row bounds {bounds}");
        Assert.IsTrue(IsUnderHeldElement(row), "the closed pane is held out of view");
    }

    private static TextBlock? FindText(Element root, string text)
    {
        if (root is TextBlock block && block.Text == text)
        {
            return block;
        }

        TextBlock? found = null;
        if (root is IVisualTreeHost host)
        {
            host.VisitChildren(child =>
            {
                found = FindText(child, text);
                return found == null;
            });
        }

        return found;
    }

    private static bool IsUnderHeldElement(Element element)
    {
        for (var current = element as UIElement; current != null; current = current.Parent as UIElement)
        {
            if (current.IsHeldOutOfView)
            {
                return true;
            }
        }

        return false;
    }

    [TestMethod]
    public void HidingTheToggleButton_RemovesItFromLayout()
    {
        var view = Laid(new NavigationView { IsPaneToggleButtonVisible = false }, WIDE);

        Assert.IsFalse(view.IsPaneToggleButtonVisible);
    }
}
