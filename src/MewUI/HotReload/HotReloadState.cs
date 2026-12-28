using System.Runtime.CompilerServices;

using Aprillz.MewUI.Automation;
using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.HotReload;

/// <summary>
/// Compare the previous defaults, live edits and new defaults. Only values may be deferred
/// for a cached page. References to controls belong to one rebuild, including on failure.
/// </summary>
internal static partial class HotReloadState
{
    [ThreadStatic]
    private static Element? _restoring;

    [ThreadStatic]
    private static Transfer? _spare;

    // The normal input path never touches the weak tables.
    internal static bool IsRestoring(Element element)
        => RuntimeFeature.IsDynamicCodeSupported && ReferenceEquals(_restoring, element);

    private static bool IsRecording
        => RuntimeFeature.IsDynamicCodeSupported && (HotReloadGate.IsActive || Design.IsPreviewMode);

    private static class Defaults
    {
        internal static readonly ConditionalWeakTable<Element, object> Values = new();
        internal static readonly ConditionalWeakTable<Element, object> Pages = new();
        internal static readonly object Unavailable = new();
        internal static readonly object NoLocal = new();
        internal static readonly object LocalNull = new();
    }

    internal static void RecordBuild(Element root)
    {
        if (IsRecording)
        {
            RecordDefaults(root);
        }
    }

    internal static void RecordPage(Element page)
    {
        // NavigationView can show the same cached page many times. A page first selected
        // before attachment will be covered by the window's initial build.
        if (IsRecording && !Defaults.Pages.TryGetValue(page, out _) && page.FindVisualRoot() is Window)
        {
            RecordPageDefaults(page);
        }
    }

    private static void RecordPageDefaults(Element page)
    {
        Defaults.Pages.GetValue(page, static _ => Defaults.Unavailable);
        RecordDefaults(page);
    }

    internal static void RecordDefaults(Element root)
    {
        try
        {
            Remember(root);
            // No sibling matching or temporary collections needed for a first build.
            if (root is NavigationView { CurrentPageContent: { } page })
            {
                RecordPageDefaults(page);
            }
            else if (root is ILogicalTreeHost host)
            {
                host.VisitLogicalChildren(static child =>
                {
                    RecordDefaults(child);
                    return true;
                });
            }
        }
        catch (Exception ex)
        {
            LogFailure(root, ex);
        }
    }

    // Reuse immutable defaults on replacement. Never intern user strings or arbitrary numbers.
    private static object? Remember(Element element, object? previous = null)
    {
        if (element is not (TextBox or MultiLineTextBox or CheckBox or ToggleSwitch or ToggleButton or
            Expander or Slider or NumericUpDown or ListBox or GridView or ComboBox or TabControl or NavigationView))
        {
            return null;
        }

        if (Defaults.Values.TryGetValue(element, out var initial)) return initial;

        if (element is ListBox or GridView or ComboBox or TabControl or NavigationView)
        {
            // A user-supplied key selector can reenter the framework.
            return Defaults.Values.GetValue(element, static key =>
                (object?)HotReloadSelection.CaptureBaseline(key) ?? Defaults.Unavailable);
        }

        initial = element is TextBox or MultiLineTextBox
            ? HotReloadText.CaptureBaseline(element, previous as HotReloadText)
            : ReadScalar(element);
        initial ??= Defaults.Unavailable;
        Defaults.Values.Add(element, initial);
        return initial;
    }

    private static object? ReadLive(Element element, object? initial) => element switch
    {
        TextBox or MultiLineTextBox => HotReloadText.Capture(element, initial as HotReloadText),
        ListBox or GridView or ComboBox or TabControl or NavigationView =>
            HotReloadSelection.Capture(element, initial as HotReloadSelection),
        _ => ReadScalar(element, live: true),
    };

    private static MewProperty? ScalarProperty(Element element) => element switch
    {
        CheckBox => CheckBox.IsCheckedProperty,
        ToggleButton or ToggleSwitch => ToggleBase.IsCheckedProperty,
        Expander => Expander.IsExpandedProperty,
        Slider or NumericUpDown => RangeBase.ValueProperty,
        _ => null,
    };

