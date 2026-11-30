namespace Aprillz.MewUI.Controls;

internal interface IItemsPresenter : IScrollContent, IVisualTreeHost
{
    IItemsView ItemsSource { get; set; }

    IDataTemplate ItemTemplate { get; set; }

    Func<int, Rect, Rect>? GetContainerRect { get; set; }

    double ExtentWidth { get; set; }

    double ItemRadius { get; set; }

    uint ItemBindingGeneration { get; set; }

    /// <summary>
    /// The viewport edge the item content anchors to. Only affects content shorter than the
    /// viewport (which edge it rests against) and whether scrolling follows the growing end.
    /// </summary>
    ItemsAnchor Anchor { get; set; }

    /// <summary>
    /// In fixed mode this is the actual item height; in variable mode this is an estimated height hint.
    /// </summary>
    double ItemHeightHint { get; set; }

    /// <summary>
    /// When true, the presenter may lay out realized containers using the horizontal extent width
    /// (for horizontal scrolling). When false, it should keep layout width constrained to the viewport.
    /// </summary>
    bool UseHorizontalExtentForLayout { get; set; }

    /// <summary>
    /// The preferred desired height of the content. Virtualized presenters return a capped
    /// preferred viewport (up to 12 rows); non-virtualized presenters return the total measured
    /// height. Owners clamp this to the available constraint.
    /// </summary>
    double PreferredViewportHeight { get; }

    /// <summary>
    /// Whether this presenter fills the available width rather than sizing to content.
    /// </summary>
    bool FillsAvailableWidth { get; }

    /// <summary>
    /// The height the items take at a viewport width, without laying them out. Counting stops once it reaches
    /// <paramref name="limit"/>, so a larger total is reported as at least that.
    /// </summary>
    double MeasureItemsHeight(double viewportWidth, double limit);

    bool TryGetItemIndexAtY(double yContent, out int index);

    /// <summary>
    /// Tries to get the item index at the given content coordinates.
    /// Default implementation delegates to <see cref="TryGetItemIndexAtY"/> (ignoring X).
    /// Override for multi-column layouts (e.g. wrap grid).
    /// </summary>
    bool TryGetItemIndexAt(double xContent, double yContent, out int index)
        => TryGetItemIndexAtY(yContent, out index);

    /// <summary>
    /// Tries to get the item's vertical range in content coordinates (DIPs).
    /// Used for variable-height virtualization where index-based scrolling cannot assume a fixed item height.
    /// </summary>
    bool TryGetItemYRange(int index, out double top, out double bottom);

    /// <summary>
    /// Requests that the presenter scrolls the specified item into view.
    /// Implementations should use <see cref="OffsetCorrectionRequested"/> to adjust the owner's scroll offsets,
    /// and may perform multi-pass corrections (e.g. estimate first, then re-measure for variable-height items).
    /// </summary>
    void RequestScrollIntoView(int index);

    void RecycleAll();

    /// <summary>
    /// Keeps the realized containers after a Reset for the next layout pass to give back to their items,
    /// found by key, bound again; the rest are recycled then.
    /// </summary>
    void HoldRealizedForReset();

    void VisitRealized(Action<Element> visitor);

    bool VisitRealized(Func<Element, bool> visitor);

    void VisitRealized(Action<int, FrameworkElement> visitor);

    event Action<Point>? OffsetCorrectionRequested;
}
