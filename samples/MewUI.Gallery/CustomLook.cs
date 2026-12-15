using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Gallery;

/// <summary>
/// A look of rounded shapes on a fixed navy and orange palette that replaces the style and template of every
/// templated control under the element that holds <see cref="CreateSheet"/>. Its styles set
/// <see cref="Style.OverridesDefaultStyle"/>, so no color or state of the default look shows through, and it
/// reads no theme color, so it looks the same in light and dark.
/// </summary>
internal static partial class CustomLook
{
    public static readonly Color Backdrop = Color.FromRgb(0x10, 0x17, 0x2A);
    public static readonly Color Panel = Color.FromRgb(0x18, 0x21, 0x3A);
    public static readonly Color Surface = Color.FromRgb(0x1F, 0x2A, 0x44);
    public static readonly Color SurfaceHot = Color.FromRgb(0x2A, 0x3A, 0x5E);
    public static readonly Color SurfacePressed = Color.FromRgb(0x35, 0x4A, 0x75);
    public static readonly Color Line = Color.FromRgb(0x3D, 0x50, 0x80);
    public static readonly Color Accent = Color.FromRgb(0xFF, 0x8A, 0x3D);
    public static readonly Color AccentHot = Color.FromRgb(0xFF, 0xA4, 0x63);
    public static readonly Color AccentPressed = Color.FromRgb(0xE8, 0x74, 0x24);
    public static readonly Color Ink = Color.FromRgb(0xF2, 0xF4, 0xFA);
    public static readonly Color InkMuted = Color.FromRgb(0x9A, 0xA7, 0xC7);
    public static readonly Color InkOnAccent = Color.FromRgb(0x1A, 0x1F, 0x2E);
    public static readonly Color DisabledSurface = Color.FromRgb(0x2A, 0x33, 0x47);
    public static readonly Color DisabledInk = Color.FromRgb(0x6B, 0x75, 0x90);
    public static readonly Color AccentMuted = Color.FromRgb(0x7A, 0x52, 0x3C);
    public static readonly Color Danger = Color.FromRgb(0xFF, 0x5C, 0x6C);

    // Controls with a fixed height are pills: the radius is half of FIELD_HEIGHT.
    private const double FIELD_HEIGHT = 32;
    private const double PILL_RADIUS = FIELD_HEIGHT / 2;
    private const double PANEL_RADIUS = 12;
    private const double ROW_RADIUS = 8;
    // The padding of the framework's own rows; the styles here replace that look, so they state it.
    private static readonly Thickness ROW_PADDING = new(8, 2, 8, 2);

    private const string FACE_WHOLE = "look-face";
    private const string FACE_LEFT = "look-face-left";
    private const string FACE_RIGHT = "look-face-right";
    private const string PLAIN_TOGGLE = "look-plain-toggle";
    private const string GHOST_BUTTON = "look-ghost-button";
    private const string SLIDER_THUMB = "look-slider-thumb";
    private const string SCROLL_THUMB = "look-scroll-thumb";

    private const string NAME_BOX = "Box";
    private const string NAME_BADGE = "Badge";
    private const string NAME_RING = "Ring";

    /// <summary>Creates the sheet that carries the look; set it on the element whose subtree takes it.</summary>
    public static StyleSheet CreateSheet()
    {
        var sheet = new StyleSheet();
        DefineButtons(sheet);
        DefineRanges(sheet);
        DefineText(sheet);
        DefineDropDowns(sheet);
        DefineItems(sheet);
        DefineMenus(sheet);
        DefineContainers(sheet);
        return sheet;
    }

    /// <summary>A style that takes nothing from the default style of <typeparamref name="T"/>: the look states every value it shows.</summary>
    private static Style Look<T>(
        IReadOnlyList<SetterBase> setters,
        IReadOnlyList<StateTrigger>? triggers = null,
        IReadOnlyList<Transition>? transitions = null)
        where T : FrameworkElement
        => new(typeof(T))
        {
            OverridesDefaultStyle = true,
            Setters = setters,
            Triggers = triggers ?? [],
            Transitions = transitions ?? [],
        };

