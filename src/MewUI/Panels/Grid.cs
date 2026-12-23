using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Grid unit type for row/column sizing.
/// </summary>
public enum GridUnitType
{
    /// <summary>Size to content.</summary>
    Auto,

    /// <summary>Fixed size in DIPs.</summary>
    Pixel,

    /// <summary>Proportional size (star sizing).</summary>
    Star
}

/// <summary>
/// Represents the length of a grid row or column: fixed, auto or star.
/// </summary>
public readonly struct GridLength
{
    /// <summary>
    /// Gets the numeric value: the length in DIPs or the star weight.
    /// </summary>
    public double Value { get; }

    /// <summary>
    /// Gets the unit type.
    /// </summary>
    public GridUnitType GridUnitType { get; }

    /// <summary>
    /// Initializes a length with a value and unit type; the unit defaults to <see cref="GridUnitType.Pixel"/>.
    /// </summary>
    public GridLength(double value, GridUnitType type = GridUnitType.Pixel)
    {
        Value = value;
        GridUnitType = type;
    }

    /// <summary>
    /// Gets whether this is Auto sizing.
    /// </summary>
    public bool IsAuto => GridUnitType == GridUnitType.Auto;

    /// <summary>
    /// Gets whether this is Star sizing.
    /// </summary>
    public bool IsStar => GridUnitType == GridUnitType.Star;

    /// <summary>
    /// Gets whether this is a fixed length in DIPs.
    /// </summary>
    public bool IsAbsolute => GridUnitType == GridUnitType.Pixel;

    /// <summary>
    /// Gets the auto length (size to content).
    /// </summary>
    public static GridLength Auto => new(1, GridUnitType.Auto);

    /// <summary>
    /// Gets the 1* star length.
    /// </summary>
    public static GridLength Star => new(1, GridUnitType.Star);

    /// <summary>
    /// Star sizing with specified value.
    /// </summary>
    /// <param name="value">Star value.</param>
    /// <returns>GridLength with star sizing.</returns>
    public static GridLength Stars(double value) => new(value, GridUnitType.Star);

    /// <summary>
    /// Fixed length in DIPs.
    /// </summary>
    /// <param name="value">The length in DIPs.</param>
    /// <returns>GridLength with a fixed length.</returns>
    public static GridLength Pixels(double value) => new(value, GridUnitType.Pixel);

    /// <summary>
    /// Converts a double to a fixed length in DIPs.
    /// </summary>
    public static implicit operator GridLength(double value) => new(value, GridUnitType.Pixel);
}

/// <summary>
/// Base class for <see cref="RowDefinition"/> and <see cref="ColumnDefinition"/>.
/// </summary>
public abstract class GridDefinitionBase
{
    internal Grid? ParentGrid { get; private set; }

    internal double MeasureSize { get; set; }

    internal double FinalSize { get; set; }

    internal double Offset { get; set; }

    internal abstract GridLength UserSize { get; }

    internal abstract double UserMinSize { get; }

    internal abstract double UserMaxSize { get; }

    internal abstract double ActualSize { get; set; }

    internal void Attach(Grid grid)
    {
        ParentGrid = grid;
    }

    internal void Detach(Grid grid)
    {
        if (ReferenceEquals(ParentGrid, grid))
        {
            ParentGrid = null;
        }
    }

    /// <summary>
    /// Invalidates the measure of the grid this definition belongs to, if any.
    /// </summary>
    protected void InvalidateParentGrid()
    {
        ParentGrid?.InvalidateMeasure();
    }
}

/// <summary>
/// Defines the height constraints of one <see cref="Grid"/> row.
/// </summary>
public sealed class RowDefinition : GridDefinitionBase
{
    private GridLength _height = GridLength.Star;
    private double _minHeight;
    private double _maxHeight = double.PositiveInfinity;

    /// <summary>
    /// Gets or sets the row height; the default is <see cref="GridLength.Star"/>.
    /// </summary>
    public GridLength Height
    {
        get => _height;
        set
        {
            if (_height.Equals(value))
            {
                return;
            }

            _height = value;
            InvalidateParentGrid();
        }
    }

    /// <summary>
    /// Gets or sets the minimum row height in DIPs.
    /// </summary>
    public double MinHeight
    {
        get => _minHeight;
        set
        {
            if (_minHeight.Equals(value))
            {
                return;
            }

            _minHeight = value;
            InvalidateParentGrid();
        }
    }

    /// <summary>
    /// Gets or sets the maximum row height in DIPs; the default is no bound.
    /// </summary>
    public double MaxHeight
    {
        get => _maxHeight;
        set
        {
            if (_maxHeight.Equals(value))
            {
                return;
            }

            _maxHeight = value;
            InvalidateParentGrid();
        }
    }

    /// <summary>
    /// Gets the height the last layout pass gave the row, in DIPs.
    /// </summary>
    public double ActualHeight
    {
        get => ActualSize;
        internal set => ActualSize = value;
    }

    internal override GridLength UserSize => Height;

    internal override double UserMinSize => MinHeight;

    internal override double UserMaxSize => MaxHeight;

    internal override double ActualSize { get; set; }
}

/// <summary>
/// Defines the width constraints of one <see cref="Grid"/> column.
/// </summary>
public sealed class ColumnDefinition : GridDefinitionBase
{
    private GridLength _width = GridLength.Star;
    private double _minWidth;
    private double _maxWidth = double.PositiveInfinity;

    /// <summary>
    /// Gets or sets the column width; the default is <see cref="GridLength.Star"/>.
    /// </summary>
    public GridLength Width
    {
        get => _width;
        set
        {
            if (_width.Equals(value))
            {
                return;
            }

            _width = value;
            InvalidateParentGrid();
        }
    }

    /// <summary>
    /// Gets or sets the minimum column width in DIPs.
    /// </summary>
    public double MinWidth
    {
        get => _minWidth;
        set
        {
            if (_minWidth.Equals(value))
            {
                return;
            }

            _minWidth = value;
            InvalidateParentGrid();
        }
    }

    /// <summary>
    /// Gets or sets the maximum column width in DIPs; the default is no bound.
    /// </summary>
    public double MaxWidth
    {
        get => _maxWidth;
        set
        {
            if (_maxWidth.Equals(value))
            {
                return;
            }

            _maxWidth = value;
            InvalidateParentGrid();
        }
    }

    /// <summary>
    /// Gets the width the last layout pass gave the column, in DIPs.
    /// </summary>
    public double ActualWidth
    {
        get => ActualSize;
        internal set => ActualSize = value;
    }

    internal override GridLength UserSize => Width;

    internal override double UserMinSize => MinWidth;

    internal override double UserMaxSize => MaxWidth;

    internal override double ActualSize { get; set; }
}

/// <summary>
/// A panel that arranges children in a grid of rows and columns.
/// </summary>
public class Grid : Panel
{
    private static readonly Comparison<KeyValuePair<SpanKey, double>> _spanRequestComparison =
        static (left, right) => left.Key.Span.CompareTo(right.Key.Span);

