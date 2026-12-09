using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>The color editor reports its color whether the color is set or edited with the pointer.</summary>
[TestClass]
[DoNotParallelize]
public sealed class ColorEditorTests
{
    private static (Window Window, ColorEditor Editor) Create()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var editor = new ColorEditor { Kind = ColorPickerKind.Wheel };
        var window = HeadlessWindow.Create(320, 320);
        window.Content = editor;
        window.PerformLayout();
        return (window, editor);
    }

    [TestMethod]
    public void SettingTheColor_RaisesColorChangedOnce()
    {
        var (_, editor) = Create();
        var reported = new List<Color>();
        editor.ColorChanged += reported.Add;

        editor.Color = Color.FromRgb(0, 128, 255);

        Assert.HasCount(1, reported);
        Assert.AreEqual(Color.FromRgb(0, 128, 255), reported[0]);
    }

    [TestMethod]
    public void APressInsideTheWheel_EditsTheColor()
    {
        var (window, editor) = Create();
        var before = editor.Color;
        var reported = new List<Color>();
        editor.ColorChanged += reported.Add;

        UIElement? wheel = null;
        VisualTree.Visit(editor, element => wheel = element as ColorWheel ?? wheel);
        Assert.IsNotNull(wheel);

        // The wheel takes its geometry from its last drawing.
        editor.Render(new DrawingSink());
        var center = wheel.CenterOf();
        window.SendMouseDown(center);
        window.SendMouseUp(center);

        Assert.AreNotEqual(before, editor.Color);
        Assert.IsGreaterThan(0, reported.Count);
        Assert.AreEqual(editor.Color, reported[^1]);
    }

    [TestMethod]
    public void ThePicker_TakesAnEditFromItsEditor()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var picker = new ColorPicker { Kind = ColorPickerKind.Wheel };
        var window = HeadlessWindow.Create(400, 500);
        window.Content = picker;
        window.PerformLayout();
        picker.IsDropDownOpen = true;
        window.PerformLayout();

        Popup? popup = null;
        VisualTree.Visit(picker, element => popup = element as Popup ?? popup);
        Assert.IsNotNull(popup);
        ColorEditor? editor = null;
        VisualTree.Visit(popup.Content!, element => editor = element as ColorEditor ?? editor);
        Assert.IsNotNull(editor);

        editor.Color = Color.FromRgb(10, 20, 30);

        Assert.AreEqual(Color.FromRgb(10, 20, 30), picker.SelectedColor);
    }

    private static (Window Window, ColorPicker Picker, ColorEditor Editor) OpenPicker(ColorPickerKind kind)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var picker = new ColorPicker { Kind = kind };
        var window = HeadlessWindow.Create(400, 500);
        window.Content = picker;
        window.PerformLayout();
        picker.IsDropDownOpen = true;
        window.PerformLayout();

        ColorEditor? editor = null;
        VisualTree.Visit(picker, element =>
        {
            if (element is Popup popup)
            {
                VisualTree.Visit(popup.Content!, inner => editor = inner as ColorEditor ?? editor);
            }
        });
        Assert.IsNotNull(editor);
        return (window, picker, editor);
    }

    [TestMethod]
    public void AnInputEditInThePickersEditor_ReachesTheApplicationSource()
    {
        var source = new ObservableValue<Color>(Color.FromRgb(255, 0, 0));
        var (window, picker, editor) = OpenPicker(ColorPickerKind.Panel);
        picker.SetBinding(ColorPicker.SelectedColorProperty, source);
        window.PerformLayout();

        ChannelInputs(editor)[0].Value = 10;

        Assert.AreEqual(Color.FromRgb(10, 0, 0), picker.SelectedColor);
        Assert.AreEqual(Color.FromRgb(10, 0, 0), source.Value);
    }

    [TestMethod]
    public void ThePickersKind_HidesTheEditorSectionItLeavesOut()
    {
        var (window, picker, editor) = OpenPicker(ColorPickerKind.Both);
        ColorWheel? wheel = null;
        VisualTree.Visit(editor, element => wheel = element as ColorWheel ?? wheel);
        Assert.IsNotNull(wheel);
        var wheelSection = (UIElement)wheel.Parent!;
        var inputSection = (UIElement)ChannelInputs(editor)[0].Parent!;
        Assert.IsTrue(wheelSection.IsVisible);
        Assert.IsTrue(inputSection.IsVisible);

        picker.Kind = ColorPickerKind.Panel;
        window.PerformLayout();
        Assert.IsFalse(wheelSection.IsVisible);
        Assert.IsTrue(inputSection.IsVisible);

        picker.Kind = ColorPickerKind.Wheel;
        window.PerformLayout();
        Assert.IsTrue(wheelSection.IsVisible);
        Assert.IsFalse(inputSection.IsVisible);
    }

    private sealed class DrawingSink : NoOpGraphicsContext
    {
    }

    private static List<NumericUpDown> ChannelInputs(ColorEditor editor)
    {
        var inputs = new List<NumericUpDown>();
        VisualTree.Visit(editor, element =>
        {
            if (element is NumericUpDown input)
            {
                inputs.Add(input);
            }
        });
        return inputs;
    }

    [TestMethod]
    public void AWiderChannelInput_WidensEveryChannelColumn()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        // A popup sizes the editor to its content, so the editor is kept from stretching here too.
        var editor = new ColorEditor { Kind = ColorPickerKind.Panel, HorizontalAlignment = HorizontalAlignment.Left };
        var window = HeadlessWindow.Create(480, 320);
        window.Content = editor;
        window.PerformLayout();

        var inputs = ChannelInputs(editor);
        Assert.HasCount(7, inputs);
        foreach (var input in inputs)
        {
            Assert.AreEqual(60, input.Bounds.Width, 0.5, "The default look keeps the channel width.");
        }

        inputs[0].MinWidth = 96;
        window.PerformLayout();

        foreach (var input in inputs)
        {
            Assert.AreEqual(96, input.Bounds.Width, 0.5);
        }
    }
}
