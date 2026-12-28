namespace Aprillz.MewUI.Text;

/// <summary>Converts a document selection into paint-only spans for a laid-out line.</summary>
public static class TextSelectionPresentation
{
    internal static TextPaintSpan[] CreatePaintSpans(
        LogicalTextLine line,
        TextRange composition,
        TextPaintSpan? selection = null)
    {
        if (composition.Length > 0)
        {
            int start = Math.Max(composition.Start, line.Offset);
            int end = Math.Min(composition.End, line.Offset + line.Length);
            if (end > start)
            {
                var underline = new TextPaintSpan(
                    new TextRange(start - line.Offset, end - start),
                    Decoration: TextDecoration.Underline);
                if (selection.HasValue)
                {
                    return [selection.Value, underline];
                }
                return [underline];
            }
        }

        if (selection.HasValue)
        {
            return [selection.Value];
        }
        return [];
    }

    /// <summary>
    /// The span covering the part of the selection that falls on this line, in the line's own
    /// coordinates. False when none of it does.
    /// </summary>
    public static bool TryCreateSpan(
        TextLineLayout line,
        TextRange documentSelection,
        Color foreground,
        Color background,
        out TextPaintSpan span)
    {
        ArgumentNullException.ThrowIfNull(line);
        var logical = line.LogicalLine;
        int lineStart = logical.Offset;
        int lineEnd = lineStart + logical.Length;
        int start = Math.Max(documentSelection.Start, lineStart);
        int end = Math.Min(documentSelection.End, lineEnd);
        if (end <= start)
        {
            span = default;
            return false;
        }

        // Paint spans address the laid-out text, which a projection can make longer or shorter than
        // the document text. Taking the document offsets straight would misplace the highlight by
        // whatever the projection moved them, while the caret, which is mapped, stayed right.
        int projectedStart = line.MapSourceOffsetToProjected(start - lineStart);
        int projectedEnd = line.MapSourceOffsetToProjected(end - lineStart);
        if (projectedEnd <= projectedStart)
        {
            span = default;
            return false;
        }
        span = new TextPaintSpan(
            new TextRange(projectedStart, projectedEnd - projectedStart),
            foreground,
            background);
        return true;
    }
}
