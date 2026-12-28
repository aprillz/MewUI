using Aprillz.MewUI.Input;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A tabbed control with header buttons and content display.
/// </summary>
[TemplatePart(PART_HEADERS_HOST, typeof(Border), IsRequired = true)]
public partial class TabControl : Control, ISelector, IIndexedSelector, ILogicalTreeHost
    , IVisualTreeHost
    , IFocusTraversalScope
{
    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<TabControl>(DefaultStyles.CreateTabControlStyle);

    /// <summary>
    /// The host part of a template: a <see cref="Border"/> the control puts its row of tab headers into, with the
    /// overflow button. The control keeps laying the headers out, so a template without this part cannot show them.
    /// The selected tab's content is shown by a <see cref="ContentPresenter"/> anywhere in the template.
    /// </summary>
    public const string PART_HEADERS_HOST = "PART_HeadersHost";

    // The selected tab's content, the slot a template's ContentPresenter projects.
    internal static readonly MewProperty<Element?> SelectedContentProperty =
        MewProperty<Element?>.Register<TabControl>("SelectedContent", null, MewPropertyOptions.None);

    private const double HeaderSpacing = 2.0;

    private readonly List<TabItem> _tabs = new();
    private readonly List<TabHeaderButton> _headers = new();
    private readonly TabHeaderStrip _headerStrip;
    private Border? _headersHost;

    internal override Element? TemplateLayoutArea => _headersHost != null ? _headerStrip : null;
    private static DelegateControlTemplate<DropDownButton>? _overflowButtonTemplate;

    private static DelegateControlTemplate<DropDownButton> OverflowButtonTemplate
        => _overflowButtonTemplate ??= new DelegateControlTemplate<DropDownButton>(static (owner, ctx) =>
        {
            var face = new Button
            {
                StyleName = BuiltInStyles.FlatButton,
                Padding = new Thickness(0),
                // The flat style inherits the base control height, which would make the chevron as tall
                // as an ordinary button and leave the owner's own minimum with nothing to say.
                MinHeight = 0,
                Focusable = false,
                IsTabStop = false,
                Content = new GlyphElement { Kind = GlyphKind.ChevronDown },
            };
            ctx.Register(DropDownButton.PART_DROP_DOWN_BUTTON, face);
            return face;
        });

    private readonly HashSet<TabHeaderButton> _hiddenHeaders = new();
    private Menu? _overflowMenu;
    private List<CommandRegistration>? _overflowRegistrations;
    private readonly DropDownButton _overflowButton;
    private int _openOverflowSignature;
    private TabItem? _lastTab;
    private Element? _lastContent;
    private int _cachedFocusedHeaderIndex = -1;
    private Size _headerDesiredSize;
    private bool _overflowActive;

    internal override UIElement GetDefaultFocusTarget()
    {
        var target = FocusManager.FindFirstFocusable(SelectedTab?.Content);
        return target ?? this;
    }

    /// <summary>
    /// Gets the collection of tab items.
    /// </summary>
    public IReadOnlyList<TabItem> Tabs => _tabs;

    public static readonly MewProperty<TabPlacement> TabPlacementProperty =
        MewProperty<TabPlacement>.Register<TabControl>(nameof(TabPlacement), TabPlacement.Top,
            MewPropertyOptions.AffectsLayout | MewPropertyOptions.AffectsRender,
            static (self, _, _) => self.OnTabPlacementChanged());

    public static readonly MewProperty<int> SelectedIndexProperty =
        MewProperty<int>.Register<TabControl>(nameof(SelectedIndex), -1,
            MewPropertyOptions.AffectsLayout,
            static (self, oldValue, newValue) => self.OnSelectedIndexChanged(oldValue, newValue),
            static (self, value) => self.CoerceSelectedIndex(value));

    public static readonly MewProperty<object?> SelectedItemProperty =
        MewProperty<object?>.Register<TabControl>(nameof(SelectedItem), null,
            MewPropertyOptions.BindsTwoWayByDefault,
            static (self, _, newVal) => self.OnSelectedItemPropertyChanged(newVal),
            static (self, item) => self.CoerceSelectedItem(item));

    private bool _syncingSelection;
    private bool _hasSelectedTab;

    // While the source of the item is told of a changed index, and while the tab a source kept replaces the one it was told of.
    private bool _tellingSelection;
    private bool _isTakingAnswer;

    // Counts the selections, of which a later one takes the place of one still on its way.
    private int _selectionVersion;

    /// <summary>
    /// Gets or sets the selected tab index.
    /// </summary>
    /// <remarks>An index asked for before its tab is added is selected once the tab is there.</remarks>
    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    /// <summary>
    /// Gets or sets where the tab headers are placed.
    /// </summary>
    public TabPlacement TabPlacement
    {
        get => GetValue(TabPlacementProperty);
        set => SetValue(TabPlacementProperty, value);
    }

    /// <summary>
    /// An index with no tab is kept while there are no tabs. With tabs, an assignment of one selects nothing; for a
    /// binding, or when the tabs change, the first tab is shown until the one asked for is there.
    /// </summary>
    private int CoerceSelectedIndex(int index)
    {
        if (index < 0)
        {
            return -1;
        }

        if (index < _tabs.Count || _tabs.Count == 0)
        {
            return index;
        }

        return IsWritten(SelectedIndexProperty) ? -1 : 0;
    }

    /// <summary>Follows <see cref="CoerceSelectedIndex"/> for an item that is not a tab of this control.</summary>
    private object? CoerceSelectedItem(object? item)
    {
        if (item is not TabItem tab)
        {
            return null;
        }

        if (_tabs.Count == 0 || _tabs.Contains(tab))
        {
            return tab;
        }

        return IsWritten(SelectedItemProperty) ? null : _tabs[0];
    }

    /// <summary>The index or the tab the properties were asked for and this control does not have, or null.</summary>
    private object? FindAwaited() => (object?)FindAwaitedIndex() ?? FindAwaitedTab();

    private int? FindAwaitedIndex()
        => PropertyStore.GetRawValue(SelectedIndexProperty) is int index && index >= _tabs.Count ? index : null;

    private TabItem? FindAwaitedTab()
        => PropertyStore.GetRawValue(SelectedItemProperty) is TabItem tab && !_tabs.Contains(tab) ? tab : null;

    private void OnSelectedIndexChanged(int previousIndex, int index)
    {
        // An observer of the property can have made another selection before this one got here.
        if (_tellingSelection || SelectedIndex != index)
        {
            return;
        }

        if (!_syncingSelection)
        {
            _selectionVersion++;
        }

        // An index that waits for its tab selects nothing yet, which the source of the item is not told.
        bool tellsItem = !_syncingSelection && SelectedIndex < _tabs.Count &&
            (IsWritten(SelectedIndexProperty) || (IsSupplied(SelectedIndexProperty) && FindAwaitedIndex() == null));
        if (tellsItem)
        {
            _tellingSelection = true;
            try
            {
                SyncSelectedItemFromIndex(commit: true);
            }
            finally { _tellingSelection = false; }

            if (SelectedIndex == previousIndex)
            {
                // The source of the item kept the tab that is shown.
                return;
            }
        }

        UpdateSelection();
        if (!tellsItem && (!_syncingSelection || SelectedTab != null))
        {
            SyncSelectedItemFromIndex(commit: false);
        }

        RaiseSelectionChanged();
    }

    private void RaiseSelectionChanged()
    {
        bool hadSelectedTab = _hasSelectedTab;
        _hasSelectedTab = SelectedTab != null;
        if (!hadSelectedTab && !_hasSelectedTab)
        {
            return;
        }

        // The selection is settled: one the application makes while it is told of it starts anew.
        var outer = (_syncingSelection, _tellingSelection, _isTakingAnswer);
        (_syncingSelection, _tellingSelection, _isTakingAnswer) = (false, false, false);
        try
        {
            if (!HotReload.HotReloadState.IsRestoring(this))
            {
                SelectionChanged?.Invoke(SelectedTab);
            }
        }
        finally { (_syncingSelection, _tellingSelection, _isTakingAnswer) = outer; }
    }

    private void OnSelectedItemPropertyChanged(object? item)
    {
        if (_syncingSelection || !ReferenceEquals(SelectedItem, item))
        {
            return;
        }

        int version = ++_selectionVersion;
        _syncingSelection = true;
        int index = item is TabItem tab ? _tabs.IndexOf(tab) : -1;
        bool awaitsTab = item != null && _tabs.Count == 0;
        bool tellsIndex = !awaitsTab &&
            (IsWritten(SelectedItemProperty) || (IsSupplied(SelectedItemProperty) && FindAwaitedTab() == null));
        try
        {
            if (tellsIndex)
            {
                CommitTargetValue(SelectedIndexProperty, index);
            }
            else
            {
                SetCurrentValue(SelectedIndexProperty, index);
            }
        }
        finally { _syncingSelection = false; }

        if (!awaitsTab && version == _selectionVersion)
        {
            // The source of the index can settle on another tab; the source of the item is told so.
            SyncSelectedItemFromIndex(commit: tellsIndex && !ReferenceEquals(SelectedTab, item));
        }
    }

    private void SyncSelectedItemFromIndex(bool commit)
    {
        if (!commit && ReferenceEquals(SelectedItem, SelectedTab))
        {
            // Echoing the displayed tab could replace a pending request or pin a style as local.
            return;
        }

        bool wasSyncing = _syncingSelection;
        _syncingSelection = true;
        try
        {
            if (commit)
            {
                CommitTargetValue(SelectedItemProperty, SelectedTab);
            }
            else
            {
                SetCurrentValue(SelectedItemProperty, SelectedTab);
            }

            if (!ReferenceEquals(SelectedItem, SelectedTab))
            {
                // The property was given this tab before it was there, and setting an equal value changes nothing.
                CoerceValue(SelectedItemProperty);
            }

            if (commit && !ReferenceEquals(SelectedItem, SelectedTab))
            {
                TakeAnswer();
            }
        }
        finally { _syncingSelection = wasSyncing; }
    }

    /// <summary>
    /// Selects the tab the source of the item kept in place of the one it was told of, and tells the source of the
    /// index. Sources that insist on different tabs leave the one the index has.
    /// </summary>
    private void TakeAnswer()
    {
        if (!_isTakingAnswer)
        {
            _isTakingAnswer = true;
            try
            {
                CommitTargetValue(SelectedIndexProperty, SelectedItem is TabItem tab ? _tabs.IndexOf(tab) : -1);
            }
            finally { _isTakingAnswer = false; }
        }

        if (!ReferenceEquals(SelectedItem, SelectedTab))
        {
            SetCurrentValue(SelectedItemProperty, SelectedTab);
        }
    }

    private void CommitSelection(int index)
    {
        bool wasAwaiting = FindAwaited() != null;
        CommitTargetValue(SelectedIndexProperty, index);

        // The index can stay as it was: with another tab behind it, or when the tab shown meanwhile is chosen.
        if (wasAwaiting || !ReferenceEquals(SelectedItem, SelectedTab))
        {
            SyncSelectedItemFromIndex(commit: true);
        }
    }

    /// <summary>
    /// Gets the currently selected tab item.
    /// </summary>
    public TabItem? SelectedTab => SelectedIndex >= 0 && SelectedIndex < _tabs.Count ? _tabs[SelectedIndex] : null;

    /// <summary>
    /// Gets the currently selected item object for selection consistency.
    /// </summary>
    /// <remarks>A tab asked for before it is added is selected once it is there.</remarks>
    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    /// <summary>
    /// Occurs when the selected tab changes.
    /// </summary>
    public event Action<object?>? SelectionChanged;

    static TabControl()
    {
        FocusableProperty.OverrideDefaultValue<TabControl>(true);
    }

    public TabControl()
    {
        _overflowButton = new DropDownButton
        {
            // The default template adds a content presenter and chrome; the strip wants a bare flat
            // chevron, so the overflow supplies its own face part through the public part contract.
            Template = OverflowButtonTemplate,
            MinWidth = 18,
            MinHeight = 18,
            // The strip is taller than the chevron, so the button centres itself in the row it is given
            // rather than the arrange pass doing that arithmetic.
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = false,
            IsTabStop = false,
        };
        _overflowButton.DropDownOpening += RebuildOverflowMenu;
        _headerStrip = new TabHeaderStrip(this);
        RecordTemplatedParent(_headerStrip, this);
        _headerStrip.Parent = this;
        _overflowButton.Parent = _headerStrip;
    }

    protected override MewProperty<Element?>? DefaultContentSource => SelectedContentProperty;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _headersHost = GetRequiredTemplateChild<Border>(PART_HEADERS_HOST);
        _headerStrip.Parent = null;
        _headersHost.Child = _headerStrip;

        // Without a presenter in the template the selected content keeps its logical owner and no visual place.
        var content = GetValue(SelectedContentProperty);
        if (content != null && content.Parent == this)
        {
            content.Parent = null;
        }
    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();

        if (_headersHost != null && ReferenceEquals(_headersHost.Child, _headerStrip))
        {
            _headersHost.Child = null;
        }

        _headersHost = null;
        _headerStrip.Parent = this;

        var content = GetValue(SelectedContentProperty);
        if (content != null && content.Parent == null)
        {
            content.Parent = this;
        }
    }

    /// <summary>Lays the header row out again, wherever it is hosted; the control's own layout follows from it.</summary>
    private void InvalidateHeaderStrip() => _headerStrip.InvalidateMeasure();

    private bool IsHorizontalPlacement =>
        TabPlacement is TabPlacement.Top or TabPlacement.Bottom;

    private void OnTabPlacementChanged()
    {
        for (int i = 0; i < _headers.Count; i++)
        {
            _headers[i].Placement = TabPlacement;
        }

        InvalidateHeaderStrip();
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnDpiChanged(uint oldDpi, uint newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);

        // Tab contents are detached from the visual tree when not selected.
        // Window DPI broadcasts won't reach them, so their cached fonts/measures can remain stale.
        var selectedContent = SelectedTab?.Content;
        for (int i = 0; i < _tabs.Count; i++)
        {
            var content = _tabs[i].Content;
            if (content == null || content == selectedContent)
            {
                continue;
            }

            NotifyDpiChangedDeep(content, oldDpi, newDpi);
        }
    }

    protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        base.OnThemeChanged(oldTheme, newTheme);
        // Tab contents are detached from the visual tree when not selected, so the window broadcast won't reach them.
        var selectedContent = SelectedTab?.Content;
        for (int i = 0; i < _tabs.Count; i++)
        {
            var content = _tabs[i].Content;
            if (content == null || content == selectedContent)
            {
                continue;
            }

            NotifyThemeChangedDeep(content, oldTheme, newTheme);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsEffectivelyEnabled)
        {
            return;
        }

        // Tab key navigation is handled at the Window backend level (it never reaches controls).
        // Keep TabControl navigation on non-Tab keys.
        if (e.ControlKey)
        {
            if (e.Key == Key.PageUp)
            {
                SelectPreviousTab();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.PageDown)
            {
                SelectNextTab();
                e.Handled = true;
                return;
            }
        }

        if ((IsHorizontalPlacement && e.Key == Key.Left) ||
            (!IsHorizontalPlacement && e.Key == Key.Up))
        {
            SelectPreviousTab();
            e.Handled = true;
            return;
        }

        if ((IsHorizontalPlacement && e.Key == Key.Right) ||
            (!IsHorizontalPlacement && e.Key == Key.Down))
        {
            SelectNextTab();
            e.Handled = true;
            return;
        }
    }

    private Element? HeaderContent(TabItem tab)
        => tab.HeaderIsText && tab.Header != null ? Owned(tab.Header, this) : tab.Header;

    /// <summary>Adds a tab after the existing ones.</summary>
    public void AddTab(TabItem tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        AddTabs(tab);
    }

    private void AppendTab(TabItem tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (tab.Header == null)
        {
            throw new ArgumentException("TabItem.Header must be set.", nameof(tab));
        }

        if (tab.Content == null)
        {
            throw new ArgumentException("TabItem.Content must be set.", nameof(tab));
        }

        _tabs.Add(tab);
        AttachTab(tab);
        RebuildHeaders();
    }

    bool IVisualTreeHost.VisitChildren(Func<Element, bool> visitor)
    {
        var templateRoot = TemplateVisualRoot;
        if (templateRoot != null)
        {
            return visitor(templateRoot);
        }

        if (!visitor(_headerStrip))
        {
            return false;
        }

        var content = SelectedTab?.Content;
        return content == null || visitor(content);
    }

    /// <summary>Visits the row in drawing order: every header, hidden ones laid out empty, then the overflow button.</summary>
    internal bool VisitHeaderStrip(Func<Element, bool> visitor)
    {
        for (int i = 0; i < _headers.Count; i++)
        {
            if (!visitor(_headers[i]))
            {
                return false;
            }
        }

        return visitor(_overflowButton);
    }

    Element? IFocusTraversalScope.ActiveTraversalRoot => SelectedTab?.Content;

    /// <summary>Adds tabs after the existing ones.</summary>
    public void AddTabs(params TabItem[] tabs)
    {
        ArgumentNullException.ThrowIfNull(tabs);

        var awaited = FindAwaited();
        int oldCount = _tabs.Count;
        try
        {
            for (int i = 0; i < tabs.Length; i++)
            {
                AppendTab(tabs[i]);
            }
        }
        finally
        {
            // The tabs before one that is refused stay.
            if (_tabs.Count > oldCount)
            {
                if (awaited == null && SelectedIndex >= 0)
                {
                    UpdateSelection();
                }
                else
                {
                    SelectAfterTabsChanged(awaited, 0);
                }

                ShowBoundSelection();
                InvalidateMeasure();
                InvalidateVisual();
            }
        }
    }

    /// <summary>Removes every tab.</summary>
    public void ClearTabs()
    {
        var awaited = FindAwaited();
        DetachCurrentContent();
        for (int i = 0; i < _tabs.Count; i++)
        {
            DetachTab(_tabs[i]);
        }
        _tabs.Clear();
        ClearHeaders();
        _lastTab = null;
        _lastContent = null;
        SelectAfterTabsChanged(awaited, -1);
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Removes the tab at <paramref name="index"/>.</summary>
    public void RemoveTabAt(int index)
    {
        if ((uint)index >= (uint)_tabs.Count)
        {
            return;
        }

        var awaited = FindAwaited();
        var removedTab = _tabs[index];
        if (_lastTab == removedTab)
        {
            DetachCurrentContent();
            _lastTab = null;
        }

        int oldSelected = SelectedIndex;
        DetachTab(removedTab);
        _tabs.RemoveAt(index);

        // Closing the active tab falls back to the previous tab; closing a tab before
        // the active one shifts the index down so the same TabItem stays selected.
        int newSelected;
        if (_tabs.Count == 0)
            newSelected = -1;
        else if (index == oldSelected)
            newSelected = Math.Max(0, index - 1);
        else if (index < oldSelected)
            newSelected = oldSelected - 1;
        else
            newSelected = Math.Max(oldSelected, 0);

        RebuildHeaders();
        SelectAfterTabsChanged(awaited, newSelected);
        ShowBoundSelection();
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureContent(Size availableSize)
    {
        if (IsTemplateApplied)
        {
            return base.MeasureContent(availableSize);
        }

        var borderInset = GetBorderVisualInset();
        var border = borderInset > 0 ? new Thickness(borderInset) : Thickness.Zero;

        var inner = availableSize.Deflate(border);

        _headerStrip.Measure(inner);

        double headerSize = IsHorizontalPlacement
            ? _headerDesiredSize.Height
            : _headerDesiredSize.Width;

        double contentW = IsHorizontalPlacement
            ? inner.Width
            : SubtractAvailable(inner.Width, headerSize);
        double contentH = IsHorizontalPlacement
            ? SubtractAvailable(inner.Height, headerSize)
            : inner.Height;

        var contentDesired = Size.Empty;
        var content = SelectedTab?.Content;
        if (content != null)
        {
            var contentAvailable = new Size(contentW, contentH).Deflate(Padding);
            content.Measure(contentAvailable);
            contentDesired = content.DesiredSize.Inflate(Padding);
        }

        double desiredW = IsHorizontalPlacement
            ? Math.Max(_headerDesiredSize.Width, contentDesired.Width)
            : _headerDesiredSize.Width + contentDesired.Width;
        double desiredH = IsHorizontalPlacement
            ? _headerDesiredSize.Height + contentDesired.Height
            : Math.Max(_headerDesiredSize.Height, contentDesired.Height);

        return new Size(desiredW, desiredH).Inflate(border);
    }

    protected override void ArrangeContent(Rect bounds)
    {
        if (IsTemplateApplied)
        {
            base.ArrangeContent(bounds);
            return;
        }

        var borderInset = GetBorderVisualInset();
        var border = borderInset > 0 ? new Thickness(borderInset) : Thickness.Zero;

        var inner = bounds.Deflate(border);

        var (headerBounds, contentBounds) = GetLayoutRects(inner);
        _headerStrip.Arrange(headerBounds);
        SelectedTab?.Content?.Arrange(contentBounds.Deflate(Padding));
    }

    internal Size MeasureHeaderStrip(Size availableSize)
    {
        MeasureHeaders(availableSize);
        return _headerDesiredSize;
    }

    internal void ArrangeHeaderStrip(Rect bounds) => ArrangeHeaders(bounds);

    protected override void OnRender(IGraphicsContext context)
    {
        // A template owns the control's entire visuals; the drawn frame would double-render.
        if (IsTemplateApplied)
        {
            return;
        }

        var contentRect = GetContentRect();
        if (contentRect.Width <= 0 || contentRect.Height <= 0)
        {
            return;
        }

        var cornerRadius = TabPlacement switch
        {
            TabPlacement.Bottom => new CornerRadius(CornerRadius, CornerRadius, 0, 0),
            TabPlacement.Left => new CornerRadius(0, CornerRadius, CornerRadius, 0),
            TabPlacement.Right => new CornerRadius(CornerRadius, 0, 0, CornerRadius),
            _ => new CornerRadius(0, 0, CornerRadius, CornerRadius),
        };

        DrawBackgroundAndBorder(context, contentRect, GetValue(BackgroundProperty), BorderBrush,
            new Thickness(BorderThickness), cornerRadius);
    }

    /// <summary>Fills the seam between the selected header and the content border, over both of them.</summary>
    protected override void OnRenderOverlay(IGraphicsContext context)
    {
        if (IsTemplateApplied)
        {
            return;
        }

        var borderInset = GetBorderVisualInset();
        if (borderInset > 0)
        {
            DrawContentOutline(context, GetContentRect(), GetValue(BackgroundProperty), borderInset);
        }
    }

    /// <summary>The content area inside the snapped border, as the arrange laid it out beside the header strip.</summary>
    private Rect GetContentRect()
    {
        var inner = GetSnappedBorderBounds(Bounds).Deflate(new Thickness(GetBorderVisualInset()));
        var (_, contentRect) = GetLayoutRects(inner);
        return contentRect;
    }

    /// <summary>The header or overflow button under the point; null over the row's empty space, so it falls through.</summary>
    internal UIElement? HitTestHeaderStrip(Point point)
    {
        if (_overflowActive && _overflowButton.HitTest(point) is UIElement overflowHit)
        {
            return overflowHit;
        }

        for (int i = 0; i < _headers.Count; i++)
        {
            var header = _headers[i];
            if (_hiddenHeaders.Contains(header))
            {
                continue;
            }

            var headerHit = header.HitTest(point);
            if (headerHit != null)
            {
                return headerHit;
            }
        }

        return null;
    }

    protected override UIElement? OnHitTest(Point point)
    {
        if (IsTemplateApplied)
        {
            return base.OnHitTest(point);
        }

        if (!IsVisible || !IsHitTestVisible || !IsEffectivelyEnabled)
        {
            return null;
        }

        if (_headerStrip.HitTest(point) is UIElement headerHit)
        {
            return headerHit;
        }

        if (SelectedTab?.Content is UIElement uiContent)
        {
            var contentHit = uiContent.HitTest(point);
            if (contentHit != null)
            {
                return contentHit;
            }
        }

        return Bounds.Contains(point) ? this : null;
    }

    private void RebuildHeaders()
    {
        ClearHeaders();

        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            var header = new TabHeaderButton
            {
                Index = i,
                IsSelected = i == SelectedIndex,
                IsEnabled = tab.IsEnabled,
                Content = HeaderContent(tab)!,
                Placement = TabPlacement,
                Parent = _headerStrip,
            };
            header.ClickedCallback = idx =>
            {
                SelectTabFromHeader(idx);
            };

            _headers.Add(header);
        }
    }

    private void AttachTab(TabItem tab)
    {
        tab.Changed += OnTabItemChanged;
        tab.Owner = this;

        // Every tab's content is a logical child of this control regardless of selection;
        // only the selected content gets a visual position (UpdateSelection).
        var content = tab.Content;
        if (content != null)
        {
            AttachLogicalChild(content);
            tab.AttachedContent = content;
        }
    }

    private void DetachTab(TabItem tab)
    {
        tab.Changed -= OnTabItemChanged;

        if (tab.AttachedContent != null)
        {
            DetachLogicalChild(tab.AttachedContent);
            tab.AttachedContent = null;
        }

        tab.Owner = null;
    }

    internal void ValidateTabContent(Element? candidate) => ValidateLogicalChild(candidate);

    bool ILogicalTreeHost.VisitLogicalChildren(Func<Element, bool> visitor)
    {
        for (int i = 0; i < _tabs.Count; i++)
        {
            var content = _tabs[i].Content;
            if (content != null && !visitor(content))
            {
                return false;
            }
        }

        return true;
    }

    protected override void OnLogicalChildTaken(Element child)
    {
        base.OnLogicalChildTaken(child);

        // A transfer-permitting host adopted a tab's content: clear that tab's record.
        for (int i = 0; i < _tabs.Count; i++)
        {
            if (ReferenceEquals(_tabs[i].AttachedContent, child))
            {
                _tabs[i].AttachedContent = null;
                _tabs[i].Content = null;
                break;
            }
        }
    }

    private void ClearHeaders()
    {
        for (int i = 0; i < _headers.Count; i++)
        {
            _headers[i].Content = null;
            _headers[i].Parent = null;
        }

        _headers.Clear();
        _hiddenHeaders.Clear();
        _overflowActive = false;
        InvalidateHeaderStrip();
    }

    private void OnTabItemChanged(TabItem tab, TabItemChange change)
    {
        int index = _tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        switch (change)
        {
            case TabItemChange.Header:
                if (index < _headers.Count)
                {
                    _headers[index].Content = HeaderContent(tab);
                }
                InvalidateMeasure();
                InvalidateVisual();
                break;

            case TabItemChange.Content:
                if (tab.AttachedContent != null)
                {
                    DetachLogicalChild(tab.AttachedContent);
                    tab.AttachedContent = null;
                }
                if (tab.Content != null)
                {
                    AttachLogicalChild(tab.Content);
                    tab.AttachedContent = tab.Content;
                }

                if (ReferenceEquals(tab, SelectedTab))
                {
                    UpdateSelection();
                }
                else
                {
                    InvalidateMeasure();
                    InvalidateVisual();
                }
                break;

            case TabItemChange.IsEnabled:
                if (index < _headers.Count)
                {
                    _headers[index].IsEnabled = tab.IsEnabled;
                    _headers[index].InvalidateVisual();
                }
                break;

            case TabItemChange.HeaderText:
                break;
        }
    }

    private void SelectTabFromHeader(int index)
    {
        CommitSelection(index);
        var root = FindVisualRoot();
        if (root is Window window)
        {
            window.FocusManager.SetFocus(this, resolveDefault: false);
        }
    }

    private void MeasureHeaders(Size inner)
    {
        if (_headers.Count == 0)
        {
            _headerDesiredSize = Size.Empty;
            _hiddenHeaders.Clear();
            _overflowActive = false;
            _overflowButton.Measure(Size.Empty);
            return;
        }

        double width = 0;
        double height = 0;

        if (IsHorizontalPlacement)
        {
            for (int i = 0; i < _headers.Count; i++)
            {
                var header = _headers[i];
                header.Measure(new Size(double.PositiveInfinity, inner.Height));
                width += header.DesiredSize.Width + (i > 0 ? HeaderSpacing : 0);
                height = Math.Max(height, header.DesiredSize.Height);
            }

            _overflowButton.Measure(new Size(double.PositiveInfinity, inner.Height));
            if (_headers.Count > 1)
            {
                height = Math.Max(height, _overflowButton.DesiredSize.Height);
            }
        }
        else
        {
            for (int i = 0; i < _headers.Count; i++)
            {
                var header = _headers[i];
                header.Measure(new Size(inner.Width, double.PositiveInfinity));
                width = Math.Max(width, header.DesiredSize.Width);
                height += header.DesiredSize.Height + (i > 0 ? HeaderSpacing : 0);
            }

            _overflowButton.Measure(Size.Empty);
            _hiddenHeaders.Clear();
            _overflowActive = false;
        }

        _headerDesiredSize = new Size(width, height);
    }

    private void ArrangeHeaders(Rect headerBounds)
    {
        ArrangeHeadersCore(headerBounds);

        // Runs after every arrange path, so an open menu never survives a layout that changed which
        // tabs are hidden.
        CloseOverflowMenuIfTargetsChanged();
    }

    private void ArrangeHeadersCore(Rect headerBounds)
    {
        if (_headers.Count == 0)
        {
            _hiddenHeaders.Clear();
            _overflowActive = false;
            _overflowButton.Arrange(Rect.Empty);
            return;
        }

        if (!IsHorizontalPlacement)
        {
            _hiddenHeaders.Clear();
            _overflowActive = false;
            _overflowButton.Arrange(Rect.Empty);

            double y = headerBounds.Y;
            for (int i = 0; i < _headers.Count; i++)
            {
                var header = _headers[i];
                double height = header.DesiredSize.Height;
                header.Arrange(new Rect(headerBounds.X, y, headerBounds.Width, height));
                y += height + HeaderSpacing;
            }
            return;
        }

        var visible = ResolveVisibleHeaders(headerBounds.Width);
        double x = headerBounds.X;
        for (int i = 0; i < visible.Count; i++)
        {
            var header = visible[i];
            double width = header.DesiredSize.Width;
            header.Arrange(new Rect(x, headerBounds.Y, width, headerBounds.Height));
            x += width + HeaderSpacing;
        }

        for (int i = 0; i < _headers.Count; i++)
        {
            var header = _headers[i];
            if (_hiddenHeaders.Contains(header))
            {
                header.Arrange(new Rect(headerBounds.X, headerBounds.Y, 0, 0));
            }
        }

        if (_overflowActive)
        {
            double width = Math.Min(_overflowButton.DesiredSize.Width, headerBounds.Width);
            double buttonX = Math.Max(headerBounds.X, headerBounds.Right - width);
            _overflowButton.Arrange(new Rect(buttonX, headerBounds.Y, width, headerBounds.Height));
        }
        else
        {
            _overflowButton.Arrange(Rect.Empty);
        }
    }

    private List<TabHeaderButton> ResolveVisibleHeaders(double availableForHeaders)
    {
        _hiddenHeaders.Clear();

        var visible = new List<TabHeaderButton>();
        if (_headers.Count == 0)
        {
            _overflowActive = false;
            return visible;
        }

        double total = 0;
        for (int i = 0; i < _headers.Count; i++)
        {
            total += _headers[i].DesiredSize.Width + (i > 0 ? HeaderSpacing : 0);
        }

        if (_headers.Count <= 1 || total <= availableForHeaders)
        {
            _overflowActive = false;
            visible.AddRange(_headers);
            return visible;
        }

        double availableForTabs = Math.Max(0, availableForHeaders - _overflowButton.DesiredSize.Width - HeaderSpacing);

        int fitCount = 0;
        double accumulated = 0;
        for (int i = 0; i < _headers.Count; i++)
        {
            double step = _headers[i].DesiredSize.Width + (i > 0 ? HeaderSpacing : 0);
            if (accumulated + step > availableForTabs)
            {
                break;
            }

            accumulated += step;
            fitCount++;
        }

        int selectedIndex = SelectedIndex >= 0 && SelectedIndex < _headers.Count ? SelectedIndex : -1;
        int leadCount = fitCount;
        if (selectedIndex >= leadCount && leadCount > 0)
        {
            leadCount--;
        }

        for (int i = 0; i < _headers.Count; i++)
        {
            if (i < leadCount || i == selectedIndex)
            {
                visible.Add(_headers[i]);
            }
            else
            {
                _hiddenHeaders.Add(_headers[i]);
            }
        }

        if (visible.Count == 0)
        {
            var fallback = selectedIndex >= 0 ? _headers[selectedIndex] : _headers[0];
            visible.Add(fallback);
            _hiddenHeaders.Remove(fallback);
        }

        _overflowActive = _hiddenHeaders.Count > 0;
        return visible;
    }

    private void RebuildOverflowMenu()
    {
        if (_overflowMenu == null)
        {
            _overflowMenu = new Menu();
            _overflowButton.DropDownMenu = _overflowMenu;
        }

        // Each rebuild drops the previous handlers and entries so repeated opens do not accumulate
        // registrations for tabs that are no longer hidden.
        var registrations = _overflowRegistrations ??= new();
        for (int index = 0; index < registrations.Count; index++)
        {
            registrations[index].Dispose();
        }

        registrations.Clear();
        _overflowMenu.Items.Clear();

        for (int i = 0; i < _tabs.Count && i < _headers.Count; i++)
        {
            if (!_hiddenHeaders.Contains(_headers[i]))
            {
                continue;
            }

            int index = i;
            var tab = _tabs[i];
            var command = new Command($"tab.select.{index}", GetOverflowMenuText(tab, i));
            registrations.Add(
                _overflowButton.Commands.Register(command, () => CommitSelection(index), () => tab.IsEnabled));
            _overflowMenu.Item(command);
        }

        _openOverflowSignature = GetHiddenHeaderSignature();
    }

    // Identifies the hidden set an open menu was built from, so a layout change that alters that set
    // closes the menu instead of leaving it pointing at stale tabs.
    private int GetHiddenHeaderSignature()
    {
        int signature = _hiddenHeaders.Count;
        for (int i = 0; i < _headers.Count; i++)
        {
            if (_hiddenHeaders.Contains(_headers[i]))
            {
                signature = HashCode.Combine(signature, i);
            }
        }

        return signature;
    }

    private void CloseOverflowMenuIfTargetsChanged()
    {
        if (!_overflowButton.IsDropDownOpen)
        {
            return;
        }

        if (!_overflowActive || GetHiddenHeaderSignature() != _openOverflowSignature)
        {
            _overflowButton.IsDropDownOpen = false;
        }
    }

    private static string GetOverflowMenuText(TabItem tab, int index)
    {
        if (!string.IsNullOrEmpty(tab.HeaderText))
        {
            return tab.HeaderText;
        }

        if (tab.Header is TextBlock textBlock && !string.IsNullOrEmpty(textBlock.Text))
        {
            return textBlock.Text;
        }

        return $"Tab {index + 1}";
    }

    /// <summary>
    /// Selects the tab the properties waited for before the tabs changed, <paramref name="awaited"/>, once it is
    /// there. Until then the first tab is shown, which no source is told. With nothing awaited it selects
    /// <paramref name="index"/>.
    /// </summary>
    private void SelectAfterTabsChanged(object? awaited, int index)
    {
        if (awaited == null)
        {
            CommitSelection(index);
            UpdateSelection();
            return;
        }

        int found;
        if (awaited is TabItem tab)
        {
            CoerceValue(SelectedItemProperty);
            found = _tabs.IndexOf(tab);
        }
        else
        {
            CoerceValue(SelectedIndexProperty);
            found = (int)awaited < _tabs.Count ? (int)awaited : -1;
            SyncSelectedItemFromIndex(commit: false);
        }

        if (found >= 0)
        {
            CommitTargetValue(SelectedIndexProperty, found);
            SyncSelectedItemFromIndex(commit: true);
        }

        UpdateSelection();
        if (found >= 0 && !_hasSelectedTab)
        {
            // The index already held the number of the tab, so its change did not report the selection.
            RaiseSelectionChanged();
        }
    }

    /// <summary>
    /// In a view that is given another item, shows the tab the bindings supply. The one a change of the tabs falls
    /// back to there belongs to neither item.
    /// </summary>
    private void ShowBoundSelection()
    {
        if (!ProtectsSources() ||
            !(HasPropertyBinding(SelectedIndexProperty.Id) || HasPropertyBinding(SelectedItemProperty.Id)))
        {
            return;
        }

        UpdateTargetFromSource(SelectedIndexProperty);
        UpdateTargetFromSource(SelectedItemProperty);
        if (SelectedIndex < 0 && _tabs.Count > 0)
        {
            CommitSelection(0);
        }
    }

    private void DetachCurrentContent()
    {
        if (_lastContent != null)
        {
            ShowSelectedContent(_lastContent, null);
            _lastContent = null;
        }
    }

    /// <summary>
    /// Moves the visual place from the outgoing content to the incoming one: the template's presenter holds it
    /// when a template is applied, this control otherwise.
    /// </summary>
    private void ShowSelectedContent(Element? oldContent, Element? newContent)
    {
        if (oldContent != null && oldContent.Parent == this)
        {
            oldContent.Parent = null;
        }

        SetValue(SelectedContentProperty, newContent);
        if (IsTemplateApplied)
        {
            RefreshTemplatePresenters(SelectedContentProperty);
        }
        else if (newContent != null)
        {
            newContent.Parent = this;
        }
    }

    private void UpdateSelection()
    {
        var root = FindVisualRoot();
        var window = root as Window;
        var oldContent = _lastContent;
        bool focusWasInOldContent = false;

        if (window != null && oldContent != null)
        {
            var focused = window.FocusManager.FocusedElement;
            for (Element? current = focused; current != null; current = current.Parent)
            {
                if (ReferenceEquals(current, oldContent))
                {
                    focusWasInOldContent = true;
                    break;
                }
            }
        }

        RefreshFocusCache();
        for (int i = 0; i < _headers.Count; i++)
        {
            var btn = _headers[i];
            btn.IsSelected = i == SelectedIndex;
            btn.IsEnabled = i >= 0 && i < _tabs.Count && _tabs[i].IsEnabled;
            btn.InvalidateVisual();
        }

        var selected = SelectedTab;
        var selectedContent = selected?.Content;
        if (!ReferenceEquals(_lastTab, selected) || !ReferenceEquals(_lastContent, selectedContent))
        {
            ShowSelectedContent(oldContent, selectedContent);
            _lastTab = selected;
            _lastContent = selectedContent;
        }

        // Which headers fit next to the overflow button follows the selection.
        InvalidateHeaderStrip();
        InvalidateMeasure();
        InvalidateVisual();

        if (window != null)
        {
            // If the selected tab swap detached the focused element, move focus into the new tab
            // so KeyUp/Focus-based RequerySuggested keeps working (and key events don't go to a detached element).
            if (focusWasInOldContent)
            {
                if (!window.FocusManager.SetFocus(this, resolveDefault: false))
                {
                    window.RequerySuggested();
                }
            }
            else
            {
                window.RequerySuggested();
            }
        }
    }

    private void SelectPreviousTab()
    {
        if (_tabs.Count == 0)
        {
            return;
        }

        int i = SelectedIndex < 0 ? 0 : SelectedIndex;
        for (int step = 0; step < _tabs.Count; step++)
        {
            i = (i - 1 + _tabs.Count) % _tabs.Count;
            if (_tabs[i].IsEnabled)
            {
                CommitSelection(i);
                return;
            }
        }
    }

    private void SelectNextTab()
    {
        if (_tabs.Count == 0)
        {
            return;
        }

        int i = SelectedIndex < 0 ? -1 : SelectedIndex;
        for (int step = 0; step < _tabs.Count; step++)
        {
            i = (i + 1) % _tabs.Count;
            if (_tabs[i].IsEnabled)
            {
                CommitSelection(i);
                return;
            }
        }
    }

    private void RefreshFocusCache()
    {
        _cachedFocusedHeaderIndex = -1;
        for (int i = 0; i < _headers.Count; i++)
        {
            if (_headers[i].IsFocused)
            {
                _cachedFocusedHeaderIndex = i;
                break;
            }
        }
    }

    protected override void OnVisualStateChanged(VisualState oldState, VisualState newState)
    {
        base.OnVisualStateChanged(oldState, newState);

        bool focusChanged = oldState.IsFocused != newState.IsFocused;
        if (!focusChanged)
        {
            return;
        }

        for (int i = 0; i < _headers.Count; i++)
        {
            _headers[i].RefreshOwnerState();
        }
    }

    private static double SubtractAvailable(double available, double amount) =>
        double.IsPositiveInfinity(available) ? double.PositiveInfinity : Math.Max(0, available - amount);

    private (Rect Header, Rect Content) GetLayoutRects(Rect inner)
    {
        double headerWidth = Math.Clamp(_headerDesiredSize.Width, 0, inner.Width);
        double headerHeight = Math.Clamp(_headerDesiredSize.Height, 0, inner.Height);

        return TabPlacement switch
        {
            TabPlacement.Bottom => (
                new Rect(inner.X, inner.Bottom - headerHeight, inner.Width, headerHeight),
                new Rect(inner.X, inner.Y, inner.Width, Math.Max(0, inner.Height - headerHeight))),
            TabPlacement.Left => (
                new Rect(inner.X, inner.Y, headerWidth, inner.Height),
                new Rect(inner.X + headerWidth, inner.Y, Math.Max(0, inner.Width - headerWidth), inner.Height)),
            TabPlacement.Right => (
                new Rect(inner.Right - headerWidth, inner.Y, headerWidth, inner.Height),
                new Rect(inner.X, inner.Y, Math.Max(0, inner.Width - headerWidth), inner.Height)),
            _ => (
                new Rect(inner.X, inner.Y, inner.Width, headerHeight),
                new Rect(inner.X, inner.Y + headerHeight, inner.Width, Math.Max(0, inner.Height - headerHeight))),
        };
    }

    private void DrawContentOutline(IGraphicsContext context, Rect contentRect, Color color, double thickness)
    {
        if (contentRect.Width <= 0 || contentRect.Height <= 0)
        {
            return;
        }

        if (SelectedIndex >= 0 &&
            SelectedIndex < _headers.Count)
        {
            var btn = _headers[SelectedIndex];
            Rect rect;
            if (IsHorizontalPlacement)
            {
                if (btn.Bounds.Width <= 0)
                {
                    return;
                }

                double gapLeft = Math.Clamp(btn.Bounds.Left + thickness, contentRect.Left, contentRect.Right);
                double gapRight = Math.Clamp(btn.Bounds.Right - thickness, contentRect.Left, contentRect.Right);
                if (gapRight <= gapLeft)
                {
                    return;
                }

                double edgeY = TabPlacement == TabPlacement.Bottom
                    ? contentRect.Bottom
                    : contentRect.Top;
                // Centre a two-border-thickness seam on the content edge. This fully covers the
                // outline for both inward-facing Top and outward-facing Bottom placements.
                rect = new Rect(gapLeft, edgeY - thickness, gapRight - gapLeft, thickness * 2);
            }
            else
            {
                if (btn.Bounds.Height <= 0)
                {
                    return;
                }

                double gapTop = Math.Clamp(btn.Bounds.Top + thickness, contentRect.Top, contentRect.Bottom);
                double gapBottom = Math.Clamp(btn.Bounds.Bottom - thickness, contentRect.Top, contentRect.Bottom);
                if (gapBottom <= gapTop)
                {
                    return;
                }

                double edgeX = TabPlacement == TabPlacement.Right
                    ? contentRect.Right
                    : contentRect.Left;
                // Right places the shared edge at the content's outer bound, so use the same
                // centred seam as MewDock to avoid leaving a rounded/snapped border sliver.
                rect = new Rect(edgeX - thickness, gapTop, thickness * 2, gapBottom - gapTop);
            }

            context.FillRectangle(rect, color);
        }
    }
}

/// <summary>
/// Specifies where a <see cref="TabControl"/> places its tab headers.
/// </summary>
public enum TabPlacement
{
    Top,
    Bottom,
    Left,
    Right,
}
