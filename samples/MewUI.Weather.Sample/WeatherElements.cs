using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Weather.Sample;

/// <summary>A weather symbol filling its square box.</summary>
public sealed class WeatherIcon : FrameworkElement
{
    public static readonly MewProperty<Condition> ConditionProperty =
        MewProperty<Condition>.Register<WeatherIcon>(nameof(Condition), Condition.Clear, MewPropertyOptions.AffectsRender);

    public static readonly MewProperty<bool> IsNightProperty =
        MewProperty<bool>.Register<WeatherIcon>(nameof(IsNight), false, MewPropertyOptions.AffectsRender);

    public WeatherIcon(double size)
    {
        Width = size;
        Height = size;
        IsHitTestVisible = false;
    }

    public Condition Condition
    {
        get => GetValue(ConditionProperty);
        set => SetValue(ConditionProperty, value);
    }

    public bool IsNight
    {
        get => GetValue(IsNightProperty);
        set => SetValue(IsNightProperty, value);
    }

    protected override void OnRender(IGraphicsContext context)
        => WeatherPainter.Draw(context, Bounds, Condition, IsNight);
}

/// <summary>Where one day's low and high sit within the week's range.</summary>
public readonly record struct TemperatureSpan(double WeekLow, double WeekHigh, double Low, double High, double? Current);

/// <summary>A thin track with the day's span colored by temperature, as on a forecast list.</summary>
public sealed class TemperatureRangeBar : FrameworkElement
{
    public static readonly MewProperty<TemperatureSpan> SpanProperty =
        MewProperty<TemperatureSpan>.Register<TemperatureRangeBar>(nameof(Span), default, MewPropertyOptions.AffectsRender);

    private const double TRACK_HEIGHT = 4;

    public TemperatureRangeBar()
    {
        Height = 10;
        IsHitTestVisible = false;
    }

    public TemperatureSpan Span
    {
        get => GetValue(SpanProperty);
        set => SetValue(SpanProperty, value);
    }

    protected override void OnRender(IGraphicsContext context)
    {
        var box = Bounds;
        var span = Span;
        double range = Math.Max(1, span.WeekHigh - span.WeekLow);
        double trackTop = box.Y + (box.Height - TRACK_HEIGHT) / 2;
        var track = new Rect(box.X, trackTop, box.Width, TRACK_HEIGHT);
        context.FillRoundedRectangle(track, TRACK_HEIGHT / 2, TRACK_HEIGHT / 2, Color.FromArgb(46, 255, 255, 255));

        double startX = box.X + box.Width * (span.Low - span.WeekLow) / range;
        double endX = box.X + box.Width * (span.High - span.WeekLow) / range;
        var filled = new Rect(startX, trackTop, Math.Max(TRACK_HEIGHT, endX - startX), TRACK_HEIGHT);
        var brush = new LinearGradientBrush(
            new Point(startX, 0),
            new Point(endX, 0),
            [
                new GradientStop(0, WeatherPainter.TemperatureColor(span.Low)),
                new GradientStop(0.5, WeatherPainter.TemperatureColor((span.Low + span.High) / 2)),
                new GradientStop(1, WeatherPainter.TemperatureColor(span.High)),
            ]);
        context.FillRoundedRectangle(filled, TRACK_HEIGHT / 2, TRACK_HEIGHT / 2, brush);

        if (span.Current is double current)
        {
            double dotX = box.X + box.Width * (Math.Clamp(current, span.WeekLow, span.WeekHigh) - span.WeekLow) / range;
            double centerY = box.Y + box.Height / 2;
            context.FillEllipse(new Rect(dotX - 4, centerY - 4, 8, 8), Color.FromArgb(150, 20, 26, 36));
            context.FillEllipse(new Rect(dotX - 3, centerY - 3, 6, 6), Color.White);
        }
    }
}

