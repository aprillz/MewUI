using System.Diagnostics;

namespace Aprillz.MewUI.Platform.Linux;

internal sealed class LinuxClipboardService : IClipboardService
{
    private static readonly object _lock = new();
    private static ClipboardBackend? _backend;
    private static string _localText = string.Empty;

    // The helper I/O captures no context, so waiting here cannot deadlock the UI thread it blocks.
    public bool TrySetText(string text) => WriteAsync(text, CancellationToken.None).GetAwaiter().GetResult();

    /// <inheritdoc/>
    public ValueTask<bool> SetTextAsync(string text, CancellationToken cancellationToken = default)
        => new(Task.Run(() => WriteAsync(text, cancellationToken), cancellationToken));

    private static async Task<bool> WriteAsync(string text, CancellationToken cancellationToken)
    {
        var backend = GetBackend();
        text ??= string.Empty;

        bool ok = backend.Kind != ClipboardBackendKind.None
            && await backend.SetTextAsync(text, cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            // Always keep an in-process fallback so copy/paste works even when no external
            // clipboard helpers are installed (or when no clipboard manager exists).
            _localText = text;
        }

        // The in-process copy never leaves this process, so it does not count as a clipboard write.
        return ok;
    }

    /// <inheritdoc/>
    public bool HasText()
    {
        // Asking the external helper costs a process launch, which a command re-evaluating on every
        // menu open cannot pay. Text this process copied is known locally; beyond that, report
        // available and let the paste itself find out.
        lock (_lock)
        {
            if (_localText.Length > 0)
            {
                return true;
            }
        }

        return GetBackend().Kind != ClipboardBackendKind.None;
    }

    public bool TryGetText(out string text)
    {
        string? result = ReadAsync(CancellationToken.None).GetAwaiter().GetResult();
        text = result ?? string.Empty;
        return result is not null;
    }

    /// <inheritdoc/>
    public ValueTask<string?> GetTextAsync(CancellationToken cancellationToken = default)
        => new(Task.Run(() => ReadAsync(cancellationToken), cancellationToken));

    private static async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        var backend = GetBackend();
        string? text = backend.Kind != ClipboardBackendKind.None
            ? await backend.GetTextAsync(cancellationToken).ConfigureAwait(false)
            : null;

