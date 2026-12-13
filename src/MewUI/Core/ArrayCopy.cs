namespace Aprillz.MewUI;

/// <summary>
/// Copies collections into new arrays with plain loops, so a trimmed app does not carry LINQ for each element type.
/// </summary>
internal static class ArrayCopy
{
    /// <summary>Returns a new array holding the items of <paramref name="source"/> in order.</summary>
    public static T[] From<T>(IReadOnlyList<T> source)
    {
        int count = source.Count;
        if (count == 0)
        {
            return [];
        }

        var copy = new T[count];
        for (int i = 0; i < count; i++)
        {
            copy[i] = source[i];
        }

        return copy;
    }

    /// <summary>Returns a new array holding the keys of <paramref name="source"/>.</summary>
    public static TKey[] Keys<TKey, TValue>(Dictionary<TKey, TValue> source) where TKey : notnull
    {
        if (source.Count == 0)
        {
            return [];
        }

        var copy = new TKey[source.Count];
        source.Keys.CopyTo(copy, 0);
        return copy;
    }

    /// <summary>Returns a new array holding the values of <paramref name="source"/>.</summary>
    public static TValue[] Values<TKey, TValue>(Dictionary<TKey, TValue> source) where TKey : notnull
    {
        if (source.Count == 0)
        {
            return [];
        }

        var copy = new TValue[source.Count];
        source.Values.CopyTo(copy, 0);
        return copy;
    }
}
