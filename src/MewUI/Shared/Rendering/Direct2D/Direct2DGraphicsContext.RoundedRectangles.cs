using System.Numerics;
using System.Runtime.InteropServices;

using Aprillz.MewUI.Native.Com;
using Aprillz.MewUI.Native.Direct2D;

namespace Aprillz.MewUI.Rendering.Direct2D;

internal sealed unsafe partial class Direct2DGraphicsContext
{
    // Large outlines use a hollow mesh. Keep the four-band SDF fallback for
    // targets that cannot submit a custom vertex buffer.
    private const int MinLargeStrokePixels = 128 * 1024;

    // A run of buttons alternates fill and outline. Keep one source for each so a
    // change of position alone needs no new constants or effect preparation.
    private RoundSource _roundFill;
    private RoundSource _roundStroke;
    private bool _roundUnavailable;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct RoundData(Guid ShaderId, Vector4 Bounds, Vector4 Shape, Vector4 Ink);

    private struct RoundSource
    {
        public nint Effect;
        public nint Image;
        public RoundData Data;

        public void Release()
        {
            if (Image != 0) ComHelpers.Release(Image);
            if (Effect != 0) ComHelpers.Release(Effect);
            this = default;
        }
    }

    private void ReleaseRoundedRectangles()
    {
        _roundFill.Release();
        _roundStroke.Release();
        _roundedMesh.Release();
        _meshUnavailable = false;
        _roundUnavailable = false;
    }

    private bool EnsureRoundedRectangle(ref RoundSource source, bool mesh = false)
    {
        if (source.Image != 0) return true;
        bool ready = (!mesh && (_roundFill.Image != 0 || _roundStroke.Image != 0)) ||
            Direct2DShaderEffect.TryPrepareRoundedRectangle(_ownerFactory.Factory1Handle, _deviceContext, mesh);
        if (ready &&
            D2D1VTable.CreateEffect((ID2D1DeviceContext*)_deviceContext, Direct2DShaderEffect.ClassIdFor(0), out source.Effect) >= 0 &&
            source.Effect != 0)
        {
            D2D1VTable.GetEffectOutput(source.Effect, out source.Image);
            if (source.Image != 0) return true;
        }

        if (mesh)
        {
            source.Release();
            _meshUnavailable = true;
            return false;
        }

        ReleaseRoundedRectangles();
        _roundUnavailable = true;
        return false;
    }

    private readonly record struct RoundedShape(float X, float Y, float Width, float Height,
        float Radius, float Stroke, Vector4 Ink);

    // The input rect of a stroke describes its centre line. Insetting, where requested,
    // has already happened in GraphicsContextBase. Evaluate distance in device pixels
    // so the transition stays one pixel wide at fractional DPI and translations.
    private bool TryGetRoundedShape(Rect rect, double radiusX, double radiusY, Color color, float strokeDip,
        out RoundedShape shape)
    {
        shape = default;
        if (radiusX != radiusY || radiusX <= 0 ||
            _transform.M12 != 0 || _transform.M21 != 0 || _transform.M11 != _transform.M22 ||
            _transform.M11 <= 0 || _deviceContext == 0 || _roundUnavailable)
        {
            return false;
        }

        float dpi = (float)DpiScale;
        float scale = dpi * _transform.M11;
        float stroke = strokeDip * scale;
        float halfStroke = stroke * .5f;
        float radius = (float)radiusX * scale + halfStroke;
        float width = (float)rect.Width * scale + stroke;
        float height = (float)rect.Height * scale + stroke;
        // Project the origin and translation separately. Rounding the DIP
        // origin before a whole-pixel scroll can move an edge across a pixel
        // boundary compared with drawing at the final position directly.
        float x = (float)(rect.X * scale + _transform.M31 * dpi - halfStroke);
        float y = (float)(rect.Y * scale + _transform.M32 * dpi - halfStroke);
        // Compare diameter and size in the same space as the vertices. For an
        // inset capsule, subtracting two half strokes in DIP can round the
        // height just below twice the adjusted radius at fractional DPI.
        if (!float.IsFinite(x + y + width + height + radius) || width <= 0 || height <= 0 ||
            width > 16384 || height > 16384 || stroke >= radius || radius * 2 > MathF.Min(width, height))
        {
            return false;
        }

        float alpha = (byte)(color.A * _globalAlpha) / 255f;
        shape = new(x, y, width, height, radius, stroke,
            new(color.R * (alpha / 255f), color.G * (alpha / 255f), color.B * (alpha / 255f), alpha));
        return true;
    }

