using System.Globalization;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Filters;

namespace Aprillz.MewUI.Weather.Sample;

public sealed class WeatherWindow : Window
{
    public const double PREFERRED_WIDTH = 1380;
    public const double PREFERRED_HEIGHT = 920;
    public const double MIN_WIDTH = 900;
    public const double MIN_HEIGHT = 520;
    // Room kept between the window and the work area edges when the preferred size does not fit.
    private const double WORK_AREA_MARGIN = 24;
    private const double TITLE_BAR_HEIGHT = 48;
    private const double CARD_RADIUS = 16;
    private const double CARD_BLUR = 28;

    private static readonly Color DimText = Color.FromArgb(190, 255, 255, 255);
    private static readonly Color FaintText = Color.FromArgb(150, 255, 255, 255);
    private static readonly Color Separator = Color.FromArgb(40, 255, 255, 255);

    private readonly SkyScene _sky = new();
    private readonly List<Border> _cards = [];
    private readonly List<LocationRow> _rows = [];
    private readonly ListBox _locations;
    private readonly StackPanel _chromeButtons;

    // Current conditions header.
    private readonly StackPanel _myLocationLine;
    private readonly TextBlock _localTimeText;
    private readonly TextBlock _cityText;
    private readonly TextBlock _temperatureText;
    private readonly TextBlock _conditionText;
    private readonly TextBlock _highLowText;

    // Forecast cards.
    private readonly TextBlock _summaryText;
    private readonly Grid _hourlyRow;
    private readonly StackPanel _dailyRows;

    // Detail cards.
    private readonly TextBlock _uvValue;
    private readonly TextBlock _uvLevel;
    private readonly TextBlock _uvNote;
    private readonly UvIndexBar _uvBar;
    private readonly TextBlock _sunsetValue;
    private readonly TextBlock _sunriseNote;
    private readonly SunPathView _sunPath;
    private readonly TextBlock _windValue;
    private readonly TextBlock _windDirection;
    private readonly TextBlock _windNote;
    private readonly TextBlock _humidityValue;
    private readonly TextBlock _humidityNote;
    private readonly TextBlock _feelsLikeValue;
    private readonly TextBlock _feelsLikeNote;
    private readonly TextBlock _visibilityValue;
    private readonly TextBlock _visibilityNote;

    private IReadOnlyList<CityWeather> _shown = SampleWeather.Cities;
    private CityWeather? _city;
    private bool _hasShownSky;

    private readonly string? _startCity;
    private readonly bool _fullScreen;

    public WeatherWindow(string? startCity = null, bool logFrameRate = false, bool fullScreen = false)
    {
        _startCity = startCity;
        _fullScreen = fullScreen;
        if (logFrameRate)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int frames = 0;
            FrameRendered += () =>
            {
                frames++;
                if (watch.Elapsed.TotalSeconds >= 2)
                {
                    Console.Error.WriteLine($"fps={frames / watch.Elapsed.TotalSeconds:0.0} backend={Application.Current.GraphicsFactory.Backend}");
                    frames = 0;
                    watch.Restart();
                }
            };
        }

        Title = "Weather";
        Padding = new Thickness(0);
        ExtendClientAreaTitleBarHeight = TITLE_BAR_HEIGHT;
        Foreground = Color.White;
        if (OperatingSystem.IsWindows())
        {
            FontFamily = "Segoe UI Variable Display, Segoe UI";
        }

        StyleSheet = CreateStyles();

        _locations = new ListBox()
            .ItemsLayout(new RowsLayout { ItemHeight = 100 })
            .ZebraStriping(false)
            .Background(Color.Transparent)
            .BorderThickness(0)
            .Padding(new Thickness(0))
            .ItemTemplate<CityWeather, LocationRow>(
                _ =>
                {
                    var row = new LocationRow();
                    _rows.Add(row);
                    return row;
                },
                (row, city) => row.Show(city))
            .Items(SampleWeather.Cities)
            .OnSelectionChanged(selected => Show(selected as CityWeather));

        _chromeButtons = new StackPanel().Horizontal();

