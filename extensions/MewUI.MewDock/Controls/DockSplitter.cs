using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;

namespace Aprillz.MewUI.MewDock.Controls;

/// <summary>
/// The draggable bar between two neighbors of the dock layout, and at the inner edge of a docked or revealed
/// panel. It reports <see cref="VisualStateFlags.Pressed"/> while it is dragged.
/// </summary>
public sealed class DockSplitter : Control
{
    static DockSplitter() { }

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DockSplitter>(DockStyles.CreateSplitterStyle);

    private static readonly MewPropertyKey<Orientation> OrientationPropertyKey =
        MewProperty<Orientation>.RegisterReadOnly<DockSplitter>(nameof(Orientation), Orientation.Vertical, MewPropertyOptions.AffectsRender);

    /// <summary>Identifies <see cref="Orientation"/>, for a style condition.</summary>
    public static readonly MewProperty<Orientation> OrientationProperty = OrientationPropertyKey.Property;

    internal event Action<MouseEventArgs>? SplitterDragStarted;
    internal event Action<MouseEventArgs>? SplitterDragging;
    internal event Action? SplitterDragCompleted;

    private bool _isDragging;
    private readonly bool _isColumnAxis;

    internal DockSplitter()
    {
        Cursor = CursorType.SizeWE;
    }

    /// <summary>Gets the direction the bar runs in: vertical between side-by-side neighbors, horizontal between stacked ones.</summary>
    public Orientation Orientation => GetValue(OrientationProperty);

    /// <summary>Whether the children the bar sits between are stacked top to bottom, so it drags vertically.</summary>
    internal bool IsColumnAxis
    {
        get => _isColumnAxis;
        init
        {
            _isColumnAxis = value;
            Cursor = value ? CursorType.SizeNS : CursorType.SizeWE;
            SetValue(OrientationPropertyKey, value ? Orientation.Horizontal : Orientation.Vertical);
        }
    }

    internal double BarThickness { get; init; }

    // Report Pressed while dragging so the style's Pressed trigger highlights the bar.
    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        if (_isDragging)
        {
            state = new VisualState { Flags = state.Flags | VisualStateFlags.Pressed };
        }
        return state;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButton.Left && FindVisualRoot() is Window window)
        {
            _isDragging = true;
            InvalidateVisualState();
            window.CaptureMouse(this);
            SplitterDragStarted?.Invoke(e);
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_isDragging)
        {
            SplitterDragging?.Invoke(e);
            e.Handled = true;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButton.Left && _isDragging)
        {
            EndDrag();
            (FindVisualRoot() as Window)?.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    protected override void OnMewPropertyChanged(MewProperty property)
    {
        base.OnMewPropertyChanged(property);
        // The platform can take the capture away mid-drag; the drag ends there too, so later moves do not resize.
        if (property == IsMouseCapturedProperty && !IsMouseCaptured && _isDragging)
        {
            EndDrag();
        }
    }

    private void EndDrag()
    {
        _isDragging = false;
        InvalidateVisualState();
        SplitterDragCompleted?.Invoke();
    }

    protected override void OnRender(IGraphicsContext context)
    {
        if (IsTemplateApplied)
        {
            return;
        }

        var bounds = Bounds;
        var background = GetValue(BackgroundProperty);
        var lineColor = GetValue(BorderBrushProperty);

        if (background.A > 0)
        {
            double radius = Math.Min(Theme.Metrics.ControlCornerRadius, BarThickness / 2.0);
            if (radius > 0)
            {
                context.FillRoundedRectangle(bounds, radius, radius, background);
            }
            else
            {
                context.FillRectangle(bounds, background);
            }
        }

        double length = Theme.Metrics.BaseControlHeight;
        double centerX = bounds.X + bounds.Width / 2;
        double centerY = bounds.Y + bounds.Height / 2;

        if (IsColumnAxis)
        {
            length = Math.Min(length, bounds.Width - 8);
            context.DrawLine(new Point(centerX - length / 2, centerY), new Point(centerX + length / 2, centerY),
                lineColor, Theme.Metrics.ControlBorderThickness);
        }
        else
        {
            length = Math.Min(length, bounds.Height - 8);
            context.DrawLine(new Point(centerX, centerY - length / 2), new Point(centerX, centerY + length / 2),
                lineColor, Theme.Metrics.ControlBorderThickness);
        }
    }
}
