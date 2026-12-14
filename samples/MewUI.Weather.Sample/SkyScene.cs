using System.Diagnostics;

using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Weather.Sample;

/// <summary>The look of a sky as amounts, so two skies can be blended while the city changes.</summary>
public readonly record struct SkyLook(
    Color Top,
    Color Bottom,
    double Rain,
    double Snow,
    double Stars,
    double Clouds,
    double Sun,
    double Moon,
    double Fog,
    double Lightning,
    double Brightness)
{
    public static SkyLook For(Condition condition, bool isNight) => (condition, isNight) switch
    {
        (Condition.Clear, false) => new(Color.FromRgb(38, 98, 182), Color.FromRgb(104, 156, 214), 0, 0, 0, 0.15, 1, 0, 0.1, 0, 1),
        (Condition.Clear, true) => new(Color.FromRgb(8, 12, 32), Color.FromRgb(30, 40, 78), 0, 0, 1, 0, 0, 1, 0.05, 0, 0),
        (Condition.PartlyCloudy, false) => new(Color.FromRgb(52, 104, 176), Color.FromRgb(118, 158, 206), 0, 0, 0, 0.6, 0.7, 0, 0.25, 0, 0.8),
        (Condition.PartlyCloudy, true) => new(Color.FromRgb(16, 22, 42), Color.FromRgb(40, 50, 80), 0, 0, 0.6, 0.45, 0, 0.7, 0.15, 0, 0),
        (Condition.Cloudy, false) => new(Color.FromRgb(96, 108, 126), Color.FromRgb(62, 72, 88), 0, 0, 0, 1, 0, 0, 0.45, 0, 0.3),
        (Condition.Cloudy, true) => new(Color.FromRgb(32, 38, 50), Color.FromRgb(18, 22, 30), 0, 0, 0, 0.8, 0, 0, 0.3, 0, 0),
        (Condition.Rain, false) => new(Color.FromRgb(46, 56, 72), Color.FromRgb(96, 108, 126), 1, 0, 0, 0.8, 0, 0, 0.9, 0, 0.15),
        (Condition.Rain, true) => new(Color.FromRgb(36, 42, 54), Color.FromRgb(18, 22, 30), 1, 0, 0, 0.7, 0, 0, 0.45, 0, 0),
        (Condition.Thunder, false) => new(Color.FromRgb(62, 66, 84), Color.FromRgb(30, 32, 44), 1, 0, 0, 1, 0, 0, 0.5, 1, 0.05),
        (Condition.Thunder, true) => new(Color.FromRgb(26, 28, 40), Color.FromRgb(12, 14, 20), 1, 0, 0, 0.9, 0, 0, 0.4, 1, 0),
        (Condition.Snow, false) => new(Color.FromRgb(120, 134, 156), Color.FromRgb(76, 88, 108), 0, 1, 0, 0.8, 0, 0, 0.7, 0, 0.35),
        (Condition.Snow, true) => new(Color.FromRgb(40, 48, 64), Color.FromRgb(22, 28, 40), 0, 1, 0, 0.7, 0, 0, 0.5, 0, 0),
        _ => new(Color.FromRgb(60, 70, 90), Color.FromRgb(30, 36, 48), 0, 0, 0, 0.5, 0, 0, 0.3, 0, 0),
    };

    public SkyLook Lerp(SkyLook target, double share) => new(
        Top.Lerp(target.Top, share),
        Bottom.Lerp(target.Bottom, share),
        Blend(Rain, target.Rain, share),
        Blend(Snow, target.Snow, share),
        Blend(Stars, target.Stars, share),
        Blend(Clouds, target.Clouds, share),
        Blend(Sun, target.Sun, share),
        Blend(Moon, target.Moon, share),
        Blend(Fog, target.Fog, share),
        Blend(Lightning, target.Lightning, share),
        Blend(Brightness, target.Brightness, share));

    private static double Blend(double from, double to, double share) => from + (to - from) * share;
}

