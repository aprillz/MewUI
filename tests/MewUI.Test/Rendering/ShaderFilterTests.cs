using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Filters;
using Aprillz.MewUI.Rendering.Gdi;

namespace MewUI.Test.Rendering;

/// <summary>
/// A shader filter checks its parameters against its program, picks the module a backend accepts, and hands the
/// shader a constant block that places the element's box against the pixels it reads.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ShaderFilterTests
{
    private static readonly ShaderModuleDescriptor _glsl = new(ShaderModuleFormat.GlslSource, "main", new byte[] { 1 });
    private static readonly ShaderModuleDescriptor _metal = new(ShaderModuleFormat.MetalSource, "glass", new byte[] { 2 });

    [TestMethod]
    public void AFilter_RejectsAParameterCountOtherThanItsPrograms()
    {
        var program = new ShaderFilterProgram([_glsl], parameterCount: 2);

        Assert.ThrowsExactly<ArgumentException>(() => new ShaderFilter(program, [1f]));
        Assert.AreEqual(2, new ShaderFilter(program, [1f, 2f]).Parameters.Length);
    }

    [TestMethod]
    public void AProgram_RejectsNoModulesAndANegativeParameterCount()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new ShaderFilterProgram([], parameterCount: 0));
        Assert.ThrowsExactly<ArgumentException>(() => new ShaderFilterProgram([_glsl], parameterCount: -1));
    }

    [TestMethod]
    public void AProgram_GivesTheFirstModuleInTheBackendsOrder()
    {
        var program = new ShaderFilterProgram([_glsl, _metal], parameterCount: 0);

        Assert.AreEqual(_metal, program.FindModule([ShaderModuleFormat.MetalLibrary, ShaderModuleFormat.MetalSource]));
        Assert.AreEqual(_glsl, program.FindModule([ShaderModuleFormat.GlslSource, ShaderModuleFormat.MetalSource]));
        Assert.IsNull(program.FindModule([ShaderModuleFormat.HlslBytecode]));
    }

    [TestMethod]
    public void AProgram_RejectsAnInputCountOutsideOneToFour()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new ShaderFilterProgram([_glsl], parameterCount: 0, inputCount: 0));
        Assert.ThrowsExactly<ArgumentException>(() => new ShaderFilterProgram([_glsl], parameterCount: 0, inputCount: 5));
        Assert.AreEqual(4, new ShaderFilterProgram([_glsl], parameterCount: 0, inputCount: 4).InputCount);
    }

    [TestMethod]
    public void AFilter_RejectsAnInputCountOtherThanItsPrograms()
    {
        var two = new ShaderFilterProgram([_glsl], parameterCount: 0, inputCount: 2);
        var blur = new BlurFilter(4);

        Assert.ThrowsExactly<ArgumentException>(() => new ShaderFilter(two, [], blur));
        Assert.ThrowsExactly<ArgumentException>(() => new ShaderFilter(two, [], [blur, null, null]));
        var filter = new ShaderFilter(two, [], [blur, null]);
        Assert.AreSame(blur, filter.Input);
        CollectionAssert.AreEqual(new ImageFilter?[] { blur, null }, filter.Inputs.ToArray());
    }

    [TestMethod]
    public void TheConstantBlock_PlacesTheBoxAgainstThePixelsRead()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var filter = new ShaderFilter(new ShaderFilterProgram([_glsl], parameterCount: 5), [1f, 2f, 3f, 4f, 5f]);
        using var source = Source(out var factory, out var image);
        using var context = new DefaultFilterContext(source, image, new Rect(0, 0, 64, 32), factory, 2.0, 2.0)
        {
            // A box that reaches 10 pixels past the left of what was read.
            ShapeBounds = new Rect(-10, 4, 60, 20),
            ShapeCornerRadius = new CornerRadius(8, 6, 4, 2),
        };

        var block = new float[filter.ConstantCount];
        filter.WriteConstants(block, context, [context.Source], ShaderTextureCoordinates.BottomUp);

        Assert.HasCount(52, block, "eleven header vectors and two parameter vectors");
        CollectionAssert.AreEqual(new[] { 64f, 32f, 2f, 1f }, block[0..4]);
        CollectionAssert.AreEqual(new[] { -10f, 4f, 50f, 24f }, block[4..8]);
        CollectionAssert.AreEqual(new[] { 8f, 6f, 4f, 2f }, block[8..12]);
        CollectionAssert.AreEqual(new[] { 0f, 0f, 64f, 32f }, block[12..16]);
        CollectionAssert.AreEqual(new[] { 1f / 64f, -1f / 32f, 0f, 1f }, block[16..20]);
        CollectionAssert.AreEqual(new float[24], block[20..44], "the unused input slots");
        CollectionAssert.AreEqual(new[] { 1f, 2f, 3f, 4f, 5f, 0f, 0f, 0f }, block[44..52]);
        image.Dispose();
        factory.Dispose();
    }

    [TestMethod]
    public void TheConstantBlock_PlacesEachInputAgainstTheFirst()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var program = new ShaderFilterProgram([_glsl], parameterCount: 1, inputCount: 2);
        var filter = new ShaderFilter(program, [7f], [null, new OffsetFilter(3, -2)]);
        using var source = Source(out var factory, out var image);
        using var context = new DefaultFilterContext(source, image, new Rect(0, 0, 64, 32), factory);
        var offset = ((IGraphicsFactory)factory).CreateImageFilterExecutor().Execute(filter.Inputs[1]!, context);

        var block = new float[filter.ConstantCount];
        filter.WriteConstants(block, context, [context.Source, offset], ShaderTextureCoordinates.TopDown);

        Assert.AreEqual(2f, block[3], "the input count");
        CollectionAssert.AreEqual(new[] { 0f, 0f, 64f, 32f, 1f / 64f, 1f / 32f, 0f, 0f }, block[12..20]);
        CollectionAssert.AreEqual(new[] { 3f, -2f, 64f, 32f, 1f / 64f, 1f / 32f, 0f, 0f }, block[20..28]);
        Assert.AreEqual(7f, block[44], "the parameters start at byte 176 for any input count");
        offset.Dispose();
        image.Dispose();
        factory.Dispose();
    }

    [TestMethod]
    public void TheConstantBlock_WithoutABox_CoversTheWholeInput()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var filter = new ShaderFilter(new ShaderFilterProgram([_glsl], parameterCount: 0), []);
        using var source = Source(out var factory, out var image);
        using var context = new DefaultFilterContext(source, image, new Rect(0, 0, 64, 32), factory);

        var block = new float[filter.ConstantCount];
        filter.WriteConstants(block, context, [context.Source], ShaderTextureCoordinates.None);

        CollectionAssert.AreEqual(new[] { 0f, 0f, 64f, 32f }, block[4..8]);
        CollectionAssert.AreEqual(new[] { 0f, 0f, 0f, 0f }, block[8..12]);
        CollectionAssert.AreEqual(new[] { 0f, 0f, 0f, 0f }, block[16..20], "no texture coordinate transform");
        image.Dispose();
        factory.Dispose();
    }

    [TestMethod]
    public void TheCpuExecutor_CannotRunAShaderFilter()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var filter = new ShaderFilter(new ShaderFilterProgram([_glsl], parameterCount: 0), []);
        using var source = Source(out var factory, out var image);
        using var context = new DefaultFilterContext(source, image, new Rect(0, 0, 64, 32), factory);

        // A backdrop catches this and draws its fallback brush.
        Assert.ThrowsExactly<NotSupportedException>(() => ((IGraphicsFactory)factory).CreateImageFilterExecutor().Execute(filter, context));
        image.Dispose();
        factory.Dispose();
    }

    private static IRenderSurface Source(out GdiGraphicsFactory factory, out IImage image)
    {
        factory = new GdiGraphicsFactory();
        var surface = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(64, 32, dpiScale: 1.0, debugName: "Source"));
        image = factory.CreateImageView(surface);
        return surface;
    }
}