        lock (_lock)
        {
            if (text is not null)
            {
                _localText = text;
                return text;
            }

            return _localText.Length > 0 ? _localText : null;
        }
    }

    private static ClipboardBackend GetBackend()
    {
        lock (_lock)
        {
            if (_backend != null)
            {
                return _backend;
            }

            // Prefer Wayland tooling when available; fall back to X11.
            // This keeps the runtime dependency surface small (external tools only when present).
            _backend =
                TryCreateWaylandBackend()
                ?? TryCreateX11Backend()
                ?? ClipboardBackend.None();
            return _backend;
        }
    }

    private static ClipboardBackend? TryCreateWaylandBackend()
    {
        var waylandDisplay = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        if (string.IsNullOrWhiteSpace(waylandDisplay))
        {
            return null;
        }

        if (ProcessHelpers.CanStart("wl-copy") && ProcessHelpers.CanStart("wl-paste"))
        {
            return ClipboardBackend.External(
                ClipboardBackendKind.WaylandWlClipboard,
                setCommand: "wl-copy",
                setArguments: string.Empty,
                getCommand: "wl-paste",
                getArguments: "--no-newline");
        }

        return null;
    }

    private static ClipboardBackend? TryCreateX11Backend()
    {
        var display = Environment.GetEnvironmentVariable("DISPLAY");
        if (string.IsNullOrWhiteSpace(display))
        {
            return null;
        }

        if (ProcessHelpers.CanStart("xclip"))
        {
            return ClipboardBackend.External(
                ClipboardBackendKind.X11Xclip,
                setCommand: "xclip",
                // No -loops cap: a clipboard manager's TARGETS query would consume the only loop and
                // kill the owner before the data request. The forked owner exits on SelectionClear.
                setArguments: "-selection clipboard -in",
                getCommand: "xclip",
                getArguments: "-selection clipboard -out");
        }

        if (ProcessHelpers.CanStart("xsel"))
        {
            return ClipboardBackend.External(
                ClipboardBackendKind.X11Xsel,
                setCommand: "xsel",
                setArguments: "--clipboard --input",
                getCommand: "xsel",
                getArguments: "--clipboard --output");
        }

        return null;
    }

    private enum ClipboardBackendKind
    {
        None = 0,
        WaylandWlClipboard = 1,
        X11Xclip = 2,
        X11Xsel = 3,
    }

    private sealed class ClipboardBackend
    {
        private const int TimeoutMs = 1500;

        private readonly string _setCommand;
        private readonly string _setArguments;
        private readonly string _getCommand;
        private readonly string _getArguments;

        public ClipboardBackendKind Kind { get; }

        private ClipboardBackend(
            ClipboardBackendKind kind,
            string setCommand,
            string setArguments,
            string getCommand,
            string getArguments)
        {
            Kind = kind;
            _setCommand = setCommand;
            _setArguments = setArguments;
            _getCommand = getCommand;
            _getArguments = getArguments;
        }

        public static ClipboardBackend None()
            => new(ClipboardBackendKind.None, string.Empty, string.Empty, string.Empty, string.Empty);

        public static ClipboardBackend External(
            ClipboardBackendKind kind,
            string setCommand,
            string setArguments,
            string getCommand,
            string getArguments)
            => new(kind, setCommand, setArguments, getCommand, getArguments);

        public async Task<bool> SetTextAsync(string text, CancellationToken cancellationToken)
        {
            // Each helper forks a background owner and exits once it holds the selection, so that exit is the result.
            string? result = await RunAsync(_setCommand, _setArguments, text, cancellationToken).ConfigureAwait(false);
            return result is not null;
        }

        public Task<string?> GetTextAsync(CancellationToken cancellationToken)
            => RunAsync(_getCommand, _getArguments, input: null, cancellationToken);

        /// <summary>
        /// Runs a helper, feeding it <paramref name="input"/> or collecting its output when that is null; returns null
        /// when it fails or does not finish in time.
        /// </summary>
        private static async Task<string?> RunAsync(string command, string arguments, string? input, CancellationToken cancellationToken)
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = command,
                    Arguments = arguments,
                    RedirectStandardInput = input is not null,
                    RedirectStandardOutput = input is null,
                    RedirectStandardError = false,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                },
            };

            bool started = false;
            try
            {
                started = process.Start();
                if (!started)
                {
                    return null;
                }

                // A read or write on the pipe may ignore cancellation, so the wait is what the limit applies to.
                return await TransferAsync(process, input)
                    .WaitAsync(TimeSpan.FromMilliseconds(TimeoutMs), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (started)
                {
                    TryKill(process);
                }

                if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                return null;
            }
        }

        private static async Task<string?> TransferAsync(Process process, string? input)
        {
            string output = string.Empty;
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(input).ConfigureAwait(false);
                process.StandardInput.Close();
            }
            else
            {
                output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            }

            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode == 0 ? output : null;
        }

        private static void TryKill(Process process)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
            }
        }
    }

    private static class ProcessHelpers
    {
        public static bool CanStart(string fileName)
        {
            try
            {
                // On Linux, PATH lookup happens in Process.Start itself; this probes availability cheaply.
                using var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = fileName,
                        Arguments = "--version",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    },
                };

                if (!process.Start())
                {
                    return false;
                }

                process.WaitForExit(400);
                return true;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is FileNotFoundException || ex is DirectoryNotFoundException)
            {
                return false;
            }
            catch
            {
                // If the process exists but errors (no display etc.), we still treat it as "available".
                return true;
            }
        }
    }
}
