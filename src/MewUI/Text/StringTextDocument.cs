namespace Aprillz.MewUI.Text;

/// <summary>Immutable string-backed document for read-only text view consumers.</summary>
public sealed class StringTextDocument : IReadOnlyTextDocument, ILogicalLineSource
{
    private readonly string _text;
    private readonly LineEntry[] _lines;

    private struct LineEntry(int offset)
    {
        internal readonly int Offset = offset;
        internal DocumentLineSnapshot? Snapshot;
    }

    public StringTextDocument(string? text, long version = 0)
    {
        _text = NormalizeNewLines(text ?? string.Empty);
        Version = version;
        var lines = new List<LineEntry> { new(0) };
        for (int index = 0; index < _text.Length; index++)
        {
            if (_text[index] == '\n')
                lines.Add(new LineEntry(index + 1));
        }
        _lines = lines.ToArray();
    }

    public int TextLength => _text.Length;
    public long Version { get; }
    public int LineCount => _lines.Length;
    public char GetCharAt(int offset) => _text[offset];

    public string GetText(int offset, int length)
    {
        if (offset < 0 || length < 0 || offset > _text.Length - length)
            throw new ArgumentOutOfRangeException(nameof(offset));
        return _text.Substring(offset, length);
    }

    public IReadOnlyDocumentLine GetLineByNumber(int lineNumber) => Snapshot(LineByNumber(lineNumber));

    public IReadOnlyDocumentLine GetLineByOffset(int offset) => Snapshot(LineByOffset(offset));

    LogicalTextLine ILogicalLineSource.LineByNumber(int lineNumber) => LineByNumber(lineNumber);

    LogicalTextLine ILogicalLineSource.LineByOffset(int offset) => LineByOffset(offset);

    private DocumentLineSnapshot Snapshot(LogicalTextLine line)
    {
        // Publish a snapshot only when a reader requests the public object for this line.
        ref var slot = ref _lines[line.LineNumber].Snapshot;
        var existing = Volatile.Read(ref slot);
        if (existing != null)
            return existing;

        var snapshot = new DocumentLineSnapshot(line, line.Length == line.TotalLength ? string.Empty : "\n");
        return Interlocked.CompareExchange(ref slot, snapshot, null) ?? snapshot;
    }

    private LogicalTextLine LineByNumber(int lineNumber)
    {
        if ((uint)lineNumber >= (uint)_lines.Length)
            throw new ArgumentOutOfRangeException(nameof(lineNumber));

        int offset = _lines[lineNumber].Offset;
        bool terminated = lineNumber + 1 < _lines.Length;
        int end = terminated ? _lines[lineNumber + 1].Offset : _text.Length;
        int totalLength = end - offset;
        return new LogicalTextLine(lineNumber, offset, terminated ? totalLength - 1 : totalLength, totalLength);
    }

    private LogicalTextLine LineByOffset(int offset)
    {
        if (offset < 0 || offset > _text.Length) throw new ArgumentOutOfRangeException(nameof(offset));
        int low = 0;
        int high = _lines.Length - 1;
        while (low <= high)
        {
            int middle = low + (high - low) / 2;
            if (offset < _lines[middle].Offset) high = middle - 1;
            else if (middle + 1 < _lines.Length && offset >= _lines[middle + 1].Offset) low = middle + 1;
            else return LineByNumber(middle);
        }
        return LineByNumber(_lines.Length - 1);
    }

    public int GetOffset(int line, int column)
    {
        var source = LineByNumber(line);
        if (column < 0 || column > source.Length) throw new ArgumentOutOfRangeException(nameof(column));
        return source.Offset + column;
    }

    public TextLocation GetLocation(int offset)
    {
        var line = LineByOffset(offset);
        return new TextLocation(line.LineNumber, Math.Min(offset - line.Offset, line.Length));
    }

    public override string ToString() => _text;

    private static string NormalizeNewLines(string text)
        => text.IndexOf('\r') < 0
            ? text
            : text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
}
