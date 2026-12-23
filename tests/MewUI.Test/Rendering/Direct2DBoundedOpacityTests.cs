using System.Numerics;
using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Direct2D;

namespace MewUI.Test.Rendering;

/// <summary>Direct2D blends a faded group over its reach only, which must show nothing the whole surface would not.</summary>
[TestClass]
public sealed class Direct2DBoundedOpacityTests
{
    private const int EXTENT = 120;

    [TestMethod]
    [DataRow(1.0, 0.0)]
    [DataRow(1.25, 0.0)]
    [DataRow(1.5, 0.4)]
    public void AReach_DrawsWhatTheWholeSurfaceDoes(double dpiScale, double angle)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Direct2D is only on Windows.");
        }

        var transform = Matrix3x2.CreateRotation((float)angle) * Matrix3x2.CreateTranslation(30.3f, 20.7f);
        var reach = new Rect(5, 15, 70, 65);

        byte[] bounded = Draw(dpiScale, transform, reach);
        byte[] whole = Draw(dpiScale, transform, default);

        Assert.IsTrue(whole.Distinct().Count() > 2, "the group has to show for the comparison to mean anything");
        CollectionAssert.AreEqual(whole, bounded);
    }

    private static byte[] Draw(double dpiScale, Matrix3x2 transform, Rect reach)
    {
        using var factory = new Direct2DGraphicsFactory();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(EXTENT, EXTENT, dpiScale, hasAlpha: true));
        using (var context = factory.CreateContext(surface))
        {
            context.BeginFrame(surface);
            context.Clear(Color.White);
            context.Save();
            context.SetTransform(transform);
            var group = OpacityGroup.Begin(context, factory, 0.5, reach);
            group.Target.FillRectangle(new Rect(0, 0, 24, 24), Color.Black);
            group.Target.Save();
            group.Target.SetClipRoundedRect(new Rect(8, 8, 24, 24), 6, 6);
            group.Target.FillRectangle(new Rect(8, 8, 24, 24), Color.FromRgb(255, 0, 0));
            group.Target.Restore();
            group.End();

            // What follows the group is drawn under the transform it was opened with.
            context.FillRectangle(new Rect(0, 30, 6, 6), Color.FromRgb(0, 0, 255));
            context.Restore();
            context.EndFrame();
        }

        var pixels = new byte[EXTENT * EXTENT * 4];
        Assert.IsTrue(((IRenderDevice)factory).TryReadPixels(surface, pixels, EXTENT * 4));
        return pixels;
    }
}
