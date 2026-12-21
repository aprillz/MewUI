using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Gallery;

internal static partial class CustomLook
{
    private const double SLIDER_THUMB_SIZE = 18;
    private const double SLIDER_BAR = 6;
    private const double SCROLL_BAR_SIZE = 10;

    private static void DefineRanges(StyleSheet sheet)
    {
        sheet.Define(SLIDER_THUMB, static () => Look<Thumb>(
            setters: [Background(Ink), BorderBrush(Accent), BorderThickness(4), Corners(SLIDER_THUMB_SIZE / 2)],
            triggers:
            [
                When(VisualStateFlags.Hot, BorderBrush(AccentHot)),
                When(VisualStateFlags.Pressed, BorderBrush(AccentPressed)),
                WhenDisabled(Background(DisabledInk), BorderBrush(DisabledSurface)),
            ],
            transitions: ColorTransitions));

        sheet.Define(SCROLL_THUMB, static () => Look<Thumb>(
            setters: [Background(InkMuted.WithAlpha(110)), BorderThickness(0), Corners(SCROLL_BAR_SIZE / 2 - 2)],
            triggers:
            [
                When(VisualStateFlags.Hot, Background(InkMuted)),
                When(VisualStateFlags.Pressed, Background(Accent)),
                WhenDisabled(Background(DisabledInk.WithAlpha(90))),
            ],
            transitions: ColorTransitions));

        sheet.Define<Slider>(Look<Slider>(
            setters:
            [
                Background(Line),
                BorderBrush(Accent.WithAlpha(0)),
                Setter.Create(Slider.FillProperty, Accent),
                MinHeight(SLIDER_THUMB_SIZE + 8),
                TemplateOf<Slider>(BuildSlider),
            ],
            triggers:
            [
                When(VisualStateFlags.Hot, Background(InkMuted)),
                When(VisualStateFlags.FocusVisible, BorderBrush(Accent)),
                When(VisualStateFlags.Invalid, BorderBrush(Danger)),
                WhenDisabled(Background(DisabledSurface), Setter.Create(Slider.FillProperty, DisabledInk)),
            ],
            transitions: [Transition.Create(Control.BorderBrushProperty, 120)]));

        sheet.Define<ScrollBar>(Look<ScrollBar>(
            setters: [Background(Color.Transparent), Corners(SCROLL_BAR_SIZE / 2), TemplateOf<ScrollBar>(BuildScrollBar)],
            triggers:
            [
                When(VisualStateFlags.Hot, Background(Surface.WithAlpha(160))),
                When(VisualStateFlags.Pressed, Background(Surface)),
            ]));

        sheet.Define<ProgressBar>(Look<ProgressBar>(
            setters:
            [
                Background(Surface),
                BorderThickness(0),
                Corners(5),
                Setter.Create(ProgressBar.FillProperty, Accent),
                Setter.Create(FrameworkElement.HeightProperty, 10.0),
                TemplateOf<ProgressBar>(BuildProgressBar),
            ],
            triggers: [WhenDisabled(Background(DisabledSurface), Setter.Create(ProgressBar.FillProperty, DisabledInk))]));

        sheet.Define<ProgressRing>(Look<ProgressRing>(
            setters:
            [
                Background(Surface),
                Foreground(Ink),
                Setter.Create(ProgressRing.FillProperty, Accent),
                TemplateOf<ProgressRing>(BuildProgressRing),
            ],
            triggers: [WhenDisabled(Background(DisabledSurface), Foreground(DisabledInk), Setter.Create(ProgressRing.FillProperty, DisabledInk))]));

        sheet.Define<NumericUpDown>(Look<NumericUpDown>(
            setters: [.. FaceSetters(), Padding(new Thickness(16, 0, 8, 0)), TemplateOf<NumericUpDown>(BuildNumericUpDown)],
            triggers:
            [
                When(VisualStateFlags.Hot, BorderBrush(InkMuted)),
                When(VisualStateFlags.Focused, BorderBrush(Accent)),
                When(VisualStateFlags.Invalid, BorderBrush(Danger)),
                WhenDisabled(Background(DisabledSurface), BorderBrush(DisabledSurface), Foreground(DisabledInk)),
            ],
            transitions: ColorTransitions));
    }

