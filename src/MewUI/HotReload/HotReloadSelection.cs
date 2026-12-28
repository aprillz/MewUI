using Aprillz.MewUI.Automation;
using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.HotReload;

/// <summary>Restores a user's selection only while the build still asks for its previous default.</summary>
internal sealed class HotReloadSelection
{
    private readonly MewProperty<int> _indexProperty;
    private readonly HotReloadProperty _origin;
    private readonly int _primary;
    private readonly bool _usesKeys;
    private readonly bool _footer;
    private readonly ItemsSelectionMode _mode;
    private readonly int[]? _indices;
    private readonly Key _primaryKey;
    private readonly object?[]? _keys;
    private readonly Dictionary<object, int>? _slots;

    // A deferred transfer may outlive the original page. Never let it root a row, VM or element.
    internal bool CanDefer { get; } = true;

    internal static bool SafeKey(object? key) => key is null or string or Guid or decimal or DateTime or
        DateTimeOffset or DateOnly or TimeOnly or TimeSpan or Enum || key.GetType().IsPrimitive;

    private sealed class WeakKey(object value) : WeakReference(value) { }

    private static bool SameKey(object? left, object? right)
    {
        if (left is WeakKey oldKey) left = oldKey.Target;
        if (right is WeakKey newKey) right = newKey.Target;
        return left != null && Equals(left, right);
    }

    // A selector describes a live control. Never keep the items source in a build baseline.
    private readonly record struct Selector(MewProperty<int> Index, ISelectableItemsView? Items,
        HotReloadProperty Origin, bool Footer, MewProperty<object?>? StyledItem)
    {
        internal int Primary(Element element) => Footer ? Items!.SelectedIndex : element.GetValue(Index);

        internal ItemsSelectionMode Mode(Element element)
            => element is IMultiSelector ? Items!.GetSelectionMode() : ItemsSelectionMode.Single;

        internal void Select(Element element, int index, bool footer)
        {
            if (StyledItem != null && footer == Footer && index == Primary(element))
            {
                // The companion index already matches. Writing it would leave the item under style control.
                element.SetCurrentValue(StyledItem, element.GetValue(StyledItem));
            }
            else if (footer)
            {
                ((NavigationView)element).FooterPane.SetCurrentValue(SelectingItemsControl.SelectedIndexProperty, index);
            }
            else if (index < 0 && Footer)
            {
                element.SetCurrentValue(NavigationView.SelectedItemProperty, (object?)null);
            }
            else
            {
                element.SetCurrentValue(Index, index);
            }
        }
    }

    private HotReloadSelection(Element element, Selector selector, bool baseline)
    {
        _indexProperty = selector.Index;
        _origin = selector.Origin;
        _footer = selector.Footer;
        _primary = selector.Primary(element);
        _usesKeys = selector.Items?.KeySelector != null;
        _mode = selector.Mode(element);
        if (_mode != ItemsSelectionMode.Single)
        {
            // SelectedIndices is already a snapshot on IMultiSelectableItemsView.
            var indices = ((IMultiSelector)element).SelectedIndices;
            _indices = indices as int[] ?? [.. indices];
        }

        if (_primary < 0)
        {
            return;
        }

        if (_indices is not { Length: > 1 })
        {
            var key = KeyAt(element, selector.Items, _primary);
            CanDefer = SafeKey(key.Value);
            if (baseline)
            {
                _primaryKey = CanDefer ? key : new Key(new WeakKey(key.Value!));
            }
            else if (key.Value != null && UniqueInSource(element, selector.Items, key, _primary))
            {
                _primaryKey = key;
            }
            return;
        }

        _keys = new object?[_indices.Length];
        if (!baseline)
        {
            _slots = new Dictionary<object, int>(_indices.Length);
        }

        for (int i = 0; i < _indices.Length; i++)
        {
            var value = KeyAt(element, selector.Items, _indices[i]).Value;
            bool safe = SafeKey(value);
            if (!safe) CanDefer = false;
            _keys[i] = baseline && !safe ? new WeakKey(value!) : value;
            if (_indices[i] == _primary)
            {
                _primaryKey = new Key(_keys[i]);
            }
            if (_slots != null && value != null && !_slots.TryAdd(value, i))
            {
                _slots[value] = -1;
            }
        }

        // A selected key can also occur on an unselected row. Check before the build can
        // mutate or dispose the source. SelectedIndices is sorted, so each key is read once.
        if (_slots != null && _slots.Count > 0 && selector.Items is { } items && _indices.Length < items.Count)
        {
            int selected = 0;
            for (int index = 0, count = items.Count; index < count; index++)
            {
                if (selected < _indices.Length && _indices[selected] == index)
                {
                    selected++;
                    continue;
                }
                if (KeyAt(element, items, index).Value is { } value)
                {
                    _slots.Remove(value);
                    if (_slots.Count == 0) break;
                }
            }
        }
    }

