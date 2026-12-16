namespace Aprillz.MewUI.Controls;

/// <summary>
/// The styles a control lays under the styles of its item containers: one for each combination of the settings
/// they carry, built when first asked for and dropped when one of those settings changes.
/// </summary>
internal sealed class ItemStyleCache
{
    // By the layers of the default style under them, whether they carry the padding and whether they carry the radius.
    private readonly Style?[] _styles = new Style?[16];

    /// <summary>
    /// The style that states <paramref name="padding"/> and <paramref name="radius"/> for a container of
    /// <paramref name="containerType"/>, over the default style of its type unless <paramref name="layers"/> leaves
    /// none; null when neither is stated.
    /// </summary>
    public Style? Get(Type containerType, DefaultStyleLayers layers, Thickness? padding, double? radius)
        => Get(containerType, layers, layers == DefaultStyleLayers.None ? null : DefaultStyles.GetStyleForTypeChain(containerType), padding, radius);

    /// <summary>
    /// The style that states <paramref name="padding"/> and <paramref name="radius"/> over
    /// <paramref name="basedOn"/>, the default style <paramref name="layers"/> leaves; <paramref name="basedOn"/>
    /// itself when neither is stated.
    /// </summary>
    public Style? Get(Type containerType, DefaultStyleLayers layers, Style? basedOn, Thickness? padding, double? radius)
    {
        if (padding == null && radius == null)
        {
            return basedOn;
        }

        int slot = (int)layers | (padding.HasValue ? 4 : 0) | (radius.HasValue ? 8 : 0);
        if (_styles[slot] is { } cached && cached.TargetType == containerType)
        {
            return cached;
        }

        var setters = new List<SetterBase>(2);
        if (padding is Thickness itemPadding)
        {
            setters.Add(Setter.Create(Control.PaddingProperty, itemPadding));
        }

        if (radius is double itemRadius)
        {
            setters.Add(Setter.Create(Control.CornerRadiusProperty, itemRadius));
        }

        var style = new Style(containerType)
        {
            BasedOn = basedOn,
            Setters = setters,
        };
        style.MarkAsDefaultStyle();
        return _styles[slot] = style;
    }

    public void Clear() => Array.Clear(_styles);
}