/// <summary>
/// The animated sky behind the window: gradient, mountains, clouds and fog, and rain, snow or stars,
/// with drops on the glass while it rains.
/// </summary>
/// <remarks>
/// The sky is three stacked layers so the parts that hold still are cached as bitmaps: the backdrop
/// (gradient, stars, sun or moon, mountains), the moving weather (clouds, fog, rain, snow, sliding drops)
/// and the drops resting on the glass. Only the moving layer redraws on every tick.
/// </remarks>
public sealed class SkyScene : Grid
{
    private const double FADE_SECONDS = 0.9;
    private const int STREAK_COUNT = 170;
    private const int DROP_COUNT = 120;
    private const int FLAKE_COUNT = 150;
    private const int STAR_COUNT = 140;
    private const int CLOUD_COUNT = 7;

    private struct Streak
    {
        public double X, Y, Speed, Length, Alpha;
    }

    private struct GlassDrop
    {
        public double X, Y, Radius, SlideSpeed;
    }

    private struct Flake
    {
        public double X, Y, Speed, Radius, SwayPhase, SwayWidth;
    }

    private struct Star
    {
        public double X, Y, Radius, Phase, Rate;
    }

    private struct CloudBank
    {
        public double X, Y, Width, Height, Speed;
    }

    private readonly Random _random = new(7);
    private readonly Streak[] _streaks = new Streak[STREAK_COUNT];
    private readonly GlassDrop[] _drops = new GlassDrop[DROP_COUNT];
    private readonly Flake[] _flakes = new Flake[FLAKE_COUNT];
    private readonly Star[] _stars = new Star[STAR_COUNT];
    private readonly CloudBank[] _clouds = new CloudBank[CLOUD_COUNT];

    private SkyLook _from;
    private SkyLook _to;
    private SkyLook _look;
    private double _fadeElapsed = FADE_SECONDS;

    private AnimationClock? _clock;
    private long _lastTimestamp;
    private double _time;
    private double _flash;
    private double _nextFlash = 4;

    private Size _ridgeSize;
    private PathGeometry? _farRidge;
    private PathGeometry? _midRidge;
    private PathGeometry? _nearRidge;

    private readonly SkyLayer _backdropLayer;
    private readonly SkyLayer _weatherLayer;
    private readonly SkyLayer _glassLayer;
    private bool _flashShown;