    private static bool UniqueInSource(Element element, IItemsView? items, Key key, int index)
    {
        int count = items?.Count ?? ((TabControl)element).Tabs.Count;
        for (int i = 0; i < count; i++)
        {
            if (i != index && key == KeyAt(element, items, i)) return false;
        }
        return true;
    }

    internal static HotReloadSelection? Capture(Element element)
        => Describe(element) is { } selector ? new(element, selector, baseline: false) : null;

    // Most controls still show their build default. Only a changed selection needs a
    // snapshot and a uniqueness check across the source, which can be virtualized.
    internal static HotReloadSelection? Capture(Element element, HotReloadSelection? original)
    {
        if (Describe(element) is not { } selector || !selector.Origin.IsLocal ||
            (original == null ? selector.Primary(element) < 0 : original.StillCurrent(element, selector)))
        {
            return null;
        }
        return new(element, selector, baseline: false);
    }

    internal static HotReloadSelection? CaptureBaseline(Element element)
        => Describe(element) is { } selector ? new(element, selector, baseline: true) : null;

    private static Selector? Describe(Element element) => element switch
    {
        ListBox list => Inspect(list, ListBox.SelectedIndexProperty, ListBox.SelectedItemProperty, list.ItemsSource),
        GridView grid => Inspect(grid, GridView.SelectedIndexProperty, GridView.SelectedItemProperty, grid.DisplayedItems),
        ComboBox combo => Inspect(combo, ComboBox.SelectedIndexProperty, ComboBox.SelectedItemProperty, combo.ItemsSource),
        TabControl tabs => Inspect(tabs, TabControl.SelectedIndexProperty, TabControl.SelectedItemProperty, null),
        NavigationView view => Inspect(view, NavigationView.SelectedIndexProperty, NavigationView.SelectedItemProperty,
            view.Pane.ItemsSource),
        _ => null,
    };

    private static Selector? Inspect(Element element, MewProperty<int> index, MewProperty<object?> item,
        ISelectableItemsView? items)
    {
        var origin = HotReloadProperty.Capture(element, index);
        // Read the companion only here. Retaining its raw value could keep a row or an entire page alive.
        var companion = HotReloadProperty.Capture(element, item);
        if (origin.IsBound || companion.IsBound || origin.IsAnimated || companion.IsAnimated) return null;

        if (element is TabControl tabs &&
            (origin.RawValue is int pending && pending >= tabs.Tabs.Count ||
             companion.RawValue is TabItem tab && !ReferenceEquals(tab, tabs.SelectedTab)))
        {
            // While the requested page is missing, the first tab can be shown in its place.
            return null;
        }

        bool footer = false;
        if (element is NavigationView view)
        {
            if (Unavailable(view.Pane) || Unavailable(view.FooterPane)) return null;
            footer = view.FooterPane.SelectedIndex >= 0;
            if (footer)
            {
                // The view's main index is -1 for every footer item.
                items = view.FooterPane.ItemsSource;
                origin = HotReloadProperty.Capture(view.FooterPane, SelectingItemsControl.SelectedIndexProperty);
            }
            else if (companion.RawValue != null && view.SelectedItem == null)
            {
                return null;
            }
        }

        // A styled item can drive a local index as its companion. It is not a local default.
        bool styledItem = companion.Source != ValueSource.Default && !companion.IsLocal;
        if (styledItem) origin = default;
        return new(index, items, origin, footer, styledItem ? item : null);

        static bool Unavailable(NavigationList pane)
        {
            var paneIndex = HotReloadProperty.Capture(pane, SelectingItemsControl.SelectedIndexProperty);
            var paneItem = HotReloadProperty.Capture(pane, SelectingItemsControl.SelectedItemProperty);
            return paneIndex.IsBound || paneItem.IsBound || paneIndex.IsAnimated || paneItem.IsAnimated;
        }
    }

