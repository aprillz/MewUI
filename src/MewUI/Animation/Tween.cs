using System.Numerics;

namespace Aprillz.MewUI.Animation;

/// <summary>
/// Interpolation function that blends between two values; <paramref name="t"/> is the progress from 0 (<paramref name="from"/>) to 1 (<paramref name="to"/>).
/// </summary>
public delegate T LerpFunc<T>(T from, T to, double t);

/// <summary>
/// Interpolates a value between <see cref="From"/> and <see cref="To"/>
/// driven by an <see cref="AnimationClock"/>.
/// </summary>
public sealed class Tween<T>
{
    private readonly LerpFunc<T> _lerp;
    private AnimationClock? _clock;
    private T _currentValue;

    /// <summary>
    /// Initializes a tween between two values with the given interpolation function.
    /// </summary>
    public Tween(T from, T to, LerpFunc<T> lerp)
    {
        ArgumentNullException.ThrowIfNull(lerp);
        From = from;
        To = to;
        _lerp = lerp;
        _currentValue = from;
    }

    /// <summary>
    /// Gets or sets the start value.
    /// </summary>
    public T From { get; set; }

    /// <summary>
    /// Gets or sets the end value.
    /// </summary>
    public T To { get; set; }

    /// <summary>
    /// Gets the current interpolated value.
    /// </summary>
    public T CurrentValue => _currentValue;

    /// <summary>
    /// Occurs when a clock tick updates <see cref="CurrentValue"/>.
    /// </summary>
    public event Action<T>? ValueChanged;

    /// <summary>
    /// Binds this tween to a clock so each tick updates <see cref="CurrentValue"/>, replacing any earlier binding.
    /// </summary>
    public Tween<T> Bind(AnimationClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        Unbind();
        _clock = clock;
        _clock.TickCallback = OnClockTick;
        return this;
    }

    /// <summary>
    /// Unbinds from the currently connected clock.
    /// </summary>
    public void Unbind()
    {
        if (_clock == null)
        {
            return;
        }

        _clock.TickCallback = null;
        _clock = null;
    }

    private void OnClockTick(double progress)
    {
        _currentValue = _lerp(From, To, progress);
        ValueChanged?.Invoke(_currentValue);
    }
}

/// <summary>
/// Built-in interpolation functions for common types.
/// </summary>
public static class Lerp
{
    /// <summary>Linearly interpolates between two doubles.</summary>
    public static double Double(double a, double b, double t) => a + (b - a) * t;

    /// <summary>Linearly interpolates between two floats.</summary>
    public static float Float(float a, float b, double t) => (float)(a + (b - a) * t);

    /// <summary>
    /// Interpolates between two colors in premultiplied alpha, so a color fading to or from a transparent one
    /// keeps its own hue instead of passing through the transparent color's.
    /// </summary>
    public static Color Color(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        if (a.A == b.A)
        {
            return a.Lerp(b, t);
        }

        double alpha = a.A + (b.A - a.A) * t;
        if (alpha <= 0)
        {
            return new Color(0, b.R, b.G, b.B);
        }

        // Premultiplied channels interpolate linearly; dividing by the interpolated alpha returns straight color.
        double red = (a.R * a.A + (b.R * b.A - a.R * a.A) * t) / alpha;
        double green = (a.G * a.A + (b.G * b.A - a.G * a.A) * t) / alpha;
        double blue = (a.B * a.A + (b.B * b.A - a.B * a.A) * t) / alpha;
        return new Color(
            (byte)Math.Round(alpha),
            (byte)Math.Clamp(Math.Round(red), 0, 255),
            (byte)Math.Clamp(Math.Round(green), 0, 255),
            (byte)Math.Clamp(Math.Round(blue), 0, 255));
    }

