using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

[TestClass]
public sealed class DropDownTemplateTests
{
    private static DelegateControlTemplate<ComboBox> FixedSizeTemplate(Action<Popup>? built = null)
        => new((owner, ctx) =>
        {
            var popup = new Popup { Content = new Border() };
            ctx.Register(PopupOwnerBase.PART_POPUP, popup);
            built?.Invoke(popup);
            return new Grid { Width = 150, Height = 60 }.Children(popup);
        });

    [TestMethod]
    public void TemplatedComboBox_MeasuresThroughTemplateRoot()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        var comboBox = new ComboBox { Template = FixedSizeTemplate() };
        window.Content = new StackPanel().Children(comboBox);
        window.PerformLayout();

        Assert.AreEqual(150, comboBox.DesiredSize.Width, "measure follows the template root, not the built-in header");
        Assert.AreEqual(60, comboBox.DesiredSize.Height, "measure follows the template root, not the built-in header");
        Assert.IsNotNull(comboBox.TemplateVisualRoot);
        Assert.AreSame(comboBox, comboBox.TemplateVisualRoot!.Parent, "the template root's visual parent is the control");
    }

    [TestMethod]
    public void TemplatedComboBox_TogglesDropDownWithoutException()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        Popup? popup = null;
        var comboBox = new ComboBox { Template = FixedSizeTemplate(built => popup = built) };
        window.Content = new StackPanel().Children(comboBox);
        window.PerformLayout();

        Assert.IsNotNull(popup);
        comboBox.IsDropDownOpen = true;
        window.PerformLayout();
        Assert.IsTrue(comboBox.IsDropDownOpen, "popup logic still reflects the open state under a template");
        Assert.IsTrue(popup.IsOpen, "the template's popup follows the open state");

        comboBox.IsDropDownOpen = false;
        window.PerformLayout();
        Assert.IsFalse(popup.IsOpen, "the template's popup follows the closed state");
    }

    [TestMethod]
    public void ClearTemplate_RestoresTheDefaultTemplate()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        var comboBox = new ComboBox { Template = FixedSizeTemplate() };
        window.Content = new StackPanel().Children(comboBox);
        window.PerformLayout();

        Assert.AreEqual(150, comboBox.DesiredSize.Width);
        Assert.AreEqual(60, comboBox.DesiredSize.Height);

        comboBox.ClearLocalValue(Control.TemplateProperty);
        window.PerformLayout();

        Assert.AreNotEqual(150, comboBox.DesiredSize.Width, "clearing the template brings the default template back");
        Assert.AreNotEqual(60, comboBox.DesiredSize.Height, "clearing the template brings the default template back");
        Assert.IsTrue(comboBox.IsTemplateApplied);
    }

    private static T FindNamed<T>(Control owner, string name) where T : Element
        => owner.AppliedTemplateContext?.Find(name) as T ?? throw new AssertFailedException($"no {typeof(T).Name} named {name}");

    [TestMethod]
    public void Placeholder_ShowsWithoutSelectionAndHidesWhileFocused()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        // The focused state needs an active window.
        window.SetIsActive(true);
        var comboBox = new ComboBox { Placeholder = "Pick", ItemsSource = ItemsView.Create(new[] { "Alpha" }) };
        var other = new Button();
        window.Content = new StackPanel().Children(comboBox, other);
        window.PerformLayout();

        var placeholder = FindNamed<TextBlock>(comboBox, DropDownBase.NAME_PLACEHOLDER);
        Assert.IsTrue(placeholder.IsVisible, "the placeholder shows while nothing is selected");

        window.FocusManager.SetFocus(comboBox);
        comboBox.ResolveVisualStateInternal(snap: true);
        Assert.IsFalse(placeholder.IsVisible, "the placeholder gives way while the control has the keyboard");

        window.FocusManager.SetFocus(other);
        comboBox.ResolveVisualStateInternal(snap: true);
        Assert.IsTrue(placeholder.IsVisible, "the placeholder returns when the keyboard leaves");

        comboBox.SelectedIndex = 0;
        Assert.IsFalse(placeholder.IsVisible, "a selection replaces the placeholder");
    }

    [TestMethod]
    public void Chevron_PointsUpWhileOpen()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var window = HeadlessWindow.Create();
        var datePicker = new DatePicker();
        window.Content = new StackPanel().Children(datePicker);
        window.PerformLayout();

        var chevron = FindNamed<GlyphElement>(datePicker, DropDownBase.NAME_CHEVRON);
        Assert.AreEqual(GlyphKind.ChevronDown, chevron.Kind);

        datePicker.IsDropDownOpen = true;
        window.PerformLayout();
        datePicker.ResolveVisualStateInternal(snap: true);
        Assert.AreEqual(GlyphKind.ChevronUp, chevron.Kind, "the style turns the arrow up while the drop-down is open");

        datePicker.IsDropDownOpen = false;
        window.PerformLayout();
        datePicker.ResolveVisualStateInternal(snap: true);
        Assert.AreEqual(GlyphKind.ChevronDown, chevron.Kind);
    }

    [TestMethod]
    public void DatePicker_DisplayTextFollowsDateAndFormat()
    {
        var datePicker = new DatePicker { SelectedDate = new DateTime(2026, 12, 5) };
        Assert.AreEqual("2026-12-05", datePicker.DisplayText);

        datePicker.DateFormat = "yyyyMMdd";
        Assert.AreEqual("20261205", datePicker.DisplayText);

        datePicker.SelectedDate = null;
        Assert.AreEqual(string.Empty, datePicker.DisplayText);
    }
}
