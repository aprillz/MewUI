using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

/// <summary>
/// Chrome-lifecycle helpers shared by the popup hosts. Both the in-surface and native hosts keep the
/// popup subtree rooted in the owner window (Parent = owner window, ContextParentOverride = owner), so
/// resolution, DPI, theme, and visual root are identical regardless of where the pixels are drawn.
/// </summary>
internal static class PopupHostSupport
{
    private static readonly MewProperty FontFamilyProperty = TextElement.FontFamilyProperty;

    /// <summary>
    /// Wraps the popup in a <see cref="PopupChrome"/>, roots it in the owner window, and refreshes its
    /// DPI/theme/style so a cached or cross-window popup measures against the owner context.
    /// </summary>
    internal static PopupChrome AttachChrome(Window window, PopupEntry entry)
    {
        var popup = entry.Element;

        // Wrap in PopupChrome so the drop shadow renders within the chrome's layout bounds,
        // avoiding clipping by ancestor clip regions.
        var chrome = new PopupChrome(popup);

        // Before attach so attach-time style/inherited resolution already sees the owner context. Attaching also
        // brings a cached popup to the window's DPI and theme, element by element.
        chrome.ContextParentOverride = entry.ContextOwner ?? entry.Owner;
        chrome.Parent = window;
        chrome.AttachChild();
        entry.Chrome = chrome;

        // Now that the popup is in the visual tree, inherited properties (e.g. FontFamily)
        // are resolvable. Force style re-resolution and measure invalidation so that any
        // measurement done before attachment (e.g. MeasureToolTip) is corrected.
        ForceStyleAndMeasureRefresh(popup);

        return chrome;
    }

    internal static void DetachChrome(PopupEntry entry)
    {
        if (entry.Chrome != null)
        {
            entry.Chrome.DetachChild();
            entry.Chrome.Parent = null;
            entry.Chrome.ContextParentOverride = null;
        }
        else
        {
            entry.Element.Parent = null;
        }
    }

    internal static void ForceStyleAndMeasureRefresh(UIElement popup)
    {
        VisualTree.Visit(popup, e =>
        {
            if (e is FrameworkElement frameworkElement)
            {
                frameworkElement.ResolveAndApplyStyle();
            }

            if (e is Control c)
            {
                c.InvalidateFontCache(FontFamilyProperty);
            }

            e.InvalidateMeasure();
        });
    }

    /// <summary>
    /// Re-derives a content-sized popup's width from a connected measure (post-attach fonts), clamped to
    /// <paramref name="availableWidth"/>, keeping the caller's height constraint and vertical placement.
    /// </summary>
    internal static Rect ResizeToContentWidth(UIElement popup, Rect bounds, double availableWidth)
    {
        popup.Measure(new Size(double.PositiveInfinity, bounds.Height));
        double width = Math.Min(popup.DesiredSize.Width, availableWidth);
        if (width.Equals(bounds.Width))
        {
            return bounds;
        }
        double x = bounds.X;
        if (x + width > availableWidth)
        {
            x = Math.Max(0, availableWidth - width);
        }
        return new Rect(x, bounds.Y, width, bounds.Height);
    }
}
