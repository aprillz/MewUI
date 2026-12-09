using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Gallery;

internal static partial class CustomLook
{
    private const double BOX_SIZE = 20;
    private const double BOX_SPACING = 8;
    private const double SWITCH_WIDTH = 44;
    private const double SWITCH_HEIGHT = 24;
    private const double SWITCH_THUMB = 18;
    private const double GLYPH_AREA_WIDTH = 28;

    private static void DefineButtons(StyleSheet sheet)
    {
        // RepeatButton has no rule of its own and takes the Button rule through its base type.
        sheet.Define<Button>(Style.DeriveFromDefault<Button>(
            setters: [.. FaceSetters(), TemplateOf<Button>(BuildFace)],
            triggers: FaceTriggers(),
            transitions: ColorTransitions));

        sheet.Define<ToggleButton>(Style.DeriveFromDefault<ToggleButton>(
            setters: [.. FaceSetters(), TemplateOf<ToggleButton>(BuildFace)],
            triggers: [.. FaceTriggers(), .. MarkedTriggers(VisualStateFlags.Checked)],
            transitions: ColorTransitions));

        sheet.Define<CheckBox>(Style.DeriveFromDefault<CheckBox>(
            setters: [.. MarkSetters(), TemplateOf<CheckBox>(BuildCheckBox)],
            triggers: MarkTriggers(VisualStateFlags.Checked, VisualStateFlags.Indeterminate)));

        sheet.Define<RadioButton>(Style.DeriveFromDefault<RadioButton>(
            setters: [.. MarkSetters(), TemplateOf<RadioButton>(BuildRadioButton)],
            triggers: MarkTriggers(VisualStateFlags.Checked)));

        sheet.Define<ToggleSwitch>(Style.DeriveFromDefault<ToggleSwitch>(
            setters:
            [
                Background(Surface),
                BorderBrush(Line),
                BorderThickness(1),
                Foreground(Ink),
                Setter.Create(ToggleSwitch.ThumbBrushProperty, InkMuted),
                Padding(_labelledPadding),
                RingBrush(Color.Transparent),
                TemplateOf<ToggleSwitch>(BuildToggleSwitch),
            ],
            triggers:
            [
                When(VisualStateFlags.Hot, BorderBrush(Accent)),
                When(VisualStateFlags.Pressed, Background(SurfacePressed)),
                When(VisualStateFlags.Checked, Background(Accent), BorderBrush(Accent), Setter.Create(ToggleSwitch.ThumbBrushProperty, InkOnAccent)),
                When(VisualStateFlags.Checked | VisualStateFlags.Hot, Background(AccentHot), BorderBrush(AccentHot)),
                When(VisualStateFlags.Checked | VisualStateFlags.Pressed, Background(AccentPressed), BorderBrush(AccentPressed)),
                When(VisualStateFlags.FocusVisible, RingBrush(Accent)),
                When(VisualStateFlags.Invalid, BorderBrush(Danger)),
                WhenDisabled(Background(DisabledSurface), BorderBrush(DisabledSurface), Foreground(DisabledInk), Setter.Create(ToggleSwitch.ThumbBrushProperty, DisabledInk)),
                WhenDisabled(VisualStateFlags.Checked, Background(AccentMuted), BorderBrush(AccentMuted), Setter.Create(ToggleSwitch.ThumbBrushProperty, InkOnAccent)),
            ],
            transitions: ColorTransitions));

        sheet.Define(FACE_WHOLE, static () => CreateFaceStyle(static radius => new CornerRadius(radius)));
        sheet.Define(FACE_LEFT, static () => CreateFaceStyle(static radius => new CornerRadius(radius, 0, 0, radius)));
        sheet.Define(FACE_RIGHT, static () => CreateFaceStyle(static radius => new CornerRadius(0, radius, radius, 0)));
        sheet.Define(PLAIN_TOGGLE, static () => new Style(typeof(ToggleButton))
        {
            OverridesDefaultStyle = true,
            Setters =
            [
                Background(Color.Transparent),
                BorderThickness(0),
                Corners(ROW_RADIUS),
                Padding(new Thickness(4)),
                TemplateOf<ToggleButton>(static (_, ctx) => Chrome(ctx, new ContentPresenter())),
            ],
            Triggers =
            [
                When(VisualStateFlags.Hot, Background(SurfaceHot)),
                When(VisualStateFlags.Pressed, Background(SurfacePressed)),
            ],
        });
        sheet.Define(GHOST_BUTTON, static () => Style.DeriveFromDefault<Button>(
            setters:
            [
                Background(Surface.WithAlpha(0)),
                BorderBrush(Accent.WithAlpha(0)),
                BorderThickness(1),
                Corners(PILL_RADIUS),
                Foreground(Ink),
                Padding(new Thickness(8, 2, 8, 2)),
                MinHeight(28),
                TemplateOf<Button>(BuildFace),
            ],
            triggers:
            [
                When(VisualStateFlags.Hot, Background(SurfaceHot)),
                When(VisualStateFlags.Pressed, Background(SurfacePressed)),
                When(VisualStateFlags.FocusVisible, BorderBrush(Accent)),
                WhenDisabled(Foreground(DisabledInk)),
            ],
            transitions: ColorTransitions));

        sheet.Define<DropDownButton>(Style.DeriveFromDefault<DropDownButton>(
            setters: [.. FaceSetters(), Padding(new Thickness(16, 0, 4, 0)), TemplateOf<DropDownButton>(BuildDropDownButton)],
            triggers: OwnerOfFacesTriggers(),
            transitions: ColorTransitions));

        sheet.Define<SplitButton>(Style.DeriveFromDefault<SplitButton>(
            setters: [.. FaceSetters(), TemplateOf<SplitButton>(BuildSplitButton)],
            triggers: OwnerOfFacesTriggers(),
            transitions: ColorTransitions));
    }

