using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Controls;

/// <summary>Hosts a Microsoft Edge WebView2 browser inside a MewUI window; the browser initializes on the first navigation
/// or <see cref="EnsureCoreWebView2Async"/>.</summary>
[SupportedOSPlatform("windows")]
public sealed partial class WebView2 : FrameworkElement
{
    private const int WS_CHILD = 0x40000000;
    private const int WS_CLIPSIBLINGS = 0x04000000;
    private const int WS_CLIPCHILDREN = 0x02000000;
    private const int SW_HIDE = 0;
    private const int SW_SHOWNOACTIVATE = 4;
    private const uint SWP_NOOWNERZORDER = 0x0200;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const int GWLP_WNDPROC = -4;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_RBUTTONDOWN = 0x0204;
    private const uint WM_MBUTTONDOWN = 0x0207;
    private const uint WM_MOUSEMOVE = 0x0200;
    private const uint WM_PARENTNOTIFY = 0x0210;

    private static readonly nint HWND_TOP = 0;

    private WebViewInfo? _webViewInfo;
    private Task<IComObject<ICoreWebView2>?>? _loadingWebView2;
    private ComObject<ICoreWebView2Controller>? _controller;
    private ComObject<ICoreWebView2>? _webView2;
    private EventRegistrationToken _navigationStarting;
    private EventRegistrationToken _navigationCompleted;
    private EventRegistrationToken _documentTitleChanged;
    private EventRegistrationToken _newWindowRequested;
    private EventRegistrationToken _frameNavigationCompleted;
    private EventRegistrationToken _webMessageReceived;
    private EventRegistrationToken _sourceChanged;
    private EventRegistrationToken _contentLoading;
    private EventRegistrationToken _zoomFactorChanged;
    private EventRegistrationToken _historyChanged;

    private nint _hostHandle;
    private nint _hostWndProcPrev;
    private bool _disposed;
    private string? _browserExecutableFolder;
    private string? _userDataFolder;
    private Rect _lastArrangedBounds;
    // Set while an assigned address waits for a window to start the browser in.
    private bool _sourcePending;
    private readonly Dictionary<string, (string FolderPath, CoreWebView2HostResourceAccessKind AccessKind)> _virtualHostNameToFolderMappings = new(StringComparer.OrdinalIgnoreCase);

    private WebViewEnvironmentOptions? _options;

    private static readonly ConcurrentDictionary<nint, WebView2> _hostMap = new();
    private static readonly WndProcDelegate _hostWndProc = HostWndProc;
    private static readonly nint _hostWndProcPtr = Marshal.GetFunctionPointerForDelegate(_hostWndProc);

    private delegate nint WndProcDelegate(nint hWnd, uint msg, nint wParam, nint lParam);

    /// <summary>The URI of the top-level document; the browser keeps it at the page it shows.</summary>
    public static readonly MewProperty<Uri?> SourceProperty =
        MewProperty<Uri?>.Register<WebView2>(nameof(Source), null, MewPropertyOptions.None,
            static (self, _, newValue) => self.OnSourceChanged(newValue));

    /// <summary>The zoom factor; the browser keeps it at the zoom the user chose.</summary>
    public static readonly MewProperty<double> ZoomFactorProperty =
        MewProperty<double>.Register<WebView2>(nameof(ZoomFactor), 1.0, MewPropertyOptions.None,
            static (self, _, _) => self.ApplyZoomFactor());

    /// <summary>The background color behind a page that sets none; null keeps the WebView2 default.</summary>
    public static readonly MewProperty<Color?> DefaultBackgroundColorProperty =
        MewProperty<Color?>.Register<WebView2>(nameof(DefaultBackgroundColor), null, MewPropertyOptions.None,
            static (self, _, _) => self.UpdateWebViewBackground(),
            validate: static (_, value) => ThrowIfTranslucent(value));

    // Published when the browser reports a change; the CLR getters read the live browser.
    private static readonly MewPropertyKey<string?> DocumentTitlePropertyKey =
        MewProperty<string?>.RegisterReadOnly<WebView2>(nameof(DocumentTitle), null);

    /// <summary>The title of the current document.</summary>
    public static readonly MewProperty<string?> DocumentTitleProperty = DocumentTitlePropertyKey.Property;

    private static readonly MewPropertyKey<bool> CanGoBackPropertyKey =
        MewProperty<bool>.RegisterReadOnly<WebView2>(nameof(CanGoBack), false);

    /// <summary>Whether the browser can navigate backward.</summary>
    public static readonly MewProperty<bool> CanGoBackProperty = CanGoBackPropertyKey.Property;

    private static readonly MewPropertyKey<bool> CanGoForwardPropertyKey =
        MewProperty<bool>.RegisterReadOnly<WebView2>(nameof(CanGoForward), false);