    #region Attached Properties

    /// <summary>The row an element occupies in a grid.</summary>
    public static readonly MewProperty<int> RowProperty =
        MewProperty<int>.Register<Element>("Row", 0, MewPropertyOptions.None,
            static (element, _, _) => element.InvalidateMeasure());

    /// <summary>The column an element occupies in a grid.</summary>
    public static readonly MewProperty<int> ColumnProperty =
        MewProperty<int>.Register<Element>("Column", 0, MewPropertyOptions.None,
            static (element, _, _) => element.InvalidateMeasure());

    /// <summary>The number of rows an element spans in a grid; the default is 1.</summary>
    public static readonly MewProperty<int> RowSpanProperty =
        MewProperty<int>.Register<Element>("RowSpan", 1, MewPropertyOptions.None,
            static (element, _, _) => element.InvalidateMeasure());

    /// <summary>The number of columns an element spans in a grid; the default is 1.</summary>
    public static readonly MewProperty<int> ColumnSpanProperty =
        MewProperty<int>.Register<Element>("ColumnSpan", 1, MewPropertyOptions.None,
            static (element, _, _) => element.InvalidateMeasure());

    /// <summary>
    /// Sets the row index for an element.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <param name="row">Row index.</param>
    public static void SetRow(Element element, int row)
    {
        bool wasSet = HasRow(element);
        element.SetValue(RowProperty, row);
        if (!wasSet)
        {
            // Stating the default value still takes the element out of automatic placement.
            element.InvalidateMeasure();
        }
    }

    /// <summary>
    /// Gets the row index of an element.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <returns>The row index.</returns>
    public static int GetRow(Element element) => element.HasPropertyStore ? element.GetValue(RowProperty) : 0;

    internal static bool HasRow(Element element)
        => element.HasPropertyStore && element.PropertyStore.GetSource(RowProperty.Id) != ValueSource.Default;

    /// <summary>
    /// Sets the column index for an element.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <param name="column">Column index.</param>
    public static void SetColumn(Element element, int column)
    {
        bool wasSet = HasColumn(element);
        element.SetValue(ColumnProperty, column);
        if (!wasSet)
        {
            // Stating the default value still takes the element out of automatic placement.
            element.InvalidateMeasure();
        }
    }

    /// <summary>
    /// Gets the column index of an element.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <returns>The column index.</returns>
    public static int GetColumn(Element element) => element.HasPropertyStore ? element.GetValue(ColumnProperty) : 0;

    internal static bool HasColumn(Element element)
        => element.HasPropertyStore && element.PropertyStore.GetSource(ColumnProperty.Id) != ValueSource.Default;

    /// <summary>
    /// Sets the row span for an element.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <param name="span">Number of rows to span.</param>
    public static void SetRowSpan(Element element, int span) => element.SetValue(RowSpanProperty, span);

    /// <summary>
    /// Gets the row span of an element.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <returns>The row span.</returns>
    public static int GetRowSpan(Element element) => element.HasPropertyStore ? element.GetValue(RowSpanProperty) : 1;

    /// <summary>
    /// Sets the column span for an element.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <param name="span">Number of columns to span.</param>
    public static void SetColumnSpan(Element element, int span) => element.SetValue(ColumnSpanProperty, span);

    /// <summary>
    /// Gets the column span of an element.
    /// </summary>
    /// <param name="element">Target element.</param>
    /// <returns>The column span.</returns>
    public static int GetColumnSpan(Element element) => element.HasPropertyStore ? element.GetValue(ColumnSpanProperty) : 1;

    // Reads the whole attached set once for the BuildPlacements path; an element without a store has only defaults.
    private static GridCell ReadCell(Element element)
    {
        if (!element.HasPropertyStore)
        {
            return new GridCell(0, false, 0, false, 1, 1);
        }

        var store = element.PropertyStore;
        bool hasRow = store.GetSource(RowProperty.Id) != ValueSource.Default;
        bool hasColumn = store.GetSource(ColumnProperty.Id) != ValueSource.Default;
        return new GridCell(
            hasRow ? store.GetValue(RowProperty) : 0,
            hasRow,
            hasColumn ? store.GetValue(ColumnProperty) : 0,
            hasColumn,
            store.GetValue(RowSpanProperty),
            store.GetValue(ColumnSpanProperty));
    }

    private readonly record struct GridCell(int Row, bool HasRow, int Column, bool HasColumn, int RowSpan, int ColumnSpan);

    #endregion

    /// <summary>Whether children without an explicit row and column are placed in the first free cell; the default is true.</summary>
    public static readonly MewProperty<bool> AutoIndexingProperty =
        MewProperty<bool>.Register<Grid>(nameof(AutoIndexing), true, MewPropertyOptions.AffectsLayout);

    /// <summary>The spacing between rows and between columns in DIPs.</summary>
    public static readonly MewProperty<double> SpacingProperty =
        MewProperty<double>.Register<Grid>(nameof(Spacing), 0.0, MewPropertyOptions.AffectsLayout);

    /// <summary>Whether lines are drawn between rows and columns, for layout debugging.</summary>
    public static readonly MewProperty<bool> ShowGridLineProperty =
        MewProperty<bool>.Register<Grid>(nameof(ShowGridLine), false, MewPropertyOptions.AffectsRender);

    /// <summary>Whether all star rows and all star columns take the measure size of the largest star track on their axis, scaled by weight.</summary>
    public static readonly MewProperty<bool> ShareStarSizeProperty =
        MewProperty<bool>.Register<Grid>(nameof(ShareStarSize), false, MewPropertyOptions.AffectsLayout);

    private readonly DefinitionCollection<RowDefinition> _rowDefinitions;
    private readonly DefinitionCollection<ColumnDefinition> _columnDefinitions;
    private readonly RowDefinition _implicitRow = new();
    private readonly ColumnDefinition _implicitColumn = new();
    private readonly IReadOnlyList<RowDefinition> _implicitRows;
    private readonly IReadOnlyList<ColumnDefinition> _implicitColumns;

    // Per-instance scratch buffers reused across measure/arrange passes to avoid per-frame
    // allocations. Safe because a Grid instance's own MeasureContent/ArrangeContent never
    // re-enters itself mid-pass: InvalidateMeasure/InvalidateArrange only set dirty flags and
    // bubble upward, they never synchronously call back into this instance's own layout, and the
    // only Measure/Arrange calls made from within these methods target child elements (separate
    // instances with their own scratch fields).
    private bool[] _occupancyScratch = [];
    private double[] _beforeColumnSizeScratch = [];
    private double[] _beforeRowSizeScratch = [];
    private double[] _columnConstraintScratch = [];
    private double[] _rowConstraintScratch = [];
    private double[] _finalColumnSizeScratch = [];
    private double[] _finalRowSizeScratch = [];
    private readonly Dictionary<SpanKey, double> _spanRequestScratch = new();
    private readonly List<KeyValuePair<SpanKey, double>> _spanRequestOrderScratch = new();

