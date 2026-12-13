namespace Aprillz.MewUI.Weather.Sample;

public enum Condition
{
    Clear,
    PartlyCloudy,
    Cloudy,
    Rain,
    Thunder,
    Snow,
}

public sealed record DailyForecast(string Day, Condition Condition, int Low, int High, int PrecipitationPercent);

public sealed record HourlyForecast(string Label, Condition Condition, int Temperature, bool IsNight);

/// <summary>Sample weather for one city; the values are fixed, only the local clock is live.</summary>
public sealed class CityWeather
{
    public required string Name { get; init; }
    public required string TimeZoneId { get; init; }
    public required string WindowsTimeZoneId { get; init; }
    public bool IsMyLocation { get; init; }
    public required Condition Condition { get; init; }
    public required int Low { get; init; }
    public required int High { get; init; }
    public required string Summary { get; init; }
    public required string HourlyPattern { get; init; }
    public required DailyForecast[] NextDays { get; init; }
    public required int UvIndex { get; init; }
    public required TimeOnly Sunrise { get; init; }
    public required TimeOnly Sunset { get; init; }
    public required int WindSpeed { get; init; }
    public required int WindGust { get; init; }
    public required string WindDirection { get; init; }
    public required int Humidity { get; init; }
    public required int DewPoint { get; init; }
    public required int FeelsLikeOffset { get; init; }
    public required double VisibilityKm { get; init; }

    private TimeZoneInfo? _zone;

    public DateTime LocalNow => TimeZoneInfo.ConvertTime(DateTime.UtcNow, Zone);

    private TimeZoneInfo Zone => _zone ??= FindZone();

    public bool IsNight => IsNightAt(TimeOnly.FromDateTime(LocalNow));

    public string ConditionText => Condition switch
    {
        Condition.Clear => IsNight ? "Clear" : "Sunny",
        Condition.PartlyCloudy => "Partly Cloudy",
        Condition.Cloudy => "Cloudy",
        Condition.Rain => "Rain",
        Condition.Thunder => "Thunderstorms",
        Condition.Snow => "Snow",
        _ => string.Empty,
    };

    public int Temperature => TemperatureAt(LocalNow);

    public int FeelsLike => Temperature + FeelsLikeOffset;

    public int TemperatureAt(DateTime local)
    {
        // A daily cycle between the low and the high that peaks mid-afternoon.
        double hour = local.Hour + local.Minute / 60.0;
        double share = 0.5 + 0.5 * Math.Cos(2 * Math.PI * (hour - 15) / 24);
        return (int)Math.Round(Low + (High - Low) * share);
    }

    public bool IsNightAt(TimeOnly time) => time < Sunrise || time >= Sunset;

    public IReadOnlyList<HourlyForecast> Hourly()
    {
        var now = LocalNow;
        var start = now.Date.AddHours(now.Hour);
        var hours = new List<HourlyForecast>(HourlyPattern.Length);
        for (int index = 0; index < HourlyPattern.Length; index++)
        {
            var at = start.AddHours(index);
            string label = index == 0 ? "Now" : at.ToString("h tt", System.Globalization.CultureInfo.InvariantCulture);
            hours.Add(new HourlyForecast(label, ParseCondition(HourlyPattern[index]), TemperatureAt(index == 0 ? now : at), IsNightAt(TimeOnly.FromDateTime(at))));
        }

        return hours;
    }

    public IReadOnlyList<DailyForecast> Daily()
    {
        var days = new List<DailyForecast>(NextDays.Length + 1)
        {
            new("Today", Condition, Low, High, Condition is Condition.Rain or Condition.Thunder or Condition.Snow ? 90 : 0),
        };
        var date = LocalNow.Date;
        for (int index = 0; index < NextDays.Length; index++)
        {
            string day = date.AddDays(index + 1).ToString("ddd", System.Globalization.CultureInfo.InvariantCulture);
            days.Add(NextDays[index] with { Day = day });
        }

        return days;
    }

    private static Condition ParseCondition(char code) => code switch
    {
        'S' => Condition.Clear,
        'P' => Condition.PartlyCloudy,
        'C' => Condition.Cloudy,
        'R' => Condition.Rain,
        'T' => Condition.Thunder,
        'N' => Condition.Snow,
        _ => Condition.Cloudy,
    };

    private TimeZoneInfo FindZone()
    {
        foreach (string id in new[] { TimeZoneId, WindowsTimeZoneId })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }
}

public static class SampleWeather
{
    private static DailyForecast Day(Condition condition, int low, int high, int precipitation = 0)
        => new(string.Empty, condition, low, high, precipitation);

