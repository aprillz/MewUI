namespace Aprillz.MewUI.Rendering.Retained;

/// <summary>
/// The areas one frame has to repaint, kept apart for as long as joining them would repaint more than
/// it saves. Two changes at opposite corners of a surface are two small areas, not one that spans it.
/// The limits come from the measurements in agent/retained-redesign/dirty-region-cost.md: joining pays while
/// the joined box stays within 1.7 times the area of the two and adds little area of its own; on the
/// backend that paints per pixel, joining eight scattered boxes cost up to sixteen times more.
/// Each area is one walk over the scene, which is what the cap on their number bounds: forty cells changed
/// across a grid of four thousand cost less as forty walks than as eight areas that take in the cells between.
/// </summary>
internal sealed class DirtyRegion
{
    /// <summary>More areas than this are joined, cheapest pair first; each one is a separate replay.</summary>
    internal const int MAX_AREAS = 32;

    private const double JOIN_AREA_RATIO = 1.7;

    // Added area, in layout units squared, up to which joining two areas costs less than replaying them
    // apart. It is the lower of the measured limits, so it holds for every backend.
    private const double JOIN_ADDED_AREA_LIMIT = 20_000;

    private readonly List<Rect> _areas = [];

    internal IReadOnlyList<Rect> Areas => _areas;

    internal bool IsEmpty => _areas.Count == 0;

    /// <summary>Sum of the areas, which is what a frame that repaints them pays for.</summary>
    internal double TotalArea
    {
        get
        {
            double total = 0;
            for (int index = 0; index < _areas.Count; index++)
            {
                total += _areas[index].Width * _areas[index].Height;
            }

            return total;
        }
    }

    internal void Clear() => _areas.Clear();

    internal void Add(Rect area)
    {
        if (area.Width <= 0 || area.Height <= 0)
        {
            return;
        }

        // Joining can bring the grown area next to another one, so it repeats until nothing joins.
        bool joined = true;
        while (joined)
        {
            joined = false;
            for (int index = 0; index < _areas.Count; index++)
            {
                if (ShouldJoin(_areas[index], area))
                {
                    area = _areas[index].Union(area);
                    _areas.RemoveAt(index);
                    joined = true;
                    break;
                }
            }
        }

        _areas.Add(area);
        while (_areas.Count > MAX_AREAS)
        {
            var (first, second, _) = CheapestPair();
            var joinedArea = _areas[first].Union(_areas[second]);
            _areas.RemoveAt(second);
            _areas.RemoveAt(first);
            Add(joinedArea);
        }
    }

    private static bool ShouldJoin(Rect first, Rect second)
    {
        if (first.IntersectsWith(second))
        {
            // Overlapping areas would repaint the overlap twice and erase what the first one painted.
            return true;
        }

        double separate = (first.Width * first.Height) + (second.Width * second.Height);
        var union = first.Union(second);
        double joinedArea = union.Width * union.Height;
        return joinedArea <= separate * JOIN_AREA_RATIO && joinedArea - separate <= JOIN_ADDED_AREA_LIMIT;
    }

    /// <summary>
    /// After the common area joins, spend at most one replay's worth of extra pixels across the
    /// frame. More clips give more candidate pairs, never an unbounded allowance for overdraw.
    /// </summary>
    internal void Optimize(RenderScene scene, int replayCostInPixels, double scale, double wholeFrameArea)
    {
        if (_areas.Count < 2 || replayCostInPixels <= 0 || scale <= 0)
        {
            return;
        }

        double remaining = Math.Min(replayCostInPixels / (scale * scale), wholeFrameArea - TotalArea);
        while (_areas.Count > 1 && remaining > 0)
        {
            var (first, second, added) = CheapestPair();
            if (added >= remaining)
            {
                break;
            }

            // Check only the winning pair against the scene. Stop on a blocked gap rather
            // than walking a dense subtree once for every candidate in a fragmented frame.
            var union = _areas[first].Union(_areas[second]);
            if (TouchesOtherArea(first, second, union) || scene.AddsReplayWork(_areas[first], _areas[second], union))
            {
                break;
            }

            _areas[first] = union;
            _areas.RemoveAt(second);
            remaining -= added;
        }
    }

    private (int First, int Second, double Added) CheapestPair()
    {
        int bestFirst = 0;
        int bestSecond = 1;
        double bestAdded = double.MaxValue;
        for (int first = 0; first < _areas.Count; first++)
        {
            for (int second = first + 1; second < _areas.Count; second++)
            {
                var union = _areas[first].Union(_areas[second]);
                double added = (union.Width * union.Height) -
                    (_areas[first].Width * _areas[first].Height) -
                    (_areas[second].Width * _areas[second].Height);
                if (added < bestAdded)
                {
                    bestAdded = added;
                    bestFirst = first;
                    bestSecond = second;
                }
            }
        }

        return (bestFirst, bestSecond, bestAdded);
    }

    private bool TouchesOtherArea(int first, int second, Rect union)
    {
        for (int i = 0; i < _areas.Count; i++)
        {
            if (i != first && i != second && _areas[i].IntersectsWith(union))
            {
                return true;
            }
        }

        return false;
    }
}