    /// <summary>
    /// Initializes a grid that lays out as one star row and column until definitions are added.
    /// </summary>
    public Grid()
    {
        _rowDefinitions = new DefinitionCollection<RowDefinition>(this);
        _columnDefinitions = new DefinitionCollection<ColumnDefinition>(this);
        _implicitRows = [_implicitRow];
        _implicitColumns = [_implicitColumn];
    }

    /// <summary>
    /// Gets the row definitions; with none, the grid lays out as a single star row.
    /// </summary>
    public IList<RowDefinition> RowDefinitions => _rowDefinitions;

    /// <summary>
    /// Gets the column definitions; with none, the grid lays out as a single star column.
    /// </summary>
    public IList<ColumnDefinition> ColumnDefinitions => _columnDefinitions;

    /// <summary>
    /// Gets or sets whether children without an explicit row and column are placed in the first free cell; the default is true.
    /// </summary>
    public bool AutoIndexing
    {
        get => GetValue(AutoIndexingProperty);
        set => SetValue(AutoIndexingProperty, value);
    }

    /// <summary>
    /// Gets or sets the spacing between rows and between columns in DIPs.
    /// </summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>
    /// Gets or sets whether lines are drawn between rows and columns, for layout debugging.
    /// </summary>
    public bool ShowGridLine
    {
        get => GetValue(ShowGridLineProperty);
        set => SetValue(ShowGridLineProperty, value);
    }

    /// <summary>
    /// Gets or sets whether all star rows and all star columns take the measure size of the largest star track on their axis, scaled by weight.
    /// </summary>
    /// <remarks>
    /// The grid's desired size grows to fit the largest star content. This is WPF SharedSizeGroup-like behavior
    /// applied to every star track on an axis, regardless of alignment.
    /// </remarks>
    public bool ShareStarSize
    {
        get => GetValue(ShareStarSizeProperty);
        set => SetValue(ShareStarSizeProperty, value);
    }

    protected override void OnChildRemoved(Element child)
    {
        // An element leaves its cell behind with the grid; values a style or binding gives stay theirs.
        if (child.HasPropertyStore)
        {
            child.ClearLocalValue(RowProperty);
            child.ClearLocalValue(ColumnProperty);
            child.ClearLocalValue(RowSpanProperty);
            child.ClearLocalValue(ColumnSpanProperty);
        }
    }

    protected override Size MeasureContent(Size availableSize)
    {
        var rows = GetEffectiveRows();
        var columns = GetEffectiveColumns();
        var placements = BuildPlacements(rows.Count, columns.Count);
        var paddedSize = availableSize.Deflate(Padding);
        double spacing = Math.Max(0, Spacing);

        MeasureByGroups(placements, rows, columns, paddedSize, spacing);

        if (ShareStarSize)
        {
            EqualizeStarMeasureSizes(columns);
            EqualizeStarMeasureSizes(rows);
        }

        CommitActualSizes(columns, rows, useFinal: false);

        CollectionPool.Return(placements);

        double totalWidth = SumMeasureSizes(columns, spacing);
        double totalHeight = SumMeasureSizes(rows, spacing);
        var result = new Size(totalWidth, totalHeight).Inflate(Padding);

        return result;
    }

    protected override void ArrangeContent(Rect bounds)
    {
        var rows = GetEffectiveRows();
        var columns = GetEffectiveColumns();
        var placements = BuildPlacements(rows.Count, columns.Count);
        var contentBounds = bounds.Deflate(Padding);
        double spacing = Math.Max(0, Spacing);

        var finalColumnSizes = CreateFinalSizes(columns, contentBounds.Width, spacing, PixelScale(), ref _finalColumnSizeScratch);
        var finalRowSizes = CreateFinalSizes(rows, contentBounds.Height, spacing, PixelScale(), ref _finalRowSizeScratch);

        ApplyFinalSizes(columns, finalColumnSizes);
        ApplyFinalSizes(rows, finalRowSizes);
        CommitActualSizes(columns, rows, useFinal: true);
        CalculateOffsets(columns, spacing);
        CalculateOffsets(rows, spacing);

        if (ShowGridLine)
        {
            // The lines follow the tracks, and tracks can move while every child stays where it was.
            double trackSignature = TrackSignature(columns) * 31 + TrackSignature(rows);
            if (trackSignature != _drawnTrackSignature)
            {
                _drawnTrackSignature = trackSignature;
                InvalidateVisual();
            }
        }

        foreach (var placement in placements)
        {
            double x = contentBounds.X + columns[placement.Column].Offset;
            double y = contentBounds.Y + rows[placement.Row].Offset;
            double width = GetRangeSize(columns, placement.Column, placement.ColumnSpan, spacing, useFinal: true);
            double height = GetRangeSize(rows, placement.Row, placement.RowSpan, spacing, useFinal: true);
            placement.Child.Arrange(new Rect(x, y, width, height));
        }

        CollectionPool.Return(placements);
    }

    // What the grid lines were last arranged from; NaN until they have been.
    private double _drawnTrackSignature = double.NaN;

    private static double TrackSignature<TDefinition>(IReadOnlyList<TDefinition> definitions)
        where TDefinition : GridDefinitionBase
    {
        double signature = definitions.Count;
        for (int index = 0; index < definitions.Count; index++)
        {
            signature = signature * 31 + definitions[index].Offset;
        }

        return signature;
    }

    protected override void OnRender(IGraphicsContext context)
    {
        base.OnRender(context);

        if (!ShowGridLine)
        {
            return;
        }

        var rows = GetEffectiveRows();
        var columns = GetEffectiveColumns();
        if (rows.Count == 0 || columns.Count == 0)
        {
            return;
        }

        var contentBounds = Bounds.Deflate(Padding);
        if (contentBounds.Width <= 0 || contentBounds.Height <= 0)
        {
            return;
        }

        var lineColor = Theme.Palette.WindowText.WithAlpha(160);
        double spacing = Math.Max(0, Spacing);
        const double thickness = 1.0;

        for (int i = 1; i < columns.Count; i++)
        {
            double x = contentBounds.X + columns[i].Offset - spacing / 2.0;
            context.DrawLine(new Point(x, contentBounds.Y), new Point(x, contentBounds.Bottom), lineColor, thickness, false);
        }

        for (int i = 1; i < rows.Count; i++)
        {
            double y = contentBounds.Y + rows[i].Offset - spacing / 2.0;
            context.DrawLine(new Point(contentBounds.X, y), new Point(contentBounds.Right, y), lineColor, thickness, false);
        }
    }

