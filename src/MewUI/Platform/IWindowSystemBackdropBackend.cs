using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Platform;

/// <summary>
/// A window backend that can put a platform material behind the transparent parts of its window.
/// </summary>
/// <remarks>
/// Only <see cref="SystemBackdropRuntime"/> calls these members, so a backend's material code stays out of an app that
/// never asks for a material; a backend that places its material again on its own goes through that runtime too.
/// </remarks>
internal interface IWindowSystemBackdropBackend
{
    /// <summary>
    /// Asks for <paramref name="material"/> behind <paramref name="area"/>, or behind the whole client area when it is
    /// null; <see cref="SystemMaterial.None"/> removes it. The backend reports what it applied through
    /// <see cref="Window.SetActualSystemBackdrop"/>, at once or once its native window exists, lowering a material it
    /// cannot show to the nearest one it can.
    /// </summary>
    void SetSystemBackdrop(SystemMaterial material, SystemBackdropArea? area);

    /// <summary>
    /// Places the requested material again after the window's chrome changed, or after the system settings changed
    /// when <paramref name="settingsChanged"/> is set.
    /// </summary>
    void ReapplySystemBackdrop(bool settingsChanged)
    {
    }
}

/// <summary>The part of a window's client area a system backdrop fills, in DIPs, cut to a corner radius.</summary>
internal readonly record struct SystemBackdropArea(Rect Bounds, double CornerRadius);
