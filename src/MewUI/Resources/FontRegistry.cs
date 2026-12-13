using System.Collections.Concurrent;

namespace Aprillz.MewUI.Resources;

/// <summary>
/// Global registry mapping a family name to the font files registered under it, one per weight and slant.
/// Populated by <see cref="FontResources.Register"/> and queried by each rendering backend's CreateFont.
/// </summary>
internal static class FontRegistry
{
    /// <summary>One registered font file and the weight and slant it declares.</summary>
    internal readonly record struct RegisteredFace(string FilePath, int Weight, bool IsItalic);

    /// <summary>A registered family and its faces, in registration order.</summary>
    internal readonly record struct ResolvedFont(string FamilyName, RegisteredFace[] Faces)
    {
        /// <summary>Every file of the family, for backends that build a collection and match faces themselves.</summary>
        public string[] FilePaths
        {
            get
            {
                var paths = new string[Faces.Length];
                for (int i = 0; i < paths.Length; i++)
                {
                    paths[i] = Faces[i].FilePath;
                }

                return paths;
            }
        }

        /// <summary>The face that draws <paramref name="weight"/> and <paramref name="italic"/>, matched the way CSS matches a family's faces.</summary>
        public RegisteredFace SelectFace(FontWeight weight, bool italic) => FontRegistry.SelectFace(Faces, (int)weight, italic);
    }

    // Key: family name (case-insensitive). A changed family gets a new array, so a cache built from one can tell it is stale.
    private static readonly ConcurrentDictionary<string, RegisteredFace[]> _families = new(StringComparer.OrdinalIgnoreCase);

    private static int _version;

    /// <summary>Changes whenever a family is registered, so a cache of resolved font files knows to start over.</summary>
    internal static int Version => Volatile.Read(ref _version);

    /// <summary>
    /// Adds a font file to a family, reading its weight and slant from the file. Registering the same file again changes nothing.
    /// </summary>
    internal static void Register(string familyName, string filePath)
    {
        if (string.IsNullOrWhiteSpace(familyName) || string.IsNullOrWhiteSpace(filePath))
            return;

        OpenTypeFaceStyle.TryRead(filePath, out int weight, out bool italic);
        Register(familyName, new RegisteredFace(filePath, weight, italic));
    }

    /// <summary>Adds a face whose weight and slant are already known.</summary>
    internal static void Register(string familyName, RegisteredFace face)
    {
        bool changed = false;
        _families.AddOrUpdate(
            familyName,
            _ =>
            {
                changed = true;
                return [face];
            },
            (_, faces) =>
            {
                if (IndexOfFile(faces, face.FilePath) >= 0)
                {
                    changed = false;
                    return faces;
                }

                changed = true;
                return [.. faces, face];
            });

        if (changed)
        {
            Interlocked.Increment(ref _version);
        }
    }

    /// <summary>Removes a font file from every family that holds it, dropping families left empty.</summary>
    internal static void Unregister(string filePath)
    {
        bool changed = false;
        foreach (var (family, faces) in _families)
        {
            if (IndexOfFile(faces, filePath) < 0)
            {
                continue;
            }

            var kept = new List<RegisteredFace>(faces.Length);
            for (int i = 0; i < faces.Length; i++)
            {
                if (!string.Equals(faces[i].FilePath, filePath, StringComparison.OrdinalIgnoreCase))
                {
                    kept.Add(faces[i]);
                }
            }

            var remaining = kept.ToArray();
            bool updated = remaining.Length == 0
                ? _families.TryRemove(new KeyValuePair<string, RegisteredFace[]>(family, faces))
                : _families.TryUpdate(family, remaining, faces);
            changed |= updated;
        }

        if (changed)
        {
            Interlocked.Increment(ref _version);
        }
    }

    /// <summary>
    /// Resolves a family name to its registered faces.
    /// Returns null if no registered font matches.
    /// </summary>
    internal static ResolvedFont? Resolve(string family)
    {
        if (string.IsNullOrWhiteSpace(family))
            return null;

        if (_families.TryGetValue(family, out var faces))
            return new ResolvedFont(family, faces);

        return null;
    }

    private static RegisteredFace SelectFace(RegisteredFace[] faces, int weight, bool italic)
    {
        // CSS Fonts 4, font matching: slant narrows the set first, then weight picks within it.
        bool anySameSlant = false;
        for (int i = 0; i < faces.Length; i++)
        {
            if (faces[i].IsItalic == italic)
            {
                anySameSlant = true;
                break;
            }
        }

        int exact = -1;
        int lighter = -1;
        int heavier = -1;
        int heavierUpToMedium = -1;
        for (int i = 0; i < faces.Length; i++)
        {
            if (anySameSlant && faces[i].IsItalic != italic)
            {
                continue;
            }

            // Strict comparisons keep the earliest registered face among equal weights.
            int faceWeight = faces[i].Weight;
            if (faceWeight == weight)
            {
                exact = i;
                break;
            }
            else if (faceWeight < weight)
            {
                if (lighter < 0 || faceWeight > faces[lighter].Weight)
                {
                    lighter = i;
                }
            }
            else
            {
                if (heavier < 0 || faceWeight < faces[heavier].Weight)
                {
                    heavier = i;
                }

                if (faceWeight <= (int)FontWeight.Medium
                    && (heavierUpToMedium < 0 || faceWeight < faces[heavierUpToMedium].Weight))
                {
                    heavierUpToMedium = i;
                }
            }
        }

        int selected;
        if (exact >= 0)
        {
            selected = exact;
        }
        else if (weight >= (int)FontWeight.Normal && weight <= (int)FontWeight.Medium)
        {
            selected = heavierUpToMedium >= 0 ? heavierUpToMedium : lighter >= 0 ? lighter : heavier;
        }
        else if (weight < (int)FontWeight.Normal)
        {
            selected = lighter >= 0 ? lighter : heavier;
        }
        else
        {
            selected = heavier >= 0 ? heavier : lighter;
        }

        if (selected < 0)
        {
            throw new InvalidOperationException("A registered font family has no faces.");
        }

        return faces[selected];
    }

    private static int IndexOfFile(RegisteredFace[] faces, string filePath)
    {
        for (int i = 0; i < faces.Length; i++)
        {
            if (string.Equals(faces[i].FilePath, filePath, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }
}
