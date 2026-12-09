using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Filters;

namespace Aprillz.MewUI.Platform;

/// <summary>
/// The code that shows platform materials, which the framework reaches only through <see cref="Current"/>.
/// </summary>
/// <remarks>
/// Installed by the first read of a material other than <see cref="Controls.SystemBackdrop.None"/>; until then a
/// window asks its backend for nothing and a trimmed app carries none of the backends' material code.
/// </remarks>
internal abstract class SystemBackdropRuntime
{
    internal static SystemBackdropRuntime? Current { get; private set; }

    internal static void Install()
    {
        // Elements that clear their box for the material, and popups that imitate it, draw through the backdrop pass.
        BackdropPass.Install();
        Current ??= new ActiveRuntime();
    }

    /// <summary>Asks <paramref name="backend"/> for <paramref name="material"/> behind <paramref name="area"/>.</summary>
    internal abstract void Push(IWindowSystemBackdropBackend backend, SystemMaterial material, SystemBackdropArea? area);

    /// <summary>Lets <paramref name="backend"/> place its material again after its chrome or the system settings changed.</summary>
    internal abstract void Reapply(IWindowSystemBackdropBackend backend, bool settingsChanged);

    /// <summary>The filter that gives an element drawn inside its window's surface the look of <paramref name="material"/>.</summary>
    internal abstract ImageFilter? OverlayFilterFor(SystemMaterial material);

    private sealed class ActiveRuntime : SystemBackdropRuntime
    {
        // A blur radius is three deviations, so these match the deviations of the platform materials.
        private const double OVERLAY_BLUR_RADIUS = 36;
        private const double OVERLAY_ACRYLIC_RADIUS = 90;
        private const float OVERLAY_ACRYLIC_SATURATION = 1.6f;

        private ImageFilter? _overlayBlur;
        private ImageFilter? _overlayAcrylic;

        internal override void Push(IWindowSystemBackdropBackend backend, SystemMaterial material, SystemBackdropArea? area)
            => backend.SetSystemBackdrop(material, area);

        internal override void Reapply(IWindowSystemBackdropBackend backend, bool settingsChanged)
            => backend.ReapplySystemBackdrop(settingsChanged);

        internal override ImageFilter? OverlayFilterFor(SystemMaterial material) => material switch
        {
            SystemMaterial.None => null,
            SystemMaterial.Blur => _overlayBlur ??= new BlurFilter(OVERLAY_BLUR_RADIUS),
            // The platform's Mica shows the wallpaper, which a surface cannot read, so the overlay comes down to the acrylic.
            _ => _overlayAcrylic ??= new ColorMatrixFilter(SaturationMatrix(OVERLAY_ACRYLIC_SATURATION), new BlurFilter(OVERLAY_ACRYLIC_RADIUS)),
        };

        private static float[] SaturationMatrix(float saturation)
        {
            const float LUMA_RED = 0.2126f;
            const float LUMA_GREEN = 0.7152f;
            const float LUMA_BLUE = 0.0722f;
            float rest = 1 - saturation;
            return
            [
                LUMA_RED * rest + saturation, LUMA_GREEN * rest, LUMA_BLUE * rest, 0, 0,
                LUMA_RED * rest, LUMA_GREEN * rest + saturation, LUMA_BLUE * rest, 0, 0,
                LUMA_RED * rest, LUMA_GREEN * rest, LUMA_BLUE * rest + saturation, 0, 0,
                0, 0, 0, 1, 0,
            ];
        }
    }
}
