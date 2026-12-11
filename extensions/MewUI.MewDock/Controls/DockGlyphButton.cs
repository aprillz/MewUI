using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>Names what a small dock button does, which decides the glyph it shows.</summary>
public enum DockGlyphKind
{
    /// <summary>Closes the pane a caption stands for.</summary>
    Close,

    /// <summary>Closes the pane a tab stands for.</summary>
    TabClose,

    /// <summary>Opens the menu of a caption.</summary>
    Menu,

    /// <summary>Docks an auto-hidden pane.</summary>
    Pin,

    /// <summary>Auto-hides a docked pane.</summary>
    Unpin,

    /// <summary>Maximizes a document group.</summary>
    Maximize,

    /// <summary>Restores a maximized document group.</summary>
    Restore,

    /// <summary>Opens the list of the tabs that do not fit their strip.</summary>
    Overflow,
}

/// <summary>
/// The small chromeless button of the dock parts: a tab's close button, the buttons of a caption and the
/// buttons at the end of a tab strip. A template of a dock part creates one for each button part it registers.
/// </summary>
public sealed class DockGlyphButton : Button
{
    static DockGlyphButton() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DockGlyphButton>(DockStyles.CreateGlyphButtonStyle);

    /// <summary>Identifies <see cref="Kind"/>, for a style condition.</summary>
    public static readonly MewProperty<DockGlyphKind> KindProperty =
        MewProperty<DockGlyphKind>.Register<DockGlyphButton>(nameof(Kind), DockGlyphKind.Close,
            MewPropertyOptions.AffectsLayout,
            static (self, _, newValue) => self._glyph.Kind = GlyphOf(newValue));

    private readonly GlyphElement _glyph = new() { Kind = GlyphKind.Cross };

    /// <summary>Creates a button that shows the close glyph until <see cref="Kind"/> is set.</summary>
    public DockGlyphButton()
    {
        Content = _glyph;
    }

    /// <summary>Gets or sets what the button does, which decides the glyph it shows.</summary>
    public DockGlyphKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    private static GlyphKind GlyphOf(DockGlyphKind kind) => kind switch
    {
        DockGlyphKind.Menu or DockGlyphKind.Overflow => GlyphKind.ChevronDown,
        DockGlyphKind.Pin => GlyphKind.Plus,
        DockGlyphKind.Unpin => GlyphKind.Minus,
        DockGlyphKind.Maximize => GlyphKind.WindowMaximize,
        DockGlyphKind.Restore => GlyphKind.WindowRestore,
        _ => GlyphKind.Cross,
    };
}