        _myLocationLine = new StackPanel().Horizontal().Spacing(4).CenterHorizontal().Children(
            new LineIcon(LineSymbol.Pin, 12, DimText).CenterVertical(),
            Text("MY LOCATION", 12, FontWeight.SemiBold, DimText));
        _localTimeText = Text(string.Empty, 12, FontWeight.SemiBold, DimText).CenterHorizontal();
        _cityText = Text(string.Empty, 36, FontWeight.Normal).CenterHorizontal();
        _temperatureText = Text(string.Empty, 96, FontWeight.Light).CenterHorizontal().Margin(16, -10, 0, -8);
        _conditionText = Text(string.Empty, 19, FontWeight.SemiBold).CenterHorizontal();
        _highLowText = Text(string.Empty, 17, FontWeight.SemiBold).CenterHorizontal();

        _summaryText = Text(string.Empty, 13, FontWeight.Normal).TextWrapping(TextWrapping.Wrap);
        _hourlyRow = new Grid();
        _dailyRows = new StackPanel().Vertical();

        _uvValue = Text(string.Empty, 30, FontWeight.SemiBold);
        _uvLevel = Text(string.Empty, 18, FontWeight.SemiBold);
        _uvNote = Text(string.Empty, 12, FontWeight.Normal).TextWrapping(TextWrapping.Wrap);
        _uvBar = new UvIndexBar();
        _sunsetValue = Text(string.Empty, 30, FontWeight.SemiBold);
        _sunriseNote = Text(string.Empty, 12, FontWeight.Normal);
        _sunPath = new SunPathView();
        _windValue = Text(string.Empty, 30, FontWeight.SemiBold);
        _windDirection = Text(string.Empty, 18, FontWeight.SemiBold);
        _windNote = Text(string.Empty, 12, FontWeight.Normal).TextWrapping(TextWrapping.Wrap);
        _humidityValue = Text(string.Empty, 30, FontWeight.SemiBold);
        _humidityNote = Text(string.Empty, 12, FontWeight.Normal).TextWrapping(TextWrapping.Wrap);
        _feelsLikeValue = Text(string.Empty, 30, FontWeight.SemiBold);
        _feelsLikeNote = Text(string.Empty, 12, FontWeight.Normal).TextWrapping(TextWrapping.Wrap);
        _visibilityValue = Text(string.Empty, 30, FontWeight.SemiBold);
        _visibilityNote = Text(string.Empty, 12, FontWeight.Normal).TextWrapping(TextWrapping.Wrap);

        Content = new Grid().Children(
            _sky,
            new DockPanel().Children(
                TitleBar().DockTop(),
                new Grid()
                    .Columns("300,*")
                    .Spacing(16)
                    .Margin(16, 4, 16, 16)
                    .Children(
                        LocationsPanel().Column(0),
                        ForecastPanel().Column(1))));