    /// <summary>The application font, which the root of a popup states itself.</summary>
    private static SetterBase[] PopupFontSetters() =>
    [
        Setter.Create(TextElement.FontFamilyProperty, static theme => theme.Metrics.FontFamily),
        Setter.Create(TextElement.FontSizeProperty, static theme => theme.Metrics.FontSize),
        Setter.Create(TextElement.FontWeightProperty, static theme => theme.Metrics.FontWeight),
    ];

    private static Setter TemplateOf<T>(Func<T, ControlTemplateContext, Element> build) where T : Control
        => Setter.Create(Control.TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<T>(build));

    private static IReadOnlyList<Transition> ColorTransitions { get; } =
    [
        Transition.Create(Control.BackgroundProperty, 120),
        Transition.Create(Control.BorderBrushProperty, 120),
    ];

    private static StateTrigger When(VisualStateFlags match, params SetterBase[] setters)
        => new() { Match = match, Setters = setters };

    private static StateTrigger WhenDisabled(params SetterBase[] setters)
        => new() { Exclude = VisualStateFlags.Enabled, Setters = setters };

    private static StateTrigger WhenDisabled(VisualStateFlags match, params SetterBase[] setters)
        => new() { Match = match, Exclude = VisualStateFlags.Enabled, Setters = setters };

    /// <summary>The accent fill of a marked (checked or selected) face in each state the mark combines with; they follow the face's own triggers.</summary>
    private static StateTrigger[] MarkedTriggers(VisualStateFlags marked) =>
    [
        When(marked, Background(Accent), BorderBrush(Accent), Foreground(InkOnAccent)),
        When(marked | VisualStateFlags.Hot, Background(AccentHot), BorderBrush(AccentHot)),
        When(marked | VisualStateFlags.Pressed, Background(AccentPressed), BorderBrush(AccentPressed)),
        When(marked | VisualStateFlags.FocusVisible, BorderBrush(Ink)),
        WhenDisabled(marked, Background(AccentMuted), BorderBrush(AccentMuted), Foreground(InkOnAccent)),
    ];

    /// <summary>The frame and ink of a disabled panel, whose own background stays.</summary>
    private static StateTrigger PanelDisabled(params SetterBase[] setters)
        => new() { Exclude = VisualStateFlags.Enabled, Setters = [BorderBrush(DisabledSurface), Foreground(DisabledInk), .. setters] };

    private static Setter BadgeFill(Color color) => Setter.ForTarget(NAME_BADGE, Control.BackgroundProperty, color);

    private static Setter Background(Color color) => Setter.Create(Control.BackgroundProperty, color);

    private static Setter BorderBrush(Color color) => Setter.Create(Control.BorderBrushProperty, color);

    private static Setter Foreground(Color color) => Setter.Create(TextElement.ForegroundProperty, color);

    private static Setter Corners(double radius) => Setter.Create(Control.CornerRadiusProperty, radius);

    private static Setter BorderThickness(double thickness) => Setter.Create(Control.BorderThicknessProperty, thickness);

    private static Setter Padding(Thickness padding) => Setter.Create(Control.PaddingProperty, padding);

    private static Setter MinHeight(double height) => Setter.Create(FrameworkElement.MinHeightProperty, height);

    /// <summary>A rounded panel that draws the owner's chrome around one child.</summary>
    private static Border Chrome(ControlTemplateContext ctx, UIElement child, bool bindPadding = true)
    {
        var chrome = new Border { Child = child };
        ctx.BindChrome(chrome);
        if (bindPadding)
        {
            ctx.Bind(chrome, Control.PaddingProperty);
        }

        return chrome;
    }

    /// <summary>A border the control fills with its own working elements.</summary>
    private static Border Host(ControlTemplateContext ctx, string partName)
    {
        var host = new Border();
        ctx.Register(partName, host);
        return host;
    }

    private static void Paint(Element element, Color foreground)
        => element.SetValue(TextElement.ForegroundProperty, foreground);
}
