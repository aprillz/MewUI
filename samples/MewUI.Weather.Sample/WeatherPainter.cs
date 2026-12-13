using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Weather.Sample;

/// <summary>Draws the weather symbols as vector shapes inside a square box.</summary>
public static class WeatherPainter
{
    private static readonly StrokeStyle RoundStroke = new() { LineCap = StrokeLineCap.Round, LineJoin = StrokeLineJoin.Round, MiterLimit = 10 };

    private static readonly Color SunCore = Color.FromRgb(255, 214, 90);
    private static readonly Color SunEdge = Color.FromRgb(255, 170, 40);
    private static readonly Color MoonColor = Color.FromRgb(236, 230, 200);
    private static readonly Color CloudTop = Color.FromRgb(250, 252, 255);
    private static readonly Color CloudBottom = Color.FromRgb(196, 206, 222);
    private static readonly Color BackCloudTop = Color.FromRgb(176, 188, 206);
    private static readonly Color BackCloudBottom = Color.FromRgb(132, 146, 168);
    private static readonly Color RainColor = Color.FromRgb(110, 182, 255);
    private static readonly Color BoltColor = Color.FromRgb(255, 206, 64);

    public static void Draw(IGraphicsContext context, Rect box, Condition condition, bool isNight)
    {
        double size = Math.Min(box.Width, box.Height);
        double left = box.X + (box.Width - size) / 2;
        double top = box.Y + (box.Height - size) / 2;

        switch (condition)
        {
            case Condition.Clear:
                if (isNight)
                {
                    Moon(context, left + size * 0.5, top + size * 0.5, size * 0.3);
                }
                else
                {
                    Sun(context, left + size * 0.5, top + size * 0.5, size * 0.2);
                }
                break;

            case Condition.PartlyCloudy:
                if (isNight)
                {
                    Moon(context, left + size * 0.36, top + size * 0.34, size * 0.22);
                }
                else
                {
                    Sun(context, left + size * 0.36, top + size * 0.34, size * 0.14);
                }
                Cloud(context, left + size * 0.2, top + size * 0.28, size * 0.8, CloudTop, CloudBottom);
                break;

            case Condition.Cloudy:
                Cloud(context, left + size * 0.28, top + size * 0.1, size * 0.68, BackCloudTop, BackCloudBottom);
                Cloud(context, left + size * 0.04, top + size * 0.26, size * 0.82, CloudTop, CloudBottom);
                break;

            case Condition.Rain:
                Cloud(context, left + size * 0.06, top + size * 0.02, size * 0.88, CloudTop, CloudBottom);
                Rain(context, left, top, size);
                break;

            case Condition.Thunder:
                Cloud(context, left + size * 0.06, top + size * 0.02, size * 0.88, CloudTop, CloudBottom);
                Bolt(context, left, top, size);
                break;

            case Condition.Snow:
                Cloud(context, left + size * 0.06, top + size * 0.02, size * 0.88, CloudTop, CloudBottom);
                Snow(context, left, top, size);
                break;
        }
    }

    public static void Sun(IGraphicsContext context, double centerX, double centerY, double radius)
    {
        var rayPen = new Pen(SunEdge, Math.Max(1, radius * 0.28), RoundStroke);
        for (int index = 0; index < 8; index++)
        {
            double angle = index * Math.PI / 4;
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            context.DrawLine(
                new Point(centerX + cos * radius * 1.45, centerY + sin * radius * 1.45),
                new Point(centerX + cos * radius * 1.9, centerY + sin * radius * 1.9),
                rayPen);
        }

        var body = new Rect(centerX - radius, centerY - radius, radius * 2, radius * 2);
        var brush = new RadialGradientBrush(
            new Point(centerX, centerY),
            new Point(centerX - radius * 0.3, centerY - radius * 0.3),
            radius,
            radius,
            [new GradientStop(0, SunCore), new GradientStop(1, SunEdge)]);
        context.FillEllipse(body, brush);
    }

