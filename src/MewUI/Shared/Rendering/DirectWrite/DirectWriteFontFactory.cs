using Aprillz.MewUI.Native;
using Aprillz.MewUI.Native.Com;
using Aprillz.MewUI.Native.DirectWrite;
using Aprillz.MewUI.Resources;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Rendering.DirectWrite;

/// <summary>
/// Owns the DirectWrite factory and the font family resolution shared by every backend that
/// creates <see cref="DirectWriteFont"/>. Holds no rendering state, so a backend can use it
/// without taking on Direct2D.
/// </summary>
internal sealed unsafe class DirectWriteFontFactory : IDisposable
{
    private nint _factory;
    private bool _disposed;

    // Cache: registered family name, or font file path, to a DirectWrite custom font collection built from its files.
    private readonly Dictionary<string, PrivateCollection> _privateFontCollections = new(StringComparer.OrdinalIgnoreCase);

    // Collections replaced after a family gained or lost a file; fonts made earlier still draw with them.
    private readonly List<nint> _retiredFontCollections = [];

    /// <summary>The shared <c>IDWriteFactory</c>, created on first access. Never 0 once returned.</summary>
    internal nint Factory
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_factory == 0)
            {
                int hr = Native.DirectWrite.DWrite.DWriteCreateFactory(
                    DWRITE_FACTORY_TYPE.SHARED, Native.DirectWrite.DWrite.IID_IDWriteFactory, out _factory);
                if (hr < 0 || _factory == 0)
                {
                    throw new InvalidOperationException($"DWriteCreateFactory failed: 0x{hr:X8}");
                }
            }

            return _factory;
        }
    }

    internal DirectWriteFont CreateFont(string family, double size, FontWeight weight,
        bool italic, bool underline, bool strikethrough, uint dpi = 96, bool gridFitMetrics = false)
    {
        var (primary, listed) = SelectFamilyCandidates(ValidateFamilyName(family));
        var (resolvedFamily, fontCollection) = ResolveWithCollection(primary);
        var listedFallbacks = listed.Length == 0 ? [] : new ListedFontFamily[listed.Length];
        for (int i = 0; i < listed.Length; i++)
        {
            var (listedFamily, listedCollection) = ResolveWithCollection(listed[i]);
            listedFallbacks[i] = new ListedFontFamily(listedFamily, listedCollection);
        }

        return new DirectWriteFont(resolvedFamily, size, weight, italic, underline, strikethrough,
            Factory, fontCollection, dpi, gridFitMetrics)
        {
            ListedFallbacks = listedFallbacks,
        };
    }

    /// <summary>
    /// Picks the first available family of a name or comma-separated list to draw with, and the available families
    /// after it to supply what it lacks. When none is available, the platform's UI font draws the text.
    /// </summary>
    internal (string Primary, string[] Listed) SelectFamilyCandidates(string family)
    {
        string[] candidates = FontFamilyList.IsList(family) ? FontFamilyList.Split(family) : [family];
        var available = new List<string>(candidates.Length);
        for (int i = 0; i < candidates.Length; i++)
        {
            if (IsFamilyAvailable(candidates[i]))
            {
                available.Add(candidates[i]);
            }
        }

        if (available.Count > 0)
        {
            string primary = available[0];
            available.RemoveAt(0);
            return (primary, available.ToArray());
        }
        else
        {
            string platformFamily = ThemeMetrics.PlatformFontFamily;
            string requested = candidates.Length > 0 ? candidates[0] : family;
            return (IsFamilyAvailable(platformFamily) ? platformFamily : requested, []);
        }
    }

    private bool IsFamilyAvailable(string family)
        => FontRegistry.Resolve(family) != null
            || (OperatingSystem.IsWindows() && FontResources.LooksLikeFontFilePath(family))
            || IsSystemFamilyInstalled(family);

    internal static string ValidateFamilyName(string? family)
    {
        if (string.IsNullOrWhiteSpace(family))
        {
            throw new ArgumentException("Font family must be provided by the caller.", nameof(family));
        }

        return family.Trim();
    }

    /// <summary>Forces DirectWrite to re-read the system font set, picking up newly installed families.</summary>
    internal void RefreshSystemFontCollection()
    {
        int hr = DWriteVTable.GetSystemFontCollection((IDWriteFactory*)Factory, out var collection, checkForUpdates: true);
        if (hr >= 0 && collection != 0)
        {
            ComHelpers.Release(collection);
        }
    }

    internal (string Family, nint FontCollection) ResolveWithCollection(string familyOrPath)
    {
        familyOrPath = ValidateFamilyName(familyOrPath);
        var resolved = FontRegistry.Resolve(familyOrPath);
        if (resolved != null)
        {
            // The GDI text path may still be the one that draws this font, and its family lookup
            // only sees files that were registered with GDI.
            if (OperatingSystem.IsWindows())
            {
                foreach (var filePath in resolved.Value.FilePaths)
                {
                    Win32Fonts.EnsurePrivateFontFamily(filePath);
                }
            }

            var fontCollection = GetOrCreatePrivateCollection(resolved.Value);
            return (resolved.Value.FamilyName, fontCollection);
        }

        if (OperatingSystem.IsWindows() && FontResources.LooksLikeFontFilePath(familyOrPath))
        {
            var path = Path.GetFullPath(familyOrPath);
            Win32Fonts.EnsurePrivateFontFamily(path);
            var family = FontResources.TryGetParsedFamilyName(path, out var parsed) && !string.IsNullOrWhiteSpace(parsed)
                ? parsed
                : Path.GetFileNameWithoutExtension(path);
            var fontCollection = GetOrCreatePrivateCollection(path, [new FontRegistry.RegisteredFace(path, (int)FontWeight.Normal, false)]);
            return (family, fontCollection);
        }

        return (familyOrPath, 0);
    }

    private bool IsSystemFamilyInstalled(string family)
    {
        if (DWriteVTable.GetSystemFontCollection((IDWriteFactory*)Factory, out nint collection, false) < 0 || collection == 0)
        {
            return false;
        }

        try
        {
            return DWriteVTable.FindFamilyName(collection, family, out _, out int exists) >= 0 && exists != 0;
        }
        finally
        {
            ComHelpers.Release(collection);
        }
    }

    private nint GetOrCreatePrivateCollection(FontRegistry.ResolvedFont resolved)
        => GetOrCreatePrivateCollection(resolved.FamilyName, resolved.Faces);

    private nint GetOrCreatePrivateCollection(string cacheKey, FontRegistry.RegisteredFace[] faces)
    {
        if (_privateFontCollections.TryGetValue(cacheKey, out var cached))
        {
            if (ReferenceEquals(cached.Faces, faces) || cached.Faces.AsSpan().SequenceEqual(faces))
            {
                return cached.Handle;
            }

            _privateFontCollections.Remove(cacheKey);
            _retiredFontCollections.Add(cached.Handle);
        }

        var collection = DWritePrivateFontCollection.CreateCollection(
            (IDWriteFactory*)Factory, new FontRegistry.ResolvedFont(cacheKey, faces).FilePaths);
        if (collection != 0)
        {
            _privateFontCollections[cacheKey] = new PrivateCollection(faces, collection);
        }

        return collection;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var collection in _privateFontCollections.Values)
        {
            ComHelpers.Release(collection.Handle);
        }
        _privateFontCollections.Clear();

        foreach (var collection in _retiredFontCollections)
        {
            ComHelpers.Release(collection);
        }
        _retiredFontCollections.Clear();

        ComHelpers.Release(_factory);
        _factory = 0;
    }

    private readonly record struct PrivateCollection(FontRegistry.RegisteredFace[] Faces, nint Handle)
    {
        public override string ToString() => nameof(PrivateCollection);
    }
}