/// <summary>The UV scale from low to extreme with a marker at the current index.</summary>
public sealed class UvIndexBar : FrameworkElement
{
    public static readonly MewProperty<int> ValueProperty =
        MewProperty<int>.Register<UvIndexBar>(nameof(Value), 0, MewPropertyOptions.AffectsRender);

    private const double MAX_INDEX = 11;
    private const double TRACK_HEIGHT = 5;

    public UvIndexBar()
    {
        Height = 10;
        IsHitTestVisible = false;
    }

    public int Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected override void OnRender(IGraphicsContext context)
    {
        var box = Bounds;
        double trackTop = box.Y + (box.Height - TRACK_HEIGHT) / 2;
        var brush = new LinearGradientBrush(
            new Point(box.X, 0),
            new Point(box.Right, 0),
            [
                new GradientStop(0, Color.FromRgb(96, 210, 110)),
                new GradientStop(0.3, Color.FromRgb(240, 220, 70)),
                new GradientStop(0.55, Color.FromRgb(255, 150, 50)),
                new GradientStop(0.8, Color.FromRgb(240, 70, 80)),
                new GradientStop(1, Color.FromRgb(180, 90, 220)),
            ]);
        context.FillRoundedRectangle(new Rect(box.X, trackTop, box.Width, TRACK_HEIGHT), TRACK_HEIGHT / 2, TRACK_HEIGHT / 2, brush);

        double dotX = box.X + box.Width * Math.Clamp(Value / MAX_INDEX, 0, 1);
        double dotCenterX = Math.Clamp(dotX, box.X + 4, box.Right - 4);
        double centerY = box.Y + box.Height / 2;
        context.FillEllipse(new Rect(dotCenterX - 5, centerY - 5, 10, 10), Color.FromArgb(160, 20, 26, 36));
        context.FillEllipse(new Rect(dotCenterX - 3.5, centerY - 3.5, 7, 7), Color.White);
    }
}

/// <summary>The sun's day path between sunrise and sunset with a marker at the local time.</summary>
public readonly record struct SunDay(TimeOnly Sunrise, TimeOnly Sunset, TimeOnly Now);

public sealed class SunPathView : FrameworkElement
{
    public static readonly MewProperty<SunDay> DayProperty =
        MewProperty<SunDay>.Register<SunPathView>(nameof(Day), default, MewPropertyOptions.AffectsRender);

    private const int STEPS = 64;

    public SunPathView()
    {
        Height = 56;
        IsHitTestVisible = false;
    }

    public SunDay Day
    {
        get => GetValue(DayProperty);
        set => SetValue(DayProperty, value);
    }

    protected override void OnRender(IGraphicsContext context)
    {
        var box = Bounds;
        var day = Day;
        double horizonY = box.Y + box.Height * 0.62;
        double peak = box.Height * 0.55;
        double nightDip = box.Height * 0.3;

        // One full day across the width: the curve rises above the horizon between sunrise and sunset.
        double sunriseShare = day.Sunrise.ToTimeSpan().TotalHours / 24;
        double sunsetShare = day.Sunset.ToTimeSpan().TotalHours / 24;
        double nowShare = day.Now.ToTimeSpan().TotalHours / 24;

        double CurveY(double share)
        {
            if (share >= sunriseShare && share <= sunsetShare)
            {
                double phase = (share - sunriseShare) / (sunsetShare - sunriseShare);
                return horizonY - Math.Sin(phase * Math.PI) * peak;
            }
            else
            {
                double nightLength = 1 - (sunsetShare - sunriseShare);
                double sinceSunset = share > sunsetShare ? share - sunsetShare : share + 1 - sunsetShare;
                return horizonY + Math.Sin(sinceSunset / nightLength * Math.PI) * nightDip;
            }
        }

        Point PointAt(double share) => new(box.X + box.Width * share, CurveY(share));

        PathGeometry Trace(double fromShare, double toShare)
        {
            var path = new PathGeometry();
            path.MoveTo(PointAt(fromShare));
            for (int index = 1; index <= STEPS; index++)
            {
                path.LineTo(PointAt(fromShare + (toShare - fromShare) * index / STEPS));
            }

            return path;
        }

        var passed = Trace(0, nowShare);
        var ahead = Trace(nowShare, 1);

        context.DrawLine(new Point(box.X, horizonY), new Point(box.Right, horizonY), Color.FromArgb(70, 255, 255, 255), 1);
        context.DrawPath(passed, new Pen(Color.FromArgb(230, 255, 255, 255), 2));
        context.DrawPath(ahead, new Pen(Color.FromArgb(90, 255, 255, 255), 2));

        var sun = PointAt(nowShare);
        bool isUp = sun.Y <= horizonY;
        context.FillEllipse(new Rect(sun.X - 8, sun.Y - 8, 16, 16), Color.FromArgb(isUp ? (byte)70 : (byte)30, 255, 214, 90));
        context.FillEllipse(new Rect(sun.X - 5, sun.Y - 5, 10, 10), isUp ? Color.FromRgb(255, 214, 90) : Color.FromRgb(150, 160, 180));
    }
}