    public static void Moon(IGraphicsContext context, double centerX, double centerY, double radius)
    {
        // The crescent is the part of the disc the offset disc does not cover, traced as one outline.
        double offsetX = radius * 0.55;
        double offsetY = -radius * 0.4;
        const int STEPS = 48;
        var path = new PathGeometry();
        bool started = false;
        for (int index = 0; index <= STEPS; index++)
        {
            double angle = 2 * Math.PI * index / STEPS;
            double pointX = centerX + Math.Cos(angle) * radius;
            double pointY = centerY + Math.Sin(angle) * radius;
            double fromInnerX = pointX - (centerX + offsetX);
            double fromInnerY = pointY - (centerY + offsetY);
            if (fromInnerX * fromInnerX + fromInnerY * fromInnerY < radius * radius)
            {
                continue;
            }

            if (started)
            {
                path.LineTo(pointX, pointY);
            }
            else
            {
                path.MoveTo(pointX, pointY);
                started = true;
            }
        }

        for (int index = STEPS; index >= 0; index--)
        {
            double angle = 2 * Math.PI * index / STEPS;
            double pointX = centerX + offsetX + Math.Cos(angle) * radius;
            double pointY = centerY + offsetY + Math.Sin(angle) * radius;
            double fromOuterX = pointX - centerX;
            double fromOuterY = pointY - centerY;
            if (fromOuterX * fromOuterX + fromOuterY * fromOuterY <= radius * radius)
            {
                path.LineTo(pointX, pointY);
            }
        }

        path.Close();
        context.FillPath(path, MoonColor);
    }

    /// <summary>A cloud whose box is <paramref name="width"/> wide and 0.66 of it tall.</summary>
    public static void Cloud(IGraphicsContext context, double left, double top, double width, Color topColor, Color bottomColor)
    {
        var brush = new LinearGradientBrush(
            new Point(left, top),
            new Point(left, top + width * 0.66),
            [new GradientStop(0.2, topColor), new GradientStop(1, bottomColor)]);

        void Puff(double centerX, double centerY, double radius)
            => context.FillEllipse(new Rect(left + (centerX - radius) * width, top + (centerY - radius) * width, radius * 2 * width, radius * 2 * width), brush);

        Puff(0.56, 0.34, 0.24);
        Puff(0.31, 0.44, 0.17);
        Puff(0.77, 0.46, 0.15);
        context.FillRoundedRectangle(
            new Rect(left + 0.14 * width, top + 0.42 * width, 0.78 * width, 0.19 * width),
            0.095 * width,
            0.095 * width,
            brush);
    }

    private static void Rain(IGraphicsContext context, double left, double top, double size)
    {
        var pen = new Pen(RainColor, Math.Max(1, size * 0.065), RoundStroke);
        for (int index = 0; index < 3; index++)
        {
            double startX = left + size * (0.32 + index * 0.18);
            double startY = top + size * 0.66;
            context.DrawLine(new Point(startX, startY), new Point(startX - size * 0.06, startY + size * 0.2), pen);
        }
    }

    private static void Snow(IGraphicsContext context, double left, double top, double size)
    {
        double radius = Math.Max(1, size * 0.045);
        (double X, double Y)[] flakes = [(0.3, 0.72), (0.5, 0.8), (0.7, 0.72), (0.4, 0.92), (0.6, 0.92)];
        foreach (var (flakeX, flakeY) in flakes)
        {
            context.FillEllipse(new Rect(left + size * flakeX - radius, top + size * flakeY - radius, radius * 2, radius * 2), Color.White);
        }
    }

    private static void Bolt(IGraphicsContext context, double left, double top, double size)
    {
        var path = new PathGeometry();
        path.MoveTo(left + size * 0.54, top + size * 0.5);
        path.LineTo(left + size * 0.38, top + size * 0.76);
        path.LineTo(left + size * 0.5, top + size * 0.76);
        path.LineTo(left + size * 0.42, top + size * 0.98);
        path.LineTo(left + size * 0.66, top + size * 0.68);
        path.LineTo(left + size * 0.53, top + size * 0.68);
        path.LineTo(left + size * 0.62, top + size * 0.5);
        path.Close();
        context.FillPath(path, BoltColor);
    }

    /// <summary>The color a temperature is shown with on the range bars, cold blue through hot red.</summary>
    public static Color TemperatureColor(double celsius)
    {
        (double Degrees, Color Color)[] scale =
        [
            (-10, Color.FromRgb(120, 150, 255)),
            (2, Color.FromRgb(90, 196, 240)),
            (10, Color.FromRgb(110, 220, 170)),
            (16, Color.FromRgb(236, 216, 90)),
            (23, Color.FromRgb(255, 160, 60)),
            (32, Color.FromRgb(255, 92, 72)),
        ];

        if (celsius <= scale[0].Degrees)
        {
            return scale[0].Color;
        }

        for (int index = 1; index < scale.Length; index++)
        {
            if (celsius <= scale[index].Degrees)
            {
                var (fromDegrees, fromColor) = scale[index - 1];
                var (toDegrees, toColor) = scale[index];
                return fromColor.Lerp(toColor, (celsius - fromDegrees) / (toDegrees - fromDegrees));
            }
        }

        return scale[^1].Color;
    }
}
