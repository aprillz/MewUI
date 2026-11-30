using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>The placeholder stays until text is typed, and the placeholder and the caret take their own colors.</summary>
[TestClass]
[DoNotParallelize]
public sealed class TextBoxColorTests
{
    private const int WIDTH = 200;
    private const int HEIGHT = 80;

    private static int CountPixels(TextBase textBox, bool focus, Func<byte, byte, byte, bool> matches)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
        }

        using var factory = new GdiGraphicsFactory();
        using var factoryScope = new DefaultGraphicsFactoryScope(factory);
        using var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        window.Content = textBox;
        window.PerformLayout();
        window.SetIsActive(true);
        if (focus)
        {
            Assert.IsTrue(textBox.Focus());
        }

        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(WIDTH, HEIGHT, 1));
        window.PerformLayout();
        window.RenderFrameToSurface(surface);
        var pixels = ((ICpuPixelSurface)surface).GetReadOnlyPixelSpan();
        int count = 0;
        for (int index = 0; index + 3 < pixels.Length; index += 4)
        {
            if (matches(pixels[index + 2], pixels[index + 1], pixels[index]))
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsGreen(byte red, byte green, byte blue) => green > red + 60 && green > blue + 60;

    private static bool IsMagenta(byte red, byte green, byte blue) => red > 200 && blue > 200 && green < 60;

    [TestMethod]
    public void Placeholder_StaysWhileFocused_InItsColor()
    {
        foreach (var create in new Func<TextBase>[] { static () => new TextBox(), static () => new MultiLineTextBox() })
        {
            var textBox = create();
            textBox.Placeholder = "WWWWWWWW";
            textBox.PlaceholderForeground = Color.FromRgb(0, 160, 0);
            Assert.IsGreaterThan(20, CountPixels(textBox, focus: true, IsGreen), textBox.GetType().Name);
        }
    }

    [TestMethod]
    public void Caret_DrawsInItsColor_OverThePlaceholder()
    {
        foreach (var create in new Func<TextBase>[] { static () => new TextBox(), static () => new MultiLineTextBox() })
        {
            var textBox = create();
            textBox.Placeholder = "hint";
            textBox.CaretBrush = Color.FromRgb(255, 0, 255);
            Assert.IsGreaterThan(5, CountPixels(textBox, focus: true, IsMagenta), textBox.GetType().Name);
        }
    }
}
