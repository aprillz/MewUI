using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Aprillz.MewUI.Platform.Browser;

/// <summary>
/// Synchronous reads are answered from what the page last copied or pasted, since a browser hands the clipboard over
/// only asynchronously or inside a paste gesture. Asynchronous reads ask the browser.
/// </summary>
internal sealed partial class BrowserClipboardService : IClipboardService
{
    private string _text = string.Empty;
    private bool _inPasteGesture;
    private int _pendingRequests;

    /// <summary>Gets whether a read or write is waiting for the browser.</summary>
    public bool IsWaiting => _pendingRequests > 0;

    /// <summary>Takes the text a paste gesture carried, which answers reads until <see cref="EndPasteGesture"/>.</summary>
    public void BeginPasteGesture(string text)
    {
        _text = text ?? string.Empty;
        _inPasteGesture = true;
    }

    public void EndPasteGesture() => _inPasteGesture = false;

    public bool TrySetText(string text)
    {
        _text = text ?? string.Empty;
        BrowserPlatform.ClipboardWriter?.Invoke(_text);
        return true;
    }

    public bool TryGetText(out string text)
    {
        text = _text;
        return text.Length > 0;
    }

    // What other pages and applications copied is unknown until it is read, so a readable clipboard counts as holding text.
    public bool HasText() => _text.Length > 0 || (OperatingSystem.IsBrowser() && Offers("readText"));

    public ValueTask<string?> GetTextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_inPasteGesture || !OperatingSystem.IsBrowser() || !Offers("readText"))
        {
            return ValueTask.FromResult(_text.Length > 0 ? _text : null);
        }

        return new ValueTask<string?>(ReadAsync().WaitAsync(cancellationToken));
    }

    public ValueTask<bool> SetTextAsync(string text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _text = text ?? string.Empty;
        if (!OperatingSystem.IsBrowser() || !Offers("writeText"))
        {
            return ValueTask.FromResult(false);
        }

        return new ValueTask<bool>(WriteAsync(_text).WaitAsync(cancellationToken));
    }

    [SupportedOSPlatform("browser")]
    private async Task<bool> WriteAsync(string text)
    {
        _pendingRequests++;
        try
        {
            await WriteTextAsync(text);
            return true;
        }
        catch (JSException)
        {
            return false;
        }
        finally
        {
            _pendingRequests--;
        }
    }

    [SupportedOSPlatform("browser")]
    private async Task<string?> ReadAsync()
    {
        _pendingRequests++;
        try
        {
            _text = await ReadTextAsync() ?? string.Empty;
        }
        catch (JSException)
        {
            // The user or the page's policy refused the read; the text this page last saw is what remains.
        }
        finally
        {
            _pendingRequests--;
        }

        return _text.Length > 0 ? _text : null;
    }

    // The clipboard object is missing outside a secure context, and some browsers offer only writing.
    [SupportedOSPlatform("browser")]
    private static bool Offers(string method)
    {
        using var navigator = JSHost.GlobalThis.GetPropertyAsJSObject("navigator");
        using var clipboard = navigator?.GetPropertyAsJSObject("clipboard");
        return clipboard is not null && clipboard.GetTypeOfProperty(method) == "function";
    }

    [SupportedOSPlatform("browser")]
    [JSImport("globalThis.navigator.clipboard.readText")]
    private static partial Task<string?> ReadTextAsync();

    [SupportedOSPlatform("browser")]
    [JSImport("globalThis.navigator.clipboard.writeText")]
    private static partial Task WriteTextAsync(string text);
}