    /// <summary>Linearly interpolates between two points.</summary>
    public static Point Point(Point a, Point b, double t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    /// <summary>Linearly interpolates between two thicknesses per side.</summary>
    public static Thickness Thickness(Thickness a, Thickness b, double t) =>
        new(Double(a.Left, b.Left, t),
            Double(a.Top, b.Top, t),
            Double(a.Right, b.Right, t),
            Double(a.Bottom, b.Bottom, t));

    /// <summary>Linearly interpolates between two vectors.</summary>
    public static Vector Vector(Vector a, Vector b, double t) =>
        new(Double(a.X, b.X, t), Double(a.Y, b.Y, t));

    /// <summary>Linearly interpolates between two sizes.</summary>
    public static Size Size(Size a, Size b, double t) =>
        new(Double(a.Width, b.Width, t), Double(a.Height, b.Height, t));

    /// <summary>Linearly interpolates between two rectangles per edge.</summary>
    public static Rect Rect(Rect a, Rect b, double t) =>
        new(Double(a.X, b.X, t), Double(a.Y, b.Y, t), Double(a.Width, b.Width, t), Double(a.Height, b.Height, t));

    /// <summary>Linearly interpolates between two corner radii per corner; a radius never goes below zero.</summary>
    public static CornerRadius CornerRadius(CornerRadius a, CornerRadius b, double t) =>
        new(Math.Max(0, Double(a.TopLeft, b.TopLeft, t)),
            Math.Max(0, Double(a.TopRight, b.TopRight, t)),
            Math.Max(0, Double(a.BottomRight, b.BottomRight, t)),
            Math.Max(0, Double(a.BottomLeft, b.BottomLeft, t)));

    /// <summary>Linearly interpolates between two matrices per element.</summary>
    public static Matrix3x2 Matrix(Matrix3x2 a, Matrix3x2 b, double t) => Matrix3x2.Lerp(a, b, (float)t);
}

/// <summary>
/// Registry of interpolation functions keyed by CLR type, used to animate property values.
/// </summary>
public static class TypeLerp
{
    private static readonly Dictionary<Type, Interpolator> _registry = new();

    // Resolve the registered type once. The animation can then hand its result directly to the typed slot.
    internal abstract class Interpolator
    {
        internal abstract object Interpolate(object from, object to, double progress);
        internal abstract void Apply(PropertyValueStore store, MewProperty property, object from, object to, double progress);
    }

    private sealed class Interpolator<T>(LerpFunc<T> lerp) : Interpolator
    {
        internal override object Interpolate(object from, object to, double progress)
            => lerp((T)from, (T)to, progress)!;

        internal override void Apply(PropertyValueStore store, MewProperty property, object from, object to, double progress)
            => store.UpdateAnimation((MewProperty<T>)property, lerp((T)from, (T)to, progress));
    }

    static TypeLerp()
    {
        Register<double>(Lerp.Double);
        Register<float>(Lerp.Float);
        Register<Color>(Lerp.Color);
        Register<Point>(Lerp.Point);
        Register<Thickness>(Lerp.Thickness);
        Register<Vector>(Lerp.Vector);
        Register<Size>(Lerp.Size);
        Register<Rect>(Lerp.Rect);
        Register<CornerRadius>(Lerp.CornerRadius);
        Register<Matrix3x2>(Lerp.Matrix);
    }

    /// <summary>
    /// Registers the interpolation function for <typeparamref name="T"/>, replacing any earlier one.
    /// </summary>
    public static void Register<T>(LerpFunc<T> lerp)
    {
        _registry[typeof(T)] = new Interpolator<T>(lerp);
    }

    /// <summary>
    /// Returns true if the type has a registered lerp function.
    /// </summary>
    public static bool CanLerp(Type type) => _registry.ContainsKey(type);

    /// <summary>
    /// Interpolates between two boxed values; returns <paramref name="to"/> when no function is registered for the type.
    /// </summary>
    public static object Interpolate(Type type, object from, object to, double t)
    {
        if (_registry.TryGetValue(type, out var lerp))
            return lerp.Interpolate(from, to, t);
        return to;
    }

    /// <summary>Resolves an interpolator once at the start of a transition.</summary>
    internal static Interpolator? GetInterpolator(Type type) => _registry.GetValueOrDefault(type);
}
