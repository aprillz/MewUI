namespace Aprillz.MewUI.Platform.Linux.X11;

/// <summary>
/// The clipboard contract over an X selection. Calls from other threads run on the UI thread, and without a running
/// host they go to <paramref name="fallback"/>.
/// </summary>
internal sealed class X11SelectionService(
    X11PlatformHost host,
    Func<X11SelectionManager, X11SelectionManager.Selection> select,
    bool allowCurrentTime,
    IClipboardService? fallback) : IClipboardService
{
    public bool TrySetText(string text)
    {
        text ??= string.Empty;
        return OnUIThread(selection => selection.TryOwn(text, allowCurrentTime), () => fallback?.TrySetText(text) == true);
    }

    public bool TryGetText(out string text)
    {
        string? result = OnUIThread(selection => selection.Read(),
            () => fallback is not null && fallback.TryGetText(out string fallbackText) ? fallbackText : null);
        text = result ?? string.Empty;
        return result is not null;
    }

    // Whether another process offers text rather than something else takes a round trip to it, so an owner is enough.
    public bool HasText()
        => OnUIThread(selection => selection.IsOwned ? selection.OwnedText.Length > 0 : selection.HasOwner,
            () => fallback?.HasText() == true);

    public ValueTask<string?> GetTextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (host.Selections is not X11SelectionManager manager)
        {
            return fallback?.GetTextAsync(cancellationToken) ?? ValueTask.FromResult<string?>(null);
        }

        if (host.IsOnUIThread)
        {
            return new ValueTask<string?>(select(manager).ReadAsync().WaitAsync(cancellationToken));
        }

        // The read completes inside the event loop, where a continuation of another thread must not run.
        var read = OnUIThread(selection => selection.ReadAsync(), () => Task.FromResult<string?>(null))
            .ContinueWith(static task => task.Result, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        return new ValueTask<string?>(read.WaitAsync(cancellationToken));
    }

    private TResult OnUIThread<TResult>(Func<X11SelectionManager.Selection, TResult> action, Func<TResult> withoutHost)
    {
        if (host.Selections is not X11SelectionManager manager)
        {
            return withoutHost();
        }

        if (host.IsOnUIThread)
        {
            return action(select(manager));
        }

        TResult result = default!;
        host.InvokeOnUIThread(() => result = action(select(manager)));
        return result;
    }
}
