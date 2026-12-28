namespace Aprillz.MewUI.Text;

public sealed class TextViewLayout : ITextViewLayout
{
    private const int VIRTUAL_WRAP_LINE_THRESHOLD = 64 * 1024;
    // NoWrap slices cut around the caret and viewport, so the threshold sits low enough that a
    // keystroke in a long single-line editor re-measures a slice, never the whole line.
    private const int VIRTUAL_NOWRAP_LINE_THRESHOLD = 1024;
    private const int VirtualWrapSampleLength = 8 * 1024;
    private const int VirtualSliceMinimumLength = 512;
    private const int VirtualWrapOverscanRows = 3;
    private const int VirtualNoWrapOverscanCharacters = 128;
    private readonly ITextEngine _engine;
    private readonly IReadOnlyTextDocument _document;
    private readonly TextRunStyle _defaultStyle;
    private readonly TextParagraphStyle _paragraph;
    private readonly uint _dpi;
    private readonly TextViewExtensionPipeline _extensions;
    private readonly List<TextLineLayout> _materialized = [];
    // What the last materialization produced, kept to tell a rebuild that changed nothing from one
    // that did. Holds the position as well: the same layout at a new y is a change to a subscriber.
    private readonly List<(TextLineLayout Layout, double DocumentY)> _previouslyMaterialized = [];
    private bool _materializedValid;
    private readonly List<LineState> _states;
    private readonly HeightTree _metrics = new();
    private double _estimatedLineHeight;
    private bool _disposed;

    public TextViewLayout(
        ITextEngine engine,
        IReadOnlyTextDocument document,
        TextRunStyle defaultStyle,
        TextParagraphStyle? paragraph = null,
        TextViewExtensionPipeline? extensions = null,
        uint dpi = 96)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _document = document ?? throw new ArgumentNullException(nameof(document));
        if (string.IsNullOrWhiteSpace(defaultStyle.FontFamily) || defaultStyle.FontSize <= 0)
        {
            throw new ArgumentException("A valid default text style is required.", nameof(defaultStyle));
        }

