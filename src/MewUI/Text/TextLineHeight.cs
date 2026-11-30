namespace Aprillz.MewUI;

/// <summary>
/// The height of a line box: the natural height, a fixed height in DIPs, or a multiple of the font size.
/// </summary>
public readonly struct TextLineHeight : IEquatable<TextLineHeight>
{
    private enum Unit : byte
    {
        Auto,
        Absolute,
        Relative
    }

    private readonly double _value;
    private readonly Unit _unit;

    private TextLineHeight(double value, Unit unit)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "A line height must be finite and positive.");
        }

        _value = value;
        _unit = unit;
    }

    /// <summary>Gets the natural height of each line, which grows with its largest content.</summary>
    public static TextLineHeight Auto => default;

    /// <summary>Returns a fixed height in DIPs; an element that inherits it uses the same height at any font size.</summary>
    public static TextLineHeight Absolute(double dip) => new(dip, Unit.Absolute);

    /// <summary>Returns a multiple of the font size; an element that inherits it multiplies its own font size.</summary>
    public static TextLineHeight Relative(double fontSizeMultiple) => new(fontSizeMultiple, Unit.Relative);

    /// <summary>Returns the line box height in DIPs for a font size, or null for the natural height.</summary>
    public double? Resolve(double fontSize) => _unit switch
    {
        Unit.Absolute => _value,
        Unit.Relative => _value * fontSize,
        _ => null
    };

    /// <inheritdoc/>
    public bool Equals(TextLineHeight other) => _unit == other._unit && _value.Equals(other._value);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is TextLineHeight other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_value, _unit);

    public static bool operator ==(TextLineHeight left, TextLineHeight right) => left.Equals(right);

    public static bool operator !=(TextLineHeight left, TextLineHeight right) => !left.Equals(right);

    /// <inheritdoc/>
    public override string ToString() => _unit switch
    {
        Unit.Absolute => FormattableString.Invariant($"{_value}"),
        Unit.Relative => FormattableString.Invariant($"{_value}x"),
        _ => nameof(Auto)
    };
}
