using System.Runtime.InteropServices;
using System.Text;

using Aprillz.MewUI.Native;

using NativeX11 = Aprillz.MewUI.Native.X11;

namespace Aprillz.MewUI.Platform.Linux.X11;

/// <summary>
/// Owns and reads X selections as text over the host's own connection, through one hidden window. Used on the UI thread.
/// </summary>
internal sealed unsafe class X11SelectionManager : IDisposable
{
    private const int DESTROY_NOTIFY = 17;
    private const int PROPERTY_NOTIFY = 28;
    private const int SELECTION_CLEAR = 29;
    private const int SELECTION_REQUEST = 30;
    private const int SELECTION_NOTIFY = 31;
    private const int PROPERTY_NEW_VALUE = 0;
    private const int PROPERTY_DELETED = 1;
    private const int PROP_MODE_REPLACE = 0;
    private const int PROP_MODE_APPEND = 2;

    private const int READ_TIMEOUT_MS = 2000;
    private const int SEND_TIMEOUT_MS = 10000;
    private const int MAX_CHUNK_BYTES = 256 * 1024;
    private const int REQUEST_OVERHEAD_BYTES = 256;
    private const int PROPERTY_NAME_COUNT = 8;

    private readonly nint _display;
    private readonly nint _window;
    private readonly int _chunkBytes;
    private readonly Action<TimeSpan, Action> _schedule;
    private readonly Func<nint, bool> _isOwnWindow;
    private readonly Selection _primary;
    private readonly Selection _clipboard;
    private readonly List<OutgoingTransfer> _transfers = new();

    private readonly nint _atomTargets;
    private readonly nint _atomTimestamp;
    private readonly nint _atomMultiple;
    private readonly nint _atomAtomPair;
    private readonly nint _atomIncr;
    private readonly nint _atomUtf8;
    private readonly nint _atomTextPlainUtf8;
    private readonly nint _atomTextPlain;
    private readonly nint _atomText;
    private readonly nint _atomTimeProbe;

    public X11SelectionManager(nint display, nint rootWindow, Action<TimeSpan, Action> schedule, Func<nint, bool> isOwnWindow)
    {
        _display = display;
        _schedule = schedule;
        _isOwnWindow = isOwnWindow;
        _window = NativeX11.XCreateSimpleWindow(display, rootWindow, -10, -10, 1, 1, 0, 0, 0);
        NativeX11.XSelectInput(display, _window, (nint)X11EventMask.PropertyChangeMask);

        // Both limits count four-byte units; the extended one is 0 without the BIG-REQUESTS extension.
        long units = Math.Max((long)NativeX11.XExtendedMaxRequestSize(display), (long)NativeX11.XMaxRequestSize(display));
        _chunkBytes = (int)Math.Clamp(units * 4 - REQUEST_OVERHEAD_BYTES, 4096, MAX_CHUNK_BYTES);

        _atomTargets = Atom("TARGETS");
        _atomTimestamp = Atom("TIMESTAMP");
        _atomMultiple = Atom("MULTIPLE");
        _atomAtomPair = Atom("ATOM_PAIR");
        _atomIncr = Atom("INCR");
        _atomUtf8 = Atom("UTF8_STRING");
        _atomTextPlainUtf8 = Atom("text/plain;charset=utf-8");
        _atomTextPlain = Atom("text/plain");
        _atomText = Atom("TEXT");
        _atomTimeProbe = Atom("MEWUI_SELECTION_TIME");

        _primary = new Selection(this, "PRIMARY");
        _clipboard = new Selection(this, "CLIPBOARD");
    }

    /// <summary>The server time of the last input event, which selection requests are stamped with.</summary>
    public nint LastInputTime { get; set; }

    public Selection Primary => _primary;

    public Selection Clipboard => _clipboard;

    private nint Atom(string name) => NativeX11.XInternAtom(_display, name, false);

    /// <summary>Handles an event that belongs to a selection; returns false when the event is not one.</summary>
    public bool ProcessEvent(in XEvent ev)
    {
        switch (ev.type)
        {
            case SELECTION_REQUEST when ev.xselectionrequest.owner == _window:
                HandleRequest(ev.xselectionrequest);
                return true;

            case SELECTION_CLEAR when ev.xselectionclear.window == _window:
                Find(ev.xselectionclear.selection)?.HandleClear();
                return true;

            case SELECTION_NOTIFY when ev.xselection.requestor == _window:
                Find(ev.xselection.selection)?.HandleNotify(ev.xselection);
                return true;

            case PROPERTY_NOTIFY when ev.xproperty.window == _window:
                if (ev.xproperty.state == PROPERTY_NEW_VALUE)
                {
                    _primary.HandlePropertyChanged(ev.xproperty.atom);
                    _clipboard.HandlePropertyChanged(ev.xproperty.atom);
                }
                return true;

            case PROPERTY_NOTIFY when ev.xproperty.state == PROPERTY_DELETED:
                return ContinueTransfer(ev.xproperty.window, ev.xproperty.atom);

            case DESTROY_NOTIFY:
                nint destroyed = ev.xdestroywindow.window;
                return _transfers.RemoveAll(transfer => transfer.Requestor == destroyed) > 0;

            default:
                return false;
        }
    }

