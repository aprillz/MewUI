using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI;

/// <summary>What the style and the element triggers share to resolve setters that read a property of the styled element.</summary>
internal static class SetterSources
{
    /// <summary>Stands for the value of a setter that reads a property until everything it may read is written.</summary>
    internal static readonly object Unresolved = new();

    /// <summary>
    /// Records that <paramref name="declared"/> replaces what was declared before for its property; only setters that read
    /// a property are kept in <paramref name="readers"/>.
    /// </summary>
    internal static void Declare(List<Setter> readers, Setter declared)
    {
        Remove(readers, declared.TargetName, declared.Property);
        if (declared.SourceProperty != null)
        {
            readers.Add(declared);
        }
    }

    internal static void Remove(List<Setter> readers, string? targetName, MewProperty property)
    {
        for (int i = readers.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(readers[i].Property, property) && readers[i].TargetName == targetName)
            {
                readers.RemoveAt(i);
            }
        }
    }

    /// <summary>Adds the setters that read a property for the styled element itself.</summary>
    internal static void AddReaders(IReadOnlyList<SetterBase> setters, List<SetterBase> readers)
    {
        for (int i = 0; i < setters.Count; i++)
        {
            if (setters[i].SourceProperty != null && setters[i] is not Setter { TargetName: not null })
            {
                readers.Add(setters[i]);
            }
        }
    }

    /// <summary>
    /// Orders setters that read a property so that one comes after the setter that supplies what it reads, and those
    /// for a template element, which read only the styled element, come last.
    /// </summary>
    /// <returns>False when some of them read each other in a circle, which no order satisfies.</returns>
    internal static bool Order(List<Setter> setters)
    {
        bool ordered = true;
        for (int placed = 0; placed < setters.Count - 1; placed++)
        {
            int next = placed;
            while (next < setters.Count && WaitsForAnother(setters, next, placed))
            {
                next++;
            }

            if (next == setters.Count)
            {
                ordered = false;
                next = placed;
            }

            (setters[placed], setters[next]) = (setters[next], setters[placed]);
        }

        return ordered;
    }

    private static bool WaitsForAnother(List<Setter> setters, int index, int start)
    {
        for (int i = start; i < setters.Count; i++)
        {
            if (i != index && setters[i].TargetName == null &&
                (setters[index].TargetName != null || ReferenceEquals(setters[i].Property, setters[index].SourceProperty)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Finds a property whose value would depend on itself through <paramref name="readers"/>, which is used up; null when
    /// there is none.
    /// </summary>
    internal static MewProperty? FindCircle(List<SetterBase> readers)
    {
        bool removed;
        do
        {
            removed = false;
            for (int i = readers.Count - 1; i >= 0; i--)
            {
                if (FindSetterOf(readers, readers[i].SourceProperty!) == null)
                {
                    readers.RemoveAt(i);
                    removed = true;
                }
            }
        }
        while (removed);

        if (readers.Count == 0)
        {
            return null;
        }

        // A setter that only reads from the circle is left as well; following the sources far enough ends inside it.
        var setter = readers[0];
        for (int i = 0; i < readers.Count; i++)
        {
            setter = FindSetterOf(readers, setter.SourceProperty!)!;
        }

        return setter.Property;
    }

    private static SetterBase? FindSetterOf(List<SetterBase> setters, MewProperty property)
    {
        for (int i = 0; i < setters.Count; i++)
        {
            if (ReferenceEquals(setters[i].Property, property))
            {
                return setters[i];
            }
        }

        return null;
    }
}
