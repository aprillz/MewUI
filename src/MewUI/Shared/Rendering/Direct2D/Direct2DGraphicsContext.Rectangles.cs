using Aprillz.MewUI.Native.Com;
using Aprillz.MewUI.Native.Direct2D;

namespace Aprillz.MewUI.Rendering.Direct2D;

internal sealed unsafe partial class Direct2DGraphicsContext
{
    // Native resources belong to this context's render target generation.
    private static readonly Guid _deviceContext3Id = new("235a7496-8351-414c-bcd4-6672ab2d8e00");
    private nint _spriteContext;
    private nint _spriteBatch;
    private nint _spriteWhite;
    private bool _spritesUnavailable;
    private D2D1_RECT_F[] _spriteBounds = [];
    private D2D1_COLOR_F[] _spriteColors = [];

    private void ReleaseRectangleBatch()
    {
        if (_spriteBatch != 0) ComHelpers.Release(_spriteBatch);
        if (_spriteWhite != 0) ComHelpers.Release(_spriteWhite);
        if (_spriteContext != 0) ComHelpers.Release(_spriteContext);
        _spriteBatch = _spriteWhite = _spriteContext = 0;
        _spritesUnavailable = false;
    }

    private bool EnsureRectangleBatch()
    {
        if (_spriteBatch != 0) return true;
        if (_spritesUnavailable || _deviceContext == 0) return false;
        uint white = uint.MaxValue;
        var props = new D2D1_BITMAP_PROPERTIES(
            new D2D1_PIXEL_FORMAT(D2D1.DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_ALPHA_MODE.PREMULTIPLIED), 96, 96);
        if (ComHelpers.QueryInterface(_deviceContext, _deviceContext3Id, out _spriteContext) < 0 || _spriteContext == 0 ||
            D2D1VTable.CreateBitmap((ID2D1RenderTarget*)_renderTarget, new D2D1_SIZE_U(1, 1), (nint)(&white), 4, props, out _spriteWhite) < 0 ||
            _spriteWhite == 0 || D2D1VTable.CreateSpriteBatch(_spriteContext, out _spriteBatch) < 0 || _spriteBatch == 0)
        {
            ReleaseRectangleBatch();
            _spritesUnavailable = true;
            return false;
        }

        return true;
    }

    bool Retained.IRectangleBatch.TryFillRectangles(ReadOnlySpan<Retained.RenderCommand> commands, ReadOnlySpan<Color> colors)
    {
        // Short runs cost more to pack than to draw. Bound scratch storage even for
        // very large recordings and decide on a fallback before issuing any draws.
        if (commands.Length < 64 || commands.Length > 16384 || (!colors.IsEmpty && colors.Length != commands.Length) ||
            _globalAlpha != 1 || _opacityLayers.Count != 0 ||
            _transform.M11 != 1 || _transform.M22 != 1 || _transform.M12 != 0 || _transform.M21 != 0 ||
            !EnsureRectangleBatch())
        {
            return false;
        }

        int count = 0;
        float dpi = (float)DpiScale;
        Span<Band> xs = stackalloc Band[3];
        Span<Band> ys = stackalloc Band[3];
        for (int i = 0; i < commands.Length; i++)
        {
            ref readonly var command = ref commands[i];
            var rect = command.Bounds;
            var color = colors.IsEmpty ? command.Color : colors[i];
            if (color.A != 255 || command.Kind != Retained.RenderCommandKind.FillRectangle || command.PaintIndex >= 0)
            {
                return false;
            }

            int nx = SplitEdge((float)rect.X, (float)rect.Right, _transform.M31, dpi, xs);
            int ny = SplitEdge((float)rect.Y, (float)rect.Bottom, _transform.M32, dpi, ys);
            if (nx == 0 || ny == 0)
            {
                return false;
            }

            if (CullFillRectangle(rect))
            {
                continue;
            }

            if (count + nx * ny > _spriteBounds.Length)
            {
                int capacity = Math.Max(commands.Length, _spriteBounds.Length * 2);
                Array.Resize(ref _spriteBounds, capacity);
                Array.Resize(ref _spriteColors, capacity);
            }

            for (int y = 0; y < ny; y++)
            {
                for (int x = 0; x < nx; x++)
                {
                    float coverage = xs[x].Coverage * ys[y].Coverage;
                    _spriteBounds[count] = new D2D1_RECT_F(xs[x].Start, ys[y].Start, xs[x].End, ys[y].End);
                    _spriteColors[count++] = new D2D1_COLOR_F(color.R / 255f, color.G / 255f, color.B / 255f, coverage);
                }
            }
        }

        if (count == 0)
        {
            return true;
        }

        fixed (D2D1_RECT_F* bounds = _spriteBounds)
        fixed (D2D1_COLOR_F* tint = _spriteColors)
        {
            if (D2D1VTable.ReplaceSprites(_spriteBatch, (uint)count, bounds, tint) < 0)
            {
                return false;
            }

            D2D1VTable.DrawSprites(_spriteContext, _spriteBatch, (uint)count, _spriteWhite);
        }

        return true;
    }

    private readonly record struct Band(float Start, float End, float Coverage);

    // DrawSpriteBatch requires aliased drawing. Cover each full pixel once, with
    // fractional coverage on the two edges. Multiplying X and Y coverage also
    // preserves the corner alpha without changing the order of overlapping fills.
    private static int SplitEdge(float start, float end, float translation, float dpi, Span<Band> bands)
    {
        float first = (start + translation) * dpi;
        float last = (end + translation) * dpi;
        if (!float.IsFinite(first) || !float.IsFinite(last) || last - first < 1)
        {
            return 0;
        }

        float a = MathF.Ceiling(first);
        float b = MathF.Floor(last);
        int count = 0;
        if (first < a) bands[count++] = new Band((a - 1) / dpi - translation, a / dpi - translation, a - first);
        if (a < b) bands[count++] = new Band(a / dpi - translation, b / dpi - translation, 1);
        if (last > b) bands[count++] = new Band(b / dpi - translation, (b + 1) / dpi - translation, last - b);
        return count;
    }
}