    private static Element BuildSlider(Slider owner, ControlTemplateContext ctx)
    {
        // The track ends each bar at the thumb's edge. Each reaches on to the thumb's middle, so the two read as
        // one bar the thumb sits on instead of ending in a round cap on either side of it.
        const double underThumb = SLIDER_THUMB_SIZE / 2;
        var filled = Bar();
        filled.Margin = new Thickness(0, 0, -underThumb, 0);
        ctx.Bind(filled, Control.BackgroundProperty, Slider.FillProperty);
        var rest = Bar();
        rest.Margin = new Thickness(-underThumb, 0, 0, 0);
        ctx.Bind(rest, Control.BackgroundProperty);

        var track = new Track
        {
            ThumbLength = SLIDER_THUMB_SIZE,
            Thumb = new Thumb { StyleName = SLIDER_THUMB, Height = SLIDER_THUMB_SIZE, VerticalAlignment = VerticalAlignment.Center },
            DecreaseElement = filled,
            IncreaseElement = rest,
        };
        ctx.Register(Slider.PART_TRACK, track);

        // The ring shows the keyboard focus, which the track and its thumb have no way to.
        var ring = new Border
        {
            Child = track,
            BorderThickness = 1,
            CornerRadius = (SLIDER_THUMB_SIZE + 8) / 2,
            Padding = new Thickness(3, 0, 3, 0),
        };
        ctx.Bind(ring, Control.BorderBrushProperty);
        return ring;
    }

    private static Border Bar()
        => new()
        {
            Height = SLIDER_BAR,
            CornerRadius = SLIDER_BAR / 2,
            VerticalAlignment = VerticalAlignment.Center,
        };

    private static Element BuildScrollBar(ScrollBar owner, ControlTemplateContext ctx)
    {
        var track = new Track
        {
            Thumb = new Thumb { StyleName = SCROLL_THUMB },
            DecreaseElement = new Border { Background = Color.Transparent },
            IncreaseElement = new Border { Background = Color.Transparent },
        };
        ctx.Register(ScrollBar.PART_TRACK, track);

        var chrome = new Border { Padding = new Thickness(2), Child = track };
        ctx.Bind(chrome, Control.BackgroundProperty);
        ctx.Bind(chrome, Control.CornerRadiusProperty);
        return chrome;
    }

    private static Element BuildProgressBar(ProgressBar owner, ControlTemplateContext ctx)
    {
        var indicator = new Border { HorizontalAlignment = HorizontalAlignment.Stretch };
        ctx.Bind(indicator, Control.BackgroundProperty, ProgressBar.FillProperty);
        ctx.Bind(indicator, Control.CornerRadiusProperty);
        ctx.Register(ProgressBar.PART_INDICATOR, indicator);

        var track = new Border { Child = indicator };
        ctx.Bind(track, Control.BackgroundProperty);
        ctx.Bind(track, Control.CornerRadiusProperty);
        ctx.Register(ProgressBar.PART_TRACK, track);
        return track;
    }

    private static Element BuildProgressRing(ProgressRing owner, ControlTemplateContext ctx)
    {
        var arc = new RingArc();
        ctx.Bind(arc, RingArc.ValueProperty, RangeBase.ValueProperty);
        ctx.Bind(arc, RingArc.MinimumProperty, RangeBase.MinimumProperty);
        ctx.Bind(arc, RingArc.MaximumProperty, RangeBase.MaximumProperty);
        ctx.Bind(arc, RingArc.TrackBrushProperty, Control.BackgroundProperty);
        ctx.Bind(arc, RingArc.FillProperty, ProgressRing.FillProperty);

        var label = new TextBlock { FontWeight = FontWeight.SemiBold }.Center();
        ctx.Bind(label, TextBlock.TextProperty, RangeBase.ValueProperty, static value => $"{value:0}");
        return new Grid().Children(arc, label);
    }