        Loaded += OnLoaded;
        ClientSizeChanged += _ => UpdateChromeButtons();
    }

    private void OnLoaded()
    {
        // GDI redraws every frame on the CPU, so the sky holds still there.
        _sky.Animated = Application.Current.GraphicsFactory.Backend != "Gdi";

        // Fitting would maximize a window on a screen smaller than its minimum size, which leaves full screen.
        if (_fullScreen)
        {
            WindowState = WindowState.FullScreen;
        }
        else
        {
            FitToWorkArea();
        }

        UpdateChromeButtons();
        int start = 0;
        for (int index = 0; index < SampleWeather.Cities.Count; index++)
        {
            if (_startCity != null && SampleWeather.Cities[index].Name.StartsWith(_startCity, StringComparison.OrdinalIgnoreCase))
            {
                start = index;
                break;
            }
        }

        _locations.SelectedIndex = start;

        // The sample data is fixed, but the clocks, the hourly labels and the sun's position follow local time.
        new DispatcherTimer()
            .Interval(TimeSpan.FromSeconds(20))
            .OnTick(RefreshClock)
            .Start();
    }

    /// <summary>Shrinks and recenters the window when its preferred size does not fit the screen it opened on.</summary>
    private void FitToWorkArea()
    {
        double scale = DpiScale;
        var position = Position;
        var centerPx = new Point(
            (position.X + (ClientSize.Width / 2)) * scale,
            (position.Y + (ClientSize.Height / 2)) * scale);
        var workAreaPx = ScreenHelper.GetWorkAreaForPoint(centerPx);
        if (workAreaPx.Width <= 0 || workAreaPx.Height <= 0 || scale <= 0)
        {
            return;
        }

        double availableWidth = (workAreaPx.Width / scale) - WORK_AREA_MARGIN;
        double availableHeight = (workAreaPx.Height / scale) - WORK_AREA_MARGIN;
        if (ClientSize.Width <= availableWidth && ClientSize.Height <= availableHeight)
        {
            return;
        }

        if (availableWidth < MIN_WIDTH || availableHeight < MIN_HEIGHT)
        {
            Maximize();
            return;
        }

        double width = Math.Min(PREFERRED_WIDTH, availableWidth);
        double height = Math.Min(PREFERRED_HEIGHT, availableHeight);
        WindowSize = WindowSize.Resizable(width, height, minWidth: MIN_WIDTH, minHeight: MIN_HEIGHT);
        MoveToScreenPixels(
            (int)Math.Round(workAreaPx.X + ((workAreaPx.Width - (width * scale)) / 2)),
            (int)Math.Round(workAreaPx.Y + ((workAreaPx.Height - (height * scale)) / 2)));
    }

    private void RefreshClock()
    {
        foreach (var row in _rows)
        {
            row.Refresh();
        }

        if (_city != null)
        {
            Show(_city);
        }
    }

    private void UpdateChromeButtons()
    {
        _chromeButtons.IsVisible = !HasNativeChromeButtons;
    }

    private static StyleSheet CreateStyles()
    {
        var sheet = new StyleSheet();
        sheet.Define<ItemContainer>(new Style(typeof(ItemContainer))
        {
            Transitions = [Transition.Create(BackgroundProperty, 160)],
            Setters =
            [
                Setter.Create(BackgroundProperty, Color.FromArgb(0, 255, 255, 255)),
                Setter.Create(CornerRadiusProperty, 12.0),
                Setter.Create(MarginProperty, new Thickness(10, 3, 10, 3)),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters = [Setter.Create(BackgroundProperty, Color.FromArgb(22, 255, 255, 255))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Selected,
                    Setters =
                    [
                        Setter.Create(BackgroundProperty, Color.FromArgb(44, 255, 255, 255)),
                        Setter.Create(ForegroundProperty, Color.White),
                    ],
                },
            ],
        });
        sheet.Define("chrome", () => new Style(typeof(Button))
        {
            Transitions = [Transition.Create(BackgroundProperty)],
            Setters =
            [
                Setter.Create(BackgroundProperty, Color.FromArgb(0, 255, 255, 255)),
                Setter.Create(BorderThicknessProperty, 0.0),
                Setter.Create(CornerRadiusProperty, 0.0),
                Setter.Create(PaddingProperty, new Thickness(0)),
                Setter.Create(ForegroundProperty, Color.White),
            ],
            Triggers =
            [
                new StateTrigger { Match = VisualStateFlags.Hot, Setters = [Setter.Create(BackgroundProperty, Color.FromArgb(30, 255, 255, 255))] },
                new StateTrigger { Match = VisualStateFlags.Pressed, Setters = [Setter.Create(BackgroundProperty, Color.FromArgb(18, 255, 255, 255))] },
            ],
        });
        sheet.Define("close", () => new Style(typeof(Button))
        {
            Transitions = [Transition.Create(BackgroundProperty)],
            Setters =
            [
                Setter.Create(BackgroundProperty, Color.FromArgb(0, 232, 17, 35)),
                Setter.Create(BorderThicknessProperty, 0.0),
                Setter.Create(CornerRadiusProperty, 0.0),
                Setter.Create(PaddingProperty, new Thickness(0)),
                Setter.Create(ForegroundProperty, Color.White),
            ],
            Triggers =
            [
                new StateTrigger { Match = VisualStateFlags.Hot, Setters = [Setter.Create(BackgroundProperty, Color.FromRgb(232, 17, 35))] },
                new StateTrigger { Match = VisualStateFlags.Pressed, Setters = [Setter.Create(BackgroundProperty, Color.FromRgb(200, 12, 28))] },
            ],
        });
        sheet.Define("plain", () => new Style(typeof(Button))
        {
            Transitions = [Transition.Create(BackgroundProperty)],
            Setters =
            [
                Setter.Create(BackgroundProperty, Color.FromArgb(0, 255, 255, 255)),
                Setter.Create(BorderThicknessProperty, 0.0),
                Setter.Create(CornerRadiusProperty, 8.0),
                Setter.Create(PaddingProperty, new Thickness(0)),
                Setter.Create(ForegroundProperty, Color.White),
            ],
            Triggers =
            [
                new StateTrigger { Match = VisualStateFlags.Hot, Setters = [Setter.Create(BackgroundProperty, Color.FromArgb(30, 255, 255, 255))] },
                new StateTrigger { Match = VisualStateFlags.Pressed, Setters = [Setter.Create(BackgroundProperty, Color.FromArgb(18, 255, 255, 255))] },
            ],
        });
        sheet.Define("search", () => new Style(typeof(TextBox))
        {
            Transitions = [Transition.Create(BackgroundProperty)],
            Setters =
            [
                Setter.Create(BackgroundProperty, Color.FromArgb(70, 16, 22, 34)),
                Setter.Create(BorderBrushProperty, Color.FromArgb(56, 255, 255, 255)),
                Setter.Create(BorderThicknessProperty, 1.0),
                Setter.Create(CornerRadiusProperty, 8.0),
                Setter.Create(PaddingProperty, new Thickness(34, 0, 10, 0)),
                Setter.Create(ForegroundProperty, Color.White),
            ],
            Triggers =
            [
                new StateTrigger { Match = VisualStateFlags.Hot, Setters = [Setter.Create(BackgroundProperty, Color.FromArgb(96, 16, 22, 34))] },
                new StateTrigger
                {
                    Match = VisualStateFlags.Focused,
                    Setters =
                    [
                        Setter.Create(BackgroundProperty, Color.FromArgb(150, 24, 30, 42)),
                        Setter.Create(BorderBrushProperty, Color.FromArgb(110, 255, 255, 255)),
                    ],
                },
            ],
        });
        return sheet;
    }

    private static TextBlock Text(string text, double size, FontWeight weight, Color? color = null)
    {
        var block = new TextBlock().Text(text).FontSize(size).FontWeight(weight);
        if (color is Color foreground)
        {
            block.Foreground = foreground;
        }

        return block;
    }

    private Border Card(UIElement child, double padding = 16)
    {
        var card = new Border()
            .CornerRadius(CARD_RADIUS)
            .BorderThickness(1)
            .Padding(padding)
            .BackdropFilter(new BlurFilter(CARD_BLUR, CARD_BLUR))
            .Child(child);
        _cards.Add(card);
        return card;
    }

    private static FrameworkElement CardTitle(string title, LineSymbol? symbol = null)
    {
        var line = new StackPanel().Horizontal().Spacing(6).Margin(0, 0, 0, 10);
        if (symbol is LineSymbol icon)
        {
            line.Add(new LineIcon(icon, 13, FaintText).CenterVertical());
        }

        line.Add(Text(title, 12, FontWeight.SemiBold, FaintText).CenterVertical());
        return line;
    }

    private FrameworkElement TitleBar()
    {
        Button ChromeButton(GlyphKind kind, string style, Action action)
        {
            var button = new Button
            {
                Content = new GlyphElement().Kind(kind).GlyphSize(4),
                MinWidth = 46,
                MinHeight = TITLE_BAR_HEIGHT,
                StyleName = style,
            };
            button.Click += action;
            return button;
        }

        var minimizeButton = ChromeButton(GlyphKind.WindowMinimize, "chrome", Minimize);
        var maximizeButton = ChromeButton(GlyphKind.WindowMaximize, "chrome", () =>
        {
            if (WindowState == WindowState.Maximized)
            {
                Restore();
            }
            else
            {
                Maximize();
            }
        });
        // Full screen keeps only close; sizing buttons there would leave full screen for a state it cannot return to.
        var previousState = WindowState;
        WindowStateChanged += state =>
        {
            // The window manager restores its own saved size, which on a small screen can still cover it all.
            if (state == WindowState.Normal && previousState is WindowState.Maximized or WindowState.FullScreen)
            {
                var timer = new DispatcherTimer().Interval(TimeSpan.FromMilliseconds(150));
                timer.OnTick(() =>
                {
                    timer.Stop();
                    if (WindowState == WindowState.Normal)
                    {
                        FitToWorkArea();
                    }
                });
                timer.Start();
            }

            previousState = state;
            minimizeButton.IsVisible = state != WindowState.FullScreen;
            maximizeButton.IsVisible = state != WindowState.FullScreen;
            ((GlyphElement)maximizeButton.Content!).Kind =
                state == WindowState.Maximized ? GlyphKind.WindowRestore : GlyphKind.WindowMaximize;
        };

        _chromeButtons.Children(
            minimizeButton,
            maximizeButton,
            ChromeButton(GlyphKind.Cross, "close", Close));

        var search = new TextBox()
            .StyleName("search")
            .Placeholder("Search for a city or airport")
            .Height(32)
            .OnTextChanged(Filter);

        return new Grid()
            .Columns("*,Auto,*")
            .Height(TITLE_BAR_HEIGHT)
            .Children(
                new StackPanel().Horizontal().Spacing(10).Margin(18, 0, 0, 0).CenterVertical().Column(0).Children(
                    new WeatherIcon(18) { Condition = Condition.PartlyCloudy }.CenterVertical(),
                    Text("Weather", 13, FontWeight.SemiBold).CenterVertical()),
                new Grid().Width(340).CenterVertical().Column(1).Children(
                    search,
                    new LineIcon(LineSymbol.Search, 14, DimText).Left().CenterVertical().Margin(12, 0, 0, 0)),
                _chromeButtons.Right().Top().Column(2));
    }

    private void Filter(string text)
    {
        string query = text.Trim();
        var selected = _city;
        _shown = query.Length == 0
            ? SampleWeather.Cities
            : SampleWeather.Cities.Where(city => city.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        _locations.Items(_shown);

        int index = selected == null ? -1 : IndexOf(_shown, selected);
        _locations.SelectedIndex = index >= 0 ? index : (_shown.Count > 0 ? 0 : -1);
    }

    private static int IndexOf(IReadOnlyList<CityWeather> cities, CityWeather city)
    {
        for (int index = 0; index < cities.Count; index++)
        {
            if (ReferenceEquals(cities[index], city))
            {
                return index;
            }
        }

        return -1;
    }

    private FrameworkElement LocationsPanel()
    {
        var add = new Button
        {
            Content = new GlyphElement().Kind(GlyphKind.Plus).GlyphSize(6),
            Width = 32,
            Height = 32,
            StyleName = "plain",
            ToolTip = new TextBlock().Text("Add a location: search for a city above"),
        };

        var header = new DockPanel().Margin(10, 2, 4, 10).Children(
            add.DockRight().CenterVertical(),
            Text("Locations", 20, FontWeight.SemiBold).CenterVertical());

        return Card(
            new DockPanel().Children(header.DockTop(), _locations),
            padding: 8);
    }

    private FrameworkElement ForecastPanel()
    {
        var header = new StackPanel().Vertical().Spacing(2).Margin(0, 6, 0, 12).Children(
            _myLocationLine,
            _localTimeText,
            _cityText,
            _temperatureText,
            _conditionText,
            _highLowText);

        var summary = Card(new StackPanel().Vertical().Children(
            _summaryText,
            new Border().Height(1).Background(Separator).Margin(0, 12, 0, 14),
            _hourlyRow));

        var daily = Card(new StackPanel().Vertical().Children(
            CardTitle("7-DAY FORECAST", LineSymbol.Calendar),
            _dailyRows));

        var uv = DetailCard("UV INDEX", new StackPanel().Vertical().Children(
            _uvValue,
            _uvLevel,
            _uvNote.Margin(0, 10, 0, 0)), _uvBar);
        var sunset = DetailCard("SUNSET", new StackPanel().Vertical().Spacing(8).Children(
            _sunsetValue,
            _sunPath), _sunriseNote);
        var wind = DetailCard("WIND", new StackPanel().Vertical().Children(_windValue, _windDirection), _windNote);
        var humidity = DetailCard("HUMIDITY", _humidityValue, _humidityNote);
        var feelsLike = DetailCard("FEELS LIKE", _feelsLikeValue, _feelsLikeNote);
        var visibility = DetailCard("VISIBILITY", _visibilityValue, _visibilityNote);

        var details = new Grid()
            .Columns("2*,*,*,*")
            .Rows("Auto,Auto")
            .Spacing(14)
            .Children(
                daily.Column(0).Row(0).RowSpan(2),
                uv.Column(1).Row(0),
                sunset.Column(2).Row(0),
                wind.Column(3).Row(0),
                humidity.Column(1).Row(1),
                feelsLike.Column(2).Row(1),
                visibility.Column(3).Row(1));

        return new ScrollViewer
        {
            VerticalScroll = ScrollMode.Auto,
            HorizontalScroll = ScrollMode.Disabled,
            Content = new StackPanel().Vertical().Spacing(14).Margin(0, 0, 4, 0).Children(header, summary, details),
        };
    }

    private Border DetailCard(string title, Element body, Element footer)
    {
        var card = Card(new DockPanel().Children(
            CardTitle(title).DockTop(),
            footer.DockBottom(),
            body));
        card.MinHeight = 186;
        return card;
    }

    private void Show(CityWeather? city)
    {
        if (city == null)
        {
            return;
        }

        bool changed = !ReferenceEquals(city, _city);
        _city = city;
        var now = city.LocalNow;
        bool isNight = city.IsNight;

        if (changed || !_hasShownSky)
        {
            _sky.ShowSky(city.Condition, isNight, animate: _hasShownSky);
            _hasShownSky = true;
            UpdateCardTint();
        }

        _myLocationLine.IsVisible = city.IsMyLocation;
        _localTimeText.IsVisible = !city.IsMyLocation;
        _localTimeText.Text = FormatTime(now).ToUpperInvariant();
        _cityText.Text = city.Name;
        _temperatureText.Text = $"{city.Temperature}°";
        _conditionText.Text = city.ConditionText;
        _highLowText.Text = $"H:{city.High}°  L:{city.Low}°";

        _summaryText.Text = city.Summary;
        ShowHourly(city);
        ShowDaily(city);

        _uvValue.Text = city.UvIndex.ToString(CultureInfo.InvariantCulture);
        (string level, string note) = city.UvIndex switch
        {
            <= 2 => ("Low", "Low for the rest of the day."),
            <= 5 => ("Moderate", "Use sun protection until 4 PM."),
            <= 7 => ("High", "Use sun protection from 10 AM to 4 PM."),
            _ => ("Very High", "Avoid the midday sun and wear protection."),
        };
        _uvLevel.Text = level;
        _uvNote.Text = note;
        _uvBar.Value = city.UvIndex;

        var today = DateTime.Today;
        _sunsetValue.Text = FormatTime(today.Add(city.Sunset.ToTimeSpan()));
        _sunriseNote.Text = $"Sunrise: {FormatTime(today.Add(city.Sunrise.ToTimeSpan()))}";
        _sunPath.Day = new SunDay(city.Sunrise, city.Sunset, TimeOnly.FromDateTime(now));

        _windValue.Text = $"{city.WindSpeed} km/h";
        _windDirection.Text = city.WindDirection;
        _windNote.Text = $"Gusts up to {city.WindGust} km/h from the {DirectionName(city.WindDirection)}.";

        _humidityValue.Text = $"{city.Humidity}%";
        _humidityNote.Text = $"The dew point is {city.DewPoint}° right now.";

        _feelsLikeValue.Text = $"{city.FeelsLike}°";
        _feelsLikeNote.Text = city.FeelsLikeOffset switch
        {
            <= -4 when city.Condition is Condition.Rain or Condition.Thunder => "Wind and rain are making it feel colder.",
            <= -3 => "Wind is making it feel colder.",
            < 0 => "Feels slightly cooler than the actual temperature.",
            0 => "Similar to the actual temperature.",
            _ => "Humidity is making it feel warmer.",
        };

        _visibilityValue.Text = $"{city.VisibilityKm:0} km";
        _visibilityNote.Text = city.VisibilityKm switch
        {
            < 5 => city.Condition == Condition.Snow ? "Snow is reducing visibility." : "Visibility is poor.",
            < 10 => city.Condition is Condition.Rain or Condition.Thunder ? "Rain is reducing visibility." : "Haze is reducing visibility.",
            < 20 => "Good visibility.",
            _ => "Perfectly clear view.",
        };
    }

    private void UpdateCardTint()
    {
        // A bright day sky washes out white text, so the glass turns darker there.
        bool bright = _sky.Brightness > 0.5;
        var fill = bright ? Color.FromArgb(56, 14, 30, 64) : Color.FromArgb(64, 10, 14, 24);
        var edge = bright ? Color.FromArgb(54, 255, 255, 255) : Color.FromArgb(40, 255, 255, 255);
        foreach (var card in _cards)
        {
            card.Background = fill;
            card.BorderBrush = edge;
        }
    }

    private void ShowHourly(CityWeather city)
    {
        var hours = city.Hourly();
        _hourlyRow.Clear();
        _hourlyRow.Columns(string.Join(",", Enumerable.Repeat("*", hours.Count)));
        for (int index = 0; index < hours.Count; index++)
        {
            var hour = hours[index];
            _hourlyRow.Add(new StackPanel().Vertical().Spacing(10).CenterHorizontal().Column(index).Children(
                Text(hour.Label, 12, FontWeight.SemiBold).CenterHorizontal(),
                new WeatherIcon(28) { Condition = hour.Condition, IsNight = hour.IsNight }.CenterHorizontal(),
                Text($"{hour.Temperature}°", 17, FontWeight.SemiBold).CenterHorizontal()));
        }
    }

    private void ShowDaily(CityWeather city)
    {
        var days = city.Daily();
        double weekLow = days.Min(day => day.Low);
        double weekHigh = days.Max(day => day.High);
        _dailyRows.Clear();
        for (int index = 0; index < days.Count; index++)
        {
            var day = days[index];
            if (index > 0)
            {
                _dailyRows.Add(new Border().Height(1).Background(Separator));
            }

            var icon = new StackPanel().Vertical().CenterHorizontal().CenterVertical().Children(
                new WeatherIcon(22) { Condition = day.Condition }.CenterHorizontal());
            if (day.PrecipitationPercent > 0)
            {
                icon.Add(Text($"{day.PrecipitationPercent}%", 10, FontWeight.SemiBold, Color.FromRgb(120, 196, 255)).CenterHorizontal());
            }

            _dailyRows.Add(new Grid()
                .Columns("64,52,42,*,42")
                .Height(46)
                .Children(
                    Text(day.Day, 15, FontWeight.SemiBold).CenterVertical().Column(0),
                    icon.Column(1),
                    Text($"{day.Low}°", 15, FontWeight.SemiBold, FaintText).Right().CenterVertical().Column(2),
                    new TemperatureRangeBar
                    {
                        Span = new TemperatureSpan(weekLow, weekHigh, day.Low, day.High, index == 0 ? city.Temperature : null),
                    }.CenterVertical().Margin(12, 0, 12, 0).Column(3),
                    Text($"{day.High}°", 15, FontWeight.SemiBold).Right().CenterVertical().Column(4)));
        }
    }

    internal static string FormatTime(DateTime time) => time.ToString("h:mm tt", CultureInfo.InvariantCulture);

    private static string DirectionName(string direction) => direction switch
    {
        "N" => "north",
        "NE" => "northeast",
        "E" => "east",
        "SE" => "southeast",
        "S" => "south",
        "SW" => "southwest",
        "W" => "west",
        "NW" => "northwest",
        _ => direction,
    };
}