    private IReadOnlyList<RowDefinition> GetEffectiveRows()
    {
        if (_rowDefinitions.Count > 0)
        {
            _implicitRow.Detach(this);
            return _rowDefinitions;
        }

        _implicitRow.Attach(this);
        return _implicitRows;
    }

    private IReadOnlyList<ColumnDefinition> GetEffectiveColumns()
    {
        if (_columnDefinitions.Count > 0)
        {
            _implicitColumn.Detach(this);
            return _columnDefinitions;
        }

        _implicitColumn.Attach(this);
        return _implicitColumns;
    }

    private List<Placement> BuildPlacements(int rowCount, int columnCount)
    {
        var placements = CollectionPool<List<Placement>>.Rent();

        int cellCount = rowCount * columnCount;
        if (_occupancyScratch.Length < cellCount)
        {
            _occupancyScratch = new bool[cellCount];
        }
        else
        {
            Array.Clear(_occupancyScratch, 0, cellCount);
        }
        var occupied = new OccupancyGrid(_occupancyScratch, rowCount, columnCount);

        // One read per visible child, split into explicit (row+column both set) and auto
        // groups so explicit children can be placed and marked occupied before auto-placement runs,
        // matching the original two-pass ordering without re-reading the attached properties.
        var explicitChildren = CollectionPool<List<ChildPlacementInfo>>.Rent();
        var autoChildren = CollectionPool<List<ChildPlacementInfo>>.Rent();

        foreach (var child in ChildrenList)
        {
            if (!IsVisibleChild(child))
            {
                continue;
            }

            var cell = ReadCell(child);
            var info = new ChildPlacementInfo(child, cell);

            if (cell.HasRow && cell.HasColumn)
            {
                explicitChildren.Add(info);
            }
            else
            {
                autoChildren.Add(info);
            }
        }

        foreach (var info in explicitChildren)
        {
            var cell = info.Cell;
            int rowSpan = Math.Max(1, cell.RowSpan);
            int columnSpan = Math.Max(1, cell.ColumnSpan);
            var placement = CreateClampedPlacement(info.Child, rowCount, columnCount, cell.Row, cell.Column, rowSpan, columnSpan);
            placements.Add(placement);
            MarkOccupied(occupied, placement);
        }

        foreach (var info in autoChildren)
        {
            var cell = info.Cell;
            bool hasRow = cell.HasRow;
            bool hasColumn = cell.HasColumn;
            int row = cell.Row;
            int column = cell.Column;
            int rowSpan = Math.Max(1, cell.RowSpan);
            int columnSpan = Math.Max(1, cell.ColumnSpan);

            var placement = CreateClampedPlacement(info.Child, rowCount, columnCount, row, column, rowSpan, columnSpan);

            if (AutoIndexing)
            {
                placement = AutoPlace(occupied, placement, rowCount, columnCount, hasRow, hasColumn);
            }

            placements.Add(placement);
            MarkOccupied(occupied, placement);
        }

        CollectionPool.Return(explicitChildren);
        CollectionPool.Return(autoChildren);

        return placements;
    }

    private static Placement AutoPlace(
        OccupancyGrid occupied,
        Placement placement,
        int rowCount,
        int columnCount,
        bool hasRow,
        bool hasColumn)
    {
        if (hasRow && !hasColumn)
        {
            if (TryFindInRow(occupied, placement.Row, placement.RowSpan, placement.ColumnSpan, out int column))
            {
                return placement with { Column = column };
            }
        }
        else if (!hasRow && hasColumn)
        {
            if (TryFindInColumn(occupied, placement.Column, placement.RowSpan, placement.ColumnSpan, out int row))
            {
                return placement with { Row = row };
            }
        }
        else if (!hasRow && !hasColumn)
        {
            if (TryFindFirstFit(occupied, placement.RowSpan, placement.ColumnSpan, out int row, out int column))
            {
                return placement with { Row = row, Column = column };
            }
        }

        return placement;
    }

    private static Placement CreateClampedPlacement(Element child, int rowCount, int columnCount, int row, int column, int rowSpan, int columnSpan)
    {
        row = Math.Clamp(row, 0, rowCount - 1);
        column = Math.Clamp(column, 0, columnCount - 1);

        rowSpan = Math.Clamp(Math.Max(1, rowSpan), 1, rowCount - row);
        columnSpan = Math.Clamp(Math.Max(1, columnSpan), 1, columnCount - column);

        return new Placement(child, row, column, rowSpan, columnSpan);
    }

    private void MeasureByGroups(
        IReadOnlyList<Placement> placements,
        IReadOnlyList<RowDefinition> rows,
        IReadOnlyList<ColumnDefinition> columns,
        Size paddedSize,
        double spacing)
    {
        bool finiteWidth = !double.IsPositiveInfinity(paddedSize.Width);
        bool finiteHeight = !double.IsPositiveInfinity(paddedSize.Height);

        MeasurePlacements(placements, rows, columns, spacing, mode: MeasureMode.Initial, targetGroup: CellGroup.Group1, null, null, finiteWidth, finiteHeight);
        RecomputeMeasureSizes(columns, rows, placements);

        bool hasCyclicGroups =
            HasGroup(placements, rows, columns, CellGroup.Group2, finiteWidth, finiteHeight) &&
            HasGroup(placements, rows, columns, CellGroup.Group3, finiteWidth, finiteHeight);

        int maxPasses = hasCyclicGroups ? 4 : 1;
        for (int pass = 0; pass < maxPasses; pass++)
        {
            var beforeColumns = CaptureMeasureSizesInto(columns, ref _beforeColumnSizeScratch);
            var beforeRows = CaptureMeasureSizesInto(rows, ref _beforeRowSizeScratch);

            var columnConstraints = CreateMeasureConstraints(columns, paddedSize.Width, spacing, ref _columnConstraintScratch);
            var rowConstraints = CreateMeasureConstraints(rows, paddedSize.Height, spacing, ref _rowConstraintScratch);

            MeasurePlacements(placements, rows, columns, spacing, mode: MeasureMode.Constrained, targetGroup: CellGroup.Group2, columnConstraints, rowConstraints, finiteWidth, finiteHeight);
            MeasurePlacements(placements, rows, columns, spacing, mode: MeasureMode.Constrained, targetGroup: CellGroup.Group3, columnConstraints, rowConstraints, finiteWidth, finiteHeight);
            RecomputeMeasureSizes(columns, rows, placements);

            if (!hasCyclicGroups || IsStable(beforeColumns, columns) && IsStable(beforeRows, rows))
            {
                break;
            }
        }

        var finalColumnConstraints = CreateMeasureConstraints(columns, paddedSize.Width, spacing, ref _columnConstraintScratch);
        var finalRowConstraints = CreateMeasureConstraints(rows, paddedSize.Height, spacing, ref _rowConstraintScratch);

        MeasurePlacements(placements, rows, columns, spacing, mode: MeasureMode.Constrained, targetGroup: CellGroup.Group2, finalColumnConstraints, finalRowConstraints, finiteWidth, finiteHeight);
        MeasurePlacements(placements, rows, columns, spacing, mode: MeasureMode.Constrained, targetGroup: CellGroup.Group3, finalColumnConstraints, finalRowConstraints, finiteWidth, finiteHeight);
        RecomputeMeasureSizes(columns, rows, placements);

        var group4ColumnConstraints = CreateMeasureConstraints(columns, paddedSize.Width, spacing, ref _columnConstraintScratch);
        var group4RowConstraints = CreateMeasureConstraints(rows, paddedSize.Height, spacing, ref _rowConstraintScratch);
        MeasurePlacements(placements, rows, columns, spacing, mode: MeasureMode.Constrained, targetGroup: CellGroup.Group4, group4ColumnConstraints, group4RowConstraints, finiteWidth, finiteHeight);

        RecomputeMeasureSizes(columns, rows, placements);
    }

