using System.Numerics;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Rendering.Retained;

/// <summary>Tracks the state visible to a recording visual without acquiring a drawing surface.</summary>
internal sealed class RecordingState : GraphicsContextBase
{
    private readonly Stack<(Matrix3x2 Transform, float Alpha)> _states = new();
    private Matrix3x2 _transform;
    private double _scale;

    public override double DpiScale => _scale;
    public override float GlobalAlpha { get; set; }
    public override bool TextPixelSnap { get; set; }
    public override ImageScaleQuality ImageScaleQuality { get; set; }

    protected override void OnBeginFrame(IRenderTarget target)
    {
        _states.Clear();
        _scale = target.DpiScale;
        _transform = Matrix3x2.Identity;
        GlobalAlpha = 1;
        TextPixelSnap = true;
        ImageScaleQuality = ImageScaleQuality.Default;
    }

    protected override void SaveCore() => _states.Push((_transform, GlobalAlpha));

    protected override void RestoreCore()
    {
        if (_states.TryPop(out var saved))
        {
            (_transform, GlobalAlpha) = saved;
        }
    }

    protected override void SetTransformCore(Matrix3x2 matrix) => _transform = matrix;
    protected override Matrix3x2 GetTransformCore() => _transform;
    protected override void ResetTransformCore() => _transform = Matrix3x2.Identity;
    protected override void TranslateCore(double dx, double dy) =>
        _transform = Matrix3x2.CreateTranslation((float)dx, (float)dy) * _transform;
    protected override void RotateCore(double angleRadians) =>
        _transform = Matrix3x2.CreateRotation((float)angleRadians) * _transform;
    protected override void ScaleCore(double sx, double sy) =>
        _transform = Matrix3x2.CreateScale((float)sx, (float)sy) * _transform;

    protected override void SetClipCore(Rect rect) { }
    protected override void SetClipRoundedRectCore(Rect rect, double radiusX, double radiusY) { }
    protected override void SetClipPathCore(PathGeometry path) { }

    private static InvalidOperationException DrawingRejected() => new("A recording state cannot draw a frame.");

    public override void Clear(Color color) => throw DrawingRejected();
    protected override void DrawLineCore(Point start, Point end, Color color, double thickness) => throw DrawingRejected();
    protected override void DrawRectangleCore(Rect rect, Color color, double thickness, bool strokeInset) => throw DrawingRejected();
    protected override void FillRectangleCore(Rect rect, Color color) => throw DrawingRejected();
    protected override void DrawRoundedRectangleCore(Rect rect, double radiusX, double radiusY, Color color, double thickness) => throw DrawingRejected();
    protected override void FillRoundedRectangleCore(Rect rect, double radiusX, double radiusY, Color color) => throw DrawingRejected();
    protected override void DrawEllipseCore(Rect bounds, Color color, double thickness) => throw DrawingRejected();
    protected override void FillEllipseCore(Rect bounds, Color color) => throw DrawingRejected();
    public override void DrawPath(PathGeometry path, Color color, double thickness) => throw DrawingRejected();
    public override void FillPath(PathGeometry path, Color color) => throw DrawingRejected();
    public override void DrawImage(IImage image, Point location) => throw DrawingRejected();
    protected override void DrawImageCore(IImage image, Rect destRect) => throw DrawingRejected();
    protected override void DrawImageCore(IImage image, Rect destRect, Rect sourceRect) => throw DrawingRejected();
    public override BackendTextLayout? CreateBackendTextLayout(ReadOnlySpan<char> text,
        BackendTextFormat format, in BackendTextLayoutConstraints constraints) => throw DrawingRejected();
    public override void DrawBackendTextLayout(ReadOnlySpan<char> text,
        BackendTextFormat format, BackendTextLayout layout, Color color) => throw DrawingRejected();
    public override Size MeasureText(ReadOnlySpan<char> text, IFont font) => throw DrawingRejected();
    public override Size MeasureText(ReadOnlySpan<char> text, IFont font, double maxWidth) => throw DrawingRejected();
}
