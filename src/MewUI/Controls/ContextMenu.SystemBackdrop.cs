namespace Aprillz.MewUI.Controls;

public sealed partial class ContextMenu
{
    public static readonly MewProperty<SystemBackdrop?> SystemBackdropProperty =
        MewProperty<SystemBackdrop?>.Register<ContextMenu>(nameof(SystemBackdrop), null, MewPropertyOptions.None,
            static (self, _, newValue) => self.EnsureRootPopup().SystemBackdrop = newValue);

    /// <summary>
    /// Gets or sets the material behind the menu; null follows the popup the menu opens from, and then the window's
    /// <see cref="Window.PopupSystemBackdrop"/>, so submenus follow their menu. A menu in its own window gets the
    /// platform's material, and a menu drawn inside its owner's surface the same look from what that surface holds.
    /// Where neither can be shown, <see cref="UIElement.BackdropFallbackBrush"/> is drawn in its place.
    /// </summary>
    public SystemBackdrop? SystemBackdrop
    {
        get => GetValue(SystemBackdropProperty);
        set => SetValue(SystemBackdropProperty, value);
    }

    /// <summary>A submenu over a material takes whatever of the menu's look was set on this menu rather than by the theme.</summary>
    private void CopyBackdropLookTo(ContextMenu subMenu)
    {
        if (!PopupChrome.IsOnMaterial(this))
        {
            return;
        }

        if (PropertyStore.GetSource(BackdropFallbackBrushProperty.Id) == ValueSource.Local)
        {
            subMenu.BackdropFallbackBrush = BackdropFallbackBrush;
        }

        if (PropertyStore.GetSource(BackgroundProperty.Id) == ValueSource.Local)
        {
            subMenu.Background = Background;
        }
    }
}
