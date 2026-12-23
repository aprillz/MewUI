namespace Aprillz.MewUI;

/// <summary>
/// Heights and widths of rows by index, where a row without a height counts as the estimate a query passes.
/// Neighbouring rows of one size share a node, and every node keeps the totals of its subtree.
/// </summary>
internal sealed class HeightTree
{
    private const int NONE = 0;

    private Node[] _nodes = new Node[16];
    private int _used = 1;
    private int _free = NONE;
    private int _root = NONE;
    private uint _random = 0x9E3779B9;

    private struct Node
    {
        internal int Left;
        internal int Right;
        internal uint Priority;
        internal int Run;
        internal double Height;
        internal double Width;
        internal int Count;
        internal int MeasuredCount;
        internal double MeasuredSum;
        internal double MaxWidth;
    }

    internal int Count => _nodes[_root].Count;

    internal int MeasuredCount => _nodes[_root].MeasuredCount;

    internal double MeasuredSum => _nodes[_root].MeasuredSum;

    internal double MaxWidth => _nodes[_root].MaxWidth;

    internal void Clear()
    {
        _used = 1;
        _free = NONE;
        _root = NONE;
    }

    /// <summary>Gets the measured height of a row, or 0 when it has none.</summary>
    internal double GetHeight(int index)
    {
        int node = _root;
        while (true)
        {
            ref readonly var current = ref _nodes[node];
            int before = _nodes[current.Left].Count;
            if (index < before)
            {
                node = current.Left;
            }
            else if (index < before + current.Run)
            {
                return current.Height;
            }
            else
            {
                index -= before + current.Run;
                node = current.Right;
            }
        }
    }

    internal double GetTotal(double estimate) => Total(_root, estimate);

    /// <summary>Gets the summed height of the rows before <paramref name="index"/>.</summary>
    internal double GetTop(int index, double estimate)
    {
        double measured = 0;
        int unmeasured = 0;
        int node = _root;
        while (node != NONE)
        {
            ref readonly var current = ref _nodes[node];
            ref readonly var left = ref _nodes[current.Left];
            if (index <= left.Count)
            {
                node = current.Left;
                continue;
            }

            measured += left.MeasuredSum;
            unmeasured += left.Count - left.MeasuredCount;
            index -= left.Count;
            int own = Math.Min(index, current.Run);
            if (current.Height > 0)
            {
                measured += own * current.Height;
            }
            else
            {
                unmeasured += own;
            }

            index -= own;
            if (index == 0)
            {
                break;
            }

            node = current.Right;
        }

        return measured + unmeasured * estimate;
    }

    /// <summary>Gets the row that covers <paramref name="y"/>: the first above the rows, <see cref="Count"/> below them.</summary>
    internal int FindIndex(double y, double estimate)
    {
        y = Math.Max(0, y);
        int index = 0;
        int node = _root;
        while (node != NONE)
        {
            ref readonly var current = ref _nodes[node];
            double leftTotal = Total(current.Left, estimate);
            if (y < leftTotal)
            {
                node = current.Left;
                continue;
            }

            y -= leftTotal;
            index += _nodes[current.Left].Count;
            double height = current.Height > 0 ? current.Height : estimate;
            double own = height * current.Run;
            if (y < own)
            {
                return index + Math.Min(current.Run - 1, (int)(y / height));
            }

            y -= own;
            index += current.Run;
            node = current.Right;
        }

        return Count;
    }

    internal void Set(int index, double height, double width = 0)
    {
        Split(_root, index, out int before, out int rest);
        Split(rest, 1, out int row, out int after);
        Release(row);
        _root = Join(Join(before, Create(1, height, width)), after);
    }

    /// <summary>Inserts rows of one size, without a height when it is 0.</summary>
    internal void Insert(int index, int count, double height = 0, double width = 0)
    {
        if (count <= 0)
        {
            return;
        }

        Split(_root, index, out int before, out int after);
        _root = Join(Join(before, Create(count, height, width)), after);
    }

    internal void Remove(int index, int count)
    {
        if (count <= 0)
        {
            return;
        }

        Split(_root, index, out int before, out int rest);
        Split(rest, count, out int removed, out int after);
        Release(removed);
        _root = Join(before, after);
    }

