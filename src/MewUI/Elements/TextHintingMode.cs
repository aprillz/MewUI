namespace Aprillz.MewUI.Controls;

/// <summary>How text is fitted to device pixels; see <see cref="TextElement.TextHintingMode"/>.</summary>
public enum TextHintingMode
{
    /// <summary>
    /// Crisp text: snapped to whole pixels with hinting and subpixel antialiasing while untransformed, smooth under a
    /// scale, rotation or fractional move.
    /// </summary>
    Auto,

    /// <summary>
    /// Smooth text at all times, drawn the way <see cref="Auto"/> draws it under a transform, so an element whose
    /// transform starts and stops animating shows no change in glyph weight or position when it does.
    /// </summary>
    Animated,
}