/// <summary>One city in the locations list.</summary>
public sealed class LocationRow : Grid
{
    private readonly TextBlock _name = new TextBlock().FontSize(17).FontWeight(FontWeight.SemiBold);
    private readonly TextBlock _subtitle = new TextBlock().FontSize(12).Foreground(Color.FromArgb(190, 255, 255, 255));
    private readonly WeatherIcon _icon = new(14);
    private readonly TextBlock _highLow = new TextBlock().FontSize(12).Foreground(Color.FromArgb(220, 255, 255, 255));
    private readonly TextBlock _temperature = new TextBlock().FontSize(36).FontWeight(FontWeight.Light);
    private CityWeather? _city;

    public LocationRow()
    {
        this.Columns("*,Auto").Rows("Auto,Auto,*").Margin(14, 10, 14, 10);
        this.Children(
            _name.Column(0).Row(0),
            _subtitle.Column(0).Row(1).Margin(0, 1, 0, 0),
            new StackPanel().Horizontal().Spacing(6).Bottom().Column(0).Row(2).Children(
                _icon.CenterVertical(),
                _highLow.CenterVertical()),
            _temperature.Column(1).Row(0).RowSpan(3).Top().Margin(0, -6, 0, 0));
    }

    public void Show(CityWeather city)
    {
        _city = city;
        Refresh();
    }

    public void Refresh()
    {
        if (_city == null)
        {
            return;
        }

        var city = _city;
        string time = WeatherWindow.FormatTime(city.LocalNow);
        _name.Text = city.Name;
        _subtitle.Text = city.IsMyLocation ? $"My Location · {time}" : time;
        _icon.Condition = city.Condition;
        _icon.IsNight = city.IsNight;
        _highLow.Text = $"H:{city.High}°  L:{city.Low}°";
        _temperature.Text = $"{city.Temperature}°";
    }
}
