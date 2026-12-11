using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A drop-down control that allows selecting a date via an embedded <see cref="Calendar"/>.
/// </summary>
public sealed partial class DatePicker : DropDownBase
{
    static DatePicker() { }

    /// <summary>Name of the style the drop-down calendar wears, which an application style sheet can redefine.</summary>
    public static readonly string PopupStyleName =
        FrameworkNamedStyles.RegisterName("datepicker-popup", BuiltInStyles.CreateDatePickerPopupStyle);

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DatePicker>(DefaultStyles.CreateDatePickerStyle);

    private Calendar? _calendar;
    private bool _syncingCalendar;

    private static readonly MewPropertyKey<string> DisplayTextPropertyKey =
        MewProperty<string>.RegisterReadOnly<DatePicker>(nameof(DisplayText), string.Empty);

    /// <summary>The selected date formatted with <see cref="DateFormat"/>, or empty with no date.</summary>
    public static readonly MewProperty<string> DisplayTextProperty = DisplayTextPropertyKey.Property;

    public static readonly MewProperty<DateTime?> SelectedDateProperty =
        MewProperty<DateTime?>.Register<DatePicker>(nameof(SelectedDate), null,
            MewPropertyOptions.AffectsRender | MewPropertyOptions.BindsTwoWayByDefault,
            static (self, oldValue, newValue) => self.OnSelectedDatePropertyChanged(oldValue, newValue));

    public static readonly MewProperty<string> PlaceholderProperty =
        MewProperty<string>.Register<DatePicker>(nameof(Placeholder), string.Empty, MewPropertyOptions.AffectsRender,
            static (self, _, _) => self.UpdateDisplay());

    public static readonly MewProperty<string> DateFormatProperty =
        MewProperty<string>.Register<DatePicker>(nameof(DateFormat), "yyyy-MM-dd", MewPropertyOptions.AffectsRender,
            static (self, _, _) =>
            {
                self.UpdateDisplay();
                self.InvalidateHeaderMeasure();
            });

    public static readonly MewProperty<DayOfWeek> FirstDayOfWeekProperty =
        MewProperty<DayOfWeek>.Register<DatePicker>(nameof(FirstDayOfWeek), DayOfWeek.Sunday);

    /// <summary>Gets or sets the selected date.</summary>
    public DateTime? SelectedDate
    {
        get => GetValue(SelectedDateProperty);
        set => SetValue(SelectedDateProperty, value);
    }

