using Aprillz.MewUI.Platform;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Specifies what the platform shows behind the transparent parts of a window.
/// </summary>
/// <remarks>
/// The materials are a class rather than an enumeration so that an app that reads none of <see cref="Blur"/>,
/// <see cref="Acrylic"/> and <see cref="Mica"/> carries none of the code that shows them.
/// </remarks>
public sealed class SystemBackdrop
{
    private static SystemBackdrop? _blur;
    private static SystemBackdrop? _acrylic;
    private static SystemBackdrop? _mica;

    private SystemBackdrop(SystemMaterial material) => Kind = material;

    /// <summary>Nothing: transparent parts show what is behind the window as it is.</summary>
    public static SystemBackdrop None { get; } = new(SystemMaterial.None);

    /// <summary>What is behind the window, blurred.</summary>
    public static SystemBackdrop Blur => _blur ??= Create(SystemMaterial.Blur);

    /// <summary>What is behind the window, blurred more heavily and saturated, as a frosted sheet.</summary>
    public static SystemBackdrop Acrylic => _acrylic ??= Create(SystemMaterial.Acrylic);

    /// <summary>The desktop wallpaper, blurred and tinted, which stays still when the window moves over other windows.</summary>
    public static SystemBackdrop Mica => _mica ??= Create(SystemMaterial.Mica);

    internal SystemMaterial Kind { get; }

    /// <inheritdoc/>
    public override string ToString() => Kind.ToString();

    private static SystemBackdrop Create(SystemMaterial material)
    {
        // Only these three getters reach here, so an app that never reads them leaves the material code out.
        SystemBackdropRuntime.Install();
        return new SystemBackdrop(material);
    }
}

/// <summary>The material a window asks for or shows.</summary>
internal enum SystemMaterial
{
    None,
    Blur,
    Acrylic,
    Mica,
}
