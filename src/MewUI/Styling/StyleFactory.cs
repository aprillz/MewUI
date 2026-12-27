namespace Aprillz.MewUI;

/// <summary>
/// Runs the factories of the style stores, and reports a factory that asks for the style it is building. A store
/// calls it outside its own lock and publishes the first result, because a factory can wait for a static constructor
/// another thread is running.
/// </summary>
internal static class StyleFactory
{
    // What this thread is building, innermost last: a style another thread builds at the same time is not a cycle.
    [ThreadStatic]
    private static List<(object Store, object Key)>? _building;

    /// <summary>
    /// Runs <paramref name="factory"/> for <paramref name="key"/> of <paramref name="store"/>; throws with
    /// <paramref name="describeCycle"/> when this thread is already building it.
    /// </summary>
    internal static Style Build<TKey>(object store, TKey key, Func<Style> factory, Func<TKey, string> describeCycle)
        where TKey : notnull
    {
        var building = _building ??= [];
        for (int i = 0; i < building.Count; i++)
        {
            if (ReferenceEquals(building[i].Store, store) && building[i].Key.Equals(key))
            {
                throw new InvalidOperationException(describeCycle(key));
            }
        }

        building.Add((store, key));
        try
        {
            return factory();
        }
        finally
        {
            building.RemoveAt(building.Count - 1);
        }
    }
}