    /// <summary>The states of a control whose faces show hot and pressed on their own.</summary>
    private static StateTrigger[] OwnerOfFacesTriggers() =>
    [
        When(VisualStateFlags.Active, BorderBrush(Accent)),
        When(VisualStateFlags.FocusVisible, BorderBrush(Accent)),
        WhenDisabled(Background(DisabledSurface), BorderBrush(DisabledSurface), Foreground(DisabledInk)),
    ];

    private static SetterBase[] FaceSetters() =>
    [
        Background(Surface),
        BorderBrush(Line),
        BorderThickness(1),
        Corners(PILL_RADIUS),
        Foreground(Ink),
        Padding(new Thickness(16, 4, 16, 4)),
        MinHeight(FIELD_HEIGHT),
    ];

    private static StateTrigger[] FaceTriggers() =>
    [
        When(VisualStateFlags.Hot, Background(SurfaceHot)),
        When(VisualStateFlags.Pressed, Background(SurfacePressed), BorderBrush(Accent)),
        // A tool bar's overflow button is a Button that stays active while its popup is up.
        When(VisualStateFlags.Active, Background(SurfacePressed), BorderBrush(Accent)),
        When(VisualStateFlags.FocusVisible, BorderBrush(Accent)),
        WhenDisabled(Background(DisabledSurface), BorderBrush(DisabledSurface), Foreground(DisabledInk)),
    ];

    private static Element BuildFace<T>(T owner, ControlTemplateContext ctx) where T : Control
        => Chrome(ctx, new ContentPresenter().Center());

    // A face lies on its owner's pill: it draws only its own state, clipped to its side of the pill.
    private static Style CreateFaceStyle(Func<double, CornerRadius> corners)
        => Style.DeriveFromDefault<Button>(
            setters:
            [
                Background(SurfaceHot.WithAlpha(0)),
                BorderThickness(0),
                Foreground(Ink),
                TemplateOf<Button>((_, ctx) =>
                {
                    var fill = new Border { Child = new ContentPresenter() };
                    ctx.Bind(fill, Control.BackgroundProperty);
                    ctx.Bind(fill, Control.PaddingProperty);
                    ctx.Bind(fill, Border.NonUniformCornerRadiusProperty, Control.CornerRadiusProperty, corners);
                    return fill;
                }),
            ],
            triggers:
            [
                When(VisualStateFlags.Hot, Background(SurfaceHot)),
                When(VisualStateFlags.Pressed, Background(SurfacePressed)),
                WhenDisabled(Foreground(DisabledInk)),
            ],
            transitions: [Transition.Create(Control.BackgroundProperty, 120)]);