    private void MeasurePlacements(
        IReadOnlyList<Placement> placements,
        IReadOnlyList<RowDefinition> rows,
        IReadOnlyList<ColumnDefinition> columns,
        double spacing,
        MeasureMode mode,
        CellGroup targetGroup,
        double[]? columnConstraints,
        double[]? rowConstraints,
        bool finiteWidth,
        bool finiteHeight)
    {
        for (int placementIndex = 0; placementIndex < placements.Count; placementIndex++)
        {
            var placement = placements[placementIndex];
            if (GetCellGroup(placement, rows, columns, finiteWidth, finiteHeight) != targetGroup)
            {
                continue;
            }

            var constraint = CreateChildConstraint(placement, rows, columns, spacing, mode, columnConstraints, rowConstraints, finiteWidth, finiteHeight);
            placement.Child.Measure(constraint);
        }
    }

    private void RecomputeMeasureSizes(
        IReadOnlyList<ColumnDefinition> columns,
        IReadOnlyList<RowDefinition> rows,
        IReadOnlyList<Placement> placements)
    {
        ComputeMeasureSizes(columns, placements, isColumn: true);
        ComputeMeasureSizes(rows, placements, isColumn: false);
    }

    private static bool HasGroup(
        IReadOnlyList<Placement> placements,
        IReadOnlyList<RowDefinition> rows,
        IReadOnlyList<ColumnDefinition> columns,
        CellGroup group,
        bool finiteWidth,
        bool finiteHeight)
    {
        for (int placementIndex = 0; placementIndex < placements.Count; placementIndex++)
        {
            var placement = placements[placementIndex];
            if (GetCellGroup(placement, rows, columns, finiteWidth, finiteHeight) == group)
            {
                return true;
            }
        }

        return false;
    }

    // Grows the scratch buffer only when it is too small, then fills the first definitions.Count
    // entries. The buffer may be larger than definitions.Count afterward; callers only ever index
    // up to definitions.Count, so the leftover capacity is harmless.
    private static double[] CaptureMeasureSizesInto<T>(IReadOnlyList<T> definitions, ref double[] scratch) where T : GridDefinitionBase
    {
        EnsureCapacity(ref scratch, definitions.Count);
        for (int i = 0; i < definitions.Count; i++)
        {
            scratch[i] = definitions[i].MeasureSize;
        }
        return scratch;
    }

    private static void EnsureCapacity(ref double[] scratch, int count)
    {
        if (scratch.Length < count)
        {
            scratch = new double[count];
        }
    }

    private static void EqualizeStarMeasureSizes<T>(IReadOnlyList<T> definitions) where T : GridDefinitionBase
    {
        double sharedUnit = 0;
        for (int defIndex = 0; defIndex < definitions.Count; defIndex++)
        {
            var def = definitions[defIndex];
            if (!def.UserSize.IsStar) continue;
            double weight = Math.Max(0.0001, def.UserSize.Value);
            double unit = def.MeasureSize / weight;
            if (unit > sharedUnit) sharedUnit = unit;
        }

        if (sharedUnit <= 0) return;

        for (int defIndex = 0; defIndex < definitions.Count; defIndex++)
        {
            var def = definitions[defIndex];
            if (!def.UserSize.IsStar) continue;
            double weight = Math.Max(0.0001, def.UserSize.Value);
            def.MeasureSize = ClampDefinitionSize(def, sharedUnit * weight);
        }
    }

    private static bool IsStable<T>(double[] before, IReadOnlyList<T> definitions) where T : GridDefinitionBase
    {
        // before is a reused scratch buffer that may be larger than definitions.Count; only the
        // first definitions.Count entries were filled for this call.
        if (before.Length < definitions.Count)
        {
            return false;
        }

        for (int i = 0; i < definitions.Count; i++)
        {
            if (Math.Abs(before[i] - definitions[i].MeasureSize) > 0.1)
            {
                return false;
            }
        }

        return true;
    }

    private static CellGroup GetCellGroup(
        Placement placement,
        IReadOnlyList<RowDefinition> rows,
        IReadOnlyList<ColumnDefinition> columns,
        bool finiteWidth,
        bool finiteHeight)
    {
        bool rowHasStar = SpanHas(rows, placement.Row, placement.RowSpan, finiteHeight, GridUnitType.Star);
        bool rowHasAuto = SpanHas(rows, placement.Row, placement.RowSpan, finiteHeight, GridUnitType.Auto);
        bool columnHasStar = SpanHas(columns, placement.Column, placement.ColumnSpan, finiteWidth, GridUnitType.Star);
        bool columnHasAuto = SpanHas(columns, placement.Column, placement.ColumnSpan, finiteWidth, GridUnitType.Auto);

        if (!rowHasStar && !columnHasStar)
        {
            return CellGroup.Group1;
        }

        if (rowHasStar && columnHasAuto)
        {
            return CellGroup.Group2;
        }

        if (rowHasAuto && columnHasStar)
        {
            return CellGroup.Group3;
        }

        return CellGroup.Group4;
    }

    private static bool SpanHas<T>(IReadOnlyList<T> definitions, int start, int span, bool finiteConstraint, GridUnitType unitType)
        where T : GridDefinitionBase
    {
        for (int i = start; i < start + span; i++)
        {
            if (GetMeasureUnitType(definitions[i], finiteConstraint) == unitType)
            {
                return true;
            }
        }

        return false;
    }

    private static GridUnitType GetMeasureUnitType(GridDefinitionBase definition, bool finiteConstraint)
    {
        if (definition.UserSize.IsAbsolute)
        {
            return GridUnitType.Pixel;
        }

        if (definition.UserSize.IsStar && finiteConstraint)
        {
            return GridUnitType.Star;
        }

        return GridUnitType.Auto;
    }

