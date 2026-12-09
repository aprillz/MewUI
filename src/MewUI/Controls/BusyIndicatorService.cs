using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Represents an active busy indicator. Dispose to dismiss.
/// </summary>
public interface IBusyIndicator : IDisposable
{
    /// <summary>
    /// Gets a cancellation token that is cancelled when the user confirms abort.
    /// Always returns <see cref="CancellationToken.None"/> if the indicator is not cancellable.
    /// </summary>
    CancellationToken CancellationToken { get; }

    /// <summary>
    /// Updates the progress message displayed below the progress ring.
    /// </summary>
    void NotifyProgress(string message);
}

/// <summary>
/// Overlay service for showing busy indicators with optional abort support.
/// </summary>
public sealed class BusyIndicatorService : IOverlayService
{
    private readonly OverlayLayer _layer;

    internal BusyIndicatorService(OverlayLayer layer)
    {
        _layer = layer;
    }

    /// <summary>
    /// Creates and shows a busy indicator.
    /// Dispose the returned <see cref="IBusyIndicator"/> to dismiss it.
    /// </summary>
    /// <param name="message">Initial progress message.</param>
    /// <param name="cancellable">If <c>true</c>, an Abort button is shown.</param>
    public IBusyIndicator Create(string? message = null, bool cancellable = false)
    {
        return new BusyIndicatorSession(_layer, message, cancellable);
    }
}

internal sealed class BusyIndicatorSession : IBusyIndicator
{
    private readonly OverlayLayer _layer;
    private readonly BusyIndicatorPresenter _presenter;
    private readonly CancellationTokenSource? _cts;
    private readonly Window? _window;
    private readonly bool _contentWasEnabled;
    private bool _disposed;

    internal BusyIndicatorSession(OverlayLayer layer, string? message, bool cancellable)
    {
        _layer = layer;
        _cts = cancellable ? new CancellationTokenSource() : null;
        _presenter = new BusyIndicatorPresenter(message, cancellable, _cts);
        _layer.Add(_presenter);
        _presenter.FadeIn();

        // Disable window content and prevent closing
        _window = _presenter.Parent as Window;
        if (_window != null)
        {
            if (_window.Content is UIElement content)
            {
                _contentWasEnabled = content.IsEnabled;
                content.IsEnabled = false;
            }
            _window.Closing += OnWindowClosing;
        }
    }

    public CancellationToken CancellationToken => _cts?.Token ?? CancellationToken.None;

    public void NotifyProgress(string message)
    {
        if (_disposed)
        {
            return;
        }

        _presenter.UpdateMessage(message);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // Restore window state
        if (_window != null)
        {
            _window.Closing -= OnWindowClosing;
            if (_window.Content is UIElement content)
            {
                content.IsEnabled = _contentWasEnabled;
            }
        }

        _presenter.FadeOut(() =>
        {
            _layer.Remove(_presenter);
            _presenter.StopAnimation();
            _cts?.Dispose();
        });
    }

    private void OnWindowClosing(ClosingEventArgs e)
    {
        if (!_disposed)
        {
            e.Cancel = true;
        }
    }
}

/// <summary>
/// Internal presenter control for busy indicator.
/// Grid layout: Row 0 (*) = bottom-aligned ring + abort, Row 1 (Auto) = spacing, Row 2 (*) = top-aligned message.
/// </summary>
internal sealed class BusyIndicatorPresenter : Control, IVisualTreeHost
{
    private const string SURFACE_STYLE = "busy-indicator-surface";

    // Without a static constructor the type is beforefieldinit, and nothing reads the fields below,
    // so the registrations can still be pending when the presenter resolves its styles.
    static BusyIndicatorPresenter() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<BusyIndicatorPresenter>(static () => new Style(typeof(BusyIndicatorPresenter))
        {
            Setters =
            [
                Setter.Create(BackgroundProperty, theme => ThemeColors.BusyScrim(theme)),

                // The overlay paints its own background, so the text on it takes the matching theme color.
                Setter.Create(ForegroundProperty, theme => theme.Palette.WindowText),
            ],
        });

    private static readonly bool _surfaceStyleRegistered =
        FrameworkNamedStyles.Register(SURFACE_STYLE, static () => new Style(typeof(Control))
        {
            Setters =
            [
                Setter.Create(BackgroundProperty, theme => theme.Palette.ControlBackground),
                Setter.Create(CornerRadiusProperty, theme => theme.Metrics.ControlCornerRadius),
            ],
        });

    private const int FadeDurationMs = 250;

    private readonly ProgressIndicator _ring;
    private readonly Label _messageLabel;
    private readonly CancellationTokenSource? _cts;
    private readonly bool _cancellable;
    private AnimationClock? _fadeClock;

    // Abort UI elements - only created when cancellable
    private readonly Button? _abortButton;

    private readonly TextBlock? _confirmLabel;
    private readonly Button? _yesButton;
    private readonly Button? _noButton;
    private readonly TextBlock? _abortingLabel;
    private readonly Border? _abortArea;
    private readonly Grid? _confirmPanel;
    private readonly StackPanel? _abortPanel;

    private AbortState _abortState = AbortState.Normal;
    private readonly Grid _child;

    private enum AbortState
    {
        Normal, Confirming, Aborting
    }


    public static readonly MewProperty<double> RingSizeProperty =
        MewProperty<double>.Register<BusyIndicatorPresenter>(nameof(RingSize), 64.0,
            MewPropertyOptions.AffectsLayout,
            static (self, _, newValue) => self.OnRingSizePropertyChanged(newValue));

    private void OnRingSizePropertyChanged(double ringSize)
    {
        var clamped = Math.Max(32, Math.Min(256, ringSize));
        _ring.Width = clamped;
        _ring.Height = clamped;
    }