    private bool TryDrawRoundedRectangle(Rect rect, double radiusX, double radiusY, Color color, float strokeDip)
    {
        if (!TryGetRoundedShape(rect, radiusX, radiusY, color, strokeDip, out var shape)) return false;
        var (x, y, width, height, radius, stroke, ink) = shape;
        if (ink.W == 0) return true;
        float left = MathF.Floor(x), top = MathF.Floor(y);
        float w = MathF.Ceiling(x - left + width), h = MathF.Ceiling(y - top + height);
        if (stroke > 0 && w * h >= MinLargeStrokePixels && TryDrawOutlineMesh(shape, left, top, w, h))
            return true;
        ref var source = ref (stroke > 0 ? ref _roundStroke : ref _roundFill);
        if (!EnsureRoundedRectangle(ref source)) return false;
        nint image = source.Image;

        var data = new RoundData(Direct2DShaderEffect.RoundedRectShaderId,
            new(w, h, x - left + width * .5f, y - top + height * .5f),
            new(width * .5f, height * .5f, radius, stroke), ink);
        if (data != source.Data)
        {
            if (D2D1VTable.SetEffectValue(source.Effect, 0, D2D1_PROPERTY_TYPE.BLOB,
                    new ReadOnlySpan<byte>(&data, sizeof(RoundData))) < 0)
            {
                ReleaseRoundedRectangles();
                _roundUnavailable = true;
                return false;
            }
            source.Data = data;
        }

        DrawRoundedImage(image, left, top, w, h, stroke, radius);
        return true;
    }

    private void DrawRoundedImage(nint image, float left, float top, float w, float h, float stroke, float radius)
    {
        float dpi = (float)DpiScale;
        // Keep the source and destination pixel grids aligned. The target's existing
        // clips and opacity layers stay in place. No BeginDraw/EndDraw or scratch bitmap.
        var rt = (ID2D1RenderTarget*)_renderTarget;
        bool resetTransform = !_transform.IsIdentity;
        if (resetTransform) D2D1VTable.SetTransform(rt, D2D1_MATRIX_3X2_F.Identity);
        if (dpi != 1) D2D1VTable.SetDpi(rt, 96, 96);
        try
        {
            // A full transparent interior is expensive on large panels. Sample four
            // disjoint rectangles, never blending a translucent corner twice. Keep
            // short runs and capsules on a single draw.
            float cap = MathF.Ceiling(radius) + 1;
            float edge = MathF.Ceiling(stroke) + 1;
            if (stroke > 0 && w * h >= MinLargeStrokePixels && h > 2 * cap && w > 2 * edge &&
                (h - 2 * cap) * (w - 2 * edge) > w * h * .5f)
            {
                DrawRegion(0, 0, w, cap);
                DrawRegion(0, h - cap, w, h);
                DrawRegion(0, cap, edge, h - cap);
                DrawRegion(w - edge, cap, w, h - cap);
            }
            else
            {
                DrawRegion(0, 0, w, h);
            }
        }
        finally
        {
            if (dpi != 1) D2D1VTable.SetDpi(rt, 96 * dpi, 96 * dpi);
            if (resetTransform) SyncNativeTransform();
        }

        void DrawRegion(float l, float t, float r, float b)
            => D2D1VTable.DrawImageRegion((ID2D1DeviceContext*)_deviceContext, image,
                new D2D1_POINT_2F(left + l, top + t), new D2D1_RECT_F(l, t, r, b));
    }
}