    // A tab id and another tab's visible label may have the same text.
    private readonly record struct Key(object? Value, bool IsAutomationId = false);

    private static Key KeyAt(Element element, IItemsView? items, int index)
    {
        if (items != null)
        {
            if ((uint)index >= (uint)items.Count)
            {
                return default;
            }

            var item = items.GetItem(index);
            return new(items.KeySelector is { } key ? key(item) : item);
        }

        var tabs = ((TabControl)element).Tabs;
        if ((uint)index >= (uint)tabs.Count)
        {
            return default;
        }

        var tab = tabs[index];
        if (tab.Content is UIElement content && AutomationProperties.GetAutomationId(content) is { Length: > 0 } id)
        {
            return new(id, IsAutomationId: true);
        }

        return new(tab.HeaderText is { Length: > 0 } text ? text
            : tab.Header is TextBlock { Text.Length: > 0 } label ? label.Text : null);
    }

    private bool SameSelection(HotReloadSelection other)
    {
        if (_indexProperty != other._indexProperty || _mode != other._mode || _footer != other._footer ||
            _primary != other._primary || !_indices.AsSpan().SequenceEqual(other._indices))
        {
            return false;
        }
        if (_primary < 0) return true;
        if (_usesKeys != other._usesKeys) return false;
        if (_keys == null)
        {
            return _primaryKey.IsAutomationId == other._primaryKey.IsAutomationId &&
                SameKey(_primaryKey.Value, other._primaryKey.Value);
        }
        for (int i = 0; i < _keys.Length; i++)
        {
            if (!SameKey(_keys[i], other._keys![i])) return false;
        }
        return true;
    }

    private bool FirstItemMoved(Element element, Selector selector, HotReloadSelection rebuilt)
    {
        // Tabs select the first page on creation. Navigation shells also commonly start at
        // index zero. Reordering those pages can change the first label without changing
        // the requested default. A different starting index or a replacement page still wins.
        if (element is not (TabControl or NavigationView) || _primary != 0 || rebuilt._primary != 0 ||
            _indexProperty != rebuilt._indexProperty || _footer != rebuilt._footer || _usesKeys != rebuilt._usesKeys)
        {
            return false;
        }

        int count = selector.Items?.Count ?? ((TabControl)element).Tabs.Count;
        for (int i = 1; i < count; i++)
        {
            var key = KeyAt(element, selector.Items, i);
            if (_primaryKey.IsAutomationId == key.IsAutomationId && SameKey(_primaryKey.Value, key.Value)) return true;
        }
        return false;
    }

    private bool StillCurrent(Element element, Selector selector)
    {
        if (!_origin.CanRestoreOver(selector.Origin) || selector.Index != _indexProperty ||
            selector.Footer != _footer || selector.Mode(element) != _mode)
        {
            return false;
        }
        // A style or trigger can change between building the tree and visiting this control.
        if (!_origin.IsLocal) return true;
        if (selector.Primary(element) != _primary) return false;
        if (_primary < 0) return true;
        if (_usesKeys != (selector.Items?.KeySelector != null)) return false;
        if (_indices != null)
        {
            var current = ((IMultiSelector)element).SelectedIndices;
            if (current.Count != _indices.Length) return false;
            for (int i = 0; i < current.Count; i++)
            {
                if (current[i] != _indices[i]) return false;
                if (_keys != null && !SameKey(_keys[i], KeyAt(element, selector.Items, current[i]).Value)) return false;
            }
            if (_keys != null) return true;
        }

        var key = KeyAt(element, selector.Items, _primary);
        return _primaryKey.IsAutomationId == key.IsAutomationId && SameKey(_primaryKey.Value, key.Value);
    }

