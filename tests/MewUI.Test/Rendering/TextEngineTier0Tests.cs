using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;
using Aprillz.MewUI.Text;
using System.Diagnostics;

namespace MewUI.Test.Rendering;

[TestClass]
[DoNotParallelize]
public sealed class TextEngineTier0Tests
{
    [TestMethod]
    public void CalendarStyleContent_UsesUnifiedFastPathAndContentCache()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        var firstPass = new ITextLayout[31];
        for (int day = 1; day <= 31; day++)
        {
            string text = day.ToString();
            var request = CreateRequest(text, TextWrapping.NoWrap, double.PositiveInfinity);
            var layout = factory.TextEngine.GetOrCreateLayout(request, TextLayoutCachePolicy.Content);
            firstPass[day - 1] = layout;
            Assert.IsTrue(((ManagedTextLayout)layout).IsFastPath);
        }

        for (int day = 1; day <= 31; day++)
        {
            string text = day.ToString();
            var request = CreateRequest(text, TextWrapping.NoWrap, double.PositiveInfinity);
            var layout = factory.TextEngine.GetOrCreateLayout(request, TextLayoutCachePolicy.Content);
            Assert.AreSame(firstPass[day - 1], layout);
        }

        Assert.AreEqual(31, factory.TextEngine.ManagedCache.Count);
    }

    [TestMethod]
    public void Labels_UseTheContentCacheWithoutBuildingRequestsOnHits()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        var engine = (ManagedTextEngine)factory.TextEngine;
        var request = CreateRequest("Status", TextWrapping.NoWrap, double.PositiveInfinity);
        var style = request.DefaultStyle;
        var paragraph = request.Paragraph;
        var expected = engine.GetOrCreateLayout(request, TextLayoutCachePolicy.Content);
        Assert.AreSame(expected, engine.GetOrCreateLabel("Status", request.Dpi, style, paragraph));
        Assert.AreNotSame(expected, engine.GetOrCreateLabel("Status", request.Dpi, style,
            paragraph with { LetterSpacing = 1 }));
        Assert.AreNotSame(expected, engine.GetOrCreateLabel("Status", 192, style, paragraph));
        Assert.AreNotSame(expected, engine.GetOrCreateLabel("Status", request.Dpi,
            style with { FontSize = style.FontSize + 1 }, paragraph));

        string[] labels = ["One", "Two", "Three", "Four", "Five", "Six", "Seven"];
        foreach (string label in labels)
        {
            engine.GetOrCreateLabel(label, request.Dpi, style, paragraph);
        }

        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 256; index++)
        {
            engine.GetOrCreateLabel(labels[index % labels.Length], request.Dpi, style, paragraph);
        }
        Assert.AreEqual(0L, GC.GetAllocatedBytesForCurrentThread() - start);

        engine.ManagedCache.Trim();
        Assert.AreNotSame(expected, engine.GetOrCreateLabel("Status", request.Dpi, style, paragraph));
    }

    [TestMethod]
    public void FullPath_WrapsAndPreservesTextElementCaretBoundaries()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
            return;
        }

        const string text = "A😀e\u0301한 A😀e\u0301한";
        using var factory = new GdiGraphicsFactory();
        var layout = factory.TextEngine.CreateLayout(CreateRequest(text, TextWrapping.Wrap, 55));

        Assert.IsFalse(((ManagedTextLayout)layout).IsFastPath);
        Assert.IsGreaterThanOrEqualTo(2, layout.Lines.Count);

        var hit = new CharacterHit(0, 0);
        var boundaries = new List<int> { 0 };
        while (hit.InsertionIndex < text.Length)
        {
            hit = layout.GetNextLogicalCaret(hit, LogicalDirection.Forward, CaretMode.TextElement);
            boundaries.Add(hit.InsertionIndex);
        }

        CollectionAssert.Contains(boundaries, 3);
        CollectionAssert.Contains(boundaries, 5);
        CollectionAssert.DoesNotContain(boundaries, 2, "Caret split the UTF-16 surrogate pair.");
        CollectionAssert.DoesNotContain(boundaries, 4, "Caret split the combining sequence.");

        foreach (int boundary in boundaries)
        {
            var caret = layout.GetCaretBounds(new CharacterHit(boundary, 0));
            var roundTrip = layout.HitTestPoint(new Point(caret.X, caret.Y + caret.Height * 0.5));
            Assert.AreEqual(boundary, roundTrip.InsertionIndex);
        }
    }

    [TestMethod]
    public void Draw_UsesFrameTextSurfaceWithoutChangingLegacyCalls()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
            return;
        }

        const int width = 200;
        const int height = 48;
        using var factory = new GdiGraphicsFactory();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(width, height, 1));
        using var context = factory.CreateContext(surface);
        var layout = factory.TextEngine.CreateLayout(CreateRequest("Calendar 31", TextWrapping.NoWrap, 180));

        context.BeginFrame(surface);
        context.Clear(Color.Transparent);
        var textSurface = (ManagedTextRenderContext)context.Text;
        textSurface.Draw(layout, new Point(4, 4), new TextDrawOptions(Color.White));
        int realizationCount = textSurface.CachedLayoutCount;
        TextPaintSpan[] paint =
        [
            new(new TextRange(0, 8), Foreground: Color.Red),
            new(new TextRange(9, 2), Foreground: Color.Blue)
        ];
        textSurface.Draw(layout, new Point(4, 24), new TextDrawOptions(Color.White, paint));
        context.EndFrame();

        Assert.IsGreaterThanOrEqualTo(1, realizationCount);
        Assert.AreEqual(realizationCount, textSurface.CachedLayoutCount,
            "Changing paint spans/origin must not split or recreate geometry realization.");

        var pixels = ((ICpuPixelSurface)surface).GetReadOnlyPixelSpan();
        int covered = 0;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] > 16)
            {
                covered++;
            }
        }
        Assert.IsGreaterThanOrEqualTo(5, covered);
    }

    [TestMethod]
    public void GeometryRuns_CannotSplitUnicodeTextElements()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        var request = CreateRequest("A😀e\u0301", TextWrapping.NoWrap, double.PositiveInfinity) with
        {
            Runs = [new GeometryStyleRun(2, 1, new TextRunStyle("Segoe UI", 18))]
        };

        Assert.ThrowsExactly<ArgumentException>(() => factory.TextEngine.CreateLayout(request));
    }

    [TestMethod]
    public void PaintDecoration_DrawsWithoutCreatingGeometryRuns()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(160, 48, 1));
        using var context = factory.CreateContext(surface);
        var layout = factory.TextEngine.CreateLayout(CreateRequest("composition", TextWrapping.NoWrap, 150));
        TextPaintSpan[] paint =
        [
            new(new TextRange(0, "composition".Length),
                Foreground: Color.White,
                Decoration: TextDecoration.Underline | TextDecoration.Strikethrough)
        ];

        context.BeginFrame(surface);
        context.Clear(Color.Transparent);
        var renderContext = (ManagedTextRenderContext)context.Text;
        renderContext.Draw(layout, new Point(4, 4), new TextDrawOptions(Color.White, paint));
        int realizationCount = renderContext.CachedLayoutCount;
        renderContext.Draw(layout, new Point(4, 24), new TextDrawOptions(Color.White));
        context.EndFrame();

        Assert.AreEqual(realizationCount, renderContext.CachedLayoutCount,
            "Paint decorations must not create geometry realizations.");
        var pixels = ((ICpuPixelSurface)surface).GetReadOnlyPixelSpan();
        int covered = 0;
        for (int index = 3; index < pixels.Length; index += 4)
        {
            if (pixels[index] > 16) covered++;
        }
        Assert.IsGreaterThan(20, covered);
    }

    [TestMethod]
    [Timeout(30_000, CooperativeCancellation = true)]
    public void TenMegabyteSingleLine_OwnerFastPathDoesNotBuildContentKeyOrClustersToDraw()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
            return;
        }

        string text = new('a', 10_000_000);
        using var factory = new GdiGraphicsFactory();
        var owner = new object();
        var request = CreateRequest(text, TextWrapping.NoWrap, double.PositiveInfinity) with
        {
            Revision = 1
        };
        var stopwatch = Stopwatch.StartNew();
        var layout = (ManagedTextLayout)factory.TextEngine.GetOrCreateLayout(
            request,
            TextLayoutCachePolicy.Owner,
            owner);
        long layoutMilliseconds = stopwatch.ElapsedMilliseconds;

        Assert.IsTrue(layout.IsFastPath);
        Assert.IsFalse(layout.Snapshot.HasMaterializedContentKey,
            "Owner caching hashed/copied the entire 10MB line into a content key.");
        Assert.IsFalse(layout.HasMaterializedColumns,
            "Fast-path layout eagerly built columns for the whole 10MB line.");

        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(320, 48, 1));
        using var context = factory.CreateContext(surface);
        stopwatch.Restart();
        context.BeginFrame(surface);
        context.Clear(Color.Transparent);
        context.IntersectClip(new Rect(0, 0, 320, 48));
        context.Text.Draw(layout, new Point(0, 0), new TextDrawOptions(Color.White, Owner: owner));
        context.EndFrame();
        long drawMilliseconds = stopwatch.ElapsedMilliseconds;
        Console.WriteLine($"10MB engine layout={layoutMilliseconds}ms draw={drawMilliseconds}ms");
        Assert.IsLessThan(750L, layoutMilliseconds,
            $"10MB Fast Path layout regressed to {layoutMilliseconds}ms.");
        Assert.IsLessThan(250L, drawMilliseconds,
            $"A clipped 10MB Fast Path draw regressed to {drawMilliseconds}ms.");

        Assert.IsFalse(layout.HasMaterializedColumns,
            "Drawing an undecorated fast-path line built columns for the whole line.");

        Rect endCaret = layout.GetCaretBounds(new CharacterHit(text.Length, 0));
        Assert.AreEqual(layout.MeasuredSize.Width, endCaret.X, 0.01);
        Assert.AreEqual(text.Length, layout.HitTestPoint(
            new Point(endCaret.X, endCaret.Y + endCaret.Height * 0.5)).InsertionIndex);
        int nearStart = layout.HitTestPoint(new Point(12, endCaret.Height * 0.5)).InsertionIndex;
        Assert.IsGreaterThan(0, nearStart);
        Assert.IsLessThan(text.Length, nearStart);
        Assert.IsFalse(layout.HasMaterializedColumns,
            "Fast-path end caret and hit-test built columns for the whole line.");
    }

    [TestMethod]
    public void RealizationCache_ReusesShortTextAcrossLayoutsWithoutSharingDifferentText()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(320, 48, 1));
        using var context = factory.CreateContext(surface);
        var text = (ManagedTextRenderContext)context.Text;
        context.BeginFrame(surface);
        var first = factory.TextEngine.CreateLayout(CreateRequest("Item 100", TextWrapping.NoWrap, 300));
        var again = factory.TextEngine.CreateLayout(CreateRequest(new string("Item 100".AsSpan()), TextWrapping.NoWrap, 300));
        var next = factory.TextEngine.CreateLayout(CreateRequest("Item 101", TextWrapping.NoWrap, 300));
        Assert.AreNotSame(first, again);
        text.Draw(first, Point.Zero, new TextDrawOptions(Color.White));
        var run = text.CachedRuns.Single();
        text.Draw(again, Point.Zero, new TextDrawOptions(Color.Black));
        Assert.AreSame(run, text.CachedRuns.Single());
        text.Draw(next, Point.Zero, new TextDrawOptions(Color.Black));
        Assert.AreEqual(2, text.CachedLayoutCount);
        context.EndFrame();
    }

    [TestMethod]
    public void RealizationCache_BoundsDistinctLayouts()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(320, 48, 1));
        using var context = factory.CreateContext(surface);
        var renderContext = (ManagedTextRenderContext)context.Text;
        context.BeginFrame(surface);
        for (int index = 0; index < 192; index++)
        {
            string text = $"cache entry {index}";
            var layout = factory.TextEngine.CreateLayout(CreateRequest(text, TextWrapping.NoWrap, 300));
            renderContext.Draw(layout, Point.Zero, new TextDrawOptions(Color.White));
        }
        context.EndFrame();

        Assert.AreEqual(128, renderContext.CachedLayoutCount,
            "Text run realizations grew beyond the bounded cache capacity.");
    }

    [TestMethod]
    public void RealizationCache_HoldsEveryRunAFrameDraws()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
            return;
        }

        // A frame that draws more runs than the cache holds would realize all of them again every frame.
        const int RUNS_A_FRAME = 300;
        using var factory = new GdiGraphicsFactory();
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.CachedImage(320, 48, 1));
        using var context = factory.CreateContext(surface);
        var renderContext = (ManagedTextRenderContext)context.Text;
        var layouts = new ITextLayout[RUNS_A_FRAME];
        for (int index = 0; index < RUNS_A_FRAME; index++)
        {
            layouts[index] = factory.TextEngine.CreateLayout(CreateRequest($"frame entry {index}", TextWrapping.NoWrap, 300));
        }

        for (int frame = 0; frame < 3; frame++)
        {
            context.BeginFrame(surface);
            for (int index = 0; index < RUNS_A_FRAME; index++)
            {
                renderContext.Draw(layouts[index], Point.Zero, new TextDrawOptions(Color.White));
            }

            context.EndFrame();
        }

        Assert.AreEqual(RUNS_A_FRAME, renderContext.CachedLayoutCount,
            "The runs one frame draws did not all stay realized for the next frame.");

        // A couple of frames that draw little keep the room: the frame after them may draw everything again.
        for (int frame = 0; frame < 2; frame++)
        {
            context.BeginFrame(surface);
            renderContext.Draw(layouts[0], Point.Zero, new TextDrawOptions(Color.White));
            context.EndFrame();
        }

        Assert.AreEqual(RUNS_A_FRAME, renderContext.CachedLayoutCount,
            "Two quiet frames threw away the runs of the busy frames before them.");

        // A long run of them gives the room back.
        for (int frame = 0; frame < 200; frame++)
        {
            context.BeginFrame(surface);
            renderContext.Draw(layouts[0], Point.Zero, new TextDrawOptions(Color.White));
            context.EndFrame();
        }

        Assert.IsLessThanOrEqualTo(128, renderContext.CachedLayoutCount,
            "The cache kept the room of a busy frame after the frames went quiet.");
    }

    [TestMethod]
    public void OwnerCache_RebuildsWhenOnlyTheTextChanges()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
            return;
        }

        using var factory = new GdiGraphicsFactory();
        var owner = new object();
        var first = factory.TextEngine.GetOrCreateLayout(
            CreateRequest("first", TextWrapping.NoWrap, double.PositiveInfinity),
            TextLayoutCachePolicy.Owner,
            owner);
        var sameText = factory.TextEngine.GetOrCreateLayout(
            CreateRequest(new string("first".AsSpan()), TextWrapping.NoWrap, double.PositiveInfinity),
            TextLayoutCachePolicy.Owner,
            owner);
        var changed = factory.TextEngine.GetOrCreateLayout(
            CreateRequest("second", TextWrapping.NoWrap, double.PositiveInfinity),
            TextLayoutCachePolicy.Owner,
            owner);

        Assert.AreSame(first, sameText, "Owner cache rebuilt a layout whose inputs were unchanged.");
        Assert.AreNotSame(first, changed, "Owner cache kept a layout whose text changed.");
        Assert.AreEqual("second", ((ManagedTextLayout)changed).Snapshot.Text);
    }

    private static TextLayoutRequest CreateRequest(string text, TextWrapping wrapping, double maxWidth)
        => new()
        {
            Text = text.AsMemory(),
            Dpi = 96,
            DefaultStyle = new TextRunStyle("Segoe UI", 16),
            Paragraph = new TextParagraphStyle
            {
                MaxWidth = maxWidth,
                Wrapping = wrapping
            }
        };
}