    public void Dispose()
    {
        _primary.CancelRead();
        _clipboard.CancelRead();
        _transfers.Clear();
        NativeX11.XDestroyWindow(_display, _window);
    }

    /// <summary>
    /// Asks a clipboard manager to keep the clipboard text after this process ends; returns false when none took it.
    /// </summary>
    public bool TrySaveClipboard()
    {
        nint manager = Atom("CLIPBOARD_MANAGER");
        if (NativeX11.XGetSelectionOwner(_display, manager) == 0)
        {
            return false;
        }

        nint saveTargets = Atom("SAVE_TARGETS");
        nint property = Atom("MEWUI_SAVE_TARGETS");
        nint target = _atomUtf8;
        NativeX11.XChangeProperty(_display, _window, property, XA_ATOM, 32, PROP_MODE_REPLACE, (nint)(&target), 1);
        _ = NativeX11.XConvertSelection(_display, manager, saveTargets, property, _window, _clipboard.OwnedSince);
        NativeX11.XFlush(_display);

        bool? saved = null;
        PumpUntil(() => saved is not null || !_clipboard.IsOwned, READ_TIMEOUT_MS, (in XEvent ev) =>
        {
            if (ev.type == SELECTION_NOTIFY && ev.xselection.selection == manager)
            {
                saved = ev.xselection.property != 0;
            }
        });
        return saved == true || !_clipboard.IsOwned;
    }

    private const int XA_ATOM = 4;
    private const int XA_INTEGER = 19;
    private const int XA_STRING = 31;

    private delegate void EventObserver(in XEvent ev);

