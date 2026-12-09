using System.Collections;
using System.Collections.ObjectModel;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A column of a <see cref="GridView"/>: header, width constraints, sort comparer and cell template.
/// </summary>
public class GridViewColumn : MewObject
{
    public static readonly MewProperty<string> HeaderProperty =
        MewProperty<string>.Register<GridViewColumn>(nameof(Header), string.Empty,
            changed: static (self, _, _) => self.Owner?.OnColumnHeaderChanged());

    public static readonly MewProperty<TextAlignment> HeaderTextAlignmentProperty =
        MewProperty<TextAlignment>.Register<GridViewColumn>(nameof(HeaderTextAlignment), TextAlignment.Left,
            changed: static (self, _, _) => self.Owner?.OnColumnHeaderChanged());

    public static readonly MewProperty<GridLength> WidthProperty =
        MewProperty<GridLength>.Register<GridViewColumn>(nameof(Width), GridLength.Pixels(0),
            changed: static (self, _, _) => self.OnWidthChanged(),
            validate: static (_, value) => ValidateWidth(value));

    public static readonly MewProperty<double> MinWidthProperty =
        MewProperty<double>.Register<GridViewColumn>(nameof(MinWidth), 0.0,
            changed: static (self, _, _) => self.Owner?.OnColumnSizeChanged(self),
            validate: static (_, value) => ValidateMinWidth(value));

    public static readonly MewProperty<double> MaxWidthProperty =
        MewProperty<double>.Register<GridViewColumn>(nameof(MaxWidth), double.PositiveInfinity,
            changed: static (self, _, _) => self.Owner?.OnColumnSizeChanged(self),
            validate: static (_, value) => ValidateMaxWidth(value));

    public static readonly MewProperty<bool> IsResizableProperty =
        MewProperty<bool>.Register<GridViewColumn>(nameof(IsResizable), true);

    /// <summary>The comparer the rows are sorted with; null makes the column non-sortable.</summary>
    public static readonly MewProperty<IComparer?> SortComparerProperty =
        MewProperty<IComparer?>.Register<GridViewColumn>(nameof(SortComparer), null,
            changed: static (self, _, _) => self.OnSortComparerChanged());

    /// <summary>The template that builds a row's cell; null shows the item's text.</summary>
    public static readonly MewProperty<IDataTemplate?> CellTemplateProperty =
        MewProperty<IDataTemplate?>.Register<GridViewColumn>(nameof(CellTemplate), null,
            changed: static (self, _, _) => self.Owner?.OnColumnTemplateChanged());

    /// <summary>The template that builds the header's content from <see cref="Header"/>; null shows the header text.</summary>
    public static readonly MewProperty<IDataTemplate?> HeaderTemplateProperty =
        MewProperty<IDataTemplate?>.Register<GridViewColumn>(nameof(HeaderTemplate), null,
            changed: static (self, _, _) => self.Owner?.OnColumnHeaderChanged());

    private static readonly IDataTemplate _defaultCellTemplate = new DelegateTemplate<object?>(
        build: static _ => new TextBlock { VerticalAlignment = VerticalAlignment.Center },
        bind: static (view, item, _, _) => ((TextBlock)view).Text = item?.ToString() ?? string.Empty);

    /// <summary>Gets or sets the header text.</summary>
    public string Header
    {
        get => GetValue(HeaderProperty) ?? string.Empty;
        set => SetValue(HeaderProperty, value ?? string.Empty);
    }

    /// <summary>Gets or sets the horizontal alignment of the header text.</summary>
    public TextAlignment HeaderTextAlignment
    {
        get => GetValue(HeaderTextAlignmentProperty);
        set => SetValue(HeaderTextAlignmentProperty, value);
    }

    /// <summary>
    /// Gets or sets the column width. Numeric values are treated as fixed pixel widths. A resize by the user writes it.
    /// </summary>
    public GridLength Width
    {
        get => GetValue(WidthProperty);
        set => SetValue(WidthProperty, value);
    }

    /// <summary>
    /// Gets or sets the minimum column width enforced during resize; 0 (the default) means no
    /// minimum.
    /// </summary>
    public double MinWidth
    {
        get => GetValue(MinWidthProperty);
        set => SetValue(MinWidthProperty, value);
    }