    // Reuse the store's already boxed bool/double candidates. Only the distinction
    // between an absent local and a three-state check box's local null needs markers.
    private static object? ReadScalar(Element element, bool live = false)
    {
        if (ScalarProperty(element) is not { } property) return null;
        var state = HotReloadProperty.Capture(element, property);
        if (state.IsBound) return null;
        if (!state.IsLocal) return live ? null : Defaults.NoLocal;
        return state.RawValue ?? Defaults.LocalNull;
    }

    private static void RestoreScalar(Element element, object live, object rebuilt)
    {
        // A callback may have installed a binding or changed a local since the build.
        if (!Equals(ReadScalar(element), rebuilt)) return;

        // Restore the candidate, not an interpolated frame or a clamped display value.
        // The new control applies its own range and coercion rules.
        switch (ScalarProperty(element))
        {
            case MewProperty<bool?> check:
                if (live is bool value) element.SetCurrentValue(check, (bool?)value);
                else if (element is CheckBox { IsThreeState: true }) element.SetCurrentValue(check, (bool?)null);
                break;
            case MewProperty<bool> toggle:
                element.SetCurrentValue(toggle, (bool)live);
                break;
            case MewProperty<double> range:
                element.SetCurrentValue(range, (double)live);
                break;
        }
    }

    private readonly struct Snapshot
    {
        internal int Id { get; }
        internal Element? Source { get; init; }
        internal bool HadContent { get; }
        internal object? Original { get; init; }
        internal object? Live { get; init; }
        internal Point Offset { get; }
        internal PageMap? Pages { get; init; }

        internal Snapshot(Element source, int id)
        {
            Id = id;
            Source = source;
            HadContent = source is UserControl { Content: not null };
            Defaults.Values.TryGetValue(source, out var original);
            Original = original;
            // A known bound or pending selection is different from a missing baseline.
            var live = ReferenceEquals(original, Defaults.Unavailable) ? null : ReadLive(source, original);
            Live = ReferenceEquals(live, original) ? null : live;
            Offset = source switch
            {
                ScrollViewer viewer => new Point(viewer.HorizontalOffset, viewer.VerticalOffset),
                ScrollableItemsBase list => new Point(list.HorizontalOffset, list.VerticalOffset),
                MultiLineTextBox editor => editor.ScrollOffset,
                _ => default,
            };
        }

        internal void Apply(Element element, object rebuilt)
        {
            if (Live == null) return;

            var original = Original;
            var outer = _restoring;
            _restoring = element;
            try
            {
                switch (Live)
                {
                    case HotReloadText text:
                        text.Restore(element, original as HotReloadText, rebuilt as HotReloadText);
                        break;
                    case HotReloadSelection selection:
                        selection.Restore(element, original as HotReloadSelection, rebuilt as HotReloadSelection);
                        break;
                    case object scalar when Equals(original, rebuilt) && !Equals(scalar, original):
                        RestoreScalar(element, scalar, rebuilt);
                        break;
                }
            }
            finally
            {
                _restoring = outer;
            }
        }
    }

    [ThreadStatic]
    private static WeakReference<Transfer>? _large;

    private static Transfer Rent()
    {
        // Nested reloads cannot overwrite the outer reload's pending matches.
        var transfer = _spare;
        _spare = null;
        if (transfer == null && _large != null && _large.TryGetTarget(out transfer))
        {
            _large.SetTarget(null!);
        }
        return transfer ?? new Transfer();
    }

    private static void Return(Transfer transfer)
    {
        if (transfer.Reset())
        {
            _spare = transfer;
        }
        else if (_large == null)
        {
            _large = new WeakReference<Transfer>(transfer);
        }
        else
        {
            _large.SetTarget(transfer);
        }
    }

    internal static void Rebuild(Element root, Action build)
    {
        var transfer = Rent();
        try
        {
            transfer.Run(root, build);
        }
        finally
        {
            Return(transfer);
        }
    }

    // Parent identity is the old node's number, independent of sibling order. Keep IDs
    // and tab headers in distinct fields so no prefixed strings need to be constructed.
    private readonly record struct Identity(Type Type, string? Id, string? Tab);
    private readonly record struct Slot(int Parent, Identity Identity, int Index, int Count);
    private readonly record struct Child(Element Element, Identity Identity, int Index, int Count);

