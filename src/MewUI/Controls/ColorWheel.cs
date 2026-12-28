using Aprillz.MewUI.Input;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Picks a hue on an outer ring and a saturation and value on an inner triangle.
/// </summary>
/// <remarks><see cref="ColorEditor"/> uses one in its template.</remarks>
public sealed class ColorWheel : FrameworkElement
{
    /// <summary>Identifies <see cref="Hsv"/>.</summary>
    public static readonly MewProperty<HsvColor> HsvProperty =
        MewProperty<HsvColor>.Register<ColorWheel>(nameof(Hsv), new HsvColor(0, 1, 1),
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newValue) => self.OnHsvChanged(newValue));

    private const double PaddingDip = 8;
    private const float RingWidthRatio = 0.12f;
    private const double DefaultSizeDip = 200 + PaddingDip * 2;

    private bool _isDraggingHue;
    private bool _isDraggingTriangle;
    private bool _hueRingDirty = true;
    private bool _triangleDirty = true;
    private float _lastRenderedHue = float.NaN;

    private WriteableBitmap? _bitmap;
    private IImage? _image;

    private float _cx, _cy;
    private float _outerR;
    private float _innerR;
    private float _triR;

    /// <summary>Gets or sets the picked color; the hue stays as set when the saturation or the value is zero.</summary>
    public HsvColor Hsv
    {
        get => GetValue(HsvProperty);
        set => SetValue(HsvProperty, value);
    }

    /// <summary>Raised when <see cref="Hsv"/> changes.</summary>
    public event Action<HsvColor>? HsvChanged;

    private void OnHsvChanged(HsvColor hsv)
    {
        if (hsv.H != _lastRenderedHue)
        {
            _hueRingDirty = true;
            _triangleDirty = true;
        }

        InvalidateVisual();
        HsvChanged?.Invoke(hsv);
    }

    protected override Size MeasureContent(Size availableSize)
        => new(DefaultSizeDip, DefaultSizeDip);

    private void EnsureBitmap()
    {
        var bounds = Bounds;
        double scale = GetDpi() / 96.0;
        int pw = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale));
        int ph = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));

        if (_bitmap != null && _bitmap.PixelWidth == pw && _bitmap.PixelHeight == ph)
        {
            return;
        }

        _image?.Dispose();
        _bitmap?.Dispose();
        _bitmap = new WriteableBitmap(pw, ph);
        _image = GetGraphicsFactory().CreateImageView(_bitmap);

        float pad = (float)(PaddingDip * scale);
        float diameter = Math.Min(pw, ph) - pad * 2;
        if (diameter <= 0)
        {
            _outerR = 0;
        }
        else
        {
            _cx = pw * 0.5f;
            _cy = ph * 0.5f;
            _outerR = diameter * 0.5f;
            _innerR = _outerR * (1f - RingWidthRatio);
            _triR = _innerR - 4f * (float)scale;
        }

        _hueRingDirty = true;
        _triangleDirty = true;
    }

    private void UpdatePixelsIfDirty()
    {
        if (_bitmap == null || _outerR <= 0) return;
        if (!_hueRingDirty && !_triangleDirty) return;

        using var wctx = _bitmap.LockForWrite();
        var pixels = wctx.PixelsUInt32;
        int w = wctx.PixelWidth;
        int h = wctx.PixelHeight;

        if (_hueRingDirty)
        {
            wctx.Clear(Color.Transparent);
            GenerateHueRing(pixels, w, h);
            _hueRingDirty = false;
        }
        else
        {
            ClearInnerCircle(pixels, w, h);
        }

        GenerateTriangle(pixels, w, h);
        _triangleDirty = false;
        _lastRenderedHue = Hsv.H;
    }

    protected override void OnDispose()
    {
        base.OnDispose();
        _image?.Dispose();
        _image = null;
        _bitmap?.Dispose();
        _bitmap = null;
    }

    private void ClearInnerCircle(Span<uint> pixels, int w, int h)
    {
        float r2 = _innerR * _innerR;
        int minY = Math.Max(0, (int)(_cy - _innerR));
        int maxY = Math.Min(h - 1, (int)(_cy + _innerR));
        for (int py = minY; py <= maxY; py++)
        {
            float dy = py - _cy;
            float dx = MathF.Sqrt(Math.Max(0, r2 - dy * dy));
            int minX = Math.Max(0, (int)(_cx - dx));
            int maxX = Math.Min(w - 1, (int)(_cx + dx));
            int offset = py * w;
            for (int px = minX; px <= maxX; px++)
                pixels[offset + px] = 0;
        }
    }

    private void GenerateHueRing(Span<uint> pixels, int w, int h)
    {
        int minY = Math.Max(0, (int)(_cy - _outerR) - 1);
        int maxY = Math.Min(h - 1, (int)(_cy + _outerR) + 1);

        const float aaThreshold = 1.0f;

        for (int py = minY; py <= maxY; py++)
        {
            float dy = py + 0.5f - _cy;
            int offset = py * w;
            int minX = Math.Max(0, (int)(_cx - _outerR) - 1);
            int maxX = Math.Min(w - 1, (int)(_cx + _outerR) + 1);

            for (int px = minX; px <= maxX; px++)
            {
                float dx = px + 0.5f - _cx;
                float dist2 = dx * dx + dy * dy;

                if (dist2 < (_innerR - aaThreshold) * (_innerR - aaThreshold)
                    || dist2 > (_outerR + aaThreshold) * (_outerR + aaThreshold))
                    continue;

                float dist = MathF.Sqrt(dist2);

                float alpha;
                if (dist > _outerR)
                    alpha = Math.Clamp(_outerR + 1f - dist, 0f, 1f);
                else if (dist < _innerR)
                    alpha = Math.Clamp(dist - _innerR + 1f, 0f, 1f);
                else
                    alpha = 1f;

                if (alpha <= 0f) continue;

                float angle = MathF.Atan2(dy, dx);
                if (angle < 0) angle += MathF.PI * 2f;
                float hue = angle / (MathF.PI * 2f) * 360f;

                var c = HsvColor.HueToRgb(hue);
                byte a = (byte)(alpha * 255f);
                pixels[offset + px] = PackBgra(c.R, c.G, c.B, a);
            }
        }
    }

    private void GenerateTriangle(Span<uint> pixels, int w, int h)
    {
        float hueRad = Hsv.H / 180f * MathF.PI;
        GetTriangleVertices(hueRad, out float x0, out float y0, out float x1, out float y1, out float x2, out float y2);

        float e0x = x1 - x0, e0y = y1 - y0;
        float e1x = x2 - x1, e1y = y2 - y1;
        float e2x = x0 - x2, e2y = y0 - y2;
        float e0Len = MathF.Sqrt(e0x * e0x + e0y * e0y);
        float e1Len = MathF.Sqrt(e1x * e1x + e1y * e1y);
        float e2Len = MathF.Sqrt(e2x * e2x + e2y * e2y);

        int minX = Math.Max(0, (int)MathF.Floor(Math.Min(x0, Math.Min(x1, x2))) - 2);
        int maxX = Math.Min(w - 1, (int)MathF.Ceiling(Math.Max(x0, Math.Max(x1, x2))) + 2);
        int minY = Math.Max(0, (int)MathF.Floor(Math.Min(y0, Math.Min(y1, y2))) - 2);
        int maxY = Math.Min(h - 1, (int)MathF.Ceiling(Math.Max(y0, Math.Max(y1, y2))) + 2);

        float denom = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2);
        if (MathF.Abs(denom) < 1e-6f) return;
        float invDenom = 1f / denom;

        var hueColor = HsvColor.HueToRgb(Hsv.H);

        for (int py = minY; py <= maxY; py++)
        {
            int offset = py * w;
            float fy = py + 0.5f;
            for (int px = minX; px <= maxX; px++)
            {
                float fx = px + 0.5f;

                float bary0 = ((y1 - y2) * (fx - x2) + (x2 - x1) * (fy - y2)) * invDenom;
                float bary1 = ((y2 - y0) * (fx - x2) + (x0 - x2) * (fy - y2)) * invDenom;

                float d0 = e0Len > 0 ? ((fx - x0) * e0y - (fy - y0) * e0x) / e0Len : 0;
                float d1 = e1Len > 0 ? ((fx - x1) * e1y - (fy - y1) * e1x) / e1Len : 0;
                float d2 = e2Len > 0 ? ((fx - x2) * e2y - (fy - y2) * e2x) / e2Len : 0;

                if (denom > 0) { d0 = -d0; d1 = -d1; d2 = -d2; }

                float minDist = Math.Min(d0, Math.Min(d1, d2));
                if (minDist < -1f) continue;

                float b0 = Math.Max(0, bary0);
                float b1 = Math.Max(0, bary1);
                float b2 = Math.Max(0, 1f - bary0 - bary1);
                float sum = b0 + b1 + b2;
                if (sum < 1e-6f) continue;
                b0 /= sum; b1 /= sum;

                float r = hueColor.R * b0 + 255f * b1;
                float g = hueColor.G * b0 + 255f * b1;
                float b = hueColor.B * b0 + 255f * b1;

                byte alpha = 255;
                if (minDist < 1f)
                    alpha = (byte)Math.Clamp((minDist + 1f) * 0.5f * 255f, 0f, 255f);

                byte rb = (byte)Math.Clamp(r, 0f, 255f);
                byte gb = (byte)Math.Clamp(g, 0f, 255f);
                byte bb = (byte)Math.Clamp(b, 0f, 255f);
                pixels[offset + px] = PackBgra(rb, gb, bb, alpha);
            }
        }
    }

    protected override void OnRender(IGraphicsContext context)
    {
        base.OnRender(context);

        var bounds = Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;

        EnsureBitmap();
        UpdatePixelsIfDirty();

        if (_image != null && _outerR > 0)
        {
            context.DrawImage(_image, bounds);
        }

        if (_outerR <= 0) return;

        double scale = GetDpi() / 96.0;
        float hueRad = Hsv.H / 180f * MathF.PI;
        double markerR = 5;

        double ox = bounds.X;
        double oy = bounds.Y;

        float ringMidR = (_outerR + _innerR) * 0.5f;
        double hmx = ox + (_cx + MathF.Cos(hueRad) * ringMidR) / scale;
        double hmy = oy + (_cy + MathF.Sin(hueRad) * ringMidR) / scale;

        DrawMarker(context, hmx, hmy, markerR);

        GetTriangleVertices(hueRad, out float vx0, out float vy0, out float vx1, out float vy1, out float vx2, out float vy2);

        float v = Hsv.V;
        float s = Hsv.S;
        float bv0 = v * s;
        float bv1 = v - bv0;
        float bv2 = 1f - v;

        double scx = ox + (bv0 * vx0 + bv1 * vx1 + bv2 * vx2) / scale;
        double scy = oy + (bv0 * vy0 + bv1 * vy1 + bv2 * vy2) / scale;

        DrawMarker(context, scx, scy, markerR);
    }

    private static void DrawMarker(IGraphicsContext context, double cx, double cy, double r)
    {
        context.DrawEllipse(new Rect(cx - r - 1, cy - r - 1, (r + 1) * 2, (r + 1) * 2),
            Color.FromArgb(180, 0, 0, 0), 1.5);
        context.DrawEllipse(new Rect(cx - r, cy - r, r * 2, r * 2),
            Color.FromRgb(255, 255, 255), 2);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!IsEffectivelyEnabled || e.Button != MouseButton.Left || e.Handled)
            return;

        Focus();
        var (px, py) = ToPixelPosition(TransformFromRoot(e.Position));

        if (HitTestHueRing(px, py))
        {
            UpdateHueFromPixel(px, py);
            BeginCapture();
            _isDraggingHue = IsMouseCaptured;
            e.Handled = true;
        }
        else if (HitTestTriangle(px, py))
        {
            UpdateTriangleFromPixel(px, py);
            BeginCapture();
            _isDraggingTriangle = IsMouseCaptured;
            e.Handled = true;
        }
    }

    private protected override void OnMouseMoveCore(ref PointerInput input)
    {
        base.OnMouseMoveCore(ref input);
        if (!IsEffectivelyEnabled || !IsMouseCaptured || !input.LeftButton)
            return;

        var (px, py) = ToPixelPosition(TransformFromRoot(input.Position));

        if (_isDraggingHue)
        {
            UpdateHueFromPixel(px, py);
            input.Handled = true;
        }
        else if (_isDraggingTriangle)
        {
            UpdateTriangleFromPixel(px, py);
            input.Handled = true;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButton.Left)
            return;

        if (_isDraggingHue || _isDraggingTriangle)
        {
            _isDraggingHue = false;
            _isDraggingTriangle = false;
            EndCapture();
            e.Handled = true;
        }
    }

    protected override void OnMewPropertyChanged(MewProperty property)
    {
        base.OnMewPropertyChanged(property);

        // A capture taken away never delivers the release that would end the drag.
        if (property == IsMouseCapturedProperty && !IsMouseCaptured)
        {
            _isDraggingHue = false;
            _isDraggingTriangle = false;
        }
    }

    private (float px, float py) ToPixelPosition(Point pos)
    {
        var bounds = Bounds;
        double localX = pos.X - bounds.X;
        double localY = pos.Y - bounds.Y;
        double scale = GetDpi() / 96.0;
        return ((float)(localX * scale), (float)(localY * scale));
    }

    private bool HitTestHueRing(float px, float py)
    {
        float dx = px - _cx;
        float dy = py - _cy;
        float dist2 = dx * dx + dy * dy;
        float tolerance = 4f;
        float inner = _innerR - tolerance;
        float outer = _outerR + tolerance;
        return dist2 >= inner * inner && dist2 <= outer * outer;
    }

    private bool HitTestTriangle(float px, float py)
    {
        float hueRad = Hsv.H / 180f * MathF.PI;
        GetTriangleVertices(hueRad, out float x0, out float y0, out float x1, out float y1, out float x2, out float y2);

        float denom = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2);
        if (MathF.Abs(denom) < 1e-6f) return false;

        float b0 = ((y1 - y2) * (px - x2) + (x2 - x1) * (py - y2)) / denom;
        float b1 = ((y2 - y0) * (px - x2) + (x0 - x2) * (py - y2)) / denom;
        float b2 = 1f - b0 - b1;

        return b0 >= -0.05f && b1 >= -0.05f && b2 >= -0.05f;
    }

    private void UpdateHueFromPixel(float px, float py)
    {
        float dx = px - _cx;
        float dy = py - _cy;
        float angle = MathF.Atan2(dy, dx);
        if (angle < 0) angle += MathF.PI * 2f;
        float h = angle / (MathF.PI * 2f) * 360f;

        CommitTargetValue(HsvProperty, new HsvColor(h, Hsv.S, Hsv.V));
    }

    private void UpdateTriangleFromPixel(float px, float py)
    {
        float hueRad = Hsv.H / 180f * MathF.PI;
        GetTriangleVertices(hueRad, out float x0, out float y0, out float x1, out float y1, out float x2, out float y2);

        float denom = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2);
        if (MathF.Abs(denom) < 1e-6f) return;

        float b0 = ((y1 - y2) * (px - x2) + (x2 - x1) * (py - y2)) / denom;
        float b1 = ((y2 - y0) * (px - x2) + (x0 - x2) * (py - y2)) / denom;
        float b2 = 1f - b0 - b1;

        b0 = Math.Max(0, b0);
        b1 = Math.Max(0, b1);
        b2 = Math.Max(0, b2);
        float sum = b0 + b1 + b2;
        if (sum < 1e-6f) return;
        b0 /= sum; b1 /= sum;

        float v = b0 + b1;
        float s = v > 1e-6f ? b0 / v : 0f;

        CommitTargetValue(HsvProperty, new HsvColor(Hsv.H, Math.Clamp(s, 0f, 1f), Math.Clamp(v, 0f, 1f)));
    }

    private void GetTriangleVertices(float hueRad,
        out float x0, out float y0,
        out float x1, out float y1,
        out float x2, out float y2)
    {
        x0 = _cx + MathF.Cos(hueRad) * _triR;
        y0 = _cy + MathF.Sin(hueRad) * _triR;
        float a1 = hueRad + MathF.PI * 2f / 3f;
        x1 = _cx + MathF.Cos(a1) * _triR;
        y1 = _cy + MathF.Sin(a1) * _triR;
        float a2 = hueRad + MathF.PI * 4f / 3f;
        x2 = _cx + MathF.Cos(a2) * _triR;
        y2 = _cy + MathF.Sin(a2) * _triR;
    }

    private void BeginCapture()
    {
        if (FindVisualRoot() is Window window)
            window.CaptureMouse(this);
    }

    private void EndCapture()
    {
        if (FindVisualRoot() is Window window)
            window.ReleaseMouseCapture();
    }

    private static uint PackBgra(byte r, byte g, byte b, byte a)
        => (uint)(b | (g << 8) | (r << 16) | (a << 24));
}
