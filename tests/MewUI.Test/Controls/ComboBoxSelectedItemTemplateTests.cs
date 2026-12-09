using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// The selected item in a ComboBox header is presented through SelectionBoxItem and
/// SelectionBoxItemTemplate (SelectedItemTemplate, falling back to ItemTemplate): the default template's
/// presenter builds the view once, rebinds it as the selection moves, keeps it out of hit testing, and the
/// view never changes the control's own size.
/// </summary>
[TestClass]
public sealed class ComboBoxSelectedItemTemplateTests
{
    private sealed class CountingTemplate
    {
        public int Builds;
        public int Binds;
        public int Unbinds;
        public object? LastItem;

        public DelegateTemplate<string> Create(Func<FrameworkElement>? build = null)
            => new(
                _ =>
                {
                    Builds++;
                    return build?.Invoke() ?? new TextBlock();
                },
                (_, item, _, _) =>
                {
                    Binds++;
                    LastItem = item;
                },
                (_, _, _, _) => Unbinds++);
    }

    private static ComboBox CreateComboBox()
        => new() { ItemsSource = ItemsView.Create(new[] { "Alpha", "Beta", "Gamma" }) };

    private static (ComboBox ComboBox, Window Window) CreateInWindow()
    {
        var window = HeadlessWindow.Create();
        var comboBox = CreateComboBox();
        window.Content = new StackPanel().Children(comboBox);
        window.PerformLayout();
        return (comboBox, window);
    }

    [TestMethod]
    public void SelectedItemTemplate_BuildsOnceAndRebindsAsSelectionMoves()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var counter = new CountingTemplate();
        var (comboBox, window) = CreateInWindow();
        comboBox.SelectedItemTemplate = counter.Create();
        window.PerformLayout();

        Assert.AreEqual(0, counter.Binds, "nothing is bound while there is no selection");

        comboBox.SelectedIndex = 0;
        comboBox.SelectedIndex = 1;
        comboBox.SelectedIndex = -1;
        comboBox.SelectedIndex = 2;
        window.PerformLayout();

        Assert.AreEqual(1, counter.Builds, "changing the selection rebinds the existing view instead of rebuilding it");
        Assert.AreEqual("Gamma", counter.LastItem);
        Assert.AreEqual("Gamma", comboBox.SelectionBoxItem);
    }

    [TestMethod]
    public void NoTemplate_PresentsTheItemText()
    {
        var comboBox = new ComboBox
        {
            ItemsSource = ItemsView.Create(new[] { 1, 2, 3 }, number => $"Item {number}"),
        };
        comboBox.SelectedIndex = 1;

        Assert.IsNull(comboBox.SelectionBoxItemTemplate);
        Assert.AreEqual("Item 2", comboBox.SelectionBoxItem, "without a template the header shows the item text");

        comboBox.SelectedIndex = -1;
        Assert.IsNull(comboBox.SelectionBoxItem);
    }

    [TestMethod]
    public void SelectedItemTemplate_FallsBackToItemTemplate()
    {
        var itemTemplate = new CountingTemplate().Create();
        var selectedTemplate = new CountingTemplate().Create();
        var comboBox = CreateComboBox();

        comboBox.ItemTemplate = itemTemplate;
        comboBox.SelectedIndex = 0;
        Assert.AreSame(itemTemplate, comboBox.SelectionBoxItemTemplate, "with no SelectedItemTemplate the header uses ItemTemplate");
        Assert.AreEqual("Alpha", comboBox.SelectionBoxItem, "a template presents the item itself");

        comboBox.SelectedItemTemplate = selectedTemplate;
        Assert.AreSame(selectedTemplate, comboBox.SelectionBoxItemTemplate, "SelectedItemTemplate takes over from ItemTemplate");
    }

    [TestMethod]
    public void HeaderView_DoesNotChangeDesiredSize()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        var plain = CreateComboBox();
        var templated = CreateComboBox();
        templated.SelectedItemTemplate = new CountingTemplate().Create(() => new Border { Width = 400, Height = 200 });
        plain.SelectedIndex = 1;
        templated.SelectedIndex = 1;

        window.Content = new StackPanel().Children(plain, templated);
        window.PerformLayout();

        Assert.AreEqual(plain.DesiredSize.Width, templated.DesiredSize.Width, 0.01, "the header view must not widen the control");
        Assert.AreEqual(plain.DesiredSize.Height, templated.DesiredSize.Height, 0.01, "the header view must not grow the control");
    }

    [TestMethod]
    public void HeaderView_IsNotHitTestable()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var (comboBox, window) = CreateInWindow();
        comboBox.SelectedItemTemplate = new CountingTemplate().Create(() => new Button().Content("inside"));
        comboBox.SelectedIndex = 0;
        window.PerformLayout();

        var probe = new Point(comboBox.Bounds.X + 12, comboBox.Bounds.Y + comboBox.Bounds.Height / 2);
        var hit = comboBox.HitTest(probe);
        Assert.IsFalse(hit is Button, "a click on the presented item must not reach the view");
        Assert.IsTrue(hit == comboBox || (hit != null && IsInside(hit, comboBox)), "a click on the presented item must reach the ComboBox");
    }

    private static bool IsInside(Element element, Element ancestor)
    {
        for (var current = element.Parent; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    [TestMethod]
    public void ReplacingItemsSource_RebindsHeaderView()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var counter = new CountingTemplate();
        var (comboBox, window) = CreateInWindow();
        comboBox.SelectedItemTemplate = counter.Create();
        comboBox.SelectedIndex = 1;
        window.PerformLayout();
        Assert.AreEqual("Beta", counter.LastItem);

        comboBox.ItemsSource = ItemsView.Create(new[] { "One", "Two", "Three" });
        window.PerformLayout();

        Assert.AreEqual(1, counter.Builds, "a new source rebinds the view rather than rebuilding it");
        Assert.AreEqual("Two", counter.LastItem, "the same index in the new source is a different item");
    }

    [TestMethod]
    public void AUserTemplateWithoutTheContentPartStillOpens()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        var comboBox = CreateComboBox();
        comboBox.SelectedIndex = 0;
        comboBox.Template = new DelegateControlTemplate<ComboBox>(static (_, ctx) =>
        {
            var popup = new Popup { Content = new Border() };
            ctx.Register(PopupOwnerBase.PART_POPUP, popup);
            return new Grid { Width = 150, Height = 60 }.Children(popup);
        });

        window.Content = new StackPanel().Children(comboBox);
        window.PerformLayout();
        comboBox.IsDropDownOpen = true;
        window.PerformLayout();

        Assert.AreEqual(1, window.OpenPopupCount, "the popup part opens without a content part");
        Assert.AreEqual("Alpha", comboBox.SelectionBoxItem);
    }
}