    private Size CreateChildConstraint(
        Placement placement,
        IReadOnlyList<RowDefinition> rows,
        IReadOnlyList<ColumnDefinition> columns,
        double spacing,
        MeasureMode mode,
        double[]? columnConstraints,
        double[]? rowConstraints,
        bool finiteWidth,
        bool finiteHeight)
    {
        double width = CreateAxisConstraint(placement.Column, placement.ColumnSpan, columns, spacing, mode, columnConstraints, finiteWidth);
        double height = CreateAxisConstraint(placement.Row, placement.RowSpan, rows, spacing, mode, rowConstraints, finiteHeight);
        return new Size(width, height);
    }

    private double CreateAxisConstraint<T>(
        int start,
        int span,
        IReadOnlyList<T> definitions,
        double spacing,
        MeasureMode mode,
        double[]? constraints,
        bool finiteConstraint)
        where T : GridDefinitionBase
    {
        // Use effective unit type (Star becomes Auto when constraint is infinite).
        bool hasAuto = false;
        bool hasStar = false;
        for (int i = start; i < start + span; i++)
        {
            var unitType = GetMeasureUnitType(definitions[i], finiteConstraint);
            if (unitType == GridUnitType.Auto)
            {
                hasAuto = true;
            }
            else if (unitType == GridUnitType.Star)
            {
                hasStar = true;
            }
        }

        if (hasAuto && !hasStar)
        {
            return double.PositiveInfinity;
        }

        // WPF GetMeasureSizeForRange: Auto → MinSize, others → MeasureSize.
        if (mode == MeasureMode.Constrained && constraints != null)
        {
            if (hasAuto)
            {
                double total = 0;
                for (int i = start; i < start + span; i++)
                {
                    total += definitions[i].UserSize.IsAuto
                        ? ClampDefinitionSize(definitions[i], definitions[i].UserMinSize)
                        : constraints[i];
                }
                if (span > 1)
                {
                    total += (span - 1) * spacing;
                }

                return total;
            }

            return GetRangeSize(constraints, start, span, spacing);
        }

        bool allPixel = true;
        for (int i = start; i < start + span; i++)
        {
            if (!definitions[i].UserSize.IsAbsolute)
            {
                allPixel = false;
                break;
            }
        }

        if (allPixel)
        {
            double total = 0;
            for (int i = start; i < start + span; i++)
            {
                total += definitions[i].UserSize.Value;
            }

            if (span > 1)
            {
                total += (span - 1) * spacing;
            }

            return total;
        }

        return double.PositiveInfinity;
    }