    public double RingSize
    {
        get => GetValue(RingSizeProperty);
        set => SetValue(RingSizeProperty, value);
    }

    internal BusyIndicatorPresenter(string? message, bool cancellable, CancellationTokenSource? cts)
    {
        _cancellable = cancellable;
        _cts = cts;

        _ring = new ProgressIndicator
        {
            IsActive = true,
            Width = RingSizeProperty.DefaultValue,
            Height = RingSizeProperty.DefaultValue,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _ring.WithTheme((t, c) => c.Foreground = t.Palette.Accent);

        _messageLabel = new Label
        {
            StyleName = SURFACE_STYLE,
            HorizontalAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(8, 4),
            Margin = new Thickness(0, 8, 0, 0),
            IsVisible = message != null,
        };

        if (message != null)
        {
            _messageLabel.Text = message;
        }

        // Center stack: ring + abort + message, all vertically stacked
        var centerStack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center
        };
        centerStack.Vertical().Spacing(4);
        centerStack.Add(_ring);

        if (cancellable)
        {
            // Normal state: "Abort" button (flat style)
            _abortButton = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Content = new Label
                {
                    Text = MewUIStrings.CommonAbort.Value,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            ApplyFlatButtonStyle(_abortButton);
            _abortButton.Click += OnAbortClicked;


            // Confirm state: message + Yes/No buttons
            _confirmLabel = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Text = MewUIStrings.BusyIndicatorAbortConfirmation.Value
            };

            _yesButton = new Button
            {
                Content = new Label
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Text = MewUIStrings.CommonYes.Value
                },
            };
            ApplyFlatButtonStyle(_yesButton);
            _yesButton.Click += OnYesClicked;

            _noButton = new Button
            {
                Content = new Label
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Text = MewUIStrings.CommonNo.Value
                },
            };
            ApplyFlatButtonStyle(_noButton);
            _noButton.Click += OnNoClicked;

            _confirmPanel = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                IsVisible = false
            };
            _confirmPanel.Columns("Auto,*,*").Spacing(8);
            _confirmPanel.Add(_confirmLabel);
            _confirmPanel.Add(_yesButton);
            _confirmPanel.Add(_noButton);

            // Aborting state label
            _abortingLabel = new TextBlock
            {
                Text = MewUIStrings.BusyIndicatorAborting.Value,
                IsVisible = false
            };

            // Border wraps abort message area
            _abortArea = new Border
            {
                StyleName = SURFACE_STYLE,
                Child = _abortingLabel,
                Padding = new(8, 4),
                HorizontalAlignment = HorizontalAlignment.Center
            };

            // Container that switches between the three states
            _abortPanel = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 0)
            };
            _abortPanel.Add(_abortButton);
            _abortPanel.Add(_confirmPanel);
            _abortPanel.Add(_abortArea);


            centerStack.Add(_abortPanel);
        }

        centerStack.Add(_messageLabel);

        // Build grid: *,Auto,* - centers everything vertically
        var grid = new Grid();
        grid.Rows("2*,Auto,*");

        centerStack.Row(1);
        grid.Add(centerStack);

        _child = grid;
        _child.Parent = this;
        IsHitTestVisible = true; // block input to controls behind the overlay


        // Nothing shows until the fade starts.
        Opacity = 0;
    }

    private void ApplyFlatButtonStyle(Button button)
    {
        button.Padding(4, 2);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.MinHeight = 0;
        button.Height = double.NaN;
    }

    internal void FadeIn()
    {
        _fadeClock?.Stop();
        _fadeClock = new AnimationClock(TimeSpan.FromMilliseconds(FadeDurationMs), Easing.EaseOutCubic)
            .AttachTo(this);
        _fadeClock.TickCallback = progress =>
        {
            Opacity = progress;
        };
        _fadeClock.Start();
    }

    internal void FadeOut(Action onCompleted)
    {
        _fadeClock?.Stop();
        _fadeClock = new AnimationClock(TimeSpan.FromMilliseconds(FadeDurationMs), Easing.EaseInCubic)
            .AttachTo(this);
        _fadeClock.TickCallback = progress =>
        {
            Opacity = 1.0 - progress;
        };
        _fadeClock.CompletedCallback = onCompleted;
        _fadeClock.Start();
    }

    protected override Size MeasureContent(Size availableSize)
    {
        _child.Measure(availableSize);
        return _child.DesiredSize;
    }

    protected override void ArrangeContent(Rect bounds)
    {
        _child.Arrange(bounds);
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor) => visitor(_child);

    internal void UpdateMessage(string message)
    {
        _messageLabel.Text = message;
        _messageLabel.IsVisible = true;
    }

    internal void StopAnimation()
    {
        _ring.IsActive = false;
    }

    private void SetAbortState(AbortState state)
    {
        if (!_cancellable)
        {
            return;
        }

        _abortState = state;

        _abortButton!.IsVisible = state == AbortState.Normal;
        _confirmPanel!.IsVisible = state == AbortState.Confirming;
        _abortingLabel!.IsVisible = state == AbortState.Aborting;
    }



    private void OnAbortClicked()
    {
        if (_abortState == AbortState.Normal)
        {
            SetAbortState(AbortState.Confirming);
        }
    }

    private void OnYesClicked()
    {
        if (_abortState == AbortState.Confirming)
        {
            SetAbortState(AbortState.Aborting);
            if (_cts?.Token.CanBeCanceled == true)
            {
                _cts?.Cancel();
            }
        }
    }

    private void OnNoClicked()
    {
        if (_abortState == AbortState.Confirming)
        {
            SetAbortState(AbortState.Normal);
        }
    }
}
