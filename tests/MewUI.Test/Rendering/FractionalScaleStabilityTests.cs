using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Gdi;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Rendering;

/// <summary>
/// At a scale whose pixel is no exact DIP value, a scroll leaves the last bits of every place it carries
/// different, which is neither a move inside the parent nor a new size of a cached bitmap.
/// Not parallelizable: assigns the process-wide Application.DefaultGraphicsFactory.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class FractionalScaleStabilityTests
{
    private const int WIDTH = 240;
    private const int HEIGHT = 180;
    private const int CARD_COUNT = 40;

    private sealed class Card : ContentControl
    {
        internal int RenderCount { get; private set; }

        protected override void OnRender(IGraphicsContext context)
        {
            RenderCount++;
            context.FillRectangle(Bounds, Color.FromArgb(255, 220, 230, 245));
        }
    }

    [TestMethod]
    [DataRow(120u)]
    [DataRow(144u)]
    [DataRow(168u)]
    public void AScroll_QueuesNoCarriedVisualAsMoved(uint dpi)
    {
        using var session = new ScrollSession(dpi, cached: false);
        int moved = 0;
        for (int step = 1; step <= 60; step++)
        {
            session.Scroll.SetScrollOffsets(0, step * 7.3);
            session.Window.PerformLayout();
            moved += session.Cards.Count(card => session.Window.RenderDirtyQueue.Queued.ContainsKey(card));
            session.Window.RenderFrameToSurface(session.Surface);
        }

        Assert.AreEqual(0, moved, $"{moved} cards that kept their places in the list were queued as moved");
    }

    [TestMethod]
    [DataRow(120u)]
    [DataRow(144u)]
    [DataRow(168u)]
    public void AScroll_KeepsTheBitmapsOfCachedVisuals(uint dpi)
    {
        using var session = new ScrollSession(dpi, cached: true);
        int[] drawn = new int[CARD_COUNT];
        int redrawn = 0;
        for (int step = 1; step <= 60; step++)
        {
            // Back and forth within a stretch that keeps the cards below in view the whole time.
            session.Scroll.SetScrollOffsets(0, (step % 13) * 2.4);
            session.Window.PerformLayout();
            session.Window.RenderFrameToSurface(session.Surface);
            for (int index = 1; index < 4; index++)
            {
                if (step > 13 && session.Cards[index].RenderCount != drawn[index])
                {
                    redrawn++;
                }

                drawn[index] = session.Cards[index].RenderCount;
            }
        }

        Assert.AreEqual(0, redrawn, $"cached cards whose content held still were drawn again {redrawn} times");
    }

    private sealed class ScrollSession : IDisposable
    {
        private readonly GdiGraphicsFactory _factory;
        private readonly DefaultGraphicsFactoryScope _factoryScope;

        internal ScrollSession(uint dpi, bool cached)
        {
            if (!OperatingSystem.IsWindows())
            {
                Assert.Inconclusive("GDI backend is Windows-only.");
            }

            _factory = new GdiGraphicsFactory();
            _factoryScope = new DefaultGraphicsFactoryScope(_factory);
            var content = new StackPanel { Orientation = Orientation.Vertical };
            for (int index = 0; index < CARD_COUNT; index++)
            {
                Cards[index] = new Card { Height = 41, CacheMode = cached ? new BitmapCache() : null };
                content.Children(Cards[index]);
            }

            Scroll = new ScrollViewer { VerticalScroll = ScrollMode.Visible, Content = content };
            Window = HeadlessWindow.Create(WIDTH, HEIGHT);
            Window.SetDpi(dpi);
            Window.Content = Scroll;
            double scale = dpi / 96.0;
            Surface = _factory.CreateSurface(RenderSurfaceDescriptor.Offscreen((int)(WIDTH * scale), (int)(HEIGHT * scale), scale, hasAlpha: false));
            Window.PerformLayout();
            Window.RenderFrameToSurface(Surface);
        }

        internal Card[] Cards { get; } = new Card[CARD_COUNT];

        internal ScrollViewer Scroll { get; }

        internal Window Window { get; }

        internal IRenderSurface Surface { get; }

        public void Dispose()
        {
            Surface.Dispose();
            _factoryScope.Dispose();
            _factory.Dispose();
        }
    }
}