    private void ComputeMeasureSizes<T>(IReadOnlyList<T> definitions, IReadOnlyList<Placement> placements, bool isColumn)
        where T : GridDefinitionBase
    {
        InitializeMeasureSizes(definitions);
        _spanRequestScratch.Clear();

        for (int placementIndex = 0; placementIndex < placements.Count; placementIndex++)
        {
            var placement = placements[placementIndex];
            int start = isColumn ? placement.Column : placement.Row;
            int span = isColumn ? placement.ColumnSpan : placement.RowSpan;
            double desired = GetDesiredSize(placement.Child, isColumn);
            if (span > 1)
            {
                desired = Math.Max(0, desired - (span - 1) * Math.Max(0, Spacing));
            }

            if (span == 1)
            {
                var definition = definitions[start];
                if (!definition.UserSize.IsAbsolute)
                {
                    definition.MeasureSize = Math.Max(definition.MeasureSize, desired);
                }
                continue;
            }

            RegisterSpanRequest(_spanRequestScratch, start, span, desired);
        }

        // Sort span requests by span width (shortest first) without LINQ's OrderBy allocation.
        _spanRequestOrderScratch.Clear();
        foreach (var spanRequest in _spanRequestScratch)
        {
            _spanRequestOrderScratch.Add(spanRequest);
        }
        _spanRequestOrderScratch.Sort(_spanRequestComparison);

        foreach (var spanRequest in _spanRequestOrderScratch)
        {
            EnsureMinSizeInDefinitionRange(definitions, spanRequest.Key.Start, spanRequest.Key.Span, spanRequest.Value);
        }

        for (int definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
        {
            var definition = definitions[definitionIndex];
            definition.MeasureSize = ClampDefinitionSize(definition, definition.MeasureSize);
        }
    }

    private static void InitializeMeasureSizes<T>(IReadOnlyList<T> definitions) where T : GridDefinitionBase
    {
        for (int definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
        {
            var definition = definitions[definitionIndex];
            if (definition.UserSize.IsAbsolute)
            {
                definition.MeasureSize = ClampDefinitionSize(definition, definition.UserSize.Value);
            }
            else
            {
                definition.MeasureSize = ClampDefinitionSize(definition, definition.UserMinSize);
            }
        }
    }

    private static void RegisterSpanRequest(Dictionary<SpanKey, double> spanRequests, int start, int span, double desired)
    {
        var key = new SpanKey(start, span);
        if (spanRequests.TryGetValue(key, out double existing))
        {
            spanRequests[key] = Math.Max(existing, desired);
        }
        else
        {
            spanRequests.Add(key, desired);
        }
    }

    private static void EnsureMinSizeInDefinitionRange<T>(IReadOnlyList<T> definitions, int start, int span, double desired)
        where T : GridDefinitionBase
    {
        double current = 0;
        for (int i = start; i < start + span; i++)
        {
            current += definitions[i].MeasureSize;
        }

        double extra = Math.Max(0, desired - current);
        if (extra <= 0)
        {
            return;
        }

        var preferredDefinitions = CollectionPool<List<T>>.Rent();
        var autoDefinitions = CollectionPool<List<T>>.Rent();
        var starDefinitions = CollectionPool<List<T>>.Rent();
        var otherDefinitions = CollectionPool<List<T>>.Rent();
        for (int i = start; i < start + span; i++)
        {
            var definition = definitions[i];
            if (definition.UserSize.IsAuto)
            {
                autoDefinitions.Add(definition);
                preferredDefinitions.Add(definition);
            }
            else if (definition.UserSize.IsStar)
            {
                starDefinitions.Add(definition);
            }
            else
            {
                otherDefinitions.Add(definition);
            }
        }

        if (preferredDefinitions.Count > 0)
        {
            DistributeExtra(preferredDefinitions, extra, useStarWeights: false);
        }
        else if (starDefinitions.Count > 0)
        {
            DistributeExtra(starDefinitions, extra, useStarWeights: true);
        }
        else if (otherDefinitions.Count > 0)
        {
            DistributeExtra(otherDefinitions, extra, useStarWeights: false);
        }

        CollectionPool.Return(preferredDefinitions);
        CollectionPool.Return(autoDefinitions);
        CollectionPool.Return(starDefinitions);
        CollectionPool.Return(otherDefinitions);
    }

    private static void DistributeExtra<T>(IReadOnlyList<T> definitions, double extra, bool useStarWeights)
        where T : GridDefinitionBase
    {
        var remaining = extra;
        var pending = CollectionPool<List<T>>.Rent();
        pending.AddRange(definitions);

        while (remaining > 0.01 && pending.Count > 0)
        {
            double totalWeight = 0;
            for (int j = 0; j < pending.Count; j++)
            {
                totalWeight += GetDefinitionWeight(pending[j], useStarWeights);
            }

            if (totalWeight <= 0)
            {
                break;
            }

            double applied = 0;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var definition = pending[i];
                double before = definition.MeasureSize;
                double share = remaining * GetDefinitionWeight(definition, useStarWeights) / totalWeight;
                definition.MeasureSize = ClampDefinitionSize(definition, before + share);
                applied += definition.MeasureSize - before;

                if (definition.MeasureSize >= definition.UserMaxSize - 0.01)
                {
                    pending.RemoveAt(i);
                }
            }

            if (applied <= 0.01)
            {
                break;
            }

            remaining -= applied;
        }

        CollectionPool.Return(pending);
    }

    private static double[] CreateMeasureConstraints<T>(IReadOnlyList<T> definitions, double available, double spacing, ref double[] scratch)
        where T : GridDefinitionBase
    {
        // Measure keeps the unrounded tracks: arranged edges depend on where the grid lands, which measure cannot know.
        if (double.IsPositiveInfinity(available))
        {
            return CaptureMeasureSizesInto(definitions, ref scratch);
        }

        return CreateDistributedSizes(definitions, available, spacing, useMeasuredForStarWhenInfinite: false, starFloorIsMeasured: false, ref scratch);
    }

    private static double[] CreateFinalSizes<T>(IReadOnlyList<T> definitions, double available, double spacing, double pixelScale, ref double[] scratch)
        where T : GridDefinitionBase
    {
        var sizes = double.IsPositiveInfinity(available)
            ? CaptureMeasureSizesInto(definitions, ref scratch)
            : CreateDistributedSizes(definitions, available, spacing, useMeasuredForStarWhenInfinite: false, starFloorIsMeasured: true, ref scratch);
        SnapToPixels(sizes, definitions.Count, pixelScale);
        return sizes;
    }

    /// <summary>The device pixel scale tracks are sized on, or 0 when the window does not round layout.</summary>
    private double PixelScale()
        => FindVisualRoot() is ILayoutRoundingHost host && host.UseLayoutRounding ? host.DpiScale : 0;

    /// <summary>Moves each track edge to a whole device pixel, keeping the total.</summary>
    private static void SnapToPixels(double[] sizes, int count, double pixelScale)
    {
        // Arrange rounds every child's edges to device pixels; snapping the tracks first keeps the total and the cells seamless.
        if (pixelScale <= 0)
        {
            return;
        }

        for (int index = 0; index < count; index++)
        {
            if (!double.IsFinite(sizes[index]))
            {
                return;
            }
        }

        double cumulative = 0;
        double previousEdge = 0;
        for (int index = 0; index < count; index++)
        {
            cumulative += sizes[index];
            double edge = LayoutRounding.RoundToPixel(cumulative, pixelScale);
            sizes[index] = Math.Max(0, edge - previousEdge);
            previousEdge = edge;
        }
    }

    private static double[] CreateDistributedSizes<T>(
        IReadOnlyList<T> definitions,
        double available,
        double spacing,
        bool useMeasuredForStarWhenInfinite,
        bool starFloorIsMeasured,
        ref double[] scratch)
        where T : GridDefinitionBase
    {
        EnsureCapacity(ref scratch, definitions.Count);
        var sizes = scratch;
        double gaps = definitions.Count > 1 ? (definitions.Count - 1) * spacing : 0;
        double usable = Math.Max(0, available - gaps);
        double occupied = 0;
        // Star definitions are tracked by index (not by reference), so the distribution loop below
        // writes straight into sizes[index] instead of doing an O(n) reference search per item.
        var starIndices = CollectionPool<List<int>>.Rent();

        for (int i = 0; i < definitions.Count; i++)
        {
            var definition = definitions[i];
            if (definition.UserSize.IsStar)
            {
                starIndices.Add(i);
                sizes[i] = ClampDefinitionSize(definition, StarFloor(definition, starFloorIsMeasured));
            }
            else
            {
                sizes[i] = definition.MeasureSize;
                occupied += sizes[i];
            }
        }

        if (starIndices.Count == 0)
        {
            CollectionPool.Return(starIndices);
            return sizes;
        }

        if (double.IsPositiveInfinity(available) && useMeasuredForStarWhenInfinite)
        {
            for (int i = 0; i < definitions.Count; i++)
            {
                if (definitions[i].UserSize.IsStar)
                {
                    sizes[i] = definitions[i].MeasureSize;
                }
            }
            CollectionPool.Return(starIndices);
            return sizes;
        }

        double remaining = Math.Max(0, usable - occupied);
        var unresolved = CollectionPool<List<int>>.Rent();
        unresolved.AddRange(starIndices);
        double remainingWeight = 0;
        for (int i = 0; i < unresolved.Count; i++)
        {
            remainingWeight += Math.Max(0, definitions[unresolved[i]].UserSize.Value);
        }

        while (unresolved.Count > 0 && remainingWeight > 0)
        {
            bool constrained = false;
            for (int i = unresolved.Count - 1; i >= 0; i--)
            {
                int index = unresolved[i];
                var definition = definitions[index];
                double floor = StarFloor(definition, starFloorIsMeasured);
                double proposed = Math.Max(floor, remaining * definition.UserSize.Value / remainingWeight);
                double clamped = ClampDefinitionSize(definition, proposed);

                if (clamped <= floor + 0.01 || clamped >= definition.UserMaxSize - 0.01)
                {
                    sizes[index] = clamped;
                    remaining -= clamped;
                    remainingWeight -= Math.Max(0, definition.UserSize.Value);
                    unresolved.RemoveAt(i);
                    constrained = true;
                }
            }

            if (!constrained)
            {
                break;
            }
        }

        if (remainingWeight > 0)
        {
            foreach (var index in unresolved)
            {
                var definition = definitions[index];
                double proposed = Math.Max(
                    StarFloor(definition, starFloorIsMeasured),
                    remaining * definition.UserSize.Value / remainingWeight);
                sizes[index] = ClampDefinitionSize(definition, proposed);
            }
        }

        CollectionPool.Return(unresolved);
        CollectionPool.Return(starIndices);

        return sizes;
    }

    /// <summary>Smallest size a star definition may take. In arrange this includes the size measure
    /// gave it, so proportional distribution never places a child in a cell narrower than the content
    /// the grid reported as its desired size.</summary>
    private static double StarFloor(GridDefinitionBase definition, bool includeMeasured)
        => includeMeasured ? Math.Max(definition.UserMinSize, definition.MeasureSize) : definition.UserMinSize;

    private static void ApplyFinalSizes<T>(IReadOnlyList<T> definitions, double[] sizes) where T : GridDefinitionBase
    {
        for (int i = 0; i < definitions.Count; i++)
        {
            definitions[i].FinalSize = sizes[i];
        }
    }

    private static void CommitActualSizes(
        IReadOnlyList<ColumnDefinition> columns,
        IReadOnlyList<RowDefinition> rows,
        bool useFinal)
    {
        for (int columnIndex = 0; columnIndex < columns.Count; columnIndex++)
        {
            var column = columns[columnIndex];
            column.ActualWidth = useFinal ? column.FinalSize : column.MeasureSize;
        }

        for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            row.ActualHeight = useFinal ? row.FinalSize : row.MeasureSize;
        }
    }

