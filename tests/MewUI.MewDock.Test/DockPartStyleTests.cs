using System.Reflection;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.MewDock;
using Aprillz.MewUI.MewDock.Controls;

using static MewUI.MewDock.Test.DockTestSupport;

namespace MewUI.MewDock.Test;

/// <summary>An app restyles and retemplates the dock parts through type rules, and the parts keep working.</summary>
[TestClass]
public sealed class DockPartStyleTests
{
    private static readonly MethodInfo RaiseClick =
        typeof(Button).GetMethod("RaiseClick", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo RaiseMouseDown =
        typeof(UIElement).GetMethod("RaiseMouseDown", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo RaiseMouseDoubleClick =
        typeof(UIElement).GetMethod("RaiseMouseDoubleClick", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo RaiseDragStarting =
        typeof(UIElement).GetMethod("RaiseDragStarting", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo RaiseDragCompleted =
        typeof(UIElement).GetMethod("RaiseDragCompleted", BindingFlags.NonPublic | BindingFlags.Instance)!;

    [TestMethod]
    public void TypeRule_ChangesOneValue_AndKeepsTheDefaultStates()
    {
        var plain = Load(Documents("One", "Two"));
        DockWindow.Create(plain);
        var styled = Load(Documents("One", "Two"));
        var sheet = new StyleSheet();
        sheet.Define<DockTabButton>(new Style(typeof(DockTabButton))
        {
            Setters = [Setter.Create(Control.PaddingProperty, new Thickness(20, 2, 20, 2))],
        });
        Show(styled, sheet);

        var plainTabs = Tabs(plain);
        var styledTabs = Tabs(styled);

        Assert.AreEqual(new Thickness(20, 2, 20, 2), styledTabs[0].Padding, "the rule's value is used");
        Assert.AreEqual(plainTabs[0].MinHeight, styledTabs[0].MinHeight, "values the rule leaves out stay");
        Assert.AreNotEqual(styledTabs.Single(tab => tab.IsSelected).Background, styledTabs.Single(tab => !tab.IsSelected).Background,
            "the selected tab still differs from the others");
        Assert.AreEqual(plainTabs.Single(tab => tab.IsSelected).Background, styledTabs.Single(tab => tab.IsSelected).Background,
            "the selected look is the default one");
    }

    [TestMethod]
    public void TypeRule_OnTheEdgeTab_ReachesAutoHideTabs()
    {
        var manager = Load(AutoHiddenTools(Tool("Explorer")));
        var sheet = new StyleSheet();
        sheet.Define<DockEdgeTabButton>(new Style(typeof(DockEdgeTabButton))
        {
            Setters = [Setter.Create(Control.CornerRadiusProperty, 9.0)],
        });
        Show(manager, sheet);

        var tab = Descendants(manager).OfType<DockEdgeTabButton>().Single();

        Assert.AreEqual(9.0, tab.CornerRadius);
        Assert.AreEqual(DockEdge.Left, tab.Edge);
    }

    [TestMethod]
    public void StripStyle_SetsTheStripThicknessAndTheTabGap()
    {
        var manager = Load(Documents("One", "Two"));
        var sheet = new StyleSheet();
        sheet.Define<DockTabStrip>(new Style(typeof(DockTabStrip))
        {
            Setters =
            [
                Setter.Create(FrameworkElement.MinHeightProperty, 40.0),
                Setter.Create(DockTabStrip.SpacingProperty, 10.0),
            ],
        });
        Show(manager, sheet);

        var tabs = Tabs(manager);

        Assert.AreEqual(40.0, tabs[0].Bounds.Height, 0.5);
        Assert.AreEqual(10.0, tabs[1].Bounds.X - tabs[0].Bounds.Right, 0.5);
    }

    [TestMethod]
    public void GlyphButtons_TakeTheirGlyphFromTheirKind()
    {
        var manager = Load(DockedTools(Tool("Explorer")));
        DockWindow.Create(manager);

        var tabClose = Descendants(Tabs(manager)[0]).OfType<DockGlyphButton>().Single();
        var captionKinds = Descendants(ToolCaption(manager)).OfType<DockGlyphButton>().Select(button => button.Kind).ToList();

        Assert.AreEqual(DockGlyphKind.TabClose, tabClose.Kind);
        Assert.AreEqual(16.0, tabClose.MinWidth, "the tab's close button is the small one");
        CollectionAssert.AreEquivalent(new[] { DockGlyphKind.Menu, DockGlyphKind.Unpin, DockGlyphKind.Close }, captionKinds);
        Assert.AreEqual(GlyphKind.Cross, ((GlyphElement)tabClose.Content!).Kind);
    }

    [TestMethod]
    public void TemplatedTab_PresentsTheHeaderOnce_AndItsClosePartClosesThePane()
    {
        var manager = Load(Documents("One", "Two"));
        Show(manager, TabTemplateSheet(withClosePart: true));

        var tab = Tabs(manager).Single(candidate => candidate.Pane.Title == "Two");
        var headers = Descendants(tab).OfType<TextBlock>().Where(text => text.Text == "Two").ToList();
        var closeButtons = Descendants(tab).OfType<DockGlyphButton>().ToList();

        Assert.HasCount(1, headers);
        Assert.HasCount(1, closeButtons, "only the template's close button is there");

        RaiseClick.Invoke(closeButtons[0], null);

        Assert.IsFalse(manager.DocumentPanes.Any(pane => pane.Title == "Two"));
    }

    [TestMethod]
    public void TemplatedTab_WithoutAClosePart_HasNoCloseButton_AndStillClosesOnMiddleClick()
    {
        var manager = Load(Documents("One", "Two"));
        Show(manager, TabTemplateSheet(withClosePart: false));

        var tab = Tabs(manager).Single(candidate => candidate.Pane.Title == "Two");

        Assert.IsFalse(Descendants(tab).OfType<DockGlyphButton>().Any());

        var point = new Point(tab.Bounds.X + 2, tab.Bounds.Y + 2);
        RaiseMouseDown.Invoke(tab, [new MouseEventArgs(point, point, MouseButton.Middle, middleButton: true)]);

        Assert.IsFalse(manager.DocumentPanes.Any(pane => pane.Title == "Two"));
    }

    [TestMethod]
    public void TemplatedTab_HidesItsClosePart_ForAPaneThatCannotClose()
    {
        var manager = Load(Documents("One", "Two").Replace("\"name\": \"Two\",", "\"name\": \"Two\", \"enableClose\": false,"));
        var window = Show(manager, TabTemplateSheet(withClosePart: true));
        window.PerformLayout();

        var open = Tabs(manager).Single(candidate => candidate.Pane.Title == "One");
        var locked = Tabs(manager).Single(candidate => candidate.Pane.Title == "Two");

        Assert.IsTrue(Descendants(open).OfType<DockGlyphButton>().Single().IsVisible);
        Assert.IsFalse(Descendants(locked).OfType<DockGlyphButton>().Single().IsVisible);
    }

    [TestMethod]
    public void TemplatedTab_RenamesInPlace_AndShowsTheHeaderAgain()
    {
        var manager = Load(Documents("One", "Two"));
        var window = Show(manager, TabTemplateSheet(withClosePart: true));
        var tab = Tabs(manager).Single(candidate => candidate.Pane.Title == "One");

        var point = new Point(tab.Bounds.X + 2, tab.Bounds.Y + 2);
        RaiseMouseDoubleClick.Invoke(tab, [new MouseEventArgs(point, point, MouseButton.Left, leftButton: true, clickCount: 2)]);
        window.PerformLayout();
        var box = Descendants(tab).OfType<TextBox>().Single();

        box.Text = "Renamed";
        window.FocusManager.ClearFocus();
        window.PerformLayout();

        Assert.AreEqual("Renamed", Pane(manager, "Renamed").Title);
        Assert.IsFalse(Descendants(tab).OfType<TextBox>().Any());
        Assert.HasCount(1, Descendants(tab).OfType<TextBlock>().Where(text => text.Text == "Renamed").ToList());
    }

    [TestMethod]
    public void TemplatedTab_StartsADragWithThePreviewChip_AndComesBackWhenTheDragIsCanceled()
    {
        var manager = Load(Documents("One", "Two"));
        var window = Show(manager, TabTemplateSheet(withClosePart: true));
        var tab = Tabs(manager).Single(candidate => candidate.Pane.Title == "One");

        var starting = new DragStartingEventArgs(new Point(4, 4), new Point(tab.Bounds.X + 4, tab.Bounds.Y + 4));
        RaiseDragStarting.Invoke(tab, [starting]);
        window.PerformLayout();

        Assert.IsInstanceOfType<DockDragPreview>(starting.Preview!.Element);
        Assert.AreEqual(0, tab.Bounds.Width, "the dragged tab leaves the strip");

        RaiseDragCompleted.Invoke(tab, [new DragCompletedEventArgs(DragDropEffects.None, wasCanceled: true)]);
        window.PerformLayout();

        Assert.IsGreaterThan(0, tab.Bounds.Width, "a canceled drag puts the tab back");
        Assert.HasCount(1, Descendants(tab).OfType<TextBlock>().Where(text => text.Text == "One").ToList());
    }

    [TestMethod]
    public void TemplatedEdgeTab_PresentsTheHeaderOnce_AndRevealsItsPaneOnClick()
    {
        var manager = Load(AutoHiddenTools(Tool("Explorer")));
        var sheet = new StyleSheet();
        sheet.Define<DockEdgeTabButton>(new Style(typeof(DockEdgeTabButton))
        {
            Setters =
            [
                Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<DockEdgeTabButton>(static (owner, context) =>
                {
                    var chrome = new Border { Child = new ContentPresenter() };
                    context.BindChrome(chrome);
                    return chrome;
                })),
            ],
        });
        var window = Show(manager, sheet);

        var tab = Descendants(manager).OfType<DockEdgeTabButton>().Single();
        var bar = Descendants(manager).OfType<DockEdgeBar>().Single(candidate => candidate.Edge == DockEdge.Left);

        Assert.IsTrue(tab.IsTemplateApplied);
        Assert.HasCount(1, Descendants(tab).OfType<TextBlock>().Where(text => text.Text == "Explorer").ToList());
        Assert.IsGreaterThan(0, tab.Bounds.Width);
        Assert.IsFalse(tab.IsSelected);

        RaiseClick.Invoke(tab, null);
        window.PerformLayout();

        Assert.IsTrue(tab.IsSelected);
        Assert.IsTrue(bar.IsExpanded);
        Assert.IsTrue(Descendants(manager).OfType<DockCaption>().Single(caption => caption.IsAutoHidden).Title == "Explorer");
    }

    [TestMethod]
    public void TemplatedCaption_OnARevealedPanel_DocksThePaneFromItsPinPart()
    {
        var manager = Load(AutoHiddenTools(Tool("Explorer")));
        var sheet = new StyleSheet();
        sheet.Define<DockCaption>(new Style(typeof(DockCaption))
        {
            Setters =
            [
                Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<DockCaption>(static (owner, context) =>
                {
                    var pin = new DockGlyphButton { Kind = DockGlyphKind.Pin };
                    context.Register(DockCaption.PART_PIN_BUTTON, pin);
                    return pin;
                })),
            ],
        });
        var window = Show(manager, sheet);
        RaiseClick.Invoke(Descendants(manager).OfType<DockEdgeTabButton>().Single(), null);
        window.PerformLayout();

        var caption = Descendants(manager).OfType<DockCaption>().Single(candidate => candidate.IsAutoHidden);
        RaiseClick.Invoke(TemplateButtons(caption).Single(), null);
        window.PerformLayout();

        Assert.IsFalse(Descendants(manager).OfType<DockEdgeTabButton>().Any(tab => tab.Bounds.Width > 0), "the pane left the auto-hide strip");
        Assert.IsNotNull(Pane(manager, "Explorer").Group);
    }

    [TestMethod]
    public void TemplatedCaption_OffersOnlyThePartsItRegisters()
    {
        var manager = Load(DockedTools(Tool("Explorer"), Tool("Outline")));
        var sheet = new StyleSheet();
        sheet.Define<DockCaption>(new Style(typeof(DockCaption))
        {
            Setters =
            [
                Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<DockCaption>(static (owner, context) =>
                {
                    var title = new TextBlock();
                    context.Bind(title, TextBlock.TextProperty, DockCaption.TitleProperty);
                    var close = new DockGlyphButton { Kind = DockGlyphKind.Close };
                    context.Register(DockCaption.PART_CLOSE_BUTTON, close);
                    var panel = new DockPanel { LastChildFill = true };
                    panel.Add(close.DockRight());
                    panel.Add(title);
                    return panel;
                })),
            ],
        });
        var window = Show(manager, sheet);

        var caption = ToolCaption(manager);
        var selected = Pane(manager, "Explorer").Group!.ActivePane!.Title;
        var buttons = TemplateButtons(caption);

        Assert.AreEqual(selected, caption.Title);
        Assert.IsFalse(caption.IsAutoHidden);
        Assert.HasCount(1, buttons, "the template left the menu and pin buttons out");

        RaiseClick.Invoke(buttons[0], null);
        window.PerformLayout();

        Assert.IsFalse(manager.Panes.Any(pane => pane.Title == selected));
    }

    [TestMethod]
    public void GroupView_ReportsItsGroup_AndJoinsTheSelectedTabByDefault()
    {
        var manager = Load(DockedTools(Tool("Explorer")));
        DockWindow.Create(manager);

        var documents = Descendants(manager).OfType<DockGroupView>().Single(view => view.IsDocument);
        var strip = Descendants(documents).OfType<DockTabStrip>().Single();

        Assert.IsTrue(documents.JoinsSelectedTab);
        Assert.AreSame(Pane(manager, "Document").Group, documents.Group);
        Assert.IsTrue(strip.IsDocument);
        Assert.AreEqual(DockEdge.Top, strip.Edge);
    }

    private static Window Show(DockingManager manager, StyleSheet sheet)
    {
        var window = DockWindow.Create(new Border());
        window.StyleSheet = sheet;
        window.Content = manager;
        window.PerformLayout();
        return window;
    }

    private static List<DockTabButton> Tabs(DockingManager manager) =>
        Descendants(manager).OfType<DockTabButton>().Where(tab => tab.IsDocument).ToList();

    /// <summary>The glyph buttons a caption's template made, without the buttons of the caption's untemplated content.</summary>
    private static List<DockGlyphButton> TemplateButtons(DockCaption caption) =>
        Descendants(caption).OfType<DockGlyphButton>().ToList();

    private static StyleSheet TabTemplateSheet(bool withClosePart)
    {
        var sheet = new StyleSheet();
        sheet.Define<DockTabButton>(new Style(typeof(DockTabButton))
        {
            Setters =
            [
                Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<DockTabButton>((owner, context) =>
                {
                    var panel = new DockPanel { LastChildFill = true };
                    if (withClosePart)
                    {
                        var close = new DockGlyphButton { Kind = DockGlyphKind.TabClose };
                        context.Register(DockTabButton.PART_CLOSE_BUTTON, close);
                        panel.Add(close.DockRight());
                    }
                    panel.Add(new ContentPresenter());
                    var chrome = new Border { Child = panel };
                    context.BindChrome(chrome);
                    context.Bind(chrome, Control.PaddingProperty);
                    return chrome;
                })),
            ],
        });
        return sheet;
    }

    private static string Documents(params string[] names) => $$"""
        {
          "layout": { "type": "row", "children": [
            { "type": "tabset", "children": [ {{string.Join(", ", names.Select(name => $$"""{ "type": "tab", "name": "{{name}}", "component": "document" }"""))}} ] }
          ]}
        }
        """;
}
