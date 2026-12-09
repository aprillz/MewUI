namespace Aprillz.MewUI;

/// <summary>Theme colors the built-in styles compute from the palette.</summary>
internal static class ThemeColors
{
    private const double INACTIVE_SELECTION_SHARE = 0.16;

    /// <summary>Dimming a busy indicator lays over the window.</summary>
    internal static Color BusyScrim(Theme theme)
        => theme.Palette.ControlBackground.WithAlpha(theme.IsDark ? (byte)192 : (byte)160);

    /// <summary>Border of a hovered control.</summary>
    internal static Color HotBorder(Theme theme)
        => Color.Composite(theme.Palette.ControlBorder, theme.Palette.AccentBorderHotOverlay);

    // The fill over a material: the theme's fill moved away from the text color, so the color behind stays visible and
    // the text stays readable over a page of the opposite brightness.
    private const byte MATERIAL_TINT_ALPHA = 156;
    private const double MATERIAL_TINT_DEPTH = 0.6;

    /// <summary>The tint a popup's <paramref name="background"/> becomes over a system material.</summary>
    internal static Color MaterialTint(Theme theme, Color background)
        => background.Lerp(theme.IsDark ? Color.Black : Color.White, MATERIAL_TINT_DEPTH).WithAlpha(MATERIAL_TINT_ALPHA);

    /// <summary>The stripe an alternating row lays over the list background.</summary>
    internal static Color AlternateRow(Theme theme)
        // A translucent overlay rather than a premixed color, so the stripe matches over an opaque list and stays clear over a material.
        => theme.Palette.ButtonFace.WithAlpha((byte)Math.Round(255 * (theme.IsDark ? 0.45 : 0.33)));

    /// <summary>Border of popups and focused tab chrome.</summary>
    internal static Color AccentTintedBorder(Theme theme)
        => theme.Palette.ControlBorder.Lerp(theme.Palette.Accent, 0.5);

    /// <summary>Border of an idle splitter thumb.</summary>
    internal static Color SplitterThumbBorder(Theme theme)
        => theme.Palette.ControlBorder.Lerp(theme.Palette.Accent, 0.15);

    /// <summary>Border of a hovered splitter thumb.</summary>
    internal static Color SplitterThumbHotBorder(Theme theme)
        => theme.Palette.ControlBorder.Lerp(theme.Palette.Accent, 0.35);

    /// <summary>Border of a dragged splitter thumb.</summary>
    internal static Color SplitterThumbPressedBorder(Theme theme)
        => theme.Palette.ControlBorder.Lerp(theme.Palette.Accent, 0.65);

    /// <summary>Fill of a hovered splitter thumb.</summary>
    internal static Color SplitterThumbHotBackground(Theme theme)
        => theme.Palette.Accent.WithAlpha(26);

    /// <summary>Fill of a dragged splitter thumb.</summary>
    internal static Color SplitterThumbPressedBackground(Theme theme)
        => theme.Palette.Accent.WithAlpha(48);

    /// <summary>Track of a hovered, unchecked toggle switch.</summary>
    internal static Color ToggleSwitchHotBackground(Theme theme)
        => theme.Palette.ButtonFace.Lerp(theme.Palette.Accent, 0.08);

    /// <summary>Track of a pressed, unchecked toggle switch.</summary>
    internal static Color ToggleSwitchPressedBackground(Theme theme)
        => theme.Palette.ButtonFace.Lerp(theme.Palette.Accent, 0.12);

    /// <summary>Track of a hovered, checked toggle switch.</summary>
    internal static Color ToggleSwitchCheckedHotBackground(Theme theme)
        => theme.Palette.Accent.Lerp(theme.Palette.ControlBackground, 0.10);

    /// <summary>Track of a pressed, checked toggle switch.</summary>
    internal static Color ToggleSwitchCheckedPressedBackground(Theme theme)
        => theme.Palette.Accent.Lerp(theme.Palette.ControlBackground, 0.06);

    /// <summary>Track of a progress ring.</summary>
    internal static Color ProgressRingTrack(Theme theme)
        => theme.Palette.ControlBorder.WithAlpha(128);