    private static void CalculateOffsets<T>(IReadOnlyList<T> definitions, double spacing) where T : GridDefinitionBase
    {
        double offset = 0;
        for (int definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
        {
            var definition = definitions[definitionIndex];
            definition.Offset = offset;
            offset += definition.FinalSize + spacing;
        }
    }

    private static double GetRangeSize<T>(IReadOnlyList<T> definitions, int start, int span, double spacing, bool useFinal)
        where T : GridDefinitionBase
    {
        double total = 0;
        for (int i = start; i < start + span; i++)
        {
            total += useFinal ? definitions[i].FinalSize : definitions[i].MeasureSize;
        }

        if (span > 1)
        {
            total += (span - 1) * spacing;
        }

        return total;
    }

    private static double GetRangeSize(double[] sizes, int start, int span, double spacing)
    {
        double total = 0;
        for (int i = start; i < start + span; i++)
        {
            total += sizes[i];
        }

        if (span > 1)
        {
            total += (span - 1) * spacing;
        }

        return total;
    }

    private static double SumMeasureSizes<T>(IReadOnlyList<T> definitions, double spacing) where T : GridDefinitionBase
    {
        double total = 0;
        for (int i = 0; i < definitions.Count; i++)
        {
            total += definitions[i].MeasureSize;
        }
        if (definitions.Count > 1)
        {
            total += (definitions.Count - 1) * spacing;
        }
        return total;
    }

    private static bool IsVisibleChild(Element child)
        => child is not UIElement ui || ui.IsVisible;

    private static double GetDesiredSize(Element child, bool isColumn)
        => isColumn ? child.DesiredSize.Width : child.DesiredSize.Height;

    private static double ClampDefinitionSize(GridDefinitionBase definition, double size)
        => Math.Clamp(size, definition.UserMinSize, definition.UserMaxSize);

    private static double GetDefinitionWeight(GridDefinitionBase definition, bool useStarWeights)
    {
        if (useStarWeights && definition.UserSize.IsStar)
        {
            return Math.Max(0.0001, definition.UserSize.Value);
        }

        return 1;
    }

    private static void MarkOccupied(OccupancyGrid occupied, Placement placement)
    {
        for (int row = placement.Row; row < placement.Row + placement.RowSpan; row++)
        {
            for (int column = placement.Column; column < placement.Column + placement.ColumnSpan; column++)
            {
                occupied[row, column] = true;
            }
        }
    }

    private static bool TryFindFirstFit(OccupancyGrid occupied, int rowSpan, int columnSpan, out int row, out int column)
    {
        row = 0;
        column = 0;

        for (int r = 0; r < occupied.RowCount; r++)
        {
            for (int c = 0; c < occupied.ColumnCount; c++)
            {
                if (CanPlace(occupied, r, c, rowSpan, columnSpan))
                {
                    row = r;
                    column = c;
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryFindInRow(OccupancyGrid occupied, int row, int rowSpan, int columnSpan, out int column)
    {
        column = 0;
        for (int c = 0; c < occupied.ColumnCount; c++)
        {
            if (CanPlace(occupied, row, c, rowSpan, columnSpan))
            {
                column = c;
                return true;
            }
        }

        return false;
    }

    private static bool TryFindInColumn(OccupancyGrid occupied, int column, int rowSpan, int columnSpan, out int row)
    {
        row = 0;
        for (int r = 0; r < occupied.RowCount; r++)
        {
            if (CanPlace(occupied, r, column, rowSpan, columnSpan))
            {
                row = r;
                return true;
            }
        }

        return false;
    }

    private static bool CanPlace(OccupancyGrid occupied, int row, int column, int rowSpan, int columnSpan)
    {
        if (row < 0 || column < 0)
        {
            return false;
        }

        if (row + rowSpan > occupied.RowCount || column + columnSpan > occupied.ColumnCount)
        {
            return false;
        }

        for (int r = row; r < row + rowSpan; r++)
        {
            for (int c = column; c < column + columnSpan; c++)
            {
                if (occupied[r, c])
                {
                    return false;
                }
            }
        }

        return true;
    }

    private sealed class DefinitionCollection<T> : Collection<T> where T : GridDefinitionBase
    {
        private readonly Grid _owner;

        public DefinitionCollection(Grid owner)
        {
            _owner = owner;
        }

        protected override void InsertItem(int index, T item)
        {
            ArgumentNullException.ThrowIfNull(item);
            base.InsertItem(index, item);
            item.Attach(_owner);
            _owner.InvalidateMeasure();
        }

        protected override void RemoveItem(int index)
        {
            this[index].Detach(_owner);
            base.RemoveItem(index);
            _owner.InvalidateMeasure();
        }

        protected override void SetItem(int index, T item)
        {
            ArgumentNullException.ThrowIfNull(item);
            this[index].Detach(_owner);
            base.SetItem(index, item);
            item.Attach(_owner);
            _owner.InvalidateMeasure();
        }

        protected override void ClearItems()
        {
            foreach (var item in this)
            {
                item.Detach(_owner);
            }

            base.ClearItems();
            _owner.InvalidateMeasure();
        }
    }

    private readonly record struct Placement(
        Element Child,
        int Row,
        int Column,
        int RowSpan,
        int ColumnSpan);

    // Child plus its attached-property lookup result, captured once per child so BuildPlacements
    // never probes the ConditionalWeakTable more than once for the same child.
    private readonly record struct ChildPlacementInfo(Element Child, GridCell Cell);

    // Wraps the reused 1D occupancy scratch buffer with row/column indexing, so the placement
    // helpers below read the same as when they took a bool[,].
    private readonly struct OccupancyGrid
    {
        private readonly bool[] _cells;

        public OccupancyGrid(bool[] cells, int rowCount, int columnCount)
        {
            _cells = cells;
            RowCount = rowCount;
            ColumnCount = columnCount;
        }

        public int RowCount { get; }

        public int ColumnCount { get; }

        public bool this[int row, int column]
        {
            get => _cells[row * ColumnCount + column];
            set => _cells[row * ColumnCount + column] = value;
        }
    }

    private enum CellGroup
    {
        Group1,
        Group2,
        Group3,
        Group4,
    }

    private enum MeasureMode
    {
        Initial,
        Constrained,
    }

    private readonly record struct SpanKey(int Start, int Span);
}