    /// <summary>Whether the browser can navigate forward.</summary>
    public static readonly MewProperty<bool> CanGoForwardProperty = CanGoForwardPropertyKey.Property;

    static WebView2()
    {
        // Treat WebView2 as a focusable element so keyboard navigation can enter the embedded browser.
        FocusableProperty.OverrideDefaultValue<WebView2>(true);
    }

    /// <summary>
    /// Occurs when navigation has completed.
    /// </summary>
    public event Action<WebViewNavigationCompletedEventArgs>? NavigationCompleted;

    /// <summary>
    /// Occurs when navigation starts.
    /// </summary>
    public event Action<WebViewNavigationStartingEventArgs>? NavigationStarting;

    /// <summary>
    /// Occurs when frame navigation has completed.
    /// </summary>
    public event Action<WebViewNavigationCompletedEventArgs>? FrameNavigationCompleted;

    /// <summary>
    /// Occurs when a new window is requested.
    /// </summary>
    public event Action<WebViewNewWindowRequestedEventArgs>? NewWindowRequested;

    /// <summary>
    /// Occurs when the document title changes.
    /// </summary>
    public event Action<string>? DocumentTitleChanged;

    /// <summary>
    /// Occurs when the <see cref="CoreWebView2"/> initialization has completed.
    /// </summary>
    public event Action<WebViewInitializationCompletedEventArgs>? CoreWebView2InitializationCompleted;

    /// <summary>
    /// Occurs when a message is received from the web content.
    /// </summary>
    public event Action<WebViewWebMessageReceivedEventArgs>? WebMessageReceived;

    /// <summary>
    /// Occurs when <see cref="Source"/> changes.
    /// </summary>
    public event Action<WebViewSourceChangedEventArgs>? SourceChanged;

    /// <summary>
    /// Occurs when content starts loading.
    /// </summary>
    public event Action<WebViewContentLoadingEventArgs>? ContentLoading;

    /// <summary>
    /// Occurs when <see cref="ZoomFactor"/> changes.
    /// </summary>
    public event Action? ZoomFactorChanged;

    /// <summary>Gets or sets the initial value of <see cref="UseSharedEnvironment"/> for new controls; the default is true.</summary>
    public static bool UseSharedEnvironmentDefault { get; set; } = true;

    /// <summary>
    /// Gets or sets the URI of the top-level document.
    /// </summary>
    /// <remarks>An address set before the browser is initialized is navigated to once it is.</remarks>
    public Uri? Source
    {
        get => IsInitialized ? CoreWebView2?.Source : GetValue(SourceProperty);
        set
        {
            var previous = GetValue(SourceProperty);
            SetValue(SourceProperty, value);

            // A canceled navigation leaves the address set while the browser stays where it was.
            if (previous == value && GetValue(SourceProperty) == value && Source != value)
            {
                _ = NavigateToSourceAsync(value);
            }
        }
    }

    private void OnSourceChanged(Uri? source)
    {
        // The browser reporting its own address asks for no navigation.
        if (!IsInitialized || CoreWebView2?.Source != source)
        {
            _ = NavigateToSourceAsync(source);
        }
    }

    private async Task NavigateToSourceAsync(Uri? source)
    {
        _sourcePending = false;
        bool navigated = await NavigateWhenLoadedAsync(source);
        _sourcePending = !navigated && !_disposed;
    }

    /// <summary>
    /// Gets the title of the current document.
    /// </summary>
    public string? DocumentTitle => CoreWebView2?.DocumentTitle;

    /// <summary>
    /// Gets whether the WebView can navigate backward.
    /// </summary>
    public bool CanGoBack => CoreWebView2?.CanGoBack ?? false;

    /// <summary>
    /// Gets whether the WebView can navigate forward.
    /// </summary>
    public bool CanGoForward => CoreWebView2?.CanGoForward ?? false;

    /// <summary>
    /// Gets or sets the zoom factor for the WebView.
    /// </summary>
    /// <remarks>A factor set before the browser is initialized is used once it is.</remarks>
    public double ZoomFactor
    {
        get
        {
            var controller = _controller;
            if (controller == null || controller.IsDisposed)
            {
                return GetValue(ZoomFactorProperty);
            }

            double zoomFactor = 1.0;
            controller.Object.get_ZoomFactor(ref zoomFactor);
            return zoomFactor;
        }
        set => SetValue(ZoomFactorProperty, value);
    }

    private void ApplyZoomFactor()
    {
        double zoomFactor = GetValue(ZoomFactorProperty);
        var controller = _controller;
        if (controller == null || controller.IsDisposed || ZoomFactor == zoomFactor)
        {
            return;
        }

        controller.Object.put_ZoomFactor(zoomFactor);
    }

