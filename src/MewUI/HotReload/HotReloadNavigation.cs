using System.Runtime.CompilerServices;

using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.HotReload;

internal static partial class HotReloadState
{
    // Keep inactive edits with the new navigation view. Do not invoke page factories during a
    // reload, keep old page controls alive or restore a removed page if it is later re-added.
    private static ConditionalWeakTable<NavigationView, PageMap>? _pending;

    private readonly record struct PageKey(bool Footer, bool Keyed, object Value);
    private readonly record struct PageItem(object? Item, Element? Content, bool Active);

    private sealed class PageMap : Dictionary<PageKey, PageTree>
    {
        internal void Detach()
        {
            foreach (var (key, tree) in this)
            {
                if (!HotReloadSelection.SafeKey(key.Value) || !tree.Detach())
                {
                    Remove(key);
                }
            }
        }
    }

    private sealed class PageTree : Dictionary<Slot, Snapshot>
    {
        private bool _detached;

        // A page can remain unopened across multiple reloads. Only retain immutable values
        // and the logical paths needed to reach them, never the old control graph.
        internal bool Detach()
        {
            if (_detached) return true;

            bool changed = false;
            foreach (var (slot, saved) in this)
            {
                saved.Pages?.Detach();
                bool safe = saved.Live is not HotReloadSelection { CanDefer: false } &&
                    saved.Original is not HotReloadSelection { CanDefer: false };
                var live = safe ? saved.Live : null;
                this[slot] = saved with
                {
                    Source = null,
                    Original = live == null ? null : saved.Original,
                    Live = live,
                };
                changed |= live != null || saved.Offset.X != 0 || saved.Offset.Y != 0 || saved.Pages?.Count > 0;
            }
            _detached = changed;
            return changed;
        }
    }

    // Resolve against both generations of the menu. Duplicate keys, removed items and
    // headers never receive a draft. Main and footer have independent key spaces.
    private static Dictionary<PageKey, PageItem> IndexPages(NavigationView view)
    {
        var result = new Dictionary<PageKey, PageItem>();
        Index(view.Pane, false);
        Index(view.FooterPane, true);
        return result;

        void Index(NavigationList pane, bool footer)
        {
            if ((footer ? view.FooterContentSelector : view.ContentSelector) == null) return;
            var items = pane.ItemsSource;
            var selector = items.KeySelector;
            for (int index = 0; index < items.Count; index++)
            {
                if (items.GetItem(index) is not { } item) continue;
                var value = selector == null ? item : selector(item);
                if (value == null) continue;
                var key = new PageKey(footer, selector != null, value);
                if (result.ContainsKey(key) || !pane.IsSelectable(index))
                {
                    result[key] = default;
                    continue;
                }

                var content = view.GetCachedPage(item);
                result[key] = new PageItem(item, content, pane.SelectedIndex == index &&
                    content != null && ReferenceEquals(content, view.CurrentPageContent));
            }
        }
    }

    internal static void ForgetPages(NavigationView view)
    {
        if (RuntimeFeature.IsDynamicCodeSupported) _pending?.Remove(view);
    }

    internal static void RestorePage(NavigationView view, Element page)
    {
        if (!RuntimeFeature.IsDynamicCodeSupported || _pending == null ||
            !_pending.TryGetValue(view, out var pending)) return;
        try
        {
            // A visit to another cached page should not allocate a menu index. Revalidate
            // uniqueness only when an actual pending draft matches the current item.
            bool footer = view.FooterPane.SelectedIndex >= 0;
            var pane = footer ? view.FooterPane : view.Pane;
            var items = pane.ItemsSource;
            var selector = items.KeySelector;
            if (pane.SelectedItem is not { } item) return;
            var value = selector == null ? item : selector(item);
            if (value == null || !pending.Remove(new PageKey(footer, selector != null, value), out var saved)) return;
            if (pending.Count == 0) _pending.Remove(view);
            int index = pane.SelectedIndex;
            if (!pane.IsSelectable(index)) return;
            for (int i = 0; i < items.Count; i++)
            {
                if (i == index || items.GetItem(i) is not { } other) continue;
                if (Equals(value, selector == null ? other : selector(other))) return;
            }

            var transfer = Rent();
            try
            {
                transfer.VisitPage(page, saved, capture: false);
                transfer.Finish(page, page.FindVisualRoot() as Window);
            }
            finally
            {
                Return(transfer);
            }
        }
        catch (Exception ex)
        {
            LogFailure(page, ex);
        }
    }

    private sealed partial class Transfer
    {
        private PageMap? CapturePages(NavigationView view)
        {
            PageMap? pending = null;
            _pending?.TryGetValue(view, out pending);
            PageMap? captured = null;
            foreach (var (key, item) in IndexPages(view))
            {
                if (item.Item == null) continue;
                if (pending != null && pending.TryGetValue(key, out var waiting))
                {
                    (captured ??= new())[key] = waiting;
                }
                else if (item.Content is Element page)
                {
                    var tree = new PageTree();
                    VisitPage(page, tree, capture: true);
                    (captured ??= new())[key] = tree;
                }
            }
            return captured;
        }

        private void RestorePages(NavigationView view, PageMap? captured)
        {
            _pending?.Remove(view);
            PageMap? waiting = null;
            bool restored = false;
            if (captured != null)
            {
                foreach (var (key, item) in IndexPages(view))
                {
                    if (item.Item == null || !captured.TryGetValue(key, out var tree)) continue;
                    if (item.Active && item.Content != null)
                    {
                        VisitPage(item.Content, tree, capture: false);
                        restored = true;
                    }
                    else if (HotReloadSelection.SafeKey(key.Value) && tree.Detach())
                    {
                        (waiting ??= new())[key] = tree;
                    }
                }
            }

            if (!restored && view.CurrentPageContent is { } page) RecordPageDefaults(page);
            if (waiting != null)
            {
                LazyInitializer.EnsureInitialized(ref _pending).Add(view, waiting);
            }
        }

        internal void VisitPage(Element page, PageTree tree, bool capture)
        {
            // Each page has its own root, even when two pages use identical controls and IDs.
            var outer = _nodes;
            _nodes = tree;
            try
            {
                if (!capture) Defaults.Pages.GetValue(page, static _ => Defaults.Unavailable);
                Visit(page, new Slot(0, Identify(page, null), 0, 1), capture);
            }
            finally
            {
                _nodes = outer;
            }
        }
    }
}