    internal void Restore(Element element, HotReloadSelection? original, HotReloadSelection? rebuilt)
    {
        if (!_origin.IsLocal || rebuilt == null || rebuilt._indexProperty != _indexProperty || rebuilt._mode != _mode ||
            Describe(element) is not { } selector)
        {
            return;
        }

        // Without a baseline, only replace the natural initial selection.
        if (original == null ? rebuilt._primary != (element is TabControl ? 0 : -1)
            : !original._origin.CanRestoreOver(rebuilt._origin) ||
              (original._origin.IsLocal && original.SameSelection(this)) ||
              (rebuilt._origin.IsLocal && !original.SameSelection(rebuilt) &&
               !original.FirstItemMoved(element, selector, rebuilt)))
        {
            return;
        }

        if (!rebuilt.StillCurrent(element, selector))
        {
            return;
        }

        if (_primary < 0)
        {
            if (rebuilt._primary >= 0 || !rebuilt._origin.IsLocal)
            {
                selector.Select(element, -1, footer: false);
            }
            return;
        }

        NavigationList? pane = element is NavigationView view ? (_footer ? view.FooterPane : view.Pane) : null;
        var items = pane?.ItemsSource ?? selector.Items;
        if (_usesKeys != (items?.KeySelector != null))
        {
            return;
        }

        if (_slots != null)
        {
            if (_slots.Count != 0 && items is IMultiSelectableItemsView multi)
            {
                RestoreMultiple(element, multi, rebuilt, _slots);
            }
            return;
        }

        // A single selection needs only one candidate, even when the items moved.
        if (_primaryKey.Value == null) return;
        int primary = -1;
        int count = items?.Count ?? ((TabControl)element).Tabs.Count;
        for (int i = 0; i < count; i++)
        {
            if (_primaryKey == KeyAt(element, items, i))
            {
                if (primary >= 0) return;
                primary = i;
            }
        }

        if (primary < 0 || (element is ListBox list && !list.IsSelectable(primary)) ||
            (element is TabControl tabs && !tabs.Tabs[primary].IsEnabled) ||
            (pane != null && !pane.IsSelectable(primary)))
        {
            return;
        }

        if (rebuilt._indices is { Length: > 1 } && items is IMultiSelectableItemsView many)
        {
            // Assigning the same primary index would leave the rest of the default set selected.
            many.SelectSingle(primary);
        }
        else if (!rebuilt._origin.IsLocal || _footer != rebuilt._footer || primary != rebuilt._primary)
        {
            selector.Select(element, primary, _footer);
        }
    }

    private void RestoreMultiple(Element element, IMultiSelectableItemsView items, HotReloadSelection rebuilt,
        Dictionary<object, int> slots)
    {
        const int Missing = -1, Ambiguous = -2;
        int size = _indices!.Length;
        Span<int> selected = size <= 64 ? stackalloc int[size] : new int[size];
        selected.Fill(Missing);
        for (int i = 0, count = items.Count; i < count; i++)
        {
            if (KeyAt(element, items, i).Value is { } key && slots.TryGetValue(key, out int slot) && slot >= 0)
            {
                selected[slot] = selected[slot] == Missing && (element is not ListBox list || list.IsSelectable(i))
                    ? i : Ambiguous;
            }
        }

        int primary = _primaryKey.Value is { } value && slots.TryGetValue(value, out int position) && position >= 0
            ? selected[position] : Missing;
        int length = 0;
        foreach (int index in selected)
        {
            if (index >= 0) selected[length++] = index;
        }
        if (length == 0) return;

        selected = selected[..length];
        selected.Sort();
        if (primary < 0) primary = selected[0];
        if (primary == rebuilt._primary && selected.SequenceEqual(rebuilt._indices))
        {
            return;
        }

        // Add the primary last. GridView's sorted view ignores re-selecting an already selected row.
        bool clear = true;
        for (int i = 0; i < selected.Length; i++)
        {
            if (selected[i] == primary) continue;

            int first = i;
            while (i + 1 < selected.Length && selected[i + 1] != primary && selected[i + 1] == selected[i] + 1)
            {
                i++;
            }
            items.SelectRange(selected[first], selected[i], clearExisting: clear);
            clear = false;
        }
        items.SelectRange(primary, primary, clearExisting: clear);
    }
}