    public static IReadOnlyList<CityWeather> Cities { get; } =
    [
        new CityWeather
        {
            Name = "Chamonix",
            TimeZoneId = "Europe/Paris",
            WindowsTimeZoneId = "Romance Standard Time",
            IsMyLocation = true,
            Condition = Condition.Rain,
            Low = 10,
            High = 16,
            Summary = "Rain will continue for the next two hours, easing to light showers this evening. Wind gusts are up to 34 km/h.",
            HourlyPattern = "RRTRRCCRRCCP",
            NextDays =
            [
                Day(Condition.Thunder, 11, 15, 80),
                Day(Condition.Rain, 9, 14, 60),
                Day(Condition.Cloudy, 8, 17),
                Day(Condition.PartlyCloudy, 9, 20),
                Day(Condition.Clear, 10, 22),
                Day(Condition.PartlyCloudy, 11, 21, 20),
            ],
            UvIndex = 0,
            Sunrise = new TimeOnly(7, 41),
            Sunset = new TimeOnly(18, 58),
            WindSpeed = 22,
            WindGust = 34,
            WindDirection = "SW",
            Humidity = 94,
            DewPoint = 13,
            FeelsLikeOffset = -4,
            VisibilityKm = 6,
        },
        new CityWeather
        {
            Name = "Geneva",
            TimeZoneId = "Europe/Zurich",
            WindowsTimeZoneId = "W. Europe Standard Time",
            Condition = Condition.Clear,
            Low = 8,
            High = 19,
            Summary = "Clear skies through the evening. A light breeze from the lake keeps the night cool.",
            HourlyPattern = "SSSSPPSSSSSS",
            NextDays =
            [
                Day(Condition.Clear, 9, 20),
                Day(Condition.PartlyCloudy, 10, 19),
                Day(Condition.Cloudy, 9, 16, 30),
                Day(Condition.Rain, 8, 14, 70),
                Day(Condition.PartlyCloudy, 7, 15),
                Day(Condition.Clear, 7, 17),
            ],
            UvIndex = 4,
            Sunrise = new TimeOnly(7, 35),
            Sunset = new TimeOnly(19, 2),
            WindSpeed = 9,
            WindGust = 15,
            WindDirection = "NE",
            Humidity = 58,
            DewPoint = 7,
            FeelsLikeOffset = 0,
            VisibilityKm = 24,
        },
        new CityWeather
        {
            Name = "Paris",
            TimeZoneId = "Europe/Paris",
            WindowsTimeZoneId = "Romance Standard Time",
            Condition = Condition.Rain,
            Low = 9,
            High = 15,
            Summary = "Light rain continues until midnight. Expect dry but cloudy conditions tomorrow morning.",
            HourlyPattern = "RRRRCCCCCPPP",
            NextDays =
            [
                Day(Condition.Cloudy, 10, 16),
                Day(Condition.PartlyCloudy, 9, 17),
                Day(Condition.Rain, 11, 15, 70),
                Day(Condition.Rain, 10, 14, 60),
                Day(Condition.Cloudy, 9, 15),
                Day(Condition.PartlyCloudy, 8, 16),
            ],
            UvIndex = 0,
            Sunrise = new TimeOnly(7, 52),
            Sunset = new TimeOnly(19, 21),
            WindSpeed = 17,
            WindGust = 28,
            WindDirection = "W",
            Humidity = 88,
            DewPoint = 11,
            FeelsLikeOffset = -2,
            VisibilityKm = 9,
        },
        new CityWeather
        {
            Name = "Reykjavík",
            TimeZoneId = "Atlantic/Reykjavik",
            WindowsTimeZoneId = "Greenwich Standard Time",
            Condition = Condition.Snow,
            Low = -5,
            High = 1,
            Summary = "Snow showers through the night with up to 4 cm on the ground by morning. Strong winds off the bay.",
            HourlyPattern = "NNNNNCCNNNCC",
            NextDays =
            [
                Day(Condition.Snow, -6, 0, 70),
                Day(Condition.Cloudy, -7, -1),
                Day(Condition.Clear, -9, -2),
                Day(Condition.PartlyCloudy, -6, 0),
                Day(Condition.Snow, -4, 1, 60),
                Day(Condition.Cloudy, -3, 2),
            ],
            UvIndex = 0,
            Sunrise = new TimeOnly(8, 32),
            Sunset = new TimeOnly(18, 11),
            WindSpeed = 38,
            WindGust = 61,
            WindDirection = "N",
            Humidity = 82,
            DewPoint = -4,
            FeelsLikeOffset = -7,
            VisibilityKm = 3,
        },
        new CityWeather
        {
            Name = "Tokyo",
            TimeZoneId = "Asia/Tokyo",
            WindowsTimeZoneId = "Tokyo Standard Time",
            Condition = Condition.Clear,
            Low = 9,
            High = 14,
            Summary = "Clear and calm until sunrise, then high clouds drift in from the west through the afternoon.",
            HourlyPattern = "SSSSSSPPPPCC",
            NextDays =
            [
                Day(Condition.PartlyCloudy, 10, 16),
                Day(Condition.Cloudy, 11, 15, 20),
                Day(Condition.Rain, 12, 14, 80),
                Day(Condition.PartlyCloudy, 10, 17),
                Day(Condition.Clear, 9, 18),
                Day(Condition.Clear, 10, 19),
            ],
            UvIndex = 3,
            Sunrise = new TimeOnly(5, 51),
            Sunset = new TimeOnly(17, 21),
            WindSpeed = 6,
            WindGust = 11,
            WindDirection = "NW",
            Humidity = 62,
            DewPoint = 5,
            FeelsLikeOffset = -1,
            VisibilityKm = 18,
        },
        new CityWeather
        {
            Name = "New York",
            TimeZoneId = "America/New_York",
            WindowsTimeZoneId = "Eastern Standard Time",
            Condition = Condition.Cloudy,
            Low = 6,
            High = 11,
            Summary = "Overcast for the rest of the day. Rain is likely to move in after midnight.",
            HourlyPattern = "CCCCCCRRRRRC",
            NextDays =
            [
                Day(Condition.Rain, 7, 12, 80),
                Day(Condition.Rain, 6, 10, 60),
                Day(Condition.PartlyCloudy, 5, 12),
                Day(Condition.Clear, 4, 13),
                Day(Condition.Clear, 6, 15),
                Day(Condition.Cloudy, 7, 13, 20),
            ],
            UvIndex = 1,
            Sunrise = new TimeOnly(6, 58),
            Sunset = new TimeOnly(18, 32),
            WindSpeed = 14,
            WindGust = 22,
            WindDirection = "E",
            Humidity = 71,
            DewPoint = 4,
            FeelsLikeOffset = -2,
            VisibilityKm = 14,
        },
        new CityWeather
        {
            Name = "San Francisco",
            TimeZoneId = "America/Los_Angeles",
            WindowsTimeZoneId = "Pacific Standard Time",
            Condition = Condition.PartlyCloudy,
            Low = 10,
            High = 18,
            Summary = "Fog clears by late morning, leaving partly cloudy skies. Breezy along the coast in the afternoon.",
            HourlyPattern = "PPPSSSSPPCCC",
            NextDays =
            [
                Day(Condition.PartlyCloudy, 11, 19),
                Day(Condition.Clear, 11, 21),
                Day(Condition.Clear, 12, 22),
                Day(Condition.PartlyCloudy, 11, 19),
                Day(Condition.Cloudy, 10, 17),
                Day(Condition.Rain, 10, 15, 50),
            ],
            UvIndex = 5,
            Sunrise = new TimeOnly(7, 6),
            Sunset = new TimeOnly(18, 49),
            WindSpeed = 19,
            WindGust = 31,
            WindDirection = "W",
            Humidity = 66,
            DewPoint = 8,
            FeelsLikeOffset = -1,
            VisibilityKm = 16,
        },
        new CityWeather
        {
            Name = "Sydney",
            TimeZoneId = "Australia/Sydney",
            WindowsTimeZoneId = "AUS Eastern Standard Time",
            Condition = Condition.Clear,
            Low = 17,
            High = 26,
            Summary = "Clear and warm into the evening. Sea breezes pick up tomorrow afternoon with a chance of a late storm.",
            HourlyPattern = "SSSSSSSSPPPT",
            NextDays =
            [
                Day(Condition.Thunder, 18, 27, 40),
                Day(Condition.PartlyCloudy, 17, 25),
                Day(Condition.Clear, 16, 24),
                Day(Condition.Clear, 17, 26),
                Day(Condition.Rain, 18, 23, 70),
                Day(Condition.PartlyCloudy, 17, 24),
            ],
            UvIndex = 9,
            Sunrise = new TimeOnly(5, 48),
            Sunset = new TimeOnly(19, 12),
            WindSpeed = 12,
            WindGust = 20,
            WindDirection = "NE",
            Humidity = 69,
            DewPoint = 14,
            FeelsLikeOffset = 1,
            VisibilityKm = 20,
        },
    ];
}