    /// <summary>
    /// Gets or sets the maximum column width enforced by layout and resize; the default is positive
    /// infinity.
    /// </summary>
    public double MaxWidth
    {
        get => GetValue(MaxWidthProperty);
        set => SetValue(MaxWidthProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the column can be resized by dragging the header separator; the default
    /// is true.
    /// </summary>
    public bool IsResizable
    {
        get => GetValue(IsResizableProperty);
        set => SetValue(IsResizableProperty, value);
    }

    /// <summary>
    /// Gets or sets the item comparer used when this column is sorted; null makes the column
    /// non-sortable.
    /// </summary>
    public IComparer? SortComparer
    {
        get => GetValue(SortComparerProperty);
        set => SetValue(SortComparerProperty, value);
    }

    /// <summary>Gets or sets the template that builds a row's cell for this column; null shows the item's text.</summary>
    public IDataTemplate? CellTemplate
    {
        get => GetValue(CellTemplateProperty);
        set => SetValue(CellTemplateProperty, value);
    }

    /// <summary>Gets or sets the template that builds the header's content from <see cref="Header"/>; null shows the header text.</summary>
    public IDataTemplate? HeaderTemplate
    {
        get => GetValue(HeaderTemplateProperty);
        set => SetValue(HeaderTemplateProperty, value);
    }

    /// <summary>The grid this column is in; null while it is in none.</summary>
    internal GridView? Owner { get; set; }

    internal IDataTemplate EffectiveCellTemplate => CellTemplate ?? _defaultCellTemplate;

    internal Comparison<object?>? SortComparison { get; private set; }

    internal bool IsSortable => SortComparison != null;

    internal double AutoDesiredWidth { get; set; }

    internal double ActualWidth { get; set; }

    /// <summary>Takes a width the user gave the column, which a two-way binding passes on.</summary>
    internal void CommitWidth(GridLength width) => CommitTargetValue(WidthProperty, width);

    internal void ValidateForGrid()
    {
        if (MaxWidth < MinWidth)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxWidth), "MaxWidth must be greater than or equal to MinWidth.");
        }
    }

    private void OnWidthChanged()
    {
        if (Width.IsAuto)
        {
            // Widths observed before say nothing about the content on screen now.
            AutoDesiredWidth = 0;
        }

        Owner?.OnColumnSizeChanged(this);
    }

    private void OnSortComparerChanged()
    {
        var comparer = SortComparer;
        SortComparison = comparer == null ? null : comparer.Compare;
        Owner?.OnColumnSortComparerChanged(this);
    }

    private static void ValidateWidth(GridLength width)
    {
        switch (width.GridUnitType)
        {
            case GridUnitType.Auto:
                break;
            case GridUnitType.Pixel:
                if (!double.IsFinite(width.Value) || width.Value < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(Width), "Pixel width must be finite and non-negative.");
                }

                break;
            case GridUnitType.Star:
                if (!double.IsFinite(width.Value) || width.Value <= 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(Width), "Star weight must be finite and greater than zero.");
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(Width), "Unknown GridUnitType.");
        }
    }

    private static void ValidateMinWidth(double minWidth)
    {
        if (!double.IsFinite(minWidth) || minWidth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MinWidth), "MinWidth must be finite and non-negative.");
        }
    }

    private static void ValidateMaxWidth(double maxWidth)
    {
        if (double.IsNaN(maxWidth) || maxWidth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxWidth), "MaxWidth must be non-negative or positive infinity.");
        }
    }
}

/// <summary>
/// A column of a <see cref="GridView"/> whose cell template and sort comparer are typed for items of
/// <typeparamref name="TItem"/>.
/// </summary>
public sealed class GridViewColumn<TItem> : GridViewColumn
{
    /// <summary>
    /// Gets or sets the item comparer used when this column is sorted; null makes the column
    /// non-sortable.
    /// </summary>
    public new IComparer<TItem>? SortComparer
    {
        get => (base.SortComparer as ItemComparer)?.Inner;
        set => base.SortComparer = value == null ? null : new ItemComparer(value);
    }

    /// <summary>Gets or sets the template that builds a row's cell for this column; null shows the item's text.</summary>
    public new IDataTemplate<TItem>? CellTemplate
    {
        get => base.CellTemplate as IDataTemplate<TItem>;
        set => base.CellTemplate = value;
    }

    private sealed class ItemComparer(IComparer<TItem> inner) : IComparer
    {
        public IComparer<TItem> Inner => inner;

        public int Compare(object? left, object? right) => inner.Compare((TItem)left!, (TItem)right!);
    }
}

/// <summary>The columns of one grid, which is told after each change.</summary>
internal sealed class GridViewColumnCollection : Collection<GridViewColumn>
{
    private readonly GridView _owner;
    private bool _adding;

    public GridViewColumnCollection(GridView owner)
    {
        _owner = owner;
    }

    /// <summary>Adds columns with a single notification.</summary>
    public void AddRange(IReadOnlyList<GridViewColumn> columns)
    {
        _adding = true;
        try
        {
            foreach (var column in columns)
            {
                Add(column);
            }
        }
        finally
        {
            _adding = false;
            _owner.OnColumnsChanged();
        }
    }

    protected override void InsertItem(int index, GridViewColumn item)
    {
        Attach(item);
        base.InsertItem(index, item);
        Notify();
    }

    protected override void SetItem(int index, GridViewColumn item)
    {
        var previous = this[index];
        if (!ReferenceEquals(previous, item))
        {
            Attach(item);
            previous.Owner = null;
            base.SetItem(index, item);
            Notify();
        }
    }

    protected override void RemoveItem(int index)
    {
        this[index].Owner = null;
        base.RemoveItem(index);
        Notify();
    }

    protected override void ClearItems()
    {
        foreach (var column in this)
        {
            column.Owner = null;
        }

        base.ClearItems();
        Notify();
    }

    private void Attach(GridViewColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        if (column.Owner != null)
        {
            throw new InvalidOperationException("The column is already in a GridView.");
        }

        column.ValidateForGrid();
        column.Owner = _owner;
        column.AutoDesiredWidth = 0;
        column.ActualWidth = 0;
    }

    private void Notify()
    {
        if (!_adding)
        {
            _owner.OnColumnsChanged();
        }
    }
}