    private sealed partial class Transfer
    {
        private Dictionary<Slot, Snapshot> _nodes = new();
        private readonly Dictionary<Identity, int> _counts = new();
        private readonly List<Child> _children = new();
        private readonly List<(Element Target, Point Offset)> _scrolling = new();
        private readonly Func<Element, bool> _collect;
        private readonly Dictionary<string, (Slot Slot, Element? Target)> _moves = new(StringComparer.Ordinal);
        private readonly Func<Element, bool> _findMoved;
        private UIElement? _focused;
        private UIElement? _nextFocus;

        internal Transfer()
        {
            _collect = child => Add(child, null);
            _findMoved = FindMoved;
        }

        internal bool Reset()
        {
            // Clear every reference, even if a builder, key selector or visitor threw.
            // Don't retain an unusually large tree's buffers for the entire UI thread.
            bool reuse = _nodes.Count <= 1024 && _children.Capacity <= 2048;
            _nodes.Clear();
            _moves.Clear();
            _counts.Clear();
            _children.Clear();
            _scrolling.Clear();
            _focused = _nextFocus = null;
            return reuse;
        }

        internal void Run(Element root, Action build)
        {
            var window = root.FindVisualRoot() as Window;
            _focused = window?.FocusManager.FocusedElement;
            Visit(root, default, capture: true, layout: true);

            // A failed build belongs to the caller's retry logic, not state recovery.
            build();

            Visit(root, default, capture: false, layout: true);
            if (_moves.Count > 0 && root is ILogicalTreeHost host)
            {
                RestoreMoved(root, host);
            }
            Finish(root, window);
        }