    public SkyScene()
    {
        IsHitTestVisible = false;
        _look = _from = _to = SkyLook.For(Condition.Rain, false);
        Seed();

        _backdropLayer = new SkyLayer(RenderBackdrop) { CacheMode = new BitmapCache() };
        _weatherLayer = new SkyLayer(RenderWeather);
        _glassLayer = new SkyLayer(RenderGlass) { CacheMode = new BitmapCache() };
        AddRange(_backdropLayer, _weatherLayer, _glassLayer);
    }

    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);
        _attached = newRoot != null;
        if (newRoot != null)
        {
            Start();
        }
        else
        {
            Stop();
        }
    }

    /// <summary>Whether the weather moves and skies fade into each other; a still sky draws only when it changes.</summary>
    public bool Animated
    {
        get => _animated;
        set
        {
            _animated = value;
            if (!value)
            {
                Stop();
                _look = _to;
                _fadeElapsed = FADE_SECONDS;
                InvalidateLayers();
            }
            else if (_attached)
            {
                Start();
            }
        }
    }

    private bool _animated = true;
    private bool _attached;

    /// <summary>The share of brightness of the current sky, 0 for a dark sky and 1 for a bright day.</summary>
    public double Brightness => _to.Brightness;

    public void ShowSky(Condition condition, bool isNight, bool animate = true)
    {
        _from = _look;
        _to = SkyLook.For(condition, isNight);
        animate &= Animated;
        _fadeElapsed = animate ? 0 : FADE_SECONDS;
        if (!animate)
        {
            _look = _to;
        }

        InvalidateLayers();
    }

    private void InvalidateLayers()
    {
        _backdropLayer.InvalidateVisual();
        _weatherLayer.InvalidateVisual();
        _glassLayer.InvalidateVisual();
    }

    private void Seed()
    {
        for (int index = 0; index < STREAK_COUNT; index++)
        {
            _streaks[index] = NewStreak(_random.NextDouble());
        }

        for (int index = 0; index < DROP_COUNT; index++)
        {
            _drops[index] = NewDrop(_random.NextDouble());
        }

        for (int index = 0; index < FLAKE_COUNT; index++)
        {
            _flakes[index] = new Flake
            {
                X = _random.NextDouble(),
                Y = _random.NextDouble(),
                Speed = 0.03 + _random.NextDouble() * 0.05,
                Radius = 1 + _random.NextDouble() * 2.4,
                SwayPhase = _random.NextDouble() * Math.PI * 2,
                SwayWidth = 6 + _random.NextDouble() * 18,
            };
        }

        for (int index = 0; index < STAR_COUNT; index++)
        {
            _stars[index] = new Star
            {
                X = _random.NextDouble(),
                Y = Math.Pow(_random.NextDouble(), 1.6) * 0.62,
                Radius = 0.5 + Math.Pow(_random.NextDouble(), 3) * 1.6,
                Phase = _random.NextDouble() * Math.PI * 2,
                Rate = 0.6 + _random.NextDouble() * 2.2,
            };
        }

        for (int index = 0; index < CLOUD_COUNT; index++)
        {
            _clouds[index] = new CloudBank
            {
                X = _random.NextDouble() * 1.4 - 0.2,
                Y = 0.04 + _random.NextDouble() * 0.36,
                Width = 0.35 + _random.NextDouble() * 0.45,
                Height = 0.1 + _random.NextDouble() * 0.12,
                Speed = 0.004 + _random.NextDouble() * 0.01,
            };
        }
    }

    private Streak NewStreak(double y) => new()
    {
        X = _random.NextDouble() * 1.2,
        Y = y,
        Speed = 0.9 + _random.NextDouble() * 0.7,
        Length = 18 + _random.NextDouble() * 26,
        Alpha = 0.12 + _random.NextDouble() * 0.22,
    };

    private GlassDrop NewDrop(double y)
    {
        double radius = 2 + Math.Pow(_random.NextDouble(), 1.4) * 9;
        return new GlassDrop
        {
            X = _random.NextDouble(),
            Y = y,
            Radius = radius,
            SlideSpeed = radius > 5.5 && _random.NextDouble() < 0.5 ? 0.01 + _random.NextDouble() * 0.04 : 0,
        };
    }

    private void Start()
    {
        if (_clock != null || !Animated)
        {
            return;
        }

        _lastTimestamp = Stopwatch.GetTimestamp();
        _clock = new AnimationClock(TimeSpan.FromSeconds(1)) { RepeatCount = -1 };
        _clock.TickCallback = OnTick;
        _clock.Start();
    }

    private void Stop()
    {
        if (_clock == null)
        {
            return;
        }

        _clock.TickCallback = null;
        _clock.Stop();
        _clock = null;
    }

    private void OnTick(double _)
    {
        long now = Stopwatch.GetTimestamp();
        double elapsed = Stopwatch.GetElapsedTime(_lastTimestamp, now).TotalSeconds;
        _lastTimestamp = now;
        if (elapsed <= 0 || elapsed > 0.25)
        {
            elapsed = 1.0 / 60;
        }

        _time += elapsed;
        bool fading = _fadeElapsed < FADE_SECONDS;
        if (fading)
        {
            _fadeElapsed = Math.Min(FADE_SECONDS, _fadeElapsed + elapsed);
            double share = _fadeElapsed / FADE_SECONDS;
            _look = _from.Lerp(_to, share * share * (3 - 2 * share));
        }

        bool restingDropAdded = Advance(elapsed);
        _weatherLayer.InvalidateVisual();

        // Stars twinkle, so a starry backdrop redraws with the weather.
        if (fading || _look.Stars > 0.01)
        {
            _backdropLayer.InvalidateVisual();
        }

        // The flash is drawn over the glass, so the glass redraws while it fades and once more to clear it.
        bool flashShown = _flash > 0 && _look.Lightning > 0;
        if (fading || restingDropAdded || flashShown || _flashShown)
        {
            _glassLayer.InvalidateVisual();
        }

        _flashShown = flashShown;
    }

    /// <summary>Moves everything that falls or drifts, and returns true when a new resting drop appeared on the glass.</summary>
    private bool Advance(double elapsed)
    {
        bool restingDropAdded = false;
        double height = Math.Max(1, Bounds.Height);
        for (int index = 0; index < STREAK_COUNT; index++)
        {
            ref var streak = ref _streaks[index];
            streak.Y += streak.Speed * elapsed;
            if (streak.Y > 1.1)
            {
                streak = NewStreak(-0.1 - _random.NextDouble() * 0.1);
            }
        }

        for (int index = 0; index < DROP_COUNT; index++)
        {
            ref var drop = ref _drops[index];
            if (drop.SlideSpeed > 0)
            {
                drop.Y += drop.SlideSpeed * elapsed;
                if (drop.Y > 1.05)
                {
                    drop = NewDrop(-0.02);
                    restingDropAdded |= drop.SlideSpeed <= 0;
                }
            }
        }

        for (int index = 0; index < FLAKE_COUNT; index++)
        {
            ref var flake = ref _flakes[index];
            flake.Y += flake.Speed * elapsed * (600 / height);
            if (flake.Y > 1.05)
            {
                flake.Y = -0.05;
                flake.X = _random.NextDouble();
            }
        }

        for (int index = 0; index < CLOUD_COUNT; index++)
        {
            ref var cloud = ref _clouds[index];
            cloud.X += cloud.Speed * elapsed;
            if (cloud.X > 1.2)
            {
                cloud.X = -0.2 - cloud.Width;
            }
        }

        _flash = Math.Max(0, _flash - elapsed * 2.6);
        if (_look.Lightning > 0.5)
        {
            _nextFlash -= elapsed;
            if (_nextFlash <= 0)
            {
                _flash = 0.55 + _random.NextDouble() * 0.35;
                _nextFlash = 5 + _random.NextDouble() * 7;
            }
        }

        return restingDropAdded;
    }

    private void RenderBackdrop(IGraphicsContext context, Rect box)
    {
        var look = _look;
        context.FillRectangle(box, new LinearGradientBrush(
            new Point(box.X, box.Y),
            new Point(box.X, box.Bottom),
            [new GradientStop(0, look.Top), new GradientStop(1, look.Bottom)]));

        DrawStars(context, box, look);
        DrawSunAndMoon(context, box, look);
        DrawRidges(context, box, look);
    }

    private void RenderWeather(IGraphicsContext context, Rect box)
    {
        var look = _look;
        DrawClouds(context, box, look);
        DrawFog(context, box, look);
        DrawRain(context, box, look);
        DrawSnow(context, box, look);
        DrawDrops(context, box, look, sliding: true);
    }

    private void RenderGlass(IGraphicsContext context, Rect box)
    {
        var look = _look;
        DrawDrops(context, box, look, sliding: false);
        if (_flash > 0 && look.Lightning > 0)
        {
            context.FillRectangle(box, Color.FromArgb((byte)(Math.Clamp(_flash * look.Lightning, 0, 1) * 150), 220, 228, 255));
        }
    }

    private void DrawStars(IGraphicsContext context, Rect box, SkyLook look)
    {
        if (look.Stars <= 0.01)
        {
            return;
        }

        for (int index = 0; index < STAR_COUNT; index++)
        {
            ref readonly var star = ref _stars[index];
            double twinkle = 0.55 + 0.45 * Math.Sin(_time * star.Rate + star.Phase);
            byte alpha = (byte)(Math.Clamp(look.Stars * twinkle, 0, 1) * 230);
            double radius = star.Radius;
            context.FillEllipse(
                new Rect(box.X + star.X * box.Width - radius, box.Y + star.Y * box.Height - radius, radius * 2, radius * 2),
                Color.FromArgb(alpha, 255, 255, 255));
        }
    }

    private static void DrawSunAndMoon(IGraphicsContext context, Rect box, SkyLook look)
    {
        double centerX = box.X + box.Width * 0.8;
        double centerY = box.Y + box.Height * 0.16;

        if (look.Sun > 0.01)
        {
            double glow = Math.Max(box.Width, box.Height) * 0.4;
            context.FillEllipse(
                new Rect(centerX - glow, centerY - glow, glow * 2, glow * 2),
                new RadialGradientBrush(
                    new Point(centerX, centerY),
                    new Point(centerX, centerY),
                    glow,
                    glow,
                    SunGlowStops(look.Sun)));

            // The disc matches the moon's size, so day and night mark the same place in the sky.
            const double DISC_RADIUS = 26;
            double halo = DISC_RADIUS * 1.3;
            context.FillEllipse(
                new Rect(centerX - halo, centerY - halo, halo * 2, halo * 2),
                new RadialGradientBrush(
                    new Point(centerX, centerY),
                    new Point(centerX, centerY),
                    halo,
                    halo,
                    [
                        new GradientStop(DISC_RADIUS / halo, Color.FromArgb((byte)(look.Sun * 230), 255, 250, 210)),
                        new GradientStop(1, Color.FromArgb(0, 255, 240, 170)),
                    ]));
            context.FillEllipse(
                new Rect(centerX - DISC_RADIUS, centerY - DISC_RADIUS, DISC_RADIUS * 2, DISC_RADIUS * 2),
                Color.FromArgb((byte)(look.Sun * 255), 255, 248, 186));
        }

        if (look.Moon > 0.01)
        {
            double glow = 150;
            context.FillEllipse(
                new Rect(centerX - glow, centerY - glow, glow * 2, glow * 2),
                new RadialGradientBrush(
                    new Point(centerX, centerY),
                    new Point(centerX, centerY),
                    glow,
                    glow,
                    [
                        new GradientStop(0, Color.FromArgb((byte)(look.Moon * 70), 200, 210, 255)),
                        new GradientStop(1, Color.FromArgb(0, 200, 210, 255)),
                    ]));
            context.Save();
            context.GlobalAlpha = (float)look.Moon;
            WeatherPainter.Moon(context, centerX, centerY, 26);
            context.Restore();
        }
    }

    /// <summary>Stops that trace a curved falloff: a bright core that drops fast, over a faint wide tail.</summary>
    private static GradientStop[] SunGlowStops(double strength)
    {
        // Gradients blend linearly between stops, so the curve is sampled, denser near the centre where it bends most.
        const int STOP_COUNT = 12;
        var stops = new GradientStop[STOP_COUNT];
        for (int index = 0; index < STOP_COUNT; index++)
        {
            double offset = Math.Pow(index / (double)(STOP_COUNT - 1), 2);
            double core = 0.62 * Math.Exp(-offset / 0.06);
            double tail = 0.38 * (1 - offset) * (1 - offset);
            double warmth = Math.Min(offset / 0.12, 1);
            stops[index] = new GradientStop(
                offset,
                Color.FromArgb(
                    (byte)Math.Round(strength * 245 * (core + tail)),
                    255,
                    (byte)Math.Round(236 - (16 * warmth)),
                    (byte)Math.Round(180 - (30 * warmth))));
        }

        return stops;
    }

    private void DrawRidges(IGraphicsContext context, Rect box, SkyLook look)
    {
        if (_ridgeSize != box.Size || _farRidge == null)
        {
            _ridgeSize = box.Size;
            _farRidge = Ridge(box, 0.58, 0.12, 1.3, 11);
            _midRidge = Ridge(box, 0.7, 0.1, 2.1, 23);
            _nearRidge = Ridge(box, 0.82, 0.07, 3.4, 41);
        }

        var haze = look.Top.Lerp(Color.FromRgb(230, 236, 245), 0.2);
        context.FillPath(_farRidge, Mix(look.Bottom, haze, 0.55));
        context.FillPath(_midRidge!, Mix(look.Bottom, haze, 0.25));
        context.FillPath(_nearRidge!, Mix(look.Bottom, Color.FromRgb(8, 10, 16), 0.35));
    }

    /// <summary>Returns the brighter end of the sky, which lights clouds and fog so a sky that darkens upward keeps its bright band.</summary>
    private static Color LitEnd(SkyLook look) => Luma(look.Bottom) > Luma(look.Top) ? look.Bottom : look.Top;

    private static double Luma(Color color) => color.R * 0.299 + color.G * 0.587 + color.B * 0.114;

    private static Color Mix(Color from, Color to, double share)
    {
        var mixed = from.Lerp(to, share);
        return Color.FromArgb(255, mixed.R, mixed.G, mixed.B);
    }

    private static PathGeometry Ridge(Rect box, double baseShare, double amplitudeShare, double frequency, int seed)
    {
        var random = new Random(seed);
        double phaseA = random.NextDouble() * 10;
        double phaseB = random.NextDouble() * 10;
        double phaseC = random.NextDouble() * 10;
        double amplitude = box.Height * amplitudeShare;
        var path = new PathGeometry();
        path.MoveTo(box.X, box.Bottom);
        const int STEPS = 120;
        for (int index = 0; index <= STEPS; index++)
        {
            double share = (double)index / STEPS;
            double angle = share * Math.PI * 2 * frequency;
            // Folded sines give the sharp peaks of a mountain line rather than rolling hills.
            double shape = 0.55 * (1 - Math.Abs(Math.Sin(angle + phaseA)))
                + 0.3 * (1 - Math.Abs(Math.Sin(angle * 2.3 + phaseB)))
                + 0.15 * Math.Sin(angle * 5.7 + phaseC);
            path.LineTo(box.X + box.Width * share, box.Y + box.Height * baseShare - shape * amplitude);
        }

        path.LineTo(box.Right, box.Bottom);
        path.Close();
        return path;
    }

    private void DrawClouds(IGraphicsContext context, Rect box, SkyLook look)
    {
        if (look.Clouds <= 0.01)
        {
            return;
        }

        // Tint and strength follow brightness smoothly; a switch at one brightness flashes while day turns to night.
        double brightness = Math.Clamp(look.Brightness, 0, 1);
        var tint = LitEnd(look).Lerp(Color.FromRgb(210, 216, 226), 0.35).Lerp(Color.FromRgb(255, 255, 255), brightness);
        byte alpha = (byte)(look.Clouds * (90 + (30 * brightness)));
        for (int index = 0; index < CLOUD_COUNT; index++)
        {
            ref readonly var cloud = ref _clouds[index];
            double width = cloud.Width * box.Width;
            double height = cloud.Height * box.Height;
            double left = box.X + cloud.X * box.Width;
            double top = box.Y + cloud.Y * box.Height;
            var center = new Point(left + width / 2, top + height / 2);
            context.FillEllipse(
                new Rect(left, top, width, height),
                new RadialGradientBrush(
                    center,
                    center,
                    width / 2,
                    height / 2,
                    [
                        new GradientStop(0, Color.FromArgb(alpha, tint.R, tint.G, tint.B)),
                        new GradientStop(1, Color.FromArgb(0, tint.R, tint.G, tint.B)),
                    ]));
        }
    }

    private static void DrawFog(IGraphicsContext context, Rect box, SkyLook look)
    {
        if (look.Fog <= 0.01)
        {
            return;
        }

        var fog = LitEnd(look).Lerp(Color.FromRgb(225, 230, 238), 0.45);
        double bandTop = box.Y + box.Height * 0.4;
        context.FillRectangle(
            new Rect(box.X, bandTop, box.Width, box.Height * 0.5),
            new LinearGradientBrush(
                new Point(box.X, bandTop),
                new Point(box.X, bandTop + box.Height * 0.5),
                [
                    new GradientStop(0, Color.FromArgb(0, fog.R, fog.G, fog.B)),
                    new GradientStop(0.45, Color.FromArgb((byte)(look.Fog * 80), fog.R, fog.G, fog.B)),
                    new GradientStop(1, Color.FromArgb(0, fog.R, fog.G, fog.B)),
                ]));
    }

    private void DrawRain(IGraphicsContext context, Rect box, SkyLook look)
    {
        if (look.Rain <= 0.01)
        {
            return;
        }

        // Rain falls with a slight lean; the streak's top point trails behind its bottom.
        const double LEAN = 0.16;
        for (int index = 0; index < STREAK_COUNT; index++)
        {
            ref readonly var streak = ref _streaks[index];
            double bottomX = box.X + streak.X * box.Width - streak.Y * box.Height * LEAN;
            double bottomY = box.Y + streak.Y * box.Height;
            byte alpha = (byte)(streak.Alpha * look.Rain * 255);
            context.DrawLine(
                new Point(bottomX + streak.Length * LEAN, bottomY - streak.Length),
                new Point(bottomX, bottomY),
                Color.FromArgb(alpha, 210, 220, 235),
                1);
        }
    }

    private void DrawSnow(IGraphicsContext context, Rect box, SkyLook look)
    {
        if (look.Snow <= 0.01)
        {
            return;
        }

        for (int index = 0; index < FLAKE_COUNT; index++)
        {
            ref readonly var flake = ref _flakes[index];
            double centerX = box.X + flake.X * box.Width + Math.Sin(_time * 0.9 + flake.SwayPhase) * flake.SwayWidth;
            double centerY = box.Y + flake.Y * box.Height;
            byte alpha = (byte)(look.Snow * (120 + flake.Radius * 40));
            context.FillEllipse(
                new Rect(centerX - flake.Radius, centerY - flake.Radius, flake.Radius * 2, flake.Radius * 2),
                Color.FromArgb(alpha, 255, 255, 255));
        }
    }

    private void DrawDrops(IGraphicsContext context, Rect box, SkyLook look, bool sliding)
    {
        if (look.Rain <= 0.01)
        {
            return;
        }

        double strength = look.Rain;
        for (int index = 0; index < DROP_COUNT; index++)
        {
            ref readonly var drop = ref _drops[index];
            if (drop.SlideSpeed > 0 != sliding)
            {
                continue;
            }

            double centerX = box.X + drop.X * box.Width;
            double centerY = box.Y + drop.Y * box.Height;
            double radius = drop.Radius;
            double tall = drop.SlideSpeed > 0 ? radius * 1.18 : radius;

            // A drop on glass: a soft shadow under it, a faint lens, a bright rim at the bottom and a highlight on top.
            context.FillEllipse(
                new Rect(centerX - radius, centerY - tall + radius * 0.25, radius * 2, tall * 2),
                Color.FromArgb((byte)(strength * 60), 10, 14, 22));
            context.FillEllipse(
                new Rect(centerX - radius, centerY - tall, radius * 2, tall * 2),
                new RadialGradientBrush(
                    new Point(centerX, centerY + tall * 0.35),
                    new Point(centerX, centerY + tall * 0.35),
                    radius * 1.1,
                    tall * 1.1,
                    [
                        new GradientStop(0, Color.FromArgb((byte)(strength * 20), 255, 255, 255)),
                        new GradientStop(0.75, Color.FromArgb((byte)(strength * 40), 230, 236, 245)),
                        new GradientStop(1, Color.FromArgb((byte)(strength * 110), 245, 248, 255)),
                    ]));
            double highlight = radius * 0.32;
            context.FillEllipse(
                new Rect(centerX - radius * 0.45 - highlight / 2, centerY - tall * 0.55 - highlight / 2, highlight, highlight),
                Color.FromArgb((byte)(strength * 190), 255, 255, 255));
        }
    }

    /// <summary>One layer of the sky, clipped to its bounds and drawn by the scene.</summary>
    private sealed class SkyLayer : FrameworkElement
    {
        private readonly Action<IGraphicsContext, Rect> _render;

        public SkyLayer(Action<IGraphicsContext, Rect> render)
        {
            _render = render;
            IsHitTestVisible = false;
        }

        protected override void OnRender(IGraphicsContext context)
        {
            var box = Bounds;
            if (box.Width <= 0 || box.Height <= 0)
            {
                return;
            }

            context.Save();
            context.IntersectClip(box);
            _render(context, box);
            context.Restore();
        }
    }
}
