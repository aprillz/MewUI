using Aprillz.MewUI.Input;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Picks an alpha on a track that fades a color from transparent to opaque over a checkerboard.
/// </summary>
/// <remarks><see cref="ColorEditor"/> uses one in its template.</remarks>
public sealed class ColorAlphaSlider : FrameworkElement
{
    private const double TrackThicknessDip = 14;
    private const double ThumbRadius = 6;
    private const double ThumbOutlinePad = 2; // outline rect +1 + 1.5px stroke rounded up
    private const double ContentThickness = 18;
    private const double NaturalLength = 200;

    private bool _isDragging;

    // Cached gradient brush for the track fill, keyed by base color and gradient endpoints
    // (both of which are baked into the brush at creation time).
    private LinearGradientBrush? _cachedGradientBrush;
    private Color _cachedGradientBaseColor;
    private Point _cachedGradientStart;
    private Point _cachedGradientEnd;

    /// <summary>Identifies <see cref="Color"/>.</summary>
    public static readonly MewProperty<Color> ColorProperty =
        MewProperty<Color>.Register<ColorAlphaSlider>(nameof(Color), Color.FromRgb(255, 0, 0), MewPropertyOptions.AffectsRender);

    /// <summary>Identifies <see cref="Alpha"/>.</summary>
    public static readonly MewProperty<byte> AlphaProperty =
        MewProperty<byte>.Register<ColorAlphaSlider>(nameof(Alpha), (byte)255,
            MewPropertyOptions.AffectsRender | MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newValue) => self.AlphaChanged?.Invoke(newValue));

    /// <summary>Identifies <see cref="Orientation"/>.</summary>
    public static readonly MewProperty<Orientation> OrientationProperty =
        MewProperty<Orientation>.Register<ColorAlphaSlider>(nameof(Orientation), Orientation.Horizontal,
            MewPropertyOptions.AffectsLayout | MewPropertyOptions.AffectsRender);

    static ColorAlphaSlider()
    {
        FocusableProperty.OverrideDefaultValue<ColorAlphaSlider>(true);
    }

    /// <summary>Gets or sets the color the track fades; its own alpha is not shown.</summary>
    public Color Color
    {
        get => GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    /// <summary>Gets or sets the picked alpha, from 0 (transparent) to 255 (opaque).</summary>
    public byte Alpha
    {
        get => GetValue(AlphaProperty);
        set => SetValue(AlphaProperty, value);
    }

    /// <summary>Raised when <see cref="Alpha"/> changes.</summary>
    public event Action<byte>? AlphaChanged;

    /// <summary>
    /// Gets or sets the slider orientation. Vertical sliders map the top of the track to
    /// fully opaque (alpha = 255) and the bottom to fully transparent (alpha = 0).
    /// </summary>
    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    protected override Size MeasureContent(Size availableSize)
    {
        if (Orientation == Orientation.Horizontal)
        {
            double w = double.IsPositiveInfinity(availableSize.Width)
                ? NaturalLength
                : Math.Min(NaturalLength, availableSize.Width);
            return new Size(w, ContentThickness);
        }
        else
        {
            double h = double.IsPositiveInfinity(availableSize.Height)
                ? NaturalLength
                : Math.Min(NaturalLength, availableSize.Height);
            return new Size(ContentThickness, h);
        }
    }

    protected override void OnRender(IGraphicsContext context)
    {
        base.OnRender(context);

        var bounds = Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        double trackPad = ThumbRadius + ThumbOutlinePad;
        Rect trackRect;
        Point gradStart, gradEnd;
        if (Orientation == Orientation.Horizontal)
        {
            double trackY = bounds.Y + (bounds.Height - TrackThicknessDip) / 2;
            double trackX = bounds.X + trackPad;
            double trackW = Math.Max(0, bounds.Width - trackPad * 2);
            trackRect = new Rect(trackX, trackY, trackW, TrackThicknessDip);
            // transparent (t=0) on the left, opaque (t=1) on the right.
            gradStart = new Point(trackRect.X, trackRect.Y);
            gradEnd = new Point(trackRect.Right, trackRect.Y);
        }
        else
        {
            double trackX = bounds.X + (bounds.Width - TrackThicknessDip) / 2;
            double trackY = bounds.Y + trackPad;
            double trackH = Math.Max(0, bounds.Height - trackPad * 2);
            trackRect = new Rect(trackX, trackY, TrackThicknessDip, trackH);
            // transparent (t=0) at the bottom, opaque (t=1) at the top.
            gradStart = new Point(trackRect.X, trackRect.Bottom);
            gradEnd = new Point(trackRect.X, trackRect.Y);
        }

        double radius = TrackThicknessDip / 2;

        context.Save();
        context.SetClipRoundedRect(trackRect, radius, radius);
        AlphaCheckerboard.Fill(context, trackRect, Theme.IsDark);

        var baseColor = Color.FromRgb(Color.R, Color.G, Color.B);
        if (_cachedGradientBrush == null || _cachedGradientBaseColor != baseColor ||
            _cachedGradientStart != gradStart || _cachedGradientEnd != gradEnd)
        {
            var opaque = Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B);
            var transparent = Color.FromArgb(0, baseColor.R, baseColor.G, baseColor.B);
            var stops = new[] { new GradientStop(0, transparent), new GradientStop(1, opaque) };
            _cachedGradientBrush = new LinearGradientBrush(gradStart, gradEnd, stops);
            _cachedGradientBaseColor = baseColor;
            _cachedGradientStart = gradStart;
            _cachedGradientEnd = gradEnd;
        }

        context.FillRectangle(trackRect, _cachedGradientBrush!);
        context.Restore();

        double alphaFraction = Alpha / 255.0;
        double thumbCx, thumbCy;
        if (Orientation == Orientation.Horizontal)
        {
            thumbCx = trackRect.X + trackRect.Width * alphaFraction;
            thumbCy = trackRect.Y + trackRect.Height / 2;
        }
        else
        {
            thumbCx = trackRect.X + trackRect.Width / 2;
            thumbCy = trackRect.Bottom - trackRect.Height * alphaFraction;
        }

        DrawMarker(context, thumbCx, thumbCy, ThumbRadius);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!IsEffectivelyEnabled || e.Button != MouseButton.Left || e.Handled)
            return;

        Focus();
        BeginCapture();
        // Only a held capture delivers the release that ends the drag.
        _isDragging = IsMouseCaptured;
        UpdateAlphaFromPosition(TransformFromRoot(e.Position));
        e.Handled = true;
    }

    private protected override void OnMouseMoveCore(ref PointerInput input)
    {
        base.OnMouseMoveCore(ref input);
        if (!_isDragging || !IsMouseCaptured || !input.LeftButton)
            return;

        UpdateAlphaFromPosition(TransformFromRoot(input.Position));
        input.Handled = true;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButton.Left || !_isDragging) return;
        _isDragging = false;
        EndCapture();
        e.Handled = true;
    }

    protected override void OnMewPropertyChanged(MewProperty property)
    {
        base.OnMewPropertyChanged(property);

        // A capture taken away never delivers the release that would end the drag.
        if (property == IsMouseCapturedProperty && !IsMouseCaptured)
        {
            _isDragging = false;
        }
    }

    private void UpdateAlphaFromPosition(Point pos)
    {
        var bounds = Bounds;
        double trackPad = ThumbRadius + ThumbOutlinePad;
        double alphaFraction;
        if (Orientation == Orientation.Horizontal)
        {
            double trackX = bounds.X + trackPad;
            double trackW = Math.Max(1, bounds.Width - trackPad * 2);
            alphaFraction = Math.Clamp((pos.X - trackX) / trackW, 0, 1);
        }
        else
        {
            double trackY = bounds.Y + trackPad;
            double trackH = Math.Max(1, bounds.Height - trackPad * 2);
            alphaFraction = Math.Clamp(1 - (pos.Y - trackY) / trackH, 0, 1);
        }

        CommitTargetValue(AlphaProperty, (byte)Math.Round(alphaFraction * 255));
    }

    private static void DrawMarker(IGraphicsContext context, double cx, double cy, double r)
    {
        context.DrawEllipse(new Rect(cx - r - 1, cy - r - 1, (r + 1) * 2, (r + 1) * 2),
            Color.FromArgb(180, 0, 0, 0), 1.5);
        context.DrawEllipse(new Rect(cx - r, cy - r, r * 2, r * 2),
            Color.FromRgb(255, 255, 255), 2);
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
}