/// <summary>Small line symbols drawn in the text color: a map pin and a magnifier.</summary>
public enum LineSymbol
{
    Pin,
    Search,
    Calendar,
}

public sealed class LineIcon : FrameworkElement
{
    private readonly LineSymbol _symbol;
    private readonly Color _color;

    public LineIcon(LineSymbol symbol, double size, Color color)
    {
        _symbol = symbol;
        _color = color;
        Width = size;
        Height = size;
        IsHitTestVisible = false;
    }

    protected override void OnRender(IGraphicsContext context)
    {
        var box = Bounds;
        double size = Math.Min(box.Width, box.Height);
        double left = box.X + (box.Width - size) / 2;
        double top = box.Y + (box.Height - size) / 2;
        var color = _color;
        var pen = new Pen(color, Math.Max(1.2, size * 0.11), new StrokeStyle { LineCap = StrokeLineCap.Round, LineJoin = StrokeLineJoin.Round, MiterLimit = 10 });

        switch (_symbol)
        {
            case LineSymbol.Pin:
            {
                double centerX = left + size / 2;
                double headY = top + size * 0.38;
                double radius = size * 0.3;
                var tail = new PathGeometry();
                tail.MoveTo(centerX - radius * 0.87, headY + radius * 0.5);
                tail.LineTo(centerX, top + size * 0.95);
                tail.LineTo(centerX + radius * 0.87, headY + radius * 0.5);
                tail.Close();
                context.FillPath(tail, color);
                context.FillEllipse(new Rect(centerX - radius, headY - radius, radius * 2, radius * 2), color);
                double hole = size * 0.11;
                context.FillEllipse(new Rect(centerX - hole, headY - hole, hole * 2, hole * 2), Color.FromArgb(200, 40, 48, 62));
                break;
            }

            case LineSymbol.Search:
                context.DrawEllipse(new Rect(left + size * 0.12, top + size * 0.12, size * 0.56, size * 0.56), pen);
                context.DrawLine(new Point(left + size * 0.62, top + size * 0.62), new Point(left + size * 0.9, top + size * 0.9), pen);
                break;

            case LineSymbol.Calendar:
                context.DrawRoundedRectangle(new Rect(left + size * 0.12, top + size * 0.2, size * 0.76, size * 0.68), size * 0.1, size * 0.1, pen);
                context.DrawLine(new Point(left + size * 0.12, top + size * 0.42), new Point(left + size * 0.88, top + size * 0.42), pen);
                context.DrawLine(new Point(left + size * 0.34, top + size * 0.08), new Point(left + size * 0.34, top + size * 0.26), pen);
                context.DrawLine(new Point(left + size * 0.66, top + size * 0.08), new Point(left + size * 0.66, top + size * 0.26), pen);
                break;
        }
    }
}