        _defaultStyle = defaultStyle;
        _paragraph = paragraph ?? new TextParagraphStyle { Wrapping = TextWrapping.Wrap };
        _extensions = extensions ?? new TextViewExtensionPipeline();
        _dpi = dpi == 0 ? 96 : dpi;
        // Seeded from a laid-out line: a guess that differs from the real row height makes the extent drift as lines are measured.
        _estimatedLineHeight = Math.Max(1, _paragraph.LineHeight ?? EnsureDefaultMetrics().Height);
        _states = CreateStates(document.LineCount, _estimatedLineHeight);
        _metrics.Insert(0, _states.Count, _estimatedLineHeight);
        ApplyLineCollapsing();
    }

    public TextViewport Viewport { get; private set; }

    public IReadOnlyList<TextLineLayout> MaterializedLines => _materialized;

    /// <summary>Raised before the visible lines are built, carrying the first line number.</summary>
    public event Action<TextViewLayout, int>? LineConstructionStarting;

    /// <summary>Raised after the visible lines were built.</summary>
    public event Action<TextViewLayout>? LinesChanged;

    private bool _materializing;
    private (int Offset, int Length)? _pendingInvalidation;

    private static (int Offset, int Length) Merge((int Offset, int Length) pending, int offset, int length)
    {
        int start = Math.Min(pending.Offset, offset);
        int end = Math.Max(pending.Offset + pending.Length, offset + length);
        return (start, end - start);
    }

    public double ExtentWidth => _metrics.MaxWidth;

    public double ExtentHeight => _metrics.MeasuredSum;

    /// <summary>Height of a line holding one character in the default style, independent of content.</summary>
    public double DefaultLineHeight => EnsureDefaultMetrics().Height;

    /// <summary>Baseline of a line holding one character in the default style.</summary>
    public double DefaultBaseline => EnsureDefaultMetrics().Baseline;

    /// <summary>Line number whose row contains <paramref name="documentY"/>.</summary>
    public int FindLineByY(double documentY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _document.LineCount == 0 ? 0 : Math.Clamp(_metrics.FindIndex(documentY, estimate: 0), 0, Math.Max(0, _states.Count - 1));
    }

    /// <summary>Document-space top of <paramref name="lineNumber"/>.</summary>
    public double GetLineY(int lineNumber)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _metrics.GetTop(Math.Clamp(lineNumber, 0, Math.Max(0, _states.Count - 1)), estimate: 0);
    }

    private (double Height, double Baseline)? _defaultMetrics;

    private (double Height, double Baseline) EnsureDefaultMetrics()
    {
        if (_defaultMetrics is { } cached)
        {
            return cached;
        }

        // A single character rather than the document: the value has to stay put when the text does
        // not, and it is what margins align their rows against.
        var layout = _engine.CreateLayout(new TextLayoutRequest
        {
            Text = "x".AsMemory(),
            Dpi = _dpi,
            DefaultStyle = _defaultStyle,
            Paragraph = _paragraph with { MaxWidth = double.PositiveInfinity, Wrapping = TextWrapping.NoWrap },
        });
        double height = Math.Max(1, layout.ContentHeight);
        double baseline = layout.Lines.Count == 0 ? height : layout.Lines[0].Baseline;
        _defaultMetrics = (height, baseline);
        return _defaultMetrics.Value;
    }

    public void SetViewport(TextViewport viewport)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (double.IsNaN(viewport.Width) || double.IsNaN(viewport.Height) ||
            viewport.Width < 0 || viewport.Height < 0 ||
            viewport.HorizontalOffset < 0 || viewport.VerticalOffset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(viewport));
        }

        // The render path applies the viewport every frame. Standing the same lines up again would
        // announce a change that did not happen, and a subscriber that repaints on it would ask for
        // the next frame from inside this one.
        if (_materializedValid && Viewport == viewport && _states.Count == _document.LineCount)
        {
            return;
        }

        Viewport = viewport;
        EnsureStateCount();
        MaterializeViewport();
    }

    public void Invalidate(TextChange change)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (change.Offset < 0 || change.RemovedLength < 0 || change.InsertedLength < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(change));
        }

        if (_document.LineCount == 0)
        {
            EnsureStateCount();
            MaterializeViewport();
            return;
        }

        int firstLine = _document.GetLogicalLineByOffset(Math.Clamp(change.Offset, 0, _document.TextLength)).LineNumber;
        int lastLine = _document.GetLogicalLineByOffset(
            Math.Clamp(change.Offset + change.InsertedLength, 0, _document.TextLength)).LineNumber;
        lastLine = Math.Max(lastLine, SpliceStates(firstLine, lastLine));
        DirtyLines(ExpandToCoveringLine(firstLine), lastLine);
        MaterializeViewport();
    }

    /// <summary>
    /// Drops the cached layout of the lines overlapping the range. Unlike <see cref="Invalidate"/>
    /// the text is unchanged, so lines outside the range keep their layout.
    /// </summary>
    public void InvalidateRange(int offset, int length)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (length < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }
        if (_document.LineCount == 0)
        {
            return;
        }
        if (_materializing)
        {
            // Called from a classifier while its line is being built. Rebuilding here would mutate
            // the loop it was called from, so the widest pending range runs once the loop ends.
            _pendingInvalidation = _pendingInvalidation is { } pending
                ? Merge(pending, offset, length)
                : (offset, length);
            return;
        }

        EnsureStateCount();
        int start = Math.Clamp(offset, 0, _document.TextLength);
        int end = Math.Clamp(offset + length, start, _document.TextLength);
        int firstLine = Math.Clamp(
            _document.GetLogicalLineByOffset(start).LineNumber, 0, Math.Max(0, _states.Count - 1));
        int lastLine = Math.Clamp(
            _document.GetLogicalLineByOffset(end).LineNumber, firstLine, Math.Max(0, _states.Count - 1));

        DirtyLines(ExpandToCoveringLine(firstLine), lastLine);
        MaterializeViewport();
    }

    /// <summary>
    /// Walks the element generators over the line's document range, growing the range when an
    /// element reaches past its end. Mirrors the construction loop the original editor uses: ask
    /// where a generator wants to act, let the winner build, and pick the line end up again from
    /// wherever the element landed.
    /// </summary>
    private List<(int Offset, GeneratedTextElement Element)> ScanElements(int lineStart, ref int length)
    {
        var elements = new List<(int, GeneratedTextElement)>();
        var generators = _extensions.ElementGenerators;
        if (generators.Count == 0)
        {
            return elements;
        }

        var context = new TextElementScanContext(_document, lineStart);
        var interests = new int[generators.Count];
        int offset = lineStart;
        int lineEnd = lineStart + length;
        // 0 or 1: after a zero-length element the same offset must not be offered again, or the
        // generators would be asked forever.
        int askInterestOffset = 0;

        while (offset + askInterestOffset <= lineEnd)
        {
            int pieceEnd = lineEnd;
            for (int i = 0; i < generators.Count; i++)
            {
                interests[i] = generators[i].GetFirstInterestedOffset(in context, offset + askInterestOffset);
                if (interests[i] >= offset && interests[i] < pieceEnd)
                {
                    pieceEnd = interests[i];
                }
            }
            if (pieceEnd > offset)
            {
                offset = pieceEnd;
            }

            askInterestOffset = 1;
            for (int i = 0; i < generators.Count; i++)
            {
                if (interests[i] != offset || generators[i].ConstructElement(in context, offset) is not { } element)
                {
                    continue;
                }
                elements.Add((offset, element));
                if (element.DocumentLength <= 0)
                {
                    continue;
                }
                askInterestOffset = 0;
                offset += element.DocumentLength;
                if (offset > lineEnd)
                {
                    var reached = _document.GetLogicalLineByOffset(Math.Min(offset, _document.TextLength));
                    lineEnd = Math.Max(lineEnd, reached.Offset + reached.Length);
                }
                break;
            }
        }

        length = lineEnd - lineStart;
        return elements;
    }

    /// <summary>Records which lines a layout that reached past its own line stands in for.</summary>
    private void MarkCoveredLines(int lineNumber, LineState state, int spanEnd)
    {
        for (int covered = 1; covered <= state.CoveredLines && lineNumber + covered < _states.Count; covered++)
        {
            var line = _states[lineNumber + covered];
            if (ReferenceEquals(line.CoveredBy, state))
            {
                line.CoveredBy = null;
            }
        }

        int lastLine = Math.Min(
            _document.GetLogicalLineByOffset(Math.Clamp(spanEnd, 0, _document.TextLength)).LineNumber, _states.Count - 1);
        state.CoveredLines = Math.Max(0, lastLine - lineNumber);
        for (int candidate = lineNumber + 1; candidate <= lastLine; candidate++)
        {
            _states[candidate].CoveredBy = state;
        }
    }

    /// <summary>
    /// The line that has to be rebuilt for <paramref name="lineNumber"/> to be redrawn, which is a
    /// line further up when an element made that line's layout swallow this one.
    /// </summary>
    private int ExpandToCoveringLine(int lineNumber)
    {
        if (_states[lineNumber].CoveredBy is LineState covering)
        {
            for (int candidate = lineNumber - 1; candidate >= Math.Max(0, lineNumber - covering.CoveredLines); candidate--)
            {
                if (ReferenceEquals(_states[candidate], covering))
                {
                    return candidate;
                }
            }
        }

        return lineNumber;
    }

    private void DirtyLines(int firstLine, int lastLine)
    {
        _materializedValid = false;
        for (int i = firstLine; i <= lastLine; i++)
        {
            var state = _states[i];
            _engine.ManagedCache.ReleaseOwner(state.Owner);
            state.Layout = null;
            state.Dirty = true;
            // Virtual estimate states and the layout width survive dirtying: dropping them made
            // every keystroke in a virtualized line re-measure the sample text. GetOrCreateLine
            // resizes or re-samples them against the current line.
            state.SliceStart = -1;
            state.SliceLength = -1;
            SetStateMetrics(i, state.Collapsed ? 0 : _estimatedLineHeight, 0);
        }
    }

    public TextViewHit HitTest(Point viewportPoint)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_document.LineCount == 0)
        {
            return default;
        }

        double documentX = viewportPoint.X + Viewport.HorizontalOffset;
        double documentY = Math.Max(0, viewportPoint.Y + Viewport.VerticalOffset);
        int lineNumber = FindLineByY(documentY);
        double lineY = GetLineY(lineNumber);
        var layout = GetOrCreateLine(lineNumber, lineY, documentY);
        var lineHit = layout.HitTestDocument(new Point(documentX, documentY - layout.DocumentY));
        int projectedInsertion = Math.Max(0, lineHit.InsertionIndex);
        int insertion = Math.Clamp(layout.MapProjectedOffsetToSource(projectedInsertion), 0, layout.LogicalLine.Length);
        int visualRow = 0;
        foreach (var visual in layout.VisualLines)
        {
            if (documentY < visual.Bounds.Bottom)
            {
                visualRow = visual.VisualRow;
                break;
            }
        }

        return new TextViewHit(
            layout.LogicalLine.Offset + insertion,
            lineNumber,
            visualRow,
            lineHit);
    }

    public Rect GetCaretBounds(int documentOffset)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_document.LineCount == 0)
        {
            return Rect.Empty;
        }

        documentOffset = Math.Clamp(documentOffset, 0, _document.TextLength);
        var source = _document.GetLogicalLineByOffset(documentOffset);
        int visibleLineNumber = FindVisibleCaretLine(source.LineNumber);
        if (visibleLineNumber != source.LineNumber)
        {
            source = _document.GetLogicalLineByNumber(visibleLineNumber);
            documentOffset = source.Offset + source.Length;
        }
        double lineY = GetLineY(source.LineNumber);
        var layout = GetOrCreateLine(source.LineNumber, lineY, sourceOffset: documentOffset - source.Offset);
        int sourceOffset = Math.Clamp(documentOffset - layout.LogicalLine.Offset, 0, layout.LogicalLine.Length);
        int projectedOffset = layout.MapSourceOffsetToProjected(sourceOffset);
        var local = layout.GetDocumentCaretBounds(new CharacterHit(projectedOffset, 0));
        return new Rect(local.X, layout.DocumentY + local.Y, local.Width, local.Height);
    }

    /// <summary>
    /// The laid-out line holding the offset, laying it out when it is outside the viewport. A line
    /// long enough to be cut into slices answers with the slice the offset falls in; an offset
    /// inside a collapsed range answers with the line that stands in for it. Null when the document
    /// has no lines.
    /// </summary>
    /// <summary>
    /// The whole line's coordinates, from its own estimate where it has one and from its laid-out
    /// text where it is short enough not to need one.
    /// </summary>
    public ITextLineExtent? GetLineExtent(int documentOffset)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_document.LineCount == 0 || _paragraph.Wrapping != TextWrapping.NoWrap)
        {
            return null;
        }

        var source = _document.GetLogicalLineByOffset(Math.Clamp(documentOffset, 0, _document.TextLength));
        var state = _states[source.LineNumber];
        if (state.VirtualNoWrap is { } estimate)
        {
            return new EstimatedLineExtent(source.Offset, source.Length, estimate);
        }

        var layout = GetLineLayout(source.Offset);
        return layout is null ? null : new LaidOutLineExtent(source.Offset, source.Length, layout);
    }

    public TextLineLayout? GetLineLayout(int documentOffset)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_document.LineCount == 0)
        {
            return null;
        }

        documentOffset = Math.Clamp(documentOffset, 0, _document.TextLength);
        var source = _document.GetLogicalLineByOffset(documentOffset);
        int visibleLineNumber = FindVisibleCaretLine(source.LineNumber);
        if (visibleLineNumber != source.LineNumber)
        {
            source = _document.GetLogicalLineByNumber(visibleLineNumber);
            documentOffset = source.Offset + source.Length;
        }
        return GetOrCreateLine(
            source.LineNumber,
            GetLineY(source.LineNumber),
            sourceOffset: documentOffset - source.Offset);
    }

    private void MaterializeViewport()
    {
        _materialized.Clear();
        _materializedValid = false;
        if (_states.Count == 0 || Viewport.Width <= 0 || Viewport.Height <= 0)
        {
            _previouslyMaterialized.Clear();
            return;
        }

        int firstVisible = FindLineByY(Viewport.VerticalOffset);
        int first = Math.Max(0, firstVisible - 1);
        double y = GetLineY(first);
        double limit = Viewport.VerticalOffset + Viewport.Height + _estimatedLineHeight;

        _materializing = true;
        try
        {
            LineConstructionStarting?.Invoke(this, first);
            for (int lineNumber = first; lineNumber < _states.Count && y <= limit; lineNumber++)
            {
                if (_states[lineNumber].Collapsed)
                {
                    continue;
                }
                double targetY = Math.Max(y, Viewport.VerticalOffset - _estimatedLineHeight);
                var layout = GetOrCreateLine(lineNumber, y, targetY);
                _materialized.Add(layout);
                y += _states[lineNumber].Height;
            }
        }
        finally
        {
            _materializing = false;
        }

        bool changed = HasMaterializationChanged();
        RecordMaterialization();
        _materializedValid = true;
        if (changed)
        {
            LinesChanged?.Invoke(this);
        }

        if (_pendingInvalidation is { } pending)
        {
            // A classifier that invalidated while its own line was being built asked for a rebuild
            // it must not perform from inside the loop.
            _pendingInvalidation = null;
            InvalidateRange(pending.Offset, pending.Length);
        }
    }

    private bool HasMaterializationChanged()
    {
        if (_previouslyMaterialized.Count != _materialized.Count)
        {
            return true;
        }
        for (int index = 0; index < _materialized.Count; index++)
        {
            (var layout, double documentY) = _previouslyMaterialized[index];
            if (!ReferenceEquals(layout, _materialized[index]) ||
                documentY != _materialized[index].DocumentY)
            {
                return true;
            }
        }
        return false;
    }

    private void RecordMaterialization()
    {
        _previouslyMaterialized.Clear();
        foreach (var layout in _materialized)
        {
            _previouslyMaterialized.Add((layout, layout.DocumentY));
        }
    }

    private TextLineLayout GetOrCreateLine(
        int lineNumber,
        double documentY,
        double? targetDocumentY = null,
        int? sourceOffset = null)
    {
        var state = _states[lineNumber];
        var source = _document.GetLogicalLineByNumber(lineNumber);
        if (sourceOffset.HasValue && state.VirtualNoWrap is not null &&
            state.Layout is not null && !state.Dirty &&
            state.SourceLine == lineNumber && state.SourceOffset == source.Offset && state.SourceLength == source.Length &&
            state.Width == Viewport.Width &&
            sourceOffset.Value >= state.SliceStart &&
            sourceOffset.Value <= state.SliceStart + state.SpanLength)
        {
            // A slice sits at its estimated x, so two slices of one line do not share a coordinate
            // system. Re-cutting the line around a caret would place the caret in a different
            // system than the text on screen, and the two would disagree by the estimate error.
            return state.Layout;
        }
        if (ShouldVirtualizeWrap(source))
        {
            if (state.Virtual is null || state.Width != Viewport.Width || !state.Virtual.CanAdopt(source.Length))
            {
                InitializeVirtualWrapState(lineNumber, state, source);
            }
            else if (state.Dirty || state.SourceLength != source.Length)
            {
                // An edit barely moves the refined estimates, so re-sampling kilobytes on every
                // keystroke bought nothing and reset the offset mapping the viewport stands on.
                state.Virtual.Resize(source.Length);
            }
        }
        else if (ShouldVirtualizeNoWrap(source))
        {
            if (state.VirtualNoWrap is null || !state.VirtualNoWrap.CanAdopt(source.Length))
            {
                InitializeVirtualNoWrapState(lineNumber, state, source);
            }
            else if (state.Dirty || state.SourceLength != source.Length)
            {
                state.VirtualNoWrap.Resize(source.Length);
            }
        }
        else
        {
            // A line that shrank below the threshold must stop slicing, or the stale mapping
            // keeps answering with the old length.
            state.Virtual = null;
            state.VirtualNoWrap = null;
        }

        int sliceStart = 0;
        int sliceLength = source.Length;
        int visualRowOffset = 0;
        double layoutX = 0;
        double layoutY = documentY;
        if (state.Virtual is { } virtualState)
        {
            int targetRow = sourceOffset.HasValue
                ? virtualState.GetRowForOffset(sourceOffset.Value)
                : virtualState.GetRowForY(Math.Max(0, (targetDocumentY ?? documentY) - documentY));
            visualRowOffset = Math.Max(0, targetRow - VirtualWrapOverscanRows);
            int requiredRows = Math.Max(1,
                (int)Math.Ceiling(Viewport.Height / virtualState.RowHeight) + VirtualWrapOverscanRows * 2 + 1);
            int requiredCharacters = Math.Max(
                VirtualSliceMinimumLength, virtualState.GetLengthForRows(requiredRows));
            // The target row comes from an estimate and can point past the last real row, which
            // would leave an empty slice at the very end of the line.
            sliceStart = Math.Clamp(
                virtualState.GetOffsetForRow(visualRowOffset),
                0,
                Math.Max(0, source.Length - requiredCharacters));
            sliceLength = Math.Min(source.Length - sliceStart, requiredCharacters);
            NormalizeSliceBoundary(source, ref sliceStart, ref sliceLength);
            visualRowOffset = virtualState.GetRowForOffset(sliceStart);
            layoutY = documentY + visualRowOffset * virtualState.RowHeight;
        }
        else if (state.VirtualNoWrap is { } noWrapState)
        {
            int targetOffset = sourceOffset.HasValue
                ? Math.Clamp(sourceOffset.Value, 0, source.Length)
                : noWrapState.GetOffsetForX(Viewport.HorizontalOffset);
            int requiredCharacters = Math.Max(
                VirtualSliceMinimumLength,
                noWrapState.GetLengthForWidth(Viewport.Width) + VirtualNoWrapOverscanCharacters * 2);
            sliceStart = Math.Clamp(
                targetOffset - VirtualNoWrapOverscanCharacters,
                0,
                Math.Max(0, source.Length - requiredCharacters));
            sliceLength = Math.Min(source.Length - sliceStart, requiredCharacters);
            NormalizeSliceBoundary(source, ref sliceStart, ref sliceLength);
            layoutX = noWrapState.GetXForOffset(sliceStart);
        }

        if (state.Layout is not null && !state.Dirty &&
            state.SourceLine == lineNumber && state.SourceOffset == source.Offset && state.SourceLength == source.Length &&
            state.Width == Viewport.Width &&
            state.SliceStart == sliceStart && state.SliceLength == sliceLength)
        {
            state.Layout.SetDocumentPosition(layoutX, layoutY);
            return state.Layout;
        }

        if (state.Layout is not null)
        {
            _engine.ManagedCache.ReleaseOwner(state.Owner);
            state.Layout = null;
        }

        // The walk runs before the text is read: an element may stand in for a range that reaches
        // past this logical line, and then the line's source has to reach that far as well. The
        // requested slice stays as it was, because it is what identifies this layout in the cache.
        int spanLength = sliceLength;
        var scannedElements = ScanElements(source.Offset + sliceStart, ref spanLength);

        string sourceText = _document.GetText(source.Offset + sliceStart, spanLength);
        var logical = new LogicalTextLine(
            source.LineNumber,
            source.Offset + sliceStart,
            spanLength,
            spanLength);
        ReadOnlyMemory<char> projectedMemory = sourceText.AsMemory();
        ITextOffsetMap offsetMap = IdentityTextOffsetMap.Instance;
        foreach (var projection in _extensions.Projections)
        {
            var projected = projection.Project(new TextProjectionContext(logical, projectedMemory));
            projectedMemory = projected.Text;
            var projectedMap = projected.OffsetMap ?? throw new InvalidOperationException("A projection must provide an offset map.");
            offsetMap = ReferenceEquals(offsetMap, IdentityTextOffsetMap.Instance)
                ? projectedMap
                : new ComposedTextOffsetMap(offsetMap, projectedMap);
        }

        string text = projectedMemory.ToString();
        var paintSpans = new List<TextPaintSpan>();
        var classificationContext = new TextClassificationContext(logical, text.AsMemory(), offsetMap);
        foreach (var classifier in _extensions.Classifiers)
        {
            classifier.Classify(in classificationContext, paintSpans);
        }

        var geometryRuns = new List<GeometryStyleRun>();
        var inlines = new List<InlineRun>();
        foreach ((int elementOffset, var element) in scannedElements)
        {
            if (element.Object is null)
            {
                continue;
            }
            var projectedSpan = offsetMap.MapRangeFromSource(
                elementOffset - logical.Offset, element.DocumentLength);
            // Only the columns the element paints become the object; anything the projection left
            // beyond them is laid out as ordinary text, which is how a tab marker paints one glyph
            // and still lets the tab reach its stop.
            int length = Math.Min(projectedSpan.Length, element.VisualLength);
            if (projectedSpan.Start >= 0 && length > 0)
            {
                inlines.Add(new InlineRun(
                    projectedSpan.Start, length, element.Object, element.BreaksLine));
            }
        }
        var transformContext = new TextLineTransformContext(logical, text.AsMemory(), _defaultStyle, offsetMap);
        foreach (var transformer in _extensions.Transformers)
        {
            transformer.Transform(in transformContext, geometryRuns, inlines);
        }

        var paragraph = _paragraph with { MaxWidth = Viewport.Width };
        var request = new TextLayoutRequest
        {
            Text = text.AsMemory(),
            Dpi = _dpi,
            Paragraph = paragraph,
            DefaultStyle = _defaultStyle,
            Runs = geometryRuns,
            Inlines = inlines,
            Revision = HashCode.Combine(_document.Version, _extensions.Revision, sliceStart, spanLength)
        };
        var textLayout = _engine.GetOrCreateLayout(request, TextLayoutCachePolicy.Owner, state.Owner);
        var layout = new TextLineLayout(
            logical,
            textLayout,
            layoutX,
            layoutY,
            offsetMap,
            paintSpans,
            visualRowOffset);

        state.Layout = layout;
        state.Version = _document.Version;
        state.Dirty = false;
        state.SourceLine = lineNumber;
        state.SourceOffset = source.Offset;
        state.SourceLength = source.Length;
        state.Width = Viewport.Width;
        state.SliceStart = sliceStart;
        state.SliceLength = sliceLength;
        state.SpanLength = spanLength;
        MarkCoveredLines(lineNumber, state, source.Offset + sliceStart + spanLength);
        if (state.Virtual is { } activeVirtual)
        {
            activeVirtual.Refine(sliceLength, layout.VisualLines.Count, layout.Height);
            SetStateMetrics(
                lineNumber,
                activeVirtual.EstimatedHeight,
                Math.Max(state.ExtentWidth,
                    layout.VisualLines.Select(static line => line.Bounds.Right).DefaultIfEmpty(0).Max()));
        }
        else if (state.VirtualNoWrap is { } activeNoWrap)
        {
            activeNoWrap.Refine(sliceLength, textLayout.MeasuredSize.Width);
            // The estimate may fall short of the slice we just measured, and the scroll limit comes
            // from it. Anything already measured has to stay reachable.
            SetStateMetrics(
                lineNumber,
                Math.Max(1, textLayout.ContentHeight),
                Math.Max(activeNoWrap.EstimatedWidth, layoutX + textLayout.MeasuredSize.Width));
        }
        else
        {
            SetStateMetrics(
                lineNumber,
                Math.Max(1, layout.Height),
                layout.VisualLines.Select(static line => line.Bounds.Right).DefaultIfEmpty(0).Max());
            _estimatedLineHeight = Math.Max(1, (_estimatedLineHeight * 7 + state.Height) / 8);
        }
        return layout;
    }

    private bool ShouldVirtualizeWrap(LogicalTextLine source)
        => _paragraph.Wrapping == TextWrapping.Wrap &&
           source.Length >= VIRTUAL_WRAP_LINE_THRESHOLD &&
           double.IsFinite(Viewport.Width) &&
           Viewport.Width > 0;

    private bool ShouldVirtualizeNoWrap(LogicalTextLine source)
        => _paragraph.Wrapping == TextWrapping.NoWrap &&
           source.Length >= VIRTUAL_NOWRAP_LINE_THRESHOLD &&
           double.IsFinite(Viewport.Width) &&
           Viewport.Width > 0;

    private void InitializeVirtualWrapState(int lineNumber, LineState state, LogicalTextLine source)
    {
        state.Virtual = null;
        state.VirtualNoWrap = null;
        state.Layout = null;
        state.SliceStart = -1;
        state.SliceLength = -1;
        int sampleLength = Math.Min(source.Length, VirtualWrapSampleLength);
        string sample = _document.GetText(source.Offset, sampleLength);
        var sampleLayout = _engine.CreateLayout(new TextLayoutRequest
        {
            Text = sample.AsMemory(),
            Dpi = _dpi,
            Paragraph = _paragraph with { MaxWidth = Viewport.Width },
            DefaultStyle = _defaultStyle,
            Revision = HashCode.Combine(_document.Version, source.LineNumber, sampleLength),
            Transient = true
        });
        int rows = Math.Max(1, sampleLayout.Lines.Count);
        double rowHeight = Math.Max(1, sampleLayout.ContentHeight / rows);
        state.Virtual = new VirtualWrapState(source.Length, sampleLength, rows, rowHeight);
        SetStateMetrics(lineNumber, state.Virtual.EstimatedHeight, Viewport.Width);
        state.Version = _document.Version;
        state.SourceOffset = source.Offset;
        state.SourceLength = source.Length;
        state.Width = Viewport.Width;
    }

    private void InitializeVirtualNoWrapState(int lineNumber, LineState state, LogicalTextLine source)
    {
        state.Virtual = null;
        state.VirtualNoWrap = null;
        state.Layout = null;
        state.SliceStart = -1;
        state.SliceLength = -1;
        int sampleLength = Math.Min(source.Length, VirtualWrapSampleLength);
        string sample = _document.GetText(source.Offset, sampleLength);
        var sampleLayout = _engine.CreateLayout(new TextLayoutRequest
        {
            Text = sample.AsMemory(),
            Dpi = _dpi,
            Paragraph = _paragraph with { MaxWidth = double.PositiveInfinity },
            DefaultStyle = _defaultStyle,
            Revision = HashCode.Combine(_document.Version, source.LineNumber, sampleLength),
            Transient = true
        });
        double averageWidth = sampleLength == 0
            ? Math.Max(1, _defaultStyle.FontSize * 0.5)
            : Math.Max(0.01, sampleLayout.MeasuredSize.Width / sampleLength);
        double rowHeight = Math.Max(1, sampleLayout.ContentHeight);
        bool uniform = IsUniformAdvance(sample, sampleLayout.MeasuredSize.Width, averageWidth);
        state.VirtualNoWrap = new VirtualNoWrapState(source.Length, averageWidth, uniform);
        SetStateMetrics(lineNumber, rowHeight, state.VirtualNoWrap.EstimatedWidth);
        state.Version = _document.Version;
        state.SourceOffset = source.Offset;
        state.SourceLength = source.Length;
        state.Width = Viewport.Width;
    }

    /// <summary>
    /// Whether the sampled text advances one fixed width per character. A narrow and a wide glyph
    /// must measure the same, and the sample as a whole must equal that width times its length, so
    /// wide scripts or emoji mixed into a monospace font are not mistaken for uniform.
    /// </summary>
    private bool IsUniformAdvance(string sample, double sampleWidth, double averageWidth)
    {
        if (sample.Length == 0)
        {
            return false;
        }

        double narrow = MeasureProbe("i");
        double wide = MeasureProbe("W");
        if (narrow <= 0 || Math.Abs(narrow - wide) > 0.01)
        {
            return false;
        }

        // One pixel of slack over the whole sample: enough for rounding, far below one character.
        return Math.Abs(sampleWidth - sample.Length * averageWidth) <= 1.0 &&
               Math.Abs(averageWidth - narrow) <= 0.01;
    }

    private double MeasureProbe(string text)
        => _engine.CreateLayout(new TextLayoutRequest
        {
            Text = text.AsMemory(),
            Dpi = _dpi,
            DefaultStyle = _defaultStyle,
            Paragraph = _paragraph with { MaxWidth = double.PositiveInfinity, Wrapping = TextWrapping.NoWrap },
            Transient = true
        }).MeasuredSize.Width;

    private void NormalizeSliceBoundary(LogicalTextLine source, ref int start, ref int length)
    {
        if (start > 0 && start < source.Length &&
            char.IsLowSurrogate(_document.GetCharAt(source.Offset + start)))
        {
            start--;
            length++;
        }
        int end = Math.Min(source.Length, start + length);
        if (end < source.Length && end > start && char.IsHighSurrogate(_document.GetCharAt(source.Offset + end - 1)))
        {
            end++;
        }
        length = end - start;
    }

    /// <summary>Starts every line over when the document changed its line count without a change to follow.</summary>
    private void EnsureStateCount()
    {
        if (_states.Count != _document.LineCount)
        {
            ReplaceStates(0, _states.Count, Math.Max(0, _document.LineCount));
        }
    }

    /// <summary>
    /// Replaces the states of the lines an edit took out by new ones for the lines it put in, and returns the last
    /// line that has a new state. Every other line keeps its state, whatever its number is now.
    /// </summary>
    private int SpliceStates(int firstLine, int lastLine)
    {
        int growth = _document.LineCount - _states.Count;
        int removed = Math.Max(0, lastLine - firstLine - growth);
        int inserted = removed + growth;
        if (firstLine + removed >= _states.Count)
        {
            EnsureStateCount();
            return _states.Count - 1;
        }

        if (removed > 0 || inserted > 0)
        {
            ReplaceStates(firstLine + 1, removed, inserted);
        }

        return firstLine + inserted;
    }

    private void ReplaceStates(int index, int removed, int inserted)
    {
        for (int line = index; line < index + removed; line++)
        {
            _engine.ManagedCache.ReleaseOwner(_states[line].Owner);
        }

        _states.RemoveRange(index, removed);
        _states.InsertRange(index, CreateStates(inserted, _estimatedLineHeight));
        _metrics.Remove(index, removed);
        _metrics.Insert(index, inserted, _estimatedLineHeight);
        _materializedValid = false;
        ApplyLineCollapsing();
    }

    private void ApplyLineCollapsing()
    {
        var collapsers = _extensions.LineCollapsers;
        if (collapsers.Count == 0) return;
        _materializedValid = false;
        for (int lineNumber = 0; lineNumber < _states.Count; lineNumber++)
        {
            var logical = _document.GetLogicalLineByNumber(lineNumber);
            bool collapsed = false;
            for (int index = 0; index < collapsers.Count; index++)
            {
                if (collapsers[index].IsCollapsed(logical))
                {
                    collapsed = true;
                    break;
                }
            }
            var state = _states[lineNumber];
            state.Collapsed = collapsed;
            if (collapsed)
            {
                _engine.ManagedCache.ReleaseOwner(state.Owner);
                state.Layout = null;
                SetStateMetrics(lineNumber, 0, 0);
            }
            else if (state.Height <= 0)
            {
                SetStateMetrics(lineNumber, _estimatedLineHeight, state.ExtentWidth);
            }
        }
    }

    private void SetStateMetrics(int lineNumber, double height, double width)
    {
        var state = _states[lineNumber];
        // A height that moved shifts every line below it, so a laying-out query made outside the
        // materialization loop leaves the standing result out of date.
        if (state.Height != height)
        {
            _materializedValid = false;
        }
        if (state.Height != height || state.ExtentWidth != width)
        {
            state.Height = height;
            state.ExtentWidth = width;
            _metrics.Set(lineNumber, height, width);
        }
    }

    private int FindVisibleCaretLine(int lineNumber)
    {
        if (!_states[lineNumber].Collapsed) return lineNumber;
        for (int candidate = lineNumber - 1; candidate >= 0; candidate--)
        {
            if (!_states[candidate].Collapsed) return candidate;
        }
        for (int candidate = lineNumber + 1; candidate < _states.Count; candidate++)
        {
            if (!_states[candidate].Collapsed) return candidate;
        }
        return lineNumber;
    }

    private static List<LineState> CreateStates(int count, double estimate)
    {
        var states = new List<LineState>(Math.Max(0, count));
        for (int i = 0; i < count; i++)
        {
            states.Add(new LineState(estimate));
        }
        return states;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var state in _states)
        {
            _engine.ManagedCache.ReleaseOwner(state.Owner);
            state.Layout = null;
        }
        _materialized.Clear();
    }

    /// <summary>A sliced line's coordinates, which come from the estimate that chose the slices.</summary>
    private sealed class EstimatedLineExtent(int sourceOffset, int sourceLength, VirtualNoWrapState estimate)
        : ITextLineExtent
    {
        public int SourceOffset => sourceOffset;
        public int SourceLength => sourceLength;
        public double Width => GetXForOffset(sourceLength);
        public bool IsExact => estimate.IsUniform;

        public double GetXForOffset(int offset)
            => estimate.GetXForOffset(Math.Clamp(offset, 0, sourceLength));

        public int GetOffsetForX(double x) => Math.Clamp(estimate.GetOffsetForX(x), 0, sourceLength);
    }

    /// <summary>
    /// A line short enough to be laid out whole, so its coordinates are the laid-out ones and exact.
    /// </summary>
    private sealed class LaidOutLineExtent(int sourceOffset, int sourceLength, TextLineLayout layout)
        : ITextLineExtent
    {
        public int SourceOffset => sourceOffset;
        public int SourceLength => sourceLength;
        public double Width => GetXForOffset(sourceLength);
        public bool IsExact => true;

        public double GetXForOffset(int offset)
            => layout.GetCaretBounds(
                new CharacterHit(
                    layout.MapSourceOffsetToProjected(Math.Clamp(offset, 0, sourceLength)),
                    0)).X;

        public int GetOffsetForX(double x)
            => Math.Clamp(
                layout.MapProjectedOffsetToSource(layout.HitTest(new Point(x, 0)).FirstCharacterIndex),
                0,
                sourceLength);
    }

    private sealed class LineState(double height)
    {
        public object Owner { get; } = new();
        public long Version { get; set; } = -1;
        public bool Dirty { get; set; } = true;
        public int SourceLine { get; set; } = -1;
        public int SourceOffset { get; set; } = -1;
        public int SourceLength { get; set; } = -1;
        public double Height { get; set; } = height;
        public TextLineLayout? Layout { get; set; }
        public VirtualWrapState? Virtual { get; set; }
        public VirtualNoWrapState? VirtualNoWrap { get; set; }
        public int SliceStart { get; set; } = -1;
        public int SliceLength { get; set; } = -1;
        // Document length the layout actually covers: the slice, grown by any element reaching past
        // the logical line. Survives dirtying so the rebuild can withdraw the marks it left behind.
        public int SpanLength { get; set; } = -1;
        // Line whose span swallowed this one. A reference, because an edit further up changes line numbers.
        public LineState? CoveredBy { get; set; }
        public int CoveredLines { get; set; }
        public double Width { get; set; } = -1;
        public double ExtentWidth { get; set; }
        public bool Collapsed { get; set; }
    }

    private sealed class VirtualWrapState(int sourceLength, int sampleLength, int sampleRows, double rowHeight)
    {
        private readonly int _sampledLength = sourceLength;
        private int _sourceLength = sourceLength;
        private double _charactersPerRow = Math.Max(1, (double)sampleLength / Math.Max(1, sampleRows));

        public double RowHeight { get; private set; } = rowHeight;
        public double EstimatedHeight
            => Math.Max(RowHeight, Math.Ceiling(_sourceLength / _charactersPerRow) * RowHeight);

        /// <summary>Whether the edited length is close enough to the sampled one to keep the estimates.</summary>
        public bool CanAdopt(int sourceLength)
            => Math.Abs((long)sourceLength - _sampledLength) * 4 <= _sampledLength;

        /// <summary>Adopts the edited line length, keeping the refined row estimates.</summary>
        public void Resize(int sourceLength) => _sourceLength = sourceLength;

        public int GetRowForY(double y)
            => Math.Max(0, (int)Math.Floor(y / RowHeight));

        public int GetRowForOffset(int offset)
            => Math.Max(0, (int)Math.Floor(Math.Clamp(offset, 0, _sourceLength) / _charactersPerRow));

        public int GetOffsetForRow(int row)
            => Math.Clamp((int)Math.Floor(Math.Max(0, row) * _charactersPerRow), 0, _sourceLength);

        public int GetLengthForRows(int rows)
            => Math.Max(1, (int)Math.Ceiling(Math.Max(1, rows) * _charactersPerRow));

        public void Refine(int materializedLength, int rows, double height)
        {
            if (materializedLength <= 0 || rows <= 0)
            {
                return;
            }
            double observed = (double)materializedLength / rows;
            _charactersPerRow = Math.Max(1, _charactersPerRow * 0.75 + observed * 0.25);
            RowHeight = Math.Max(1, RowHeight * 0.75 + height / rows * 0.25);
        }
    }

    /// <summary>
    /// Maps a horizontal scroll offset to a character offset inside one very long line.
    /// </summary>
    /// <remarks>
    /// The mapping width is fixed at construction and never refined. Refining it would move which
    /// characters a stationary viewport resolves to, so the text would crawl under the reader while
    /// the estimate converged, and returning to an offset would land somewhere else. The refined
    /// value is kept for the scroll extent alone, where being wrong only resizes the scrollbar.
    /// </remarks>
    private sealed class VirtualNoWrapState(int sourceLength, double averageCharacterWidth, bool isUniform)
    {
        private readonly int _sampledLength = sourceLength;
        private int _sourceLength = sourceLength;
        private readonly double _mappingCharacterWidth = Math.Max(0.01, averageCharacterWidth);
        private double _averageCharacterWidth = Math.Max(0.01, averageCharacterWidth);

        /// <summary>
        /// True when every character in the line advances the same amount, which makes the offset
        /// and x mapping exact arithmetic rather than an estimate.
        /// </summary>
        public bool IsUniform => isUniform;

        public double EstimatedWidth => _sourceLength * _averageCharacterWidth;

        /// <summary>Whether the edited length is close enough to the sampled one to keep the estimates.</summary>
        public bool CanAdopt(int sourceLength)
            => Math.Abs((long)sourceLength - _sampledLength) * 4 <= _sampledLength;

        /// <summary>Adopts the edited line length, keeping the refined width estimate and mapping.</summary>
        public void Resize(int sourceLength) => _sourceLength = sourceLength;

        public int GetOffsetForX(double x)
            => Math.Clamp((int)Math.Floor(Math.Max(0, x) / _mappingCharacterWidth), 0, _sourceLength);

        public double GetXForOffset(int offset)
            => Math.Clamp(offset, 0, _sourceLength) * _mappingCharacterWidth;

        public int GetLengthForWidth(double width)
            => Math.Max(1, (int)Math.Ceiling(Math.Max(1, width) / _mappingCharacterWidth));

        public void Refine(int materializedLength, double measuredWidth)
        {
            if (isUniform || materializedLength <= 0 || measuredWidth <= 0)
            {
                return;
            }
            double observed = measuredWidth / materializedLength;
            _averageCharacterWidth = Math.Max(0.01, _averageCharacterWidth * 0.75 + observed * 0.25);
        }
    }
}