    private void PublishDocumentTitle() => SetValue(DocumentTitlePropertyKey, DocumentTitle);

    private void PublishHistory()
    {
        SetValue(CanGoBackPropertyKey, CanGoBack);
        SetValue(CanGoForwardPropertyKey, CanGoForward);
    }

    protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        base.OnThemeChanged(oldTheme, newTheme);
    }

    protected override void OnGotFocus()
    {
        base.OnGotFocus();

        // WebView2 is hosted in a native child HWND. When this element is focused at the MewUI level,
        // transfer Win32 focus to the host so keyboard input is routed to the browser.
        if (_hostHandle != 0)
        {
            Interop.SetFocus(_hostHandle);
        }

        // If controller is ready, ask the WebView to move focus to a reasonable element.
        var controller = _controller;
        if (controller != null && !controller.IsDisposed)
        {
            try
            {
                controller.Object.MoveFocus(COREWEBVIEW2_MOVE_FOCUS_REASON.COREWEBVIEW2_MOVE_FOCUS_REASON_PROGRAMMATIC);
            }
            catch
            {
                // Best-effort: not all controller implementations expose MoveFocus.
            }
        }
    }

    protected override void OnLostFocus()
    {
        base.OnLostFocus();

        if (_hostHandle == 0)
        {
            return;
        }

        // Without returning Win32 focus, keystrokes keep reaching the browser after MewUI moves focus away.
        nint focused = Interop.GetFocus();
        bool focusInsideHost = focused == _hostHandle || Interop.IsChild(_hostHandle, focused) != 0;
        if (!focusInsideHost)
        {
            return;
        }

        if (FindVisualRoot() is Window window && window.Handle != 0)
        {
            Interop.SetFocus(window.Handle);
        }
    }

    /// <summary>Gets or sets whether this control shares one WebView2 environment with the other controls that do; throws
    /// <see cref="InvalidOperationException"/> when set after the environment is created.</summary>
    public bool UseSharedEnvironment
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            WebViewInfo.ThrowIfInitialized(_webViewInfo);
            field = value;
        }
    } = UseSharedEnvironmentDefault;

    /// <summary>Gets or sets the folder of the WebView2 runtime to use, or null for the installed runtime; throws
    /// <see cref="InvalidOperationException"/> when set after the environment is created.</summary>
    public string? BrowserExecutableFolder
    {
        get => _browserExecutableFolder;
        set
        {
            if (_browserExecutableFolder == value)
            {
                return;
            }

            WebViewInfo.ThrowIfInitialized(_webViewInfo);
            _browserExecutableFolder = value;
        }
    }

    /// <summary>Gets or sets the user data folder, or null for the default; throws <see cref="InvalidOperationException"/>
    /// when set after the environment is created.</summary>
    public string? UserDataFolder
    {
        get => _userDataFolder;
        set
        {
            if (_userDataFolder == value)
            {
                return;
            }

            WebViewInfo.ThrowIfInitialized(_webViewInfo);
            _userDataFolder = value;
        }
    }

    /// <summary>Gets or sets the environment options, or null for the defaults; throws <see cref="InvalidOperationException"/>
    /// when set after the environment is created.</summary>
    public WebViewEnvironmentOptions? Options
    {
        get => _options;
        set
        {
            if (_options == value)
            {
                return;
            }

            WebViewInfo.ThrowIfInitialized(_webViewInfo);
            _options = value;
        }
    }

    /// <summary>
    /// Gets or sets the options used when creating the WebView2 controller, or null for the defaults; throws
    /// <see cref="InvalidOperationException"/> when set after the controller is created.
    /// </summary>
    public WebViewControllerOptions? ControllerOptions
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            if (_controller != null || _loadingWebView2 != null)
            {
                throw new InvalidOperationException($"{nameof(ControllerOptions)} cannot be set after WebView2 Controller is created.");
            }

            field = value;
        }
    }

    /// <summary>
    /// Gets or sets the default background color of the WebView controller; null keeps the WebView2 default, and a
    /// translucent color throws <see cref="ArgumentException"/>.
    /// </summary>
    /// <remarks>Setting null after a color was applied does not restore the WebView2 default.</remarks>
    public Color? DefaultBackgroundColor
    {
        get => GetValue(DefaultBackgroundColorProperty);
        set => SetValue(DefaultBackgroundColorProperty, value);
    }

    private static void ThrowIfTranslucent(Color? value)
    {
        if (value is not null && value.Value.A > 0 && value.Value.A < 255)
        {
            throw new ArgumentException(
                "DefaultBackgroundColor does not support translucent colors. Use null, a fully opaque color, or a fully transparent color.",
                nameof(value));
        }
    }

    /// <summary>Gets whether the browser is initialized and not disposed.</summary>
    public bool IsInitialized => _webView2 != null && !_webView2.IsDisposed;

    /// <summary>
    /// Gets the <see cref="Controls.CoreWebView2"/> of this control; null until initialization completes.
    /// </summary>
    public CoreWebView2? CoreWebView2 { get; private set; }

    /// <summary>
    /// Gets the underlying CoreWebView2 COM object for internal use.
    /// </summary>
    internal ICoreWebView2? CoreWebView2Internal => CoreWebView2?.ComObject;

    /// <summary>
    /// Reloads the current document.
    /// </summary>
    public void Reload() => CoreWebView2?.Reload();

    /// <summary>
    /// Navigates to the previous page in the navigation history.
    /// </summary>
    public void GoBack() => CoreWebView2?.GoBack();

    /// <summary>
    /// Navigates to the next page in the navigation history.
    /// </summary>
    public void GoForward() => CoreWebView2?.GoForward();

    /// <summary>
    /// Stops any in-progress navigation.
    /// </summary>
    public void Stop() => CoreWebView2?.Stop();

    /// <summary>
    /// Maps a virtual host name to a local folder.
    /// </summary>
    /// <param name="hostName">The virtual host name.</param>
    /// <param name="folderPath">The local folder path.</param>
    /// <param name="accessKind">The resource access kind for the mapping.</param>
    public void SetVirtualHostNameToFolderMapping(
        string hostName,
        string folderPath,
        CoreWebView2HostResourceAccessKind accessKind)
    {
        _virtualHostNameToFolderMappings[hostName] = (folderPath, accessKind);
        CoreWebView2?.SetVirtualHostNameToFolderMapping(hostName, folderPath, accessKind);
    }

    /// <summary>
    /// Removes a virtual host name to folder mapping.
    /// </summary>
    /// <param name="hostName">The virtual host name.</param>
    public void ClearVirtualHostNameToFolderMapping(string hostName)
    {
        _virtualHostNameToFolderMappings.Remove(hostName);
        CoreWebView2?.ClearVirtualHostNameToFolderMapping(hostName);
    }

    /// <summary>
    /// Navigates to the specified HTML content.
    /// </summary>
    /// <param name="htmlContent">The HTML content to display.</param>
    public void NavigateToString(string htmlContent)
    {
        _ = NavigateToStringAsync(htmlContent);
    }

    /// <summary>Navigates to the HTML content once the browser is initialized, or to about:blank when it is empty.</summary>
    public async Task NavigateToStringAsync(string htmlContent)
    {
        if (_disposed)
        {
            return;
        }

        await EnsureWebView2LoadedAsync();
        var coreWebView2 = CoreWebView2;
        if (coreWebView2 == null || coreWebView2.IsDisposed)
        {
            return;
        }

        // The content replaces the address, which the browser then reports as its blank page.
        coreWebView2.Navigate("about:blank");
        if (!string.IsNullOrEmpty(htmlContent))
        {
            coreWebView2.NavigateToString(htmlContent);
        }
    }

    /// <summary>
    /// Ensures that the CoreWebView2 is initialized.
    /// </summary>
    /// <returns>A task that completes when initialization is complete.</returns>
    public Task EnsureCoreWebView2Async()
    {
        return EnsureWebView2LoadedAsync();
    }

    /// <summary>
    /// Executes JavaScript code in the WebView.
    /// </summary>
    /// <param name="script">The JavaScript code to execute.</param>
    /// <returns>The result of the script execution as a JSON string.</returns>
    public Task<string?> ExecuteScriptAsync(string script)
        => CoreWebView2?.ExecuteScriptAsync(script) ?? Task.FromResult<string?>(null);

    /// <summary>
    /// Posts a message to the web content as a JSON string.
    /// </summary>
    /// <param name="webMessageAsJson">The message to post as JSON.</param>
    public void PostWebMessageAsJson(string webMessageAsJson)
        => CoreWebView2?.PostWebMessageAsJson(webMessageAsJson);

    /// <summary>
    /// Posts a message to the web content as a string.
    /// </summary>
    /// <param name="webMessageAsString">The message to post as a string.</param>
    public void PostWebMessageAsString(string webMessageAsString)
        => CoreWebView2?.PostWebMessageAsString(webMessageAsString);

    /// <summary>Navigates to <paramref name="source"/> once the browser is initialized, or to about:blank when it is null.</summary>
    public Task NavigateAsync(Uri? source) => NavigateWhenLoadedAsync(source);

    /// <summary>Returns false when there is no browser to navigate, since the control is in no window yet or is disposed.</summary>
    private async Task<bool> NavigateWhenLoadedAsync(Uri? source)
    {
        if (_disposed)
        {
            return false;
        }

        await EnsureWebView2LoadedAsync();
        return TryNavigate(source);
    }

    private bool TryNavigate(Uri? source)
    {
        var coreWebView2 = CoreWebView2;
        if (coreWebView2 == null || coreWebView2.IsDisposed)
        {
            return false;
        }

        if (source != null)
        {
            coreWebView2.Navigate(source);
        }
        else
        {
            coreWebView2.Navigate("about:blank");
        }

        return true;
    }

    protected override Size MeasureContent(Size availableSize) => new(320, 240);

    protected override void OnParentChanged()
    {
        base.OnParentChanged();

        UpdateWebViewVisibility();
    }

    protected override void OnDpiChanged(uint oldDpi, uint newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);

        UpdateWebViewBounds();
        UpdateWebViewVisibility();
    }

    protected override void OnVisualRootChanged(Element? oldRoot, Element? newRoot)
    {
        base.OnVisualRootChanged(oldRoot, newRoot);
        UpdateWebViewVisibility();
    }

    protected override void ArrangeContent(Rect bounds)
    {
        _lastArrangedBounds = bounds;
        _ = EnsureWebView2LoadedAsync();
        UpdateWebViewBounds();
        UpdateWebViewVisibility();
    }

    protected override void OnVisibilityChanged()
    {
        base.OnVisibilityChanged();
        UpdateWebViewVisibility();
    }

    protected override void OnRender(IGraphicsContext context)
    {
        base.OnRender(context);

        if (!IsInitialized)
        {
            var message = _webViewInfo?.ErrorMessage;
            string text = string.IsNullOrWhiteSpace(message) ? "WebView2 (Win32)" : message;
            var bounds = Bounds;
            var layout = GetGraphicsFactory().TextEngine.GetOrCreateLayout(
                new TextLayoutRequest
                {
                    Text = text.AsMemory(),
                    Dpi = GetDpi(),
                    DefaultStyle = new TextRunStyle(Theme.Metrics.FontFamily, Theme.Metrics.FontSize),
                    Paragraph = new TextParagraphStyle
                    {
                        MaxWidth = bounds.Width,
                        MaxHeight = bounds.Height,
                        Alignment = TextAlignment.Center,
                        Wrapping = string.IsNullOrWhiteSpace(message) ? TextWrapping.NoWrap : TextWrapping.Wrap
                    }
                },
                TextLayoutCachePolicy.Content);
            double y = bounds.Y + Math.Max(0, (bounds.Height - layout.ContentHeight) * 0.5);
            context.Text.Draw(
                layout,
                new Point(bounds.X, y),
                new TextDrawOptions(Theme.Palette.DisabledText));
        }
    }

    protected override void OnDispose()
    {
        base.OnDispose();

        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {

            if (_navigationStarting.value != 0)
            {
                _webView2?.Object.remove_NavigationStarting(_navigationStarting);
                _navigationStarting.value = 0;
            }

            if (_navigationCompleted.value != 0)
            {
                _webView2?.Object.remove_NavigationCompleted(_navigationCompleted);
                _navigationCompleted.value = 0;
            }

            if (_frameNavigationCompleted.value != 0)
            {
                _webView2?.Object.remove_FrameNavigationCompleted(_frameNavigationCompleted);
                _frameNavigationCompleted.value = 0;
            }

            if (_documentTitleChanged.value != 0)
            {
                _webView2?.Object.remove_DocumentTitleChanged(_documentTitleChanged);
                _documentTitleChanged.value = 0;
            }

            if (_newWindowRequested.value != 0)
            {
                _webView2?.Object.remove_NewWindowRequested(_newWindowRequested);
                _newWindowRequested.value = 0;
            }

            if (_webMessageReceived.value != 0)
            {
                _webView2?.Object.remove_WebMessageReceived(_webMessageReceived);
                _webMessageReceived.value = 0;
            }

            if (_sourceChanged.value != 0)
            {
                _webView2?.Object.remove_SourceChanged(_sourceChanged);
                _sourceChanged.value = 0;
            }

            if (_contentLoading.value != 0)
            {
                _webView2?.Object.remove_ContentLoading(_contentLoading);
                _contentLoading.value = 0;
            }

            if (_zoomFactorChanged.value != 0)
            {
                _controller?.Object.remove_ZoomFactorChanged(_zoomFactorChanged);
                _zoomFactorChanged.value = 0;
            }

            if (_historyChanged.value != 0)
            {
                _webView2?.Object.remove_HistoryChanged(_historyChanged);
                _historyChanged.value = 0;
            }
        }
        catch
        {
        }

        // Close controller first, then dispose COM objects.
        // Controller owns the WebView2, so it should be released first.
        try
        {
            _controller?.Object.Close();
        }
        catch
        {
        }

        _controller?.Dispose();
        _controller = null;
        CoreWebView2?.DisposeManaged();
        CoreWebView2 = null;
        _webView2?.Dispose();
        _webView2 = null;
        PublishDocumentTitle();
        PublishHistory();

        if (_hostHandle != 0)
        {
            _hostMap.TryRemove(_hostHandle, out _);
            if (_hostWndProcPrev != 0)
            {
                Interop.SetWindowLongPtr(_hostHandle, GWLP_WNDPROC, _hostWndProcPrev);
                _hostWndProcPrev = 0;
            }

            try
            {
                Interop.DestroyWindow(_hostHandle);
            }
            catch
            {
            }
            _hostHandle = 0;
        }

        if (_webViewInfo != null)
        {
            if (_webViewInfo.IsShared)
            {
                var count = Interlocked.Decrement(ref WebViewInfo.SharedCount);
                if (count == 0)
                {
                    _webViewInfo.Dispose();
                }
            }
            else
            {
                _webViewInfo.Dispose();
            }

            _webViewInfo = null;
        }
    }

    private IComObject<ICoreWebView2Environment3>? EnsureWebView2EnvironmentLoaded()
    {
        if (_disposed)
        {
            return null;
        }

        if (_webViewInfo != null && _webViewInfo.Initialized)
        {
            return _webViewInfo.Environment;
        }

        if (UseSharedEnvironment)
        {
            WebViewInfo.Shared.EnsureEnvironment(BrowserExecutableFolder, UserDataFolder, Options);
            _webViewInfo = WebViewInfo.Shared;
            Interlocked.Increment(ref WebViewInfo.SharedCount);
            _browserExecutableFolder = WebViewInfo.Shared.BrowserExecutableFolder;
            _userDataFolder = WebViewInfo.Shared.UserDataFolder;
            _options = WebViewInfo.Shared.Options;
        }
        else
        {
            _webViewInfo = new WebViewInfo();
            _webViewInfo.EnsureEnvironment(BrowserExecutableFolder, UserDataFolder, Options);
        }

        var environment = _webViewInfo.Environment;
        if (environment != null && !environment.IsDisposed)
        {
            return environment;
        }

        return null;
    }

    private Task<IComObject<ICoreWebView2>?> EnsureWebView2LoadedAsync()
    {
        if (_disposed)
        {
            return Task.FromResult<IComObject<ICoreWebView2>?>(null);
        }

        if (_webView2 != null && !_webView2.IsDisposed)
        {
            return Task.FromResult<IComObject<ICoreWebView2>?>(_webView2);
        }

        var environment = EnsureWebView2EnvironmentLoaded();
        if (environment == null || environment.IsDisposed)
        {
            return Task.FromResult<IComObject<ICoreWebView2>?>(null);
        }

        var root = FindVisualRoot();
        if (root is not Window window || window.Handle == 0)
        {
            return Task.FromResult<IComObject<ICoreWebView2>?>(null);
        }

        EnsureHostWindow(window);
        if (_hostHandle == 0)
        {
            return Task.FromResult<IComObject<ICoreWebView2>?>(null);
        }

        if (_loadingWebView2 != null)
        {
            return _loadingWebView2;
        }

        var tcs = new TaskCompletionSource<IComObject<ICoreWebView2>?>();
        _loadingWebView2 = tcs.Task;

        var hr = environment.Object.CreateCoreWebView2Controller(
            _hostHandle,
            new CoreWebView2CreateCoreWebView2ControllerCompletedHandler((result, controller) =>
            {
                if (result.IsError)
                {
                    var ex = new InvalidOperationException($"WebView controller cannot be initialized: {result}.");
                    CoreWebView2InitializationCompleted?.Invoke(new WebViewInitializationCompletedEventArgs(false, ex));
                    tcs.TrySetException(ex);
                    _loadingWebView2 = null;
                    return;
                }

                try
                {
                    _controller = new ComObject<ICoreWebView2Controller>(controller);
                    // Apply the background before the controller becomes visible to avoid a default-background flash.
                    UpdateWebViewBackground();
                    _controller.Object.get_CoreWebView2(out var webView).ThrowOnError();


                    _webView2 = new ComObject<ICoreWebView2>(webView);
                    CoreWebView2 = new CoreWebView2(_webView2);
                    ApplyPendingVirtualHostNameToFolderMappings();
                    ApplyZoomFactor();

                    // Configure defaults.
                    _webView2.Object.get_Settings(out var settingsObj).ThrowOnError();
                    using (var settings = new ComObject<ICoreWebView2Settings3>(settingsObj))
                    {
                        settingsObj.put_IsBuiltInErrorPageEnabled(false).ThrowOnError();
                        settingsObj.put_AreDefaultContextMenusEnabled(false).ThrowOnError();
                        settingsObj.put_IsStatusBarEnabled(false).ThrowOnError();
                        settings.Object.put_AreBrowserAcceleratorKeysEnabled(false).ThrowOnError();
                    }

                    _webView2.Object.add_FrameNavigationCompleted(
                        new CoreWebView2NavigationCompletedEventHandler((_, args) =>
                            FrameNavigationCompleted?.Invoke(new WebViewNavigationCompletedEventArgs(args))),
                        ref _frameNavigationCompleted);

                    _webView2.Object.add_NavigationStarting(
                        new CoreWebView2NavigationStartingEventHandler((_, args) =>
                        {
                            var e = new WebViewNavigationStartingEventArgs(args);
                            NavigationStarting?.Invoke(e);
                            if (e.Cancel)
                            {
                                args.put_Cancel(1);
                            }
                        }),
                        ref _navigationStarting);

                    _webView2.Object.add_NavigationCompleted(
                        new CoreWebView2NavigationCompletedEventHandler((_, args) =>
                            NavigationCompleted?.Invoke(new WebViewNavigationCompletedEventArgs(args))),
                        ref _navigationCompleted);

                    _webView2.Object.add_DocumentTitleChanged(
                        new CoreWebView2DocumentTitleChangedEventHandler((sender, _) =>
                        {
                            PublishDocumentTitle();
                            sender.get_DocumentTitle(out var title);
                            try
                            {
                                DocumentTitleChanged?.Invoke(title.ToString() ?? string.Empty);
                            }
                            finally
                            {
                                Marshal.FreeCoTaskMem(title.Value);
                            }
                        }),
                        ref _documentTitleChanged);

                    _webView2.Object.add_NewWindowRequested(
                        new CoreWebView2NewWindowRequestedEventHandler((_, args) =>
                        {
                            // Handled and NewWindow are applied directly to args via their setters.
                            // This supports both sync and async (deferral) patterns.
                            var e = new WebViewNewWindowRequestedEventArgs(args);
                            NewWindowRequested?.Invoke(e);
                        }),
                        ref _newWindowRequested);

                    _webView2.Object.add_WebMessageReceived(
                        new CoreWebView2WebMessageReceivedEventHandler((_, args) =>
                            WebMessageReceived?.Invoke(new WebViewWebMessageReceivedEventArgs(args))),
                        ref _webMessageReceived);

                    _webView2.Object.add_SourceChanged(
                        new CoreWebView2SourceChangedEventHandler((_, args) =>
                        {
                            CommitTargetValue(SourceProperty, CoreWebView2?.Source);
                            SourceChanged?.Invoke(new WebViewSourceChangedEventArgs(args));
                        }),
                        ref _sourceChanged);

                    _webView2.Object.add_HistoryChanged(
                        new CoreWebView2HistoryChangedEventHandler((_, _) => PublishHistory()),
                        ref _historyChanged);

                    _webView2.Object.add_ContentLoading(
                        new CoreWebView2ContentLoadingEventHandler((_, args) =>
                            ContentLoading?.Invoke(new WebViewContentLoadingEventArgs(args))),
                        ref _contentLoading);

                    _controller.Object.add_ZoomFactorChanged(
                        new CoreWebView2ZoomFactorChangedEventHandler((_, _) =>
                        {
                            CommitTargetValue(ZoomFactorProperty, ZoomFactor);
                            ZoomFactorChanged?.Invoke();
                        }),
                        ref _zoomFactorChanged);

                    CoreWebView2InitializationCompleted?.Invoke(new WebViewInitializationCompletedEventArgs(true, null));

                    UpdateWebViewBounds();
                    UpdateWebViewVisibility();
                    if (_sourcePending)
                    {
                        _sourcePending = false;
                        TryNavigate(GetValue(SourceProperty));
                    }

                    tcs.TrySetResult(_webView2);
                }
                catch (Exception ex)
                {
                    CoreWebView2InitializationCompleted?.Invoke(new WebViewInitializationCompletedEventArgs(false, ex));
                    tcs.TrySetException(ex);
                }
                finally
                {
                    _loadingWebView2 = null;
                }
            }));

        if (hr.IsError)
        {
            tcs.TrySetException(new InvalidOperationException($"WebView controller cannot be created: {hr}."));
            _loadingWebView2 = null;
        }

        return tcs.Task;
    }

    private void UpdateWebViewBounds()
    {
        if (_disposed)
        {
            return;
        }

        var controller = _controller;
        if (controller == null || controller.IsDisposed)
        {
            return;
        }

        var root = FindVisualRoot();
        if (root is not Window window || window.Handle == 0 || window.Dpi == 0)
        {
            return;
        }

        EnsureHostWindow(window);
        if (_hostHandle == 0)
        {
            return;
        }

        var local = new Rect(0, 0, _lastArrangedBounds.Width, _lastArrangedBounds.Height);
        var inWindowDip = TranslateRect(local, window);

        var dpiScale = window.Dpi / 96.0;
        int left = LayoutRounding.RoundToPixelInt(inWindowDip.X, dpiScale);
        int top = LayoutRounding.RoundToPixelInt(inWindowDip.Y, dpiScale);
        int right = LayoutRounding.RoundToPixelInt(inWindowDip.Right, dpiScale);
        int bottom = LayoutRounding.RoundToPixelInt(inWindowDip.Bottom, dpiScale);

        int width = Math.Max(0, right - left);
        int height = Math.Max(0, bottom - top);

        Interop.SetWindowPos(
            _hostHandle,
            HWND_TOP,
            left,
            top,
            width,
            height,
            SWP_NOACTIVATE | SWP_NOOWNERZORDER);

        // Bounds are relative to the host window.
        controller.Object.put_Bounds(new RECT(0, 0, width, height)).ThrowOnError();

    }

    private void UpdateWebViewVisibility()
    {
        if (_disposed)
        {
            return;
        }

        var controller = _controller;
        if (controller == null || controller.IsDisposed)
        {
            return;
        }

        var root = FindVisualRoot();
        bool attached = root is Window window && window.Handle != 0;
        controller.Object.put_IsVisible(attached && IsVisible ? 1 : 0).ThrowOnError();

        if (_hostHandle != 0)
        {
            Interop.ShowWindow(_hostHandle, attached && IsVisible ? SW_SHOWNOACTIVATE : SW_HIDE);
        }
    }

    private void UpdateWebViewBackground()
    {
        if (_disposed || DefaultBackgroundColor is not Color color)
        {
            return;
        }

        var controller = _controller;
        if (controller == null || controller.IsDisposed)
        {
            return;
        }

        if (controller.Object is not ICoreWebView2Controller2 controller2)
        {
            throw new NotSupportedException(
                "DefaultBackgroundColor is not supported by this WebView2 controller.");
        }

        var webView2Color = new COREWEBVIEW2_COLOR()
        {
            A = color.A,
            B = color.B,
            G = color.G,
            R = color.R
        };
        controller2.put_DefaultBackgroundColor(webView2Color).ThrowOnError();
    }

    private void ApplyPendingVirtualHostNameToFolderMappings()
    {
        var coreWebView2 = CoreWebView2;
        if (coreWebView2 == null)
        {
            return;
        }

        foreach (var (hostName, (folderPath, accessKind)) in _virtualHostNameToFolderMappings)
        {
            coreWebView2.SetVirtualHostNameToFolderMapping(hostName, folderPath, accessKind);
        }
    }

    private void EnsureHostWindow(Window window)
    {
        if (_hostHandle != 0)
        {
            return;
        }

        if (window.Handle == 0)
        {
            return;
        }

        // A lightweight child window to host the WebView2 controller.
        // Use a focusable built-in window class so a click inside the WebView can naturally transfer
        // Win32 focus to the hosted browser.
        const int BS_OWNERDRAW = 0x0000000B;
        _hostHandle = Interop.CreateWindowExW(
            0,
            "BUTTON",
            string.Empty,
            WS_CHILD | WS_CLIPSIBLINGS | WS_CLIPCHILDREN | BS_OWNERDRAW,
            0,
            0,
            0,
            0,
            window.Handle,
            0,
            0,
            0);

        if (_hostHandle != 0)
        {
            _hostMap[_hostHandle] = this;
            _hostWndProcPrev = Interop.SetWindowLongPtr(_hostHandle, GWLP_WNDPROC, _hostWndProcPtr);
        }

        // Do not show here; visibility is controlled by UpdateWebViewVisibility after bounds are set.
    }

    private static nint HostWndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WM_PARENTNOTIFY && _hostMap.TryGetValue(hWnd, out var webViewFromNotify))
        {
            uint childMsg = (uint)wParam & 0xFFFF;
            if (childMsg == WM_MOUSEMOVE)
            {
                var root = webViewFromNotify.FindVisualRoot();
                if (root is Window window)
                {
                    window.ClearMouseOver();
                }
            }
            else if (childMsg == WM_LBUTTONDOWN || childMsg == WM_RBUTTONDOWN || childMsg == WM_MBUTTONDOWN)
            {
                var root = webViewFromNotify.FindVisualRoot();
                if (root is Window window)
                {
                    window.ClearMouseOver();
                    window.FocusManager.SetFocus(webViewFromNotify);
                }
            }
        }

        if (_hostMap.TryGetValue(hWnd, out var target) && target._hostWndProcPrev != 0)
        {
            return Interop.CallWindowProc(target._hostWndProcPrev, hWnd, msg, wParam, lParam);
        }

        return Interop.DefWindowProc(hWnd, msg, wParam, lParam);
    }
}
