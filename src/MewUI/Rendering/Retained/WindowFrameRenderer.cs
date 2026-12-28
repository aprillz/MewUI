using Aprillz.MewUI.Platform;

namespace Aprillz.MewUI.Rendering.Retained;

/// <summary>Owns a window's drawing context and device resources on its presentation thread.</summary>
internal sealed class WindowFrameRenderer : IWindowFrameRenderer
{
    private readonly IGraphicsFactory _factory;
    private readonly WindowRenderTarget _target;
    private readonly IGraphicsContext _context;

    internal WindowFrameRenderer(IGraphicsFactory factory, IWindowSurface surface)
    {
        _factory = factory;
        try
        {
            _target = new WindowRenderTarget(surface);
            _context = factory.CreateContext(_target);
        }
        catch
        {
            factory.Dispose();
            throw;
        }
    }

    public bool TryPresent(FrameSnapshot frame, Color clear, Rect viewport)
    {
        if (_context is not IFrameFailureContext failure)
        {
            DrawFrame(frame, clear, viewport);
            return true;
        }

        // A private device has no window subscribed to its loss notifications.
        failure.HasFrameFailed = false;
        var device = _factory as IRenderDevice;
        var identity = device?.RenderIdentity;
        try
        {
            DrawFrame(frame, clear, viewport);
        }
        catch (InvalidOperationException) when (failure.HasFrameFailed || device?.RenderIdentity != identity)
        {
            return false;
        }

        return !failure.HasFrameFailed && device?.RenderIdentity == identity;
    }

    private void DrawFrame(FrameSnapshot frame, Color clear, Rect viewport)
    {
        _context.BeginFrame(_target);
        try
        {
            _context.Clear(clear);
            _context.Save();
            try
            {
                _context.SetClip(viewport);
                frame.Replay(_context, _factory);
            }
            finally
            {
                _context.Restore();
            }
        }
        finally
        {
            _context.EndFrame();
        }
    }

    public void Dispose()
    {
        try
        {
            _context.Dispose();
        }
        finally
        {
            _factory.Dispose();
        }
    }
}