    private static Element BuildNumericUpDown(NumericUpDown owner, ControlTemplateContext ctx)
    {
        var displayText = new TextBlock().CenterVertical();
        ctx.Register(NumericUpDown.PART_DISPLAY_TEXT, displayText);
        ctx.Bind(displayText, TextBlock.TextProperty, NumericUpDown.DisplayTextProperty);
        // Transparent rather than hidden while editing: the control's width keeps following the formatted value, not the edit text.
        ctx.Bind(displayText, UIElement.OpacityProperty, NumericUpDown.IsEditingProperty, static editing => editing ? 0.0 : 1.0);

        var editBox = new TextBox
        {
            StyleName = BARE_TEXT,
            BorderThickness = 0,
            Background = Color.Transparent,
            Padding = Thickness.Zero,
            MinHeight = 0,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
            IsTabStop = false,
            ImeMode = ImeMode.Disabled,
        };
        ctx.Register(NumericUpDown.PART_TEXT_BOX, editBox);
        ctx.Bind(editBox, UIElement.IsVisibleProperty, NumericUpDown.IsEditingProperty);

        var textHost = new Border { Child = new Grid().Children(displayText, editBox) }.Column(0);
        ctx.Bind(textHost, Control.PaddingProperty);

        var decrease = SpinButton(GlyphKind.Minus).Column(1);
        ctx.Register(NumericUpDown.PART_DECREASE_BUTTON, decrease);
        var increase = SpinButton(GlyphKind.Plus).Column(2);
        ctx.Register(NumericUpDown.PART_INCREASE_BUTTON, increase);

        return Chrome(ctx,
            new Grid().Columns(GridLength.Star, GridLength.Auto, GridLength.Auto).Children(textHost, decrease, increase),
            bindPadding: false);
    }

    private static RepeatButton SpinButton(GlyphKind kind)
        => new()
        {
            StyleName = GHOST_BUTTON,
            Focusable = false,
            IsTabStop = false,
            Width = 26,
            Height = 26,
            Margin = new Thickness(0, 0, 2, 0),
            Padding = Thickness.Zero,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new GlyphElement { Kind = kind },
        };

    /// <summary>A ring drawn as a track circle and an arc for the value's share of the range.</summary>
    private sealed class RingArc : FrameworkElement
    {
        private const double STROKE = 5;

        public static readonly MewProperty<double> ValueProperty =
            MewProperty<double>.Register<RingArc>(nameof(Value), 0.0, MewPropertyOptions.AffectsRender);

        public static readonly MewProperty<double> MinimumProperty =
            MewProperty<double>.Register<RingArc>(nameof(Minimum), 0.0, MewPropertyOptions.AffectsRender);

        public static readonly MewProperty<double> MaximumProperty =
            MewProperty<double>.Register<RingArc>(nameof(Maximum), 100.0, MewPropertyOptions.AffectsRender);

        public static readonly MewProperty<Color> TrackBrushProperty =
            MewProperty<Color>.Register<RingArc>(nameof(TrackBrush), Color.Transparent, MewPropertyOptions.AffectsRender);

        public static readonly MewProperty<Color> FillProperty =
            MewProperty<Color>.Register<RingArc>(nameof(Fill), Color.Transparent, MewPropertyOptions.AffectsRender);

        public double Value => GetValue(ValueProperty);

        public double Minimum => GetValue(MinimumProperty);

        public double Maximum => GetValue(MaximumProperty);

        public Color TrackBrush => GetValue(TrackBrushProperty);

        public Color Fill => GetValue(FillProperty);

        protected override void OnRender(IGraphicsContext context)
        {
            var bounds = Bounds;
            double radius = Math.Min(bounds.Width, bounds.Height) / 2 - STROKE / 2;
            if (radius <= 0)
            {
                return;
            }

            double centerX = bounds.X + bounds.Width / 2;
            double centerY = bounds.Y + bounds.Height / 2;
            context.DrawEllipse(new Rect(centerX - radius, centerY - radius, radius * 2, radius * 2), TrackBrush, STROKE);

            double range = Maximum - Minimum;
            double share = range <= 0 ? 0 : Math.Clamp((Value - Minimum) / range, 0, 1);
            if (share <= 0)
            {
                return;
            }

            double start = -Math.PI / 2;
            var path = new PathGeometry();
            path.Arc(centerX, centerY, radius, radius, start, start + (share * Math.PI * 2));
            context.DrawPath(path, Fill, STROKE);
        }
    }
}