    /// <summary>Handles selection events alone, leaving the others queued, until the condition holds or the wait stalls.</summary>
    private void PumpUntil(Func<bool> isDone, int timeoutMs, EventObserver? observer = null)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (!isDone() && Environment.TickCount64 < deadline)
        {
            bool any = false;
            foreach (int type in (ReadOnlySpan<int>)[SELECTION_REQUEST, SELECTION_CLEAR, PROPERTY_NOTIFY, SELECTION_NOTIFY])
            {
                while (NativeX11.XCheckTypedWindowEvent(_display, _window, type, out var ev))
                {
                    any = true;
                    observer?.Invoke(in ev);
                    ProcessEvent(in ev);
                }
            }

            foreach (var transfer in _transfers.ToArray())
            {
                while (NativeX11.XCheckTypedWindowEvent(_display, transfer.Requestor, PROPERTY_NOTIFY, out var ev))
                {
                    any = true;
                    ProcessEvent(in ev);
                }
            }

            if (any)
            {
                // Incremental transfers have no overall limit, only one between their parts.
                deadline = Environment.TickCount64 + timeoutMs;
            }
            else
            {
                Thread.Sleep(1);
            }
        }
    }

    private Selection? Find(nint atom)
        => atom == _primary.Atom ? _primary : atom == _clipboard.Atom ? _clipboard : null;

    /// <summary>Reads the server's current time, for a request no input event stands behind.</summary>
    private nint ReadServerTime()
    {
        NativeX11.XChangeProperty(_display, _window, _atomTimeProbe, XA_INTEGER, 32, PROP_MODE_APPEND, 0, 0);
        NativeX11.XFlush(_display);
        nint time = 0;
        PumpUntil(() => time != 0, READ_TIMEOUT_MS, (in XEvent ev) =>
        {
            if (ev.type == PROPERTY_NOTIFY && ev.xproperty.atom == _atomTimeProbe)
            {
                time = (nint)ev.xproperty.time;
            }
        });
        return time;
    }

    private void HandleRequest(in XSelectionRequestEvent request)
    {
        // Clients that predate the property argument leave it empty and expect the target's name.
        nint property = request.property != 0 ? request.property : request.target;
        var selection = Find(request.selection);
        bool converted = selection is not null
            && selection.IsOwned
            && !IsBefore(request.time, selection.OwnedSince)
            && (request.target == _atomMultiple
                ? request.property != 0 && ConvertMultiple(selection, request.requestor, property)
                : Convert(selection, request.requestor, request.target, property));

        XEvent reply = default;
        reply.xselection.type = SELECTION_NOTIFY;
        reply.xselection.display = _display;
        reply.xselection.requestor = request.requestor;
        reply.xselection.selection = request.selection;
        reply.xselection.target = request.target;
        reply.xselection.property = converted ? property : 0;
        reply.xselection.time = request.time;
        _ = NativeX11.XSendEvent(_display, request.requestor, false, 0, ref reply);
        NativeX11.XFlush(_display);
    }

    // Server times are 32-bit milliseconds that wrap; 0 stands for the current time.
    private static bool IsBefore(nint time, nint reference)
        => time != 0 && reference != 0 && unchecked((int)((uint)time - (uint)reference)) < 0;

    private bool ConvertMultiple(Selection selection, nint requestor, nint property)
    {
        nint[]? pairs = ReadAtoms(requestor, property);
        if (pairs is null)
        {
            return false;
        }

        for (int index = 0; index + 1 < pairs.Length; index += 2)
        {
            if (pairs[index] == _atomMultiple
                || pairs[index + 1] == 0
                || !Convert(selection, requestor, pairs[index], pairs[index + 1]))
            {
                pairs[index + 1] = 0;
            }
        }

        WriteItems(requestor, property, _atomAtomPair, pairs);
        return true;
    }

    private bool Convert(Selection selection, nint requestor, nint target, nint property)
    {
        if (target == _atomTargets)
        {
            WriteItems(requestor, property, XA_ATOM,
            [
                _atomTargets, _atomTimestamp, _atomMultiple, _atomUtf8, _atomTextPlainUtf8, _atomTextPlain, XA_STRING, _atomText,
            ]);
            return true;
        }

        if (target == _atomTimestamp)
        {
            WriteItems(requestor, property, XA_INTEGER, [selection.OwnedSince]);
            return true;
        }

        if (target == XA_STRING)
        {
            return WriteText(requestor, property, XA_STRING, Encoding.Latin1.GetBytes(selection.OwnedText));
        }

        if (target == _atomUtf8 || target == _atomTextPlainUtf8 || target == _atomTextPlain || target == _atomText)
        {
            return WriteText(requestor, property, target == _atomText ? _atomUtf8 : target, Encoding.UTF8.GetBytes(selection.OwnedText));
        }

        return false;
    }

    // Xlib takes and returns 32-bit items as C longs.
    private void WriteItems(nint window, nint property, nint type, nint[] items)
    {
        fixed (nint* data = items)
        {
            NativeX11.XChangeProperty(_display, window, property, type, 32, PROP_MODE_REPLACE, (nint)data, items.Length);
        }
    }

    private void WriteBytes(nint window, nint property, nint type, ReadOnlySpan<byte> bytes)
    {
        fixed (byte* data = bytes)
        {
            NativeX11.XChangeProperty(_display, window, property, type, 8, PROP_MODE_REPLACE, (nint)data, bytes.Length);
        }
    }

    private bool WriteText(nint requestor, nint property, nint type, byte[] bytes)
    {
        if (bytes.Length <= _chunkBytes)
        {
            WriteBytes(requestor, property, type, bytes);
            return true;
        }

        // Watching the requestor replaces this client's event mask on it, which would cut off a window of our own.
        if (_isOwnWindow(requestor))
        {
            return false;
        }

        _transfers.RemoveAll(transfer => transfer.Requestor == requestor && transfer.Property == property);
        var outgoing = new OutgoingTransfer(requestor, property, type, bytes);
        _transfers.Add(outgoing);
        NativeX11.XSelectInput(_display, requestor, (nint)(X11EventMask.PropertyChangeMask | X11EventMask.StructureNotifyMask));
        WriteItems(requestor, property, _atomIncr, [bytes.Length]);
        WatchTransfer(outgoing);
        return true;
    }

    private bool ContinueTransfer(nint requestor, nint property)
    {
        var transfer = _transfers.Find(candidate => candidate.Requestor == requestor && candidate.Property == property);
        if (transfer is null)
        {
            return false;
        }

        int count = Math.Min(_chunkBytes, transfer.Bytes.Length - transfer.Offset);
        WriteBytes(requestor, property, transfer.Type, transfer.Bytes.AsSpan(transfer.Offset, count));
        transfer.Offset += count;
        transfer.LastProgress = Environment.TickCount64;
        if (count == 0)
        {
            // The empty part just written is what ends the transfer.
            EndTransfer(transfer);
        }

        NativeX11.XFlush(_display);
        return true;
    }

    private void EndTransfer(OutgoingTransfer transfer)
    {
        if (_transfers.Remove(transfer) && !_transfers.Exists(other => other.Requestor == transfer.Requestor))
        {
            NativeX11.XSelectInput(_display, transfer.Requestor, 0);
        }
    }

    private void WatchTransfer(OutgoingTransfer transfer)
    {
        _schedule(TimeSpan.FromMilliseconds(SEND_TIMEOUT_MS), () =>
        {
            if (!_transfers.Contains(transfer))
            {
                return;
            }

            if (Environment.TickCount64 - transfer.LastProgress >= SEND_TIMEOUT_MS)
            {
                EndTransfer(transfer);
            }
            else
            {
                WatchTransfer(transfer);
            }
        });
    }

    private nint[]? ReadAtoms(nint window, nint property)
    {
        int status = NativeX11.XGetWindowProperty(_display, window, property, 0, int.MaxValue / 4, false, 0,
            out _, out int format, out nuint count, out _, out nint data);
        try
        {
            return status == 0 && data != 0 && format == 32
                ? new ReadOnlySpan<nint>((void*)data, checked((int)count)).ToArray()
                : null;
        }
        finally
        {
            if (data != 0)
            {
                NativeX11.XFree(data);
            }
        }
    }

    /// <summary>
    /// Reads and deletes a property holding bytes, which for an incremental transfer also asks for the next part.
    /// </summary>
    internal static byte[]? TakeBytes(nint display, nint window, nint property, out nint type)
    {
        int status = NativeX11.XGetWindowProperty(display, window, property, 0, int.MaxValue / 4, true, 0,
            out type, out int format, out nuint count, out _, out nint data);
        try
        {
            if (status != 0 || type == 0)
            {
                return null;
            }

            return format == 8 && data != 0 ? new ReadOnlySpan<byte>((void*)data, checked((int)count)).ToArray() : [];
        }
        finally
        {
            if (data != 0)
            {
                NativeX11.XFree(data);
            }
        }
    }

    private sealed class OutgoingTransfer(nint requestor, nint property, nint type, byte[] bytes)
    {
        public nint Requestor { get; } = requestor;

        public nint Property { get; } = property;

        public nint Type { get; } = type;

        public byte[] Bytes { get; } = bytes;

        public int Offset { get; set; }

        public long LastProgress { get; set; } = Environment.TickCount64;
    }

    /// <summary>One selection: the text this process offers through it, and reads of what another process offers.</summary>
    internal sealed class Selection
    {
        private readonly X11SelectionManager _manager;
        private readonly string _name;
        private readonly nint[] _properties = new nint[PROPERTY_NAME_COUNT];
        private int _nextProperty;
        private PendingRead? _read;

        public Selection(X11SelectionManager manager, string name)
        {
            _manager = manager;
            Atom = manager.Atom(name);
            _name = name;
        }

        public nint Atom { get; }

        public bool IsOwned { get; private set; }

        public string OwnedText { get; private set; } = string.Empty;

        /// <summary>The server time ownership was taken at.</summary>
        public nint OwnedSince { get; private set; }

        public bool HasOwner => IsOwned || NativeX11.XGetSelectionOwner(_manager._display, Atom) != 0;

        /// <summary>Offers <paramref name="text"/> as of the last input event, or as of now when that is allowed and needed.</summary>
        public bool TryOwn(string text, bool allowCurrentTime)
        {
            nint time = _manager.LastInputTime;
            if (time == 0 || !Claim(time))
            {
                // The server refuses a time older than the current owner's, as with a copy no recent input started.
                time = allowCurrentTime ? _manager.ReadServerTime() : 0;
                if (time == 0 || !Claim(time))
                {
                    return false;
                }
            }

            IsOwned = true;
            OwnedText = text;
            OwnedSince = time;
            return true;
        }

        private bool Claim(nint time)
        {
            NativeX11.XSetSelectionOwner(_manager._display, Atom, _manager._window, time);
            if (NativeX11.XGetSelectionOwner(_manager._display, Atom) != _manager._window)
            {
                return false;
            }

            // A refused claim leaves an earlier one of ours in place, still stamped with its own later time.
            return !IsOwned || !IsBefore(time, OwnedSince);
        }

        public void HandleClear()
        {
            // The event may predate a claim made since, so the server is asked who owns the selection now.
            if (NativeX11.XGetSelectionOwner(_manager._display, Atom) != _manager._window)
            {
                IsOwned = false;
                OwnedText = string.Empty;
            }
        }

        /// <summary>Reads the text; the result is null when nobody offers any or the owner does not answer.</summary>
        public Task<string?> ReadAsync()
        {
            if (IsOwned)
            {
                return Task.FromResult<string?>(OwnedText);
            }

            if (_read is not null)
            {
                return _read.Completion.Task;
            }

            if (!HasOwner)
            {
                return Task.FromResult<string?>(null);
            }

            var read = new PendingRead([_manager._atomUtf8, _manager._atomTextPlainUtf8, XA_STRING]);
            _read = read;
            Request(read);
            Watch(read);
            return read.Completion.Task;
        }

        /// <summary>Reads the text while handling nothing but selection events.</summary>
        public string? Read()
        {
            var pending = ReadAsync();
            if (!pending.IsCompleted)
            {
                _manager.PumpUntil(() => pending.IsCompleted, READ_TIMEOUT_MS);
                CancelRead();
            }

            return pending.Result;
        }

        public void CancelRead() => Finish(null);

        private void Finish(string? text)
        {
            var read = _read;
            _read = null;
            read?.Completion.SetResult(text);
        }

        private void Request(PendingRead read)
        {
            // A late answer to an abandoned request then lands in a property nobody waits on.
            ref nint property = ref _properties[_nextProperty];
            if (property == 0)
            {
                property = _manager.Atom($"MEWUI_{_name}_{_nextProperty}");
            }

            read.Property = property;
            _nextProperty = (_nextProperty + 1) % _properties.Length;
            read.LastProgress = Environment.TickCount64;
            NativeX11.XDeleteProperty(_manager._display, _manager._window, read.Property);
            _ = NativeX11.XConvertSelection(_manager._display, Atom, read.Targets[read.TargetIndex], read.Property, _manager._window,
                _manager.LastInputTime);
            NativeX11.XFlush(_manager._display);
        }

        private void Watch(PendingRead read)
        {
            long remaining = Math.Max(1, READ_TIMEOUT_MS - (Environment.TickCount64 - read.LastProgress));
            _manager._schedule(TimeSpan.FromMilliseconds(remaining), () =>
            {
                if (!ReferenceEquals(_read, read))
                {
                    return;
                }

                if (Environment.TickCount64 - read.LastProgress >= READ_TIMEOUT_MS)
                {
                    Finish(null);
                }
                else
                {
                    Watch(read);
                }
            });
        }

        public void HandleNotify(in XSelectionEvent notify)
        {
            var read = _read;
            if (read is null || read.Incoming is not null || notify.target != read.Targets[read.TargetIndex])
            {
                return;
            }

            if (notify.property == 0)
            {
                read.TargetIndex++;
                if (read.TargetIndex < read.Targets.Length)
                {
                    Request(read);
                }
                else
                {
                    Finish(null);
                }
                return;
            }

            if (notify.property != read.Property)
            {
                return;
            }

            read.LastProgress = Environment.TickCount64;
            byte[]? bytes = TakeBytes(_manager._display, _manager._window, read.Property, out nint type);
            if (type == _manager._atomIncr)
            {
                read.Incoming = new MemoryStream();
                NativeX11.XFlush(_manager._display);
            }
            else
            {
                Finish(bytes is null ? null : Decode(bytes, type));
            }
        }

        public void HandlePropertyChanged(nint property)
        {
            var read = _read;
            if (read?.Incoming is null || property != read.Property)
            {
                return;
            }

            byte[]? bytes = TakeBytes(_manager._display, _manager._window, property, out nint type);
            if (bytes is null)
            {
                return;
            }

            read.LastProgress = Environment.TickCount64;
            NativeX11.XFlush(_manager._display);
            if (bytes.Length > 0)
            {
                read.Incoming.Write(bytes);
            }
            else
            {
                Finish(Decode(read.Incoming.ToArray(), read.Targets[read.TargetIndex]));
            }
        }

        private static string Decode(byte[] bytes, nint type)
            => (type == XA_STRING ? Encoding.Latin1 : Encoding.UTF8).GetString(bytes);

        private sealed class PendingRead(nint[] targets)
        {
            public nint[] Targets { get; } = targets;

            public int TargetIndex { get; set; }

            public nint Property { get; set; }

            public long LastProgress { get; set; }

            // Set once the owner announced an incremental transfer.
            public MemoryStream? Incoming { get; set; }

            public TaskCompletionSource<string?> Completion { get; } = new();
        }
    }
}
