using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.HotReload;

/// <summary>
/// The winning MP candidate before coercion or animation. Only retain snapshots for
/// scalar properties, text and indices. An item or document can root the old tree.
/// </summary>
internal readonly struct HotReloadProperty
{
    internal ValueSource Source { get; }
    internal object? RawValue { get; }
    internal bool IsAnimated { get; }
    internal bool IsBound { get; }
    internal bool IsLocal => Source == ValueSource.Local;
    internal bool IsTransient => IsAnimated || Source is ValueSource.ElementTrigger or ValueSource.TemplateTrigger;

    private HotReloadProperty(ValueSource source, object? rawValue, bool animated, bool bound)
    {
        Source = source;
        RawValue = rawValue;
        IsAnimated = animated;
        IsBound = bound;
    }

    internal static bool HasBinding(Element element, MewProperty property)
        => element.HasPropertyBinding(property.Id) || element.HasBindingTargetValue(property.Id);

    internal static HotReloadProperty Capture(Element element, MewProperty property)
    {
        // A binding can be masked by a higher slot, or be waiting for its first value.
        bool bound = HasBinding(element, property);
        if (!element.HasPropertyStore)
        {
            return new(ValueSource.Default, null, false, bound);
        }

        object? raw = element.PropertyStore.GetRawValue(property, out var source, out bool animated);
        return new(source, bound ? null : raw, animated, bound);
    }

    internal bool SameAs(HotReloadProperty other)
        => Source == other.Source && IsBound == other.IsBound && IsAnimated == other.IsAnimated &&
            Equals(RawValue, other.RawValue);

    // Adding, changing or removing a local initializer is a code change, even if
    // coercion hides it. Lower slots can change freely underneath a local edit.
    internal bool CanRestoreOver(HotReloadProperty rebuilt)
        => !IsBound && !rebuilt.IsBound && IsLocal == rebuilt.IsLocal &&
            (!IsLocal || Equals(RawValue, rebuilt.RawValue));
}