    private static Element BuildDropDownButton(DropDownButton owner, ControlTemplateContext ctx)
    {
        var contentHost = new Border { Child = new ContentPresenter().CenterVertical() }.Column(0);
        ctx.Bind(contentHost, Control.PaddingProperty);

        var face = new Button
        {
            StyleName = FACE_WHOLE,
            Focusable = false,
            IsTabStop = false,
            Padding = Thickness.Zero,
            Content = new Grid()
                .Columns(GridLength.Star, GridLength.Pixels(GLYPH_AREA_WIDTH))
                .Children(contentHost, Chevron(GlyphKind.ChevronDown).Column(1)),
        };
        ctx.Register(DropDownButton.PART_DROP_DOWN_BUTTON, face);
        ctx.Bind(face, Control.CornerRadiusProperty);

        var chrome = new Border { Child = face, ClipToBounds = true };
        ctx.BindChrome(chrome);
        return chrome;
    }

    private static Element BuildSplitButton(SplitButton owner, ControlTemplateContext ctx)
    {
        var primary = new Button
        {
            StyleName = FACE_LEFT,
            Focusable = false,
            IsTabStop = false,
            Content = new ContentPresenter().CenterVertical(),
        }.Column(0);
        ctx.Register(SplitButton.PART_PRIMARY_BUTTON, primary);
        ctx.Bind(primary, Control.PaddingProperty);
        ctx.Bind(primary, Control.CornerRadiusProperty);

        var separator = new Border
        {
            Width = 1,
            Margin = new Thickness(0, 7),
            Background = Line,
            HorizontalAlignment = HorizontalAlignment.Right,
            IsHitTestVisible = false,
        }.Column(0);

        var dropDown = new Button
        {
            StyleName = FACE_RIGHT,
            Focusable = false,
            IsTabStop = false,
            Padding = Thickness.Zero,
            Content = Chevron(GlyphKind.ChevronDown),
        }.Column(1);
        ctx.Register(SplitButton.PART_DROP_DOWN_BUTTON, dropDown);
        ctx.Bind(dropDown, Control.CornerRadiusProperty);

        var chrome = new Border
        {
            Child = new Grid()
                .Columns(GridLength.Star, GridLength.Pixels(GLYPH_AREA_WIDTH + 4))
                .Children(primary, separator, dropDown),
            ClipToBounds = true,
        };
        ctx.BindChrome(chrome);
        return chrome;
    }

    private static GlyphElement Chevron(GlyphKind kind) => new GlyphElement { Kind = kind }.Center();

    private static SetterBase[] MarkSetters() =>
    [
        Background(Color.Transparent),
        Foreground(Ink),
        Padding(_labelledPadding),
        Setter.ForTarget(NAME_BOX, Control.BackgroundProperty, Surface),
        Setter.ForTarget(NAME_BOX, Control.BorderBrushProperty, InkMuted),
        RingBrush(Color.Transparent),
    ];

    private static readonly Thickness _labelledPadding = new(4, 3, 8, 3);

    private static Setter RingBrush(Color color) => Setter.ForTarget(NAME_RING, Control.BorderBrushProperty, color);

    private static StateTrigger[] MarkTriggers(params VisualStateFlags[] markedStates)
    {
        var triggers = new List<StateTrigger>
        {
            When(VisualStateFlags.Hot, Setter.ForTarget(NAME_BOX, Control.BorderBrushProperty, Accent)),
            When(VisualStateFlags.Pressed, Setter.ForTarget(NAME_BOX, Control.BackgroundProperty, SurfacePressed)),
        };
        foreach (var state in markedStates)
        {
            triggers.Add(When(state,
                Setter.ForTarget(NAME_BOX, Control.BackgroundProperty, Accent),
                Setter.ForTarget(NAME_BOX, Control.BorderBrushProperty, Accent)));
            triggers.Add(When(state | VisualStateFlags.Hot,
                Setter.ForTarget(NAME_BOX, Control.BackgroundProperty, AccentHot),
                Setter.ForTarget(NAME_BOX, Control.BorderBrushProperty, AccentHot)));
            triggers.Add(When(state | VisualStateFlags.Pressed,
                Setter.ForTarget(NAME_BOX, Control.BackgroundProperty, AccentPressed),
                Setter.ForTarget(NAME_BOX, Control.BorderBrushProperty, AccentPressed)));
        }

        triggers.Add(When(VisualStateFlags.FocusVisible, RingBrush(Accent)));
        triggers.Add(When(VisualStateFlags.Invalid, Setter.ForTarget(NAME_BOX, Control.BorderBrushProperty, Danger)));
        triggers.Add(WhenDisabled(
            Foreground(DisabledInk),
            Setter.ForTarget(NAME_BOX, Control.BackgroundProperty, DisabledSurface),
            Setter.ForTarget(NAME_BOX, Control.BorderBrushProperty, DisabledSurface)));
        foreach (var state in markedStates)
        {
            triggers.Add(WhenDisabled(state,
                Setter.ForTarget(NAME_BOX, Control.BackgroundProperty, AccentMuted),
                Setter.ForTarget(NAME_BOX, Control.BorderBrushProperty, AccentMuted)));
        }

        return [.. triggers];
    }

