using System.Numerics;
using System.Runtime.InteropServices;

using Aprillz.MewUI.Native.Direct2D;
using Aprillz.MewUI.Rendering.Retained;

namespace Aprillz.MewUI.Rendering.Direct2D;

internal sealed unsafe partial class Direct2DGraphicsContext : IRoundedRectangleBatch
{
    private RoundSource _roundedMesh;
    private bool _meshUnavailable;
    internal int RoundedMeshDrawCount { get; private set; }

    int IRoundedRectangleBatch.DrawRoundedRectangles(ReadOnlySpan<RenderCommand> commands, ReadOnlySpan<double> values)
    {
        // Test the whole run once. Keep a short tail in the mesh path after a full batch.
        if (commands.Length < 2 || _renderTarget == 0 || _deviceContext == 0 ||
            _roundUnavailable || _meshUnavailable || _opacityLayers.Count != 0)
        {
            return 0;
        }

        // Large strokes already use a mesh individually. Submit consecutive
        // ones together even when the usual eight-command threshold isn't met.
        if (commands.Length < 8)
        {
            double scale = DpiScale * _transform.M11;
            foreach (ref readonly var command in commands)
            {
                var rect = command.Bounds;
                if (command.Kind != RenderCommandKind.DrawRoundedRectangle ||
                    rect.Width * rect.Height * scale * scale < MinLargeStrokePixels)
                    return 0;
            }
        }

        int drawn = 0;
        while (drawn < commands.Length)
        {
            int count = Math.Min(commands.Length - drawn, Direct2DShaderEffect.MaxRoundedShapes);
            if (!TryDrawRoundedBatch(commands.Slice(drawn, count), values)) break;
            drawn += count;
        }
        return drawn;
    }

    private bool TryDrawRoundedBatch(ReadOnlySpan<RenderCommand> commands, ReadOnlySpan<double> values)
    {
        // Guid + output box + three float4s per shape. Validate the entire run
        // before touching either the render target or the logical draw counters.
        Span<Vector4> data = stackalloc Vector4[2 + commands.Length * 3];
        float left = float.PositiveInfinity, top = float.PositiveInfinity;
        float right = float.NegativeInfinity, bottom = float.NegativeInfinity, area = 0;
        int count = 0, fills = 0, outlines = 0, culled = 0;
        foreach (ref readonly var command in commands)
        {
            var rect = command.Bounds;
            bool outline = command.Kind == RenderCommandKind.DrawRoundedRectangle;
            bool inset = outline && command.UsesBooleanOverload && command.BooleanValue;
            bool hidden = OutsideCullRect(outline ? StrokeCullBounds(rect, values[command.ValueOffset + 2]) : rect);
            if (!outline) fills++;
            else if (!inset || !hidden) outlines++;
            if (hidden)
            {
                culled++;
                continue;
            }

            int index = command.ValueOffset;
            double rx = values[index], ry = values[index + 1];
            float strokeDip = 0;
            if (outline)
            {
                double thickness = values[index + 2];
                strokeDip = QuantizeStrokeDip((float)thickness);
                if (strokeDip <= 0) return false;
                if (inset)
                {
                    double half = QuantizeHalfStroke(thickness, DpiScale);
                    rect = rect.Deflate(new Thickness(half));
                    rx = Math.Max(0, rx - half);
                    ry = Math.Max(0, ry - half);
                }
            }

            if (!TryGetRoundedShape(rect, rx, ry, command.Color, strokeDip, out var shape)) return false;
            var (x, y, width, height, radius, stroke, ink) = shape;
            if (ink.W == 0) continue;
            // The patch has a constant interior. A smaller inner radius needs
            // the full signed distance even inside the arc centre lines.
            if (radius - stroke < .5f) return false;

            left = MathF.Min(left, x);
            top = MathF.Min(top, y);
            right = MathF.Max(right, x + width);
            bottom = MathF.Max(bottom, y + height);
            area += width * height;
            int start = 2 + count++ * 3;
            data[start] = new(x + width * .5f, y + height * .5f, width * .5f, height * .5f);
            data[start + 1] = new(radius, stroke, 0, 0);
            data[start + 2] = ink;
        }

        if (count > 0)
        {
            left = MathF.Floor(left);
            top = MathF.Floor(top);
            float w = MathF.Ceiling(right) - left, h = MathF.Ceiling(bottom) - top;
            // Avoid a large intermediate for widely separated patches.
            if (w > 4096 || h > 4096 || w * h > MathF.Max(1024 * 1024, area * 8)) return false;
            if (!EnsureRoundedRectangle(ref _roundedMesh, mesh: true)) return false;

            data[1] = new(w, h, left, top);
            data[3].Z = outlines == 0 ? 1 : 0; // Compact all-fill mesh.
            if (!SubmitRoundedMesh(data[..(2 + count * 3)])) return false;
        }

        CountRoundedBatch(commands.Length, fills, outlines, culled);
        return true;
    }

    private bool TryDrawOutlineMesh(in RoundedShape shape, float left, float top, float w, float h)
    {
        if (_meshUnavailable || _opacityLayers.Count != 0 || w > 4096 || h > 4096 ||
            shape.Radius - shape.Stroke < .5f || !EnsureRoundedRectangle(ref _roundedMesh, mesh: true))
        {
            return false;
        }

        Span<Vector4> data = stackalloc Vector4[5];
        float hw = shape.Width * .5f, hh = shape.Height * .5f;
        data[1] = new(w, h, left, top);
        data[2] = new(shape.X + hw, shape.Y + hh, hw, hh);
        data[3] = new(shape.Radius, shape.Stroke, 0, 0);
        data[4] = shape.Ink;
        return SubmitRoundedMesh(data);
    }

    private bool SubmitRoundedMesh(Span<Vector4> data)
    {
        var bytes = MemoryMarshal.AsBytes(data);
        Direct2DShaderEffect.RoundedMeshId.TryWriteBytes(bytes);
        if (D2D1VTable.SetEffectValue(_roundedMesh.Effect, 0, D2D1_PROPERTY_TYPE.BLOB, bytes) < 0)
        {
            _roundedMesh.Release();
            _meshUnavailable = true;
            return false;
        }

        var bounds = data[1];
        DrawRoundedImage(_roundedMesh.Image, bounds.Z, bounds.W, bounds.X, bounds.Y, 0, 0);
        RoundedMeshDrawCount++;
        return true;
    }
}