        internal void Finish(Element root, Window? window)
        {
            if (window == null || (_nextFocus == null && _scrolling.Count == 0))
            {
                return;
            }

            try
            {
                window.PerformLayout();
                var current = window.FocusManager.FocusedElement;
                if (_nextFocus != null && (current == null || current == _focused) && CanFocus(_nextFocus, window))
                {
                    window.FocusManager.SetFocus(_nextFocus, resolveDefault: false, bringIntoView: false);
                }
            }
            catch (Exception ex)
            {
                LogFailure(root, ex);
                return;
            }

            foreach (var (target, offset) in _scrolling)
            {
                try
                {
                    switch (target)
                    {
                        case ScrollViewer viewer:
                            viewer.SetScrollOffsets(offset.X, offset.Y);
                            break;
                        case ScrollableItemsBase list:
                            list.ScrollHost.SetScrollOffsets(offset.X, offset.Y);
                            break;
                        case MultiLineTextBox editor:
                            editor.RestoreScrollOffset(offset);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    LogFailure(target, ex);
                }
            }
        }

        private void Visit(Element element, Slot slot, bool capture, bool layout = false)
        {
            try
            {
                bool continueLayout = layout && (slot.Parent == 0 ||
                    (element is Panel or Border && slot.Identity.Id == null));
                if (capture)
                {
                    var snapshot = new Snapshot(element, _nodes.Count + 1)
                    {
                        Pages = element is NavigationView view ? CapturePages(view) : null,
                    };
                    _nodes.Add(slot, snapshot);
                    VisitChildren(element, snapshot.Id, capture: true, continueLayout);
                    return;
                }

                if (!_nodes.TryGetValue(slot, out var old))
                {
                    RecordDefaults(element);
                    return;
                }

                if (layout && slot.Identity.Id is string id) _moves.Remove(id);
                RestoreValues(element, old);
                if (element is NavigationView nav)
                {
                    RestorePages(nav, old.Pages);
                    return;
                }
                VisitChildren(element, old.Id, capture: false, continueLayout);
            }
            catch (Exception ex)
            {
                // A broken key selector, for example, must not discard sibling drafts.
                LogFailure(element, ex);
            }
        }

        private void RestoreValues(Element element, Snapshot old)
        {
            if (old.Source == element) return;
            if (old.HadContent && element is UserControl control)
            {
                control.EnsureContentBuilt();
            }
            if (Remember(element, old.Original) is { } rebuilt)
            {
                old.Apply(element, rebuilt);
            }
            if (old.Source != null && old.Source == _focused)
            {
                _nextFocus = element as UIElement;
            }
            if (old.Offset.X != 0 || old.Offset.Y != 0)
            {
                _scrolling.Add((element, old.Offset));
            }
        }

        // A uniquely named input may have moved when an anonymous layout panel or border
        // was inserted. Never cross a named container, a component, a tab or a page boundary.
        // Only do a second walk when a named input did not already match by its path.
        private bool FindMoved(Element child)
        {
            var id = child is UIElement ui ? AutomationProperties.GetAutomationId(ui) : null;
            if (string.IsNullOrEmpty(id))
            {
                if (child is Panel or Border) ((ILogicalTreeHost)child).VisitLogicalChildren(_findMoved);
            }
            else if (_moves.TryGetValue(id, out var match))
            {
                _moves[id] = match.Target == null && match.Slot.Identity.Type == child.GetType()
                    ? (match.Slot, child) : default;
            }
            return true;
        }

        private void RestoreMoved(Element root, ILogicalTreeHost host)
        {
            try
            {
                host.VisitLogicalChildren(_findMoved);
            }
            catch (Exception ex)
            {
                LogFailure(root, ex);
                return;
            }

            foreach (var (slot, target) in _moves.Values)
            {
                if (target == null || !_nodes.TryGetValue(slot, out var old)) continue;
                try
                {
                    RestoreValues(target, old);
                }
                catch (Exception ex)
                {
                    LogFailure(target, ex);
                }
            }
        }

        private static Identity Identify(Element child, string? header)
        {
            string? id = child is UIElement ui ? AutomationProperties.GetAutomationId(ui) : null;
            if (string.IsNullOrEmpty(id)) id = null;
            if (id != null || string.IsNullOrEmpty(header)) header = null;
            return new Identity(child.GetType(), id, header);
        }

        private bool Add(Element? child, string? header)
        {
            if (child == null) return true;
            var identity = Identify(child, header);
            _children.Add(new Child(child, identity, 0, 1));
            return true;
        }

        private void VisitChildren(Element parent, int parentId, bool capture, bool layout)
        {
            // Template parts and recycled rows must not receive another item's state.
            if (parent is not ILogicalTreeHost host) return;

            int first = _children.Count;
            try
            {
                if (parent is TabControl tabs)
                {
                    for (int i = 0; i < tabs.Tabs.Count; i++)
                    {
                        var tab = tabs.Tabs[i];
                        Add(tab.Content, tab.HeaderText ?? (tab.Header as TextBlock)?.Text);
                    }
                }
                else
                {
                    host.VisitLogicalChildren(_collect);
                }

                int end = _children.Count;
                if (end - first > 1)
                {
                    AssignSlots(first, end);
                }

                for (int i = first; i < end; i++)
                {
                    var child = _children[i];
                    var slot = new Slot(parentId, child.Identity, child.Index, child.Count);
                    if (capture && layout && child.Identity.Id is string id &&
                        child.Element is TextBox or MultiLineTextBox or CheckBox or ToggleSwitch or
                            ToggleButton or Slider or NumericUpDown or ComboBox or ListBox or GridView)
                    {
                        if (!_moves.TryAdd(id, (slot, null))) _moves[id] = default;
                    }
                    if (child.Count != 1 && (child.Identity.Id != null || child.Identity.Tab != null))
                    {
                        // Duplicated names are ambiguous. Still baseline the new controls.
                        if (!capture) RecordDefaults(child.Element);
                        continue;
                    }

                    Visit(child.Element, slot, capture, layout);
                }
            }
            finally
            {
                _children.RemoveRange(first, _children.Count - first);
            }
        }

        // An anonymous sibling can only match if its type's count is unchanged.
        // Finish the current level before recursion so all parents share one counter.
        private void AssignSlots(int first, int end)
        {
            for (int i = first; i < end; i++)
            {
                var child = _children[i];
                _counts.TryGetValue(child.Identity, out int index);
                _children[i] = child with { Index = index };
                _counts[child.Identity] = index + 1;
            }
            for (int i = first; i < end; i++)
            {
                var child = _children[i];
                _children[i] = child with { Count = _counts[child.Identity] };
            }
            _counts.Clear();
        }
    }

    private static bool CanFocus(UIElement element, Window window)
    {
        for (Element? current = element; current != null; current = current.Parent)
        {
            if (current is UIElement { IsVisible: false }) return false;
            if (current == window) return true;
        }
        return false;
    }

    private static void LogFailure(Element element, Exception error)
        => MewUiHotReload.Log($"could not transfer state for {element.GetType().Name}: {error.Message}");
}
