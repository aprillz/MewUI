using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;

namespace Aprillz.MewUI;

public partial class Window
{
    public static readonly MewProperty<SystemBackdrop> SystemBackdropProperty =
        MewProperty<SystemBackdrop>.Register<Window>(nameof(SystemBackdrop), SystemBackdrop.None, MewPropertyOptions.AffectsRender,
            static (self, _, _) => self.PushSystemBackdrop());

    private SystemBackdropArea? _systemBackdropArea;

    // The elements that show a material in their own box, and the material and area they ask for together.
    private readonly List<SystemBackdropElement> _backdropElements = [];
    private SystemBackdrop _elementBackdrop;
    private SystemBackdropArea? _elementBackdropArea;
    // The area is kept in DIPs, so its device pixels change with the DPI even when it does not.
    private uint _elementBackdropDpi;

    /// <summary>Whether the window or one of its elements asks for a material.</summary>
    private bool AsksForSystemBackdrop => SystemBackdrop != SystemBackdrop.None || _elementBackdrop != SystemBackdrop.None;

    public static readonly MewProperty<SystemBackdrop?> PopupSystemBackdropProperty =
        MewProperty<SystemBackdrop?>.Register<Window>(nameof(PopupSystemBackdrop), null, MewPropertyOptions.None,
            static (self, _, _) => self.RefreshDefaultPopupMaterial());

    /// <summary>
    /// Gets or sets the material behind the popups of this window that neither set their own nor open from another
    /// popup; null follows the theme's <see cref="ThemeMetrics.PreferredPopupBackdrop"/>, and <see cref="SystemBackdrop.None"/> shows none.
    /// </summary>
    public SystemBackdrop? PopupSystemBackdrop
    {
        get => GetValue(PopupSystemBackdropProperty);
        set => SetValue(PopupSystemBackdropProperty, value);
    }

    /// <summary>The material of a popup that neither sets one nor opens from another popup: the window's, else the theme's.</summary>
    internal SystemBackdrop DefaultPopupMaterial => PopupSystemBackdrop ?? ThemeInternal.Metrics.PreferredPopupBackdrop;

    /// <summary>
    /// Gets or sets the material the platform shows behind the transparent parts of the window. It applies only while
    /// <see cref="AllowsTransparency"/> is set; a platform that cannot show the material lowers it to the nearest one it
    /// can, and where it can show none <see cref="UIElement.BackdropFallbackBrush"/> is drawn under the background.
    /// </summary>
    public SystemBackdrop SystemBackdrop
    {
        get => GetValue(SystemBackdropProperty);
        set => SetValue(SystemBackdropProperty, value);
    }

    /// <summary>The material the backend shows now.</summary>
    internal SystemBackdrop ActualSystemBackdrop { get; private set; }

    /// <summary>Whether a frame fills the window with the fallback brush because the asked-for material is not showing.</summary>
    private bool DrawsBackdropFallback
        => SystemBackdrop != SystemBackdrop.None && ActualSystemBackdrop == SystemBackdrop.None && BackdropFallbackBrush != null;

    /// <summary>Records the material the backend applied.</summary>
    internal void SetActualSystemBackdrop(SystemBackdrop material)
    {
        if (ActualSystemBackdrop == material)
        {
            return;
        }

        ActualSystemBackdrop = material;
        InvalidateVisual();
        foreach (var element in _backdropElements)
        {
            // Each one clears its box or fills it with its fallback brush, depending on what shows now.
            element.InvalidateVisual();
        }

        OnActualSystemBackdropChanged();
    }

    /// <summary>Called when the material the backend shows has changed.</summary>
    private protected virtual void OnActualSystemBackdropChanged()
    {
    }

    /// <summary>Limits the material to part of the client area; null fills all of it.</summary>
    internal void SetSystemBackdropArea(SystemBackdropArea? area)
    {
        if (_systemBackdropArea == area)
        {
            return;
        }

        _systemBackdropArea = area;
        PushSystemBackdrop();
    }

    internal void AddSystemBackdropElement(SystemBackdropElement element)
    {
        if (!_backdropElements.Contains(element))
        {
            _backdropElements.Add(element);
            RefreshElementBackdrop();
        }
    }

    internal void RemoveSystemBackdropElement(SystemBackdropElement element)
    {
        if (_backdropElements.Remove(element))
        {
            RefreshElementBackdrop();
        }
    }

    /// <summary>
    /// Works out the material the shown <see cref="SystemBackdropElement"/>s ask for, the first one's, and the area
    /// that covers their boxes, cut to the corners of a lone one, and asks the platform for it when that changed.
    /// </summary>
    internal void RefreshElementBackdrop()
    {
        var material = SystemBackdrop.None;
        var area = default(Rect);
        var corners = default(CornerRadius);
        int count = 0;
        foreach (var element in _backdropElements)
        {
            var box = element.Bounds;
            if (element.SystemBackdrop == SystemBackdrop.None || box.Width <= 0 || box.Height <= 0 || !element.IsShownInTree())
            {
                continue;
            }

            if (count == 0)
            {
                material = element.SystemBackdrop;
                area = box;
            }
            else
            {
                area = area.Union(box);
            }

            corners = element.CornerRadius;
            count++;
        }

        SystemBackdropArea? next = null;
        if (count > 0)
        {
            // The platform cuts the area to one radius; where the corners differ the largest keeps the material inside the box.
            double radius = count == 1 ? Math.Max(Math.Max(corners.TopLeft, corners.TopRight), Math.Max(corners.BottomRight, corners.BottomLeft)) : 0;
            next = new SystemBackdropArea(area, radius);
        }

        if (material == _elementBackdrop && next == _elementBackdropArea && (next == null || _elementBackdropDpi == Dpi))
        {
            return;
        }

        _elementBackdrop = material;
        _elementBackdropArea = next;
        _elementBackdropDpi = Dpi;
        PushSystemBackdrop();
    }

    private protected void PushSystemBackdrop()
    {
        // The window's own material covers its area; without one, the elements' material covers theirs.
        bool ownMaterial = SystemBackdrop != SystemBackdrop.None;
        var material = ownMaterial ? SystemBackdrop : _elementBackdrop;
        var area = ownMaterial ? _systemBackdropArea : _elementBackdropArea;
        // Without per-pixel transparency the window covers whatever a material would show.
        var requested = AllowsTransparency ? material : SystemBackdrop.None;
        if (_backend is IWindowSystemBackdropBackend materialBackend)
        {
            materialBackend.SetSystemBackdrop(requested, area);
        }
        else
        {
            SetActualSystemBackdrop(SystemBackdrop.None);
        }
    }
}