    private static Element BuildCheckBox(CheckBox owner, ControlTemplateContext ctx)
    {
        var mark = new GlyphElement { Kind = GlyphKind.CheckMark, GlyphSize = 5, StrokeThickness = 2 }.Center();
        ctx.Bind(mark, UIElement.IsVisibleProperty, CheckBox.IsCheckedProperty, static value => value == true);
        var indeterminate = new GlyphElement { Kind = GlyphKind.IndeterminateMark, GlyphSize = 5, StrokeThickness = 2 }.Center();
        ctx.Bind(indeterminate, UIElement.IsVisibleProperty, CheckBox.IsCheckedProperty, static value => value == null);

        var marks = new Grid().Children(mark, indeterminate);
        Paint(marks, InkOnAccent);

        var box = new Border
        {
            Width = BOX_SIZE,
            Height = BOX_SIZE,
            CornerRadius = 7,
            BorderThickness = 1.5,
            VerticalAlignment = VerticalAlignment.Center,
            Child = marks,
        };
        ctx.Register(NAME_BOX, box);
        return Labelled(ctx, box);
    }

    private static Element BuildRadioButton(RadioButton owner, ControlTemplateContext ctx)
    {
        var dot = new Border { Width = 8, Height = 8, CornerRadius = 4, Background = InkOnAccent }.Center();
        ctx.Bind(dot, UIElement.IsVisibleProperty, ToggleBase.IsCheckedProperty);

        var circle = new Border
        {
            Width = BOX_SIZE,
            Height = BOX_SIZE,
            CornerRadius = BOX_SIZE / 2,
            BorderThickness = 1.5,
            VerticalAlignment = VerticalAlignment.Center,
            Child = dot,
        };
        ctx.Register(NAME_BOX, circle);
        return Labelled(ctx, circle);
    }

    private static Element BuildToggleSwitch(ToggleSwitch owner, ControlTemplateContext ctx)
    {
        var thumb = new Border
        {
            Width = SWITCH_THUMB,
            Height = SWITCH_THUMB,
            CornerRadius = SWITCH_THUMB / 2,
            Margin = new Thickness((SWITCH_HEIGHT - SWITCH_THUMB) / 2 - 1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ctx.Bind(thumb, Control.BackgroundProperty, ToggleSwitch.ThumbBrushProperty);
        ctx.Bind(thumb, FrameworkElement.HorizontalAlignmentProperty, ToggleBase.IsCheckedProperty,
            static isChecked => isChecked ? HorizontalAlignment.Right : HorizontalAlignment.Left);

        var track = new Border
        {
            Width = SWITCH_WIDTH,
            Height = SWITCH_HEIGHT,
            CornerRadius = SWITCH_HEIGHT / 2,
            VerticalAlignment = VerticalAlignment.Center,
            Child = thumb,
        };
        ctx.Bind(track, Control.BackgroundProperty);
        ctx.Bind(track, Control.BorderBrushProperty);
        ctx.Bind(track, Control.BorderThicknessProperty);
        return Labelled(ctx, track);
    }

    /// <summary>The indicator at the left and the owner's content beside it, in a ring that shows the keyboard focus.</summary>
    private static Element Labelled(ControlTemplateContext ctx, FrameworkElement indicator)
    {
        var content = new ContentPresenter { Margin = new Thickness(BOX_SPACING, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }.Column(1);
        var root = new Border
        {
            Background = Color.Transparent,
            BorderThickness = 1,
            CornerRadius = ROW_RADIUS,
            Child = new Grid().Columns(GridLength.Auto, GridLength.Star).Children(indicator.Column(0), content),
        };
        ctx.Bind(root, Control.PaddingProperty);
        ctx.Register(NAME_RING, root);
        return root;
    }
}
