using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// Places the <see cref="DockDropIndicator"/> over the candidate drop zone during a drag. Lives in the window's
/// <see cref="OverlayLayer"/>, hit-test invisible; the zone is in window coordinates
/// (<see cref="Model.DropInfo.Rect"/>). Fades the indicator in and out and moves it when the zone changes, ticked
/// off <see cref="AnimationClock"/> with the render loop.
/// </summary>
internal sealed class DockDropIndicatorHost : FrameworkElement, IVisualTreeHost
{
    private static readonly TimeSpan MorphDuration = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(120);

    private readonly OverlayLayer _overlayLayer;
    private readonly DockDropIndicator _indicator = new() { Opacity = 0 };

    private Rect _targetRect;
    private Rect _currentRect;
    private Rect _morphStartRect;

    private readonly AnimationClock _morphClock;
    private readonly AnimationClock _fadeClock;

    private double _opacity;
    private double _fadeFrom;
    private double _fadeTo;
    private bool _visible;
    private bool _hasShown;
    private bool _dismissing;

    public DockDropIndicatorHost(OverlayLayer overlayLayer)
    {
        _overlayLayer = overlayLayer;
        IsHitTestVisible = false;
        AttachChild(_indicator);

        _morphClock = new AnimationClock(MorphDuration, Easing.EaseOutCubic) { TickCallback = OnMorphTick };
        _fadeClock = new AnimationClock(FadeDuration, Easing.EaseOutQuad)
        {
            TickCallback = OnFadeTick,
            CompletedCallback = OnFadeCompleted,
        };
    }

    /// <summary>Shows the indicator over <paramref name="area"/> (window coords), inset by <paramref name="margin"/>.</summary>
    public void HighlightArea(Rect area, double margin)
    {
        var rect = new Rect(
            area.X + margin,
            area.Y + margin,
            Math.Max(0, area.Width - margin * 2),
            Math.Max(0, area.Height - margin * 2));

        if (!_visible)
        {
            _visible = true;
            FadeTo(1.0);
        }

        if (!_hasShown)
        {
            _hasShown = true;
            _morphClock.Stop();
            _targetRect = rect;
            MoveTo(rect);
            return;
        }

        if (_targetRect == rect)
        {
            return;
        }

        _targetRect = rect;
        _morphStartRect = _currentRect;
        _morphClock.Start();
    }

    /// <summary>Fades out but keeps the element so a later <see cref="HighlightArea"/> can re-show it.</summary>
    public void Hide()
    {
        if (!_visible)
        {
            return;
        }
        _visible = false;
        _hasShown = false;
        FadeTo(0.0);
    }

    /// <summary>Fades out and removes itself from the overlay when the fade completes (drag end).</summary>
    public void Dismiss()
    {
        _dismissing = true;
        _visible = false;
        FadeTo(0.0);
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor) => visitor(_indicator);

    protected override Size MeasureOverride(Size availableSize)
    {
        _indicator.Measure(_currentRect.Size);
        return Size.Empty;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _indicator.Place(_currentRect);
        return finalSize;
    }

    protected override UIElement? OnHitTest(Point point) => null;

    private void MoveTo(Rect rect)
    {
        _currentRect = rect;
        InvalidateMeasure();
        InvalidateArrange();
    }

    private void SetOpacity(double opacity)
    {
        _opacity = opacity;
        _indicator.Opacity = opacity;
    }

    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);
        if (newRoot is null)
        {
            _morphClock.Stop();
            _fadeClock.Stop();
        }
    }

    private void FadeTo(double targetOpacity)
    {
        _fadeFrom = _opacity;
        _fadeTo = targetOpacity;
        _fadeClock.Start();
    }

    private void OnFadeTick(double progress) => SetOpacity(_fadeFrom + (_fadeTo - _fadeFrom) * progress);

    private void OnFadeCompleted()
    {
        SetOpacity(_fadeTo);
        if (_dismissing && _opacity <= 0)
        {
            _overlayLayer.Remove(this);
        }
    }

    private void OnMorphTick(double progress)
    {
        MoveTo(new Rect(
            _morphStartRect.X + (_targetRect.X - _morphStartRect.X) * progress,
            _morphStartRect.Y + (_targetRect.Y - _morphStartRect.Y) * progress,
            _morphStartRect.Width + (_targetRect.Width - _morphStartRect.Width) * progress,
            _morphStartRect.Height + (_targetRect.Height - _morphStartRect.Height) * progress));
    }
}
