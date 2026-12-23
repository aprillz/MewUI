using System.Reflection;
using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Direct2D;
using Aprillz.MewUI.Text;

namespace MewUI.Test.Rendering;

/// <summary>State Direct2D keeps on what the passes of a thread share, and what a lost device has to let go.</summary>
[TestClass]
[DoNotParallelize]
public sealed class Direct2DNestedFrameTests
{
    private const int EXTENT = 96;

    private static int _releases;

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ANestedPass_LeavesTheTextOfTheOuterOneAsItWas(bool snapped)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Direct2D is only on Windows.");
        }

        byte[] alone = Draw(nested: false, snapped);
        byte[] afterNested = Draw(nested: true, snapped);

        if (snapped)
        {
            Assert.IsTrue(HasColouredPixel(alone), "the text has to be ClearType for the comparison to mean anything");
        }

        CollectionAssert.AreEqual(alone, afterNested);
    }

    [TestMethod]
    [DataRow("InvalidateAllFactoryRenderTargetsForDeviceLost")]
    [DataRow("Dispose")]
    public void DroppingTheWindowTargets_ReleasesTheirSwapChains(string method)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Direct2D is only on Windows.");
        }

        using var factory = new Direct2DGraphicsFactory();
        nint swapChain = CreateCountingComObject();
        const BindingFlags HIDDEN = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var targets = typeof(Direct2DGraphicsFactory).GetField("_windowTargets", HIDDEN)!.GetValue(factory)!;
        var targetType = targets.GetType().GetGenericArguments()[1];
        var constructor = targetType.GetConstructors().Single();
        var arguments = constructor.GetParameters().Select(parameter =>
            parameter.Name == "swapChain" ? swapChain : Activator.CreateInstance(parameter.ParameterType)).ToArray();
        targets.GetType().GetMethod("Add")!.Invoke(targets, [(nint)1, constructor.Invoke(arguments)]);

        _releases = 0;
        typeof(Direct2DGraphicsFactory).GetMethod(method, HIDDEN, [])!.Invoke(factory, null);

        Assert.AreEqual(1, _releases);
    }

    private static byte[] Draw(bool nested, bool snapped)
    {
        using var factory = new Direct2DGraphicsFactory();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(EXTENT, EXTENT, 1.0, hasAlpha: false));
        using var inner = factory.CreateSurface(RenderSurfaceDescriptor.Offscreen(16, 16, 1.0, hasAlpha: true));
        var layout = ((IGraphicsFactory)factory).TextEngine.CreateLayout(new TextLayoutRequest
        {
            Text = "willow".AsMemory(),
            Dpi = 96,
            DefaultStyle = new TextRunStyle("Segoe UI", 20),
            Paragraph = new TextParagraphStyle { MaxWidth = 1000 },
        });
        using (var context = factory.CreateContext(surface))
        {
            context.BeginFrame(surface);
            context.Clear(Color.White);
            context.TextPixelSnap = snapped;
            if (nested)
            {
                using var innerContext = factory.CreateContext(inner);
                innerContext.BeginFrame(inner);
                innerContext.Clear(Color.Transparent);
                innerContext.EndFrame();
            }

            context.Text.Draw(layout, new Point(4, 30), new TextDrawOptions(Color.Black));
            context.EndFrame();
        }

        var pixels = new byte[EXTENT * EXTENT * 4];
        Assert.IsTrue(((IRenderDevice)factory).TryReadPixels(surface, pixels, EXTENT * 4));
        return pixels;
    }

    private static bool HasColouredPixel(byte[] pixels)
    {
        for (int offset = 0; offset < pixels.Length; offset += 4)
        {
            if (pixels[offset] != pixels[offset + 1] || pixels[offset + 1] != pixels[offset + 2])
            {
                return true;
            }
        }

        return false;
    }

    private delegate uint ReleaseCall(nint self);

    private static readonly ReleaseCall _release = _ =>
    {
        _releases++;
        return 0;
    };

    /// <summary>A COM object that only counts releases; it outlives the test, being a few bytes.</summary>
    private static nint CreateCountingComObject()
    {
        nint block = Marshal.AllocHGlobal(4 * IntPtr.Size);
        Marshal.WriteIntPtr(block, 0, block + IntPtr.Size);
        Marshal.WriteIntPtr(block, 3 * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(_release));
        return block;
    }
}