    /// <summary>Fill of a keyboard-focused segment.</summary>
    internal static Color SegmentFocusBackground(Theme theme)
        => Color.Composite(theme.Palette.ButtonFace, theme.Palette.Accent.WithAlpha(72));

    /// <summary>Fill of a keyboard-focused, hovered segment.</summary>
    internal static Color SegmentFocusHotBackground(Theme theme)
        => Color.Composite(theme.Palette.ButtonHoverBackground, theme.Palette.Accent.WithAlpha(72));

    /// <summary>Fill of a checked or selected button face.</summary>
    internal static Color CheckedBackground(Theme theme)
        => Color.Composite(theme.Palette.ButtonFace, theme.Palette.Accent.WithAlpha(96));

    /// <summary>Fill of a checked or selected button face under the pointer.</summary>
    internal static Color CheckedHotBackground(Theme theme)
        => Color.Composite(theme.Palette.ButtonHoverBackground, theme.Palette.Accent.WithAlpha(96));

    /// <summary>Fill of a checked button face while pressed.</summary>
    internal static Color CheckedPressedBackground(Theme theme)
        => Color.Composite(theme.Palette.ButtonPressedBackground, theme.Palette.Accent.WithAlpha(96));

    /// <summary>Fill of a checked or selected button face while disabled.</summary>
    internal static Color CheckedDisabledBackground(Theme theme)
        => Color.Composite(theme.Palette.ButtonFace, theme.Palette.WindowText.WithAlpha(48));

    /// <summary>Fill of a checked or open toolbar button.</summary>
    internal static Color ToolBarCheckedBackground(Theme theme)
        => Color.Composite(theme.Palette.ContainerBackground, theme.Palette.Accent.WithAlpha(96));

    /// <summary>Fill of a checked toolbar button while disabled.</summary>
    internal static Color ToolBarCheckedDisabledBackground(Theme theme)
        => Color.Composite(theme.Palette.ContainerBackground, theme.Palette.WindowText.WithAlpha(48));

    /// <summary>Hover fill at zero opacity, the start of a fade to the hover fill.</summary>
    internal static Color TransparentHoverBackground(Theme theme)
        => theme.Palette.ButtonHoverBackground.WithAlpha(0);

    /// <summary>Fill of a hovered flat button.</summary>
    internal static Color FlatHotBackground(Theme theme)
        => theme.Palette.ButtonHoverBackground.WithAlpha(128);

    /// <summary>Fill of a keyboard-focused flat button.</summary>
    internal static Color FlatFocusBackground(Theme theme)
        => theme.Palette.Accent.WithAlpha(56);

    /// <summary>Fill of a keyboard-focused, hovered flat button.</summary>
    internal static Color FlatFocusHotBackground(Theme theme)
        => theme.Palette.Accent.WithAlpha(88);

    /// <summary>Fill of a disabled flat button.</summary>
    internal static Color FlatDisabledBackground(Theme theme)
        => theme.Palette.ButtonDisabledBackground.WithAlpha(128);

    /// <summary>Text selection fill while the input is unfocused.</summary>
    internal static Color InactiveSelectionBackground(Theme theme)
        => theme.Palette.ControlBackground.Lerp(theme.Palette.WindowText, INACTIVE_SELECTION_SHARE);

    /// <summary>Line between the two faces of a split button on an accent fill.</summary>
    internal static Color AccentSplitLine(Theme theme)
        => theme.Palette.AccentText.WithAlpha(64);

    /// <summary>Hovered accent fill at zero opacity, the start of a fade to it.</summary>
    internal static Color AccentHotBackgroundTransparent(Theme theme)
        => theme.Palette.Accent.Lerp(theme.Palette.WindowBackground, 0.15).WithAlpha(0);

    /// <summary>Fill of a hovered accent button.</summary>
    internal static Color AccentHotBackground(Theme theme)
        => theme.Palette.Accent.Lerp(theme.Palette.WindowBackground, 0.15);

    /// <summary>Fill of a pressed accent button.</summary>
    internal static Color AccentPressedBackground(Theme theme)
        => theme.Palette.Accent.Lerp(theme.Palette.WindowBackground, 0.25);
}
