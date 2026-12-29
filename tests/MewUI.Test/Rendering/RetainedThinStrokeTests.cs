using System.Numerics;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Direct2D;
using Aprillz.MewUI.Rendering.Gdi;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Rendering;

/// <summary>
/// A backend draws a stroke at least one device pixel wide and rounds its width to whole pixels, so a thin
/// stroke inks past the width it was asked for. A frame that repaints only what changed has to reach that ink.
/// Not parallelizable: assigns the process-wide Application.DefaultGraphicsFactory.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class RetainedThinStrokeTests
{
    private const int WIDTH = 120;
    private const int HEIGHT = 90;
    private const int STEPS = 40;

    public enum Figure
    {
        Line,
        PenLine,
        Rectangle,
        RoundedRectangle,
        Ellipse,
        Path,
        InsetRectangle,
        InsetRoundedRectangle,
    }

    private sealed class Stroke : Control
    {
        private static readonly Color _ink = Color.FromRgb(200, 30, 30);

        internal Figure Figure { get; init; }

        internal double Thickness { get; init; }

        internal double Shift { get; set; }

        protected override Size MeasureContent(Size availableSize) => new(80, 60);

        protected override void OnRender(IGraphicsContext context)
        {
            var box = new Rect(Bounds.X + 10 + Shift, Bounds.Y + 10 + Shift, 30, 20);
            switch (Figure)
            {
                case Figure.Line:
                    context.DrawLine(box.TopLeft, box.BottomLeft, _ink, Thickness);
                    break;
                case Figure.PenLine:
                    context.DrawLine(box.TopLeft, box.BottomLeft, new Pen(new SolidColorBrush(_ink), Thickness));
                    break;
                case Figure.Rectangle:
                    context.DrawRectangle(box, _ink, Thickness);
                    break;
                case Figure.RoundedRectangle:
                    context.DrawRoundedRectangle(box, 4, 4, _ink, Thickness);
                    break;
                case Figure.Ellipse:
                    context.DrawEllipse(box, _ink, Thickness);
                    break;
                case Figure.Path:
                    var path = new PathGeometry();
                    path.MoveTo(box.X, box.Bottom);
                    path.LineTo(box.X + 15, box.Y);
                    path.LineTo(box.Right, box.Bottom);
                    context.DrawPath(path, _ink, Thickness);
                    break;
                case Figure.InsetRectangle:
                    context.DrawRectangle(box, _ink, Thickness, strokeInset: true);
                    break;
                case Figure.InsetRoundedRectangle:
                    context.DrawRoundedRectangle(box, 4, 4, _ink, Thickness, strokeInset: true);
                    break;
            }
        }
    }

    public static IEnumerable<object[]> Cases =>
        from figure in Enum.GetValues<Figure>()
        from thickness in new[] { 0.5, 1.6 }
        from direct2D in new[] { false, true }
        select new object[] { figure, thickness, direct2D };

    [TestMethod]
    [DynamicData(nameof(Cases))]
    public void MovedStroke_LeavesNothingBehind(Figure figure, double thickness, bool direct2D)
    {
        var stroke = new Stroke { Figure = figure, Thickness = thickness };
        AssertFramesMatch(stroke, direct2D, step =>
        {
            stroke.Shift = Fraction(step) * 20;
            stroke.InvalidateVisual();
        });
    }

    [TestMethod]
    [DynamicData(nameof(Cases))]
    public void RescaledStroke_LeavesNothingBehind(Figure figure, double thickness, bool direct2D)
    {
        var scaled = new TransformDecorator { Child = new Stroke { Figure = figure, Thickness = thickness } };
        AssertFramesMatch(scaled, direct2D, step => scaled.Transform = Matrix3x2.CreateScale(0.3f + ((float)Fraction(step) * 0.9f)));
    }

    // Steps through positions in no order, so consecutive frames overlap by any amount.
    private static double Fraction(int step) => step * 37 % 101 / 101.0;

    private static void AssertFramesMatch(UIElement content, bool direct2D, Action<int> change)
    {
        IGraphicsFactory factory = direct2D ? new Direct2DGraphicsFactory() : new GdiGraphicsFactory();
        using var ownedFactory = factory as IDisposable;
        using var scope = new DefaultGraphicsFactoryScope(factory);
        var window = HeadlessWindow.Create(WIDTH, HEIGHT);
        window.Padding = default;
        window.Content = content;
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(WIDTH, HEIGHT, 1));
        int partialFrames = 0;
        for (int step = 0; step < STEPS; step++)
        {
            change(step);
            window.PerformLayout();
            window.RenderFrameToSurface(surface);
            partialFrames += window.LastRetainedDirtyRect == null ? 0 : 1;
            using var reference = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(WIDTH, HEIGHT, 1));
            window.RenderReferenceFrameToSurface(reference);
            Assert.IsTrue(
                ((ICpuPixelSurface)surface).GetReadOnlyPixelSpan().SequenceEqual(((ICpuPixelSurface)reference).GetReadOnlyPixelSpan()),
                $"Step {step} differs from a frame drawn from scratch.");
        }

        Assert.IsGreaterThan(STEPS / 2, partialFrames, "Most frames have to repaint only a part.");
    }
}
