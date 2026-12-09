using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Manages toast notification lifecycle: slide-in/out with shadow.
/// Hosted directly by <see cref="Window"/> as an overlay between Content and Adorners.
/// </summary>
internal sealed class ToastPresenter : Control, IVisualTreeHost
{
    private const string TOAST_STYLE = "toast";

    // Without a static constructor the type is beforefieldinit, and nothing reads the field below,
    // so the registration can still be pending when the toast resolves its style name.
    static ToastPresenter() { }

    private static readonly bool _toastStyleRegistered =
        FrameworkNamedStyles.Register(TOAST_STYLE, static () => new Style(typeof(Border))
        {
            Setters =
            [
                Setter.Create(CornerRadiusProperty, theme => theme.Metrics.ControlCornerRadius),
                Setter.Create(BorderThicknessProperty, theme => theme.Metrics.ControlBorderThickness),
                Setter.Create(BackgroundProperty, theme => theme.Palette.ControlBackground),
                Setter.Create(ForegroundProperty, theme => theme.Palette.WindowText),
                Setter.Create(BorderBrushProperty, theme => ThemeColors.AccentTintedBorder(theme)),
            ],
        });

    private const double SHADOW_BLUR_RADIUS = 24;
    private const double SHADOW_OFFSET_Y = 4;

    private readonly TransitionContentControl _transition;
    private DispatcherTimer? _timer;

    public ToastPresenter()
    {
        _transition = new TransitionContentControl
        {
            Transition = ContentTransition.CreateSlide(SlideDirection.Down, 300),
        };

        // Idle is when the run out has played, not when the content was dropped: the service takes this
        // presenter off the overlay on that signal, which would otherwise cut the toast off mid-exit.
        _transition.TransitionCompleted += () =>
        {
            if (_transition.Content == null)
            {
                BecameIdle?.Invoke();
            }
        };

        AttachChild(_transition);
        IsHitTestVisible = false;
    }

    /// <summary>
    /// Vertical position as a ratio of the available height (0.0 = top, 1.0 = bottom). Default is 0.8 (4/5).
    /// </summary>
    public double VerticalPosition { get; set; } = 0.80;

    /// <summary>
    /// Raised once the toast has finished dismissing and holds no content. Lets the owning
    /// service remove this presenter from the overlay layer instead of it sitting idle forever.
    /// </summary>
    public event Action? BecameIdle;

    public void Show(string text, TimeSpan duration)
    {
        _transition.Content = CreateDefaultContent(text);

        _timer?.Stop();
        _timer ??= new DispatcherTimer();
        _timer.Tick -= OnTimerTick;
        _timer.Tick += OnTimerTick;
        _timer.Interval = duration;
        _timer.Start();

        InvalidateMeasure();
    }

    public void Hide()
    {
        _timer?.Stop();
        _transition.Content = null;
    }

    private void OnTimerTick()
    {
        _timer?.Stop();
        _transition.Content = null;
    }

    internal static TimeSpan ComputeDuration(string text)
        => TimeSpan.FromMilliseconds(1000 + text.Length * 35);

    private Element CreateDefaultContent(string text)
    {
        var border = new Border
        {
            StyleName = TOAST_STYLE,
            HorizontalAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(16, 6, 16, 6),
            Child = new TextBlock
            {
                Text = text,
            },
        };
        RecordTemplatedParent(border, this);
        return new ShadowHost(border);
    }

    /// <summary>
    /// Wrapper that draws a drop shadow behind its child.
    /// Lives inside TransitionContentControl so Transform + GlobalAlpha apply to shadow too.
    /// </summary>
    private sealed class ShadowHost : ContentControl
    {
        internal ShadowHost(UIElement child) => Content = child;

        protected override void OnRender(IGraphicsContext context)
        {
            if (Content != null)
            {
                var cb = Content.Bounds;
                if (cb.Width > 0 && cb.Height > 0)
                {
                    int strength = Theme.IsDark ? 128 : 64;
                    double cornerRadius = Content is Control surface ? surface.CornerRadius : 0;
                    OuterBoxShadow.Draw(
                        context,
                        cb,
                        cornerRadius,
                        new Rect(cb.X, cb.Y + SHADOW_OFFSET_Y, cb.Width, cb.Height - SHADOW_OFFSET_Y),
                        cornerRadius,
                        SHADOW_BLUR_RADIUS,
                        Color.FromArgb((byte)strength, 0, 0, 0));
                }
            }

            base.OnRender(context);
        }
    }

    #region Layout

    protected override Size MeasureContent(Size availableSize)
    {
        _transition.Measure(availableSize);
        return availableSize;
    }

    protected override void ArrangeContent(Rect bounds)
    {
        var desired = _transition.DesiredSize;
        double x = bounds.X + (bounds.Width - desired.Width) * 0.5;
        double y = bounds.Y + bounds.Height * VerticalPosition - desired.Height * 0.5;
        _transition.Arrange(new Rect(x, y, desired.Width, desired.Height));
    }

    #endregion

    #region HitTest

    protected override UIElement? OnHitTest(Point point) => null;

    #endregion

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
        => visitor(_transition);

    protected override void OnDispose()
    {
        _timer?.Dispose();
        _timer = null;
        base.OnDispose();
    }
}