    /// <summary>Gets or sets the placeholder text shown when no date is selected.</summary>
    public string Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value ?? string.Empty);
    }

    /// <summary>Gets or sets the date display format string.</summary>
    public string DateFormat
    {
        get => GetValue(DateFormatProperty);
        set => SetValue(DateFormatProperty, value ?? "yyyy-MM-dd");
    }

    /// <summary>Gets or sets the first day of the week for the calendar popup.</summary>
    public DayOfWeek FirstDayOfWeek
    {
        get => GetValue(FirstDayOfWeekProperty);
        set => SetValue(FirstDayOfWeekProperty, value);
    }

    /// <summary>Gets the selected date formatted with <see cref="DateFormat"/>, or empty with no date.</summary>
    public string DisplayText => GetValue(DisplayTextProperty);

    /// <summary>Raised when the selected date changes.</summary>
    public event Action<DateTime?>? SelectedDateChanged;

    private void OnSelectedDatePropertyChanged(DateTime? oldValue, DateTime? newValue)
    {
        if (_calendar != null)
            SyncCalendarSelectedDate(newValue);

        UpdateDisplay();
        SelectedDateChanged?.Invoke(newValue);
    }

    protected override UIElement CreatePopupContent()
    {
        _calendar = new Calendar
        {
            FirstDayOfWeek = FirstDayOfWeek,
            StyleName = PopupStyleName,
        };

        if (SelectedDate.HasValue)
        {
            SyncCalendarSelectedDate(SelectedDate);
            _calendar.DisplayDate = SelectedDate.Value;
        }

        _calendar.SelectedDateChanged += OnCalendarSelectedDateChanged;
        _calendar.DateActivated += OnCalendarDateActivated;
        return _calendar;
    }

    protected override void SyncPopupContent(UIElement popup)
    {
        // Only sync lightweight properties that the owner may change while open.
        // Avoid overwriting DisplayDate/DisplayMode/SelectedDate - the Calendar
        // manages those internally (nav buttons, mode drill-down, etc.) and
        // SyncPopupContent is called every render frame via UpdatePopupBoundsCore.
        if (_calendar == null) return;

        _calendar.FirstDayOfWeek = FirstDayOfWeek;
    }

    private protected override void OnDropDownOpening(UIElement popup)
    {
        if (_calendar == null)
        {
            return;
        }

        // The whole calendar state is synced only when opening; while open the calendar owns it.
        if (SelectedDate.HasValue)
        {
            SyncCalendarSelectedDate(SelectedDate);
            _calendar.DisplayDate = SelectedDate.Value;
        }

        _calendar.DisplayMode = CalendarMode.Month;
    }

    private void UpdateDisplay()
    {
        SetValue(DisplayTextPropertyKey, SelectedDate is DateTime date ? date.ToString(DateFormat) : string.Empty);
        UpdatePlaceholderVisibility(SelectedDate.HasValue, Placeholder);
    }

    protected override UIElement GetPopupFocusTarget(UIElement popup) => popup;

    private void OnCalendarSelectedDateChanged(DateTime? date)
    {
        if (_syncingCalendar)
        {
            return;
        }

        // Sync value during navigation (keyboard arrows) without closing popup.
        if (date.HasValue)
        {
            CommitTargetValue(SelectedDateProperty, date);
        }
    }

    private void SyncCalendarSelectedDate(DateTime? date)
    {
        if (_calendar == null)
        {
            return;
        }

        _syncingCalendar = true;
        try
        {
            _calendar.SelectedDate = date;
        }
        finally
        {
            _syncingCalendar = false;
        }
    }

    private void OnCalendarDateActivated(DateTime date)
    {
        // Commit action (mouse click or Enter key) - close popup.
        CommitTargetValue(SelectedDateProperty, date);
        IsDropDownOpen = false;
    }

    internal override double MeasureHeaderContentWidth()
    {
        // A representative date sets the width, so picking a date never resizes the control.
        string sample = DateTime.Today.ToString(DateFormat);
        var style = GetTextRunStyle();
        return TextLayoutOperations.Measure(GetGraphicsFactory(), sample, GetDpi(), in style, letterSpacing: LetterSpacing).Width;
    }

    protected override Rect CalculatePopupBounds(Window window, UIElement popup)
    {
        var bounds = GetBoundsInRoot();
        var region = window.GetPopupPlacementRegion(bounds, this);

        // Calendar measures itself - use its desired size
        popup.Measure(new Size(region.Width, region.Height));
        var chrome = PopupHostChrome;
        double popupW = Math.Max(popup.DesiredSize.Width + chrome.Width, bounds.Width);
        double popupH = popup.DesiredSize.Height + chrome.Height;

        double x = PopupPlacement.ClampHorizontal(bounds.X, popupW, region, floorToLeftEdge: false);

        double belowY = GetAnchorInRoot(ResolveHeaderHeight()).Bottom;
        var (y, height) = PopupPlacement.ResolveVerticalPreferBelowIfFits(bounds.Y, belowY, region, popupH);

        return new Rect(x, y, popupW, height);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!IsEffectivelyEnabled || e.Handled)
        {
            base.OnKeyDown(e);
            return;
        }

        // Allow Escape in Calendar to drill up modes before closing the dropdown
        if (e.Key == Key.Escape && IsDropDownOpen && _calendar != null && _calendar.DisplayMode != CalendarMode.Month)
        {
            // Let Calendar handle it (mode drill-up)
            return;
        }

        base.OnKeyDown(e);
    }
}
