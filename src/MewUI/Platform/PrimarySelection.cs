namespace Aprillz.MewUI.Platform;

/// <summary>
/// The selection text shared between applications without a copy command, where the platform has one.
/// </summary>
internal static class PrimarySelection
{
    /// <summary>Gets the service to paste from, or null when the platform has none or the user turned pasting off.</summary>
    public static IClipboardService? PasteSource
    {
        get
        {
            var host = Host;
            return host is not null && host.IsPrimaryPasteEnabled ? host.PrimarySelection : null;
        }
    }

    /// <summary>Gets whether <see cref="Publish"/> reaches anything.</summary>
    public static bool IsSupported => Host?.PrimarySelection is not null;

    /// <summary>Makes <paramref name="text"/> the shared selection; an empty one leaves the last text in place.</summary>
    public static void Publish(string? text)
    {
        if (!string.IsNullOrEmpty(text))
        {
            Host?.PrimarySelection?.TrySetText(text);
        }
    }

    private static IPlatformHost? Host => Application.IsRunning ? Application.Current.PlatformHost : null;
}