    /// <summary>Joins two trees, sharing one node between the rows that meet when their sizes are equal.</summary>
    private int Join(int left, int right)
    {
        if (left == NONE || right == NONE)
        {
            return left == NONE ? right : left;
        }

        int last = left;
        while (_nodes[last].Right != NONE)
        {
            last = _nodes[last].Right;
        }

        int first = right;
        while (_nodes[first].Left != NONE)
        {
            first = _nodes[first].Left;
        }

        if (_nodes[last].Height == _nodes[first].Height && _nodes[last].Width == _nodes[first].Width)
        {
            int run = _nodes[first].Run;
            Split(right, run, out int absorbed, out right);
            Release(absorbed);
            GrowLast(left, run);
            if (right == NONE)
            {
                return left;
            }
        }

        return Merge(left, right);
    }

    private void GrowLast(int node, int run)
    {
        if (_nodes[node].Right == NONE)
        {
            _nodes[node].Run += run;
        }
        else
        {
            GrowLast(_nodes[node].Right, run);
        }

        Update(node);
    }

    private int Merge(int left, int right)
    {
        if (left == NONE || right == NONE)
        {
            return left == NONE ? right : left;
        }

        if (_nodes[left].Priority >= _nodes[right].Priority)
        {
            int merged = Merge(_nodes[left].Right, right);
            _nodes[left].Right = merged;
            Update(left);
            return left;
        }
        else
        {
            int merged = Merge(left, _nodes[right].Left);
            _nodes[right].Left = merged;
            Update(right);
            return right;
        }
    }

    /// <summary>Splits off the first <paramref name="count"/> rows, cutting a shared node in two when it straddles them.</summary>
    private void Split(int node, int count, out int left, out int right)
    {
        if (node == NONE)
        {
            left = NONE;
            right = NONE;
            return;
        }

        int before = _nodes[_nodes[node].Left].Count;
        if (count <= before)
        {
            Split(_nodes[node].Left, count, out left, out int rest);
            _nodes[node].Left = rest;
            Update(node);
            right = node;
        }
        else if (count >= before + _nodes[node].Run)
        {
            Split(_nodes[node].Right, count - before - _nodes[node].Run, out int rest, out right);
            _nodes[node].Right = rest;
            Update(node);
            left = node;
        }
        else
        {
            int kept = count - before;
            int cut = Create(_nodes[node].Run - kept, _nodes[node].Height, _nodes[node].Width);
            right = Merge(cut, _nodes[node].Right);
            _nodes[node].Run = kept;
            _nodes[node].Right = NONE;
            Update(node);
            left = node;
        }
    }

    private void Update(int node)
    {
        ref var current = ref _nodes[node];
        ref readonly var left = ref _nodes[current.Left];
        ref readonly var right = ref _nodes[current.Right];
        bool measured = current.Height > 0;
        current.Count = left.Count + current.Run + right.Count;
        current.MeasuredCount = left.MeasuredCount + (measured ? current.Run : 0) + right.MeasuredCount;
        current.MeasuredSum = left.MeasuredSum + (measured ? current.Run * current.Height : 0) + right.MeasuredSum;
        current.MaxWidth = Math.Max(current.Width, Math.Max(left.MaxWidth, right.MaxWidth));
    }

    private double Total(int node, double estimate)
    {
        ref readonly var current = ref _nodes[node];
        return current.MeasuredSum + (current.Count - current.MeasuredCount) * estimate;
    }

    private int Create(int run, double height, double width)
    {
        int node = _free;
        if (node != NONE)
        {
            _free = _nodes[node].Left;
        }
        else
        {
            if (_used == _nodes.Length)
            {
                Array.Resize(ref _nodes, _nodes.Length * 2);
            }

            node = _used++;
        }

        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        _nodes[node] = new Node { Run = run, Height = height > 0 ? height : 0, Width = width, Priority = _random };
        Update(node);
        return node;
    }

    private void Release(int node)
    {
        if (node == NONE)
        {
            return;
        }

        Release(_nodes[node].Left);
        Release(_nodes[node].Right);
        _nodes[node] = default;
        _nodes[node].Left = _free;
        _free = node;
    }
}
