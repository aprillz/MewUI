namespace Aprillz.MewUI.Controls;

/// <summary>
/// A control that states values for its item containers below their styles: a style a container selects
/// replaces any of them, and a container without one takes them all.
/// </summary>
internal interface IItemStyleSource
{
    /// <summary>
    /// The style to lay under the selected style of <paramref name="container"/>, or null to leave the default
    /// style of its type there. <paramref name="overridden"/> is true when the selected style replaces the default look.
    /// </summary>
    Style? GetItemDefaultStyle(ItemContainer container, bool overridden);
}
