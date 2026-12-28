using System.Runtime.InteropServices;

using Aprillz.MewUI.Native.Structs;

namespace Aprillz.MewUI.Native;

internal static partial class User32
{
    private const string LibraryName = "user32.dll";

    // Keep frame calls bound across tier changes. Resolving imports again can allocate the DLL name.
    private static unsafe class FrameFunctions
    {
        private static readonly nint _library = NativeLibrary.Load(LibraryName, typeof(User32).Assembly, DllImportSearchPath.System32);
        internal static readonly delegate* unmanaged<nint, nint> GetDC =
            (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(_library, nameof(GetDC));
        internal static readonly delegate* unmanaged<nint, nint, int> ReleaseDC =
            (delegate* unmanaged<nint, nint, int>)NativeLibrary.GetExport(_library, nameof(ReleaseDC));
        internal static readonly delegate* unmanaged<MSG*, nint, uint, uint, uint, int> Peek =
            (delegate* unmanaged<MSG*, nint, uint, uint, uint, int>)NativeLibrary.GetExport(_library, "PeekMessageW");
        internal static readonly delegate* unmanaged<MSG*, int> Translate =
            (delegate* unmanaged<MSG*, int>)NativeLibrary.GetExport(_library, "TranslateMessage");
        internal static readonly delegate* unmanaged<MSG*, nint> Dispatch =
            (delegate* unmanaged<MSG*, nint>)NativeLibrary.GetExport(_library, "DispatchMessageW");
        internal static readonly delegate* unmanaged<nint, uint, nint, nint, int> Post =
            (delegate* unmanaged<nint, uint, nint, nint, int>)NativeLibrary.GetExport(_library, "PostMessageW");
    }

    #region Window Class

    [LibraryImport(LibraryName, EntryPoint = "RegisterClassExW", SetLastError = true)]
    public static partial ushort RegisterClassEx(ref WNDCLASSEX lpWndClass);

    [LibraryImport(LibraryName, EntryPoint = "UnregisterClassW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterClass(string lpClassName, nint hInstance);

    #endregion

    #region Window Creation and Management

    [LibraryImport(LibraryName, EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWindowEx(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        nint hWndParent,
        nint hMenu,
        nint hInstance,
        nint lpParam);

    [LibraryImport(LibraryName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyWindow(nint hWnd);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UpdateWindow(nint hWnd);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindow(nint hWnd);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindowVisible(nint hWnd);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(nint hWnd);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnableWindow(nint hWnd, [MarshalAs(UnmanagedType.Bool)] bool bEnable);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint hWnd);

    #endregion

    #region Window Properties

    [LibraryImport(LibraryName, EntryPoint = "SetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowText(nint hWnd, string lpString);

    [LibraryImport(LibraryName, EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int GetWindowText(nint hWnd, [Out] char[] lpString, int nMaxCount);

    [LibraryImport(LibraryName, EntryPoint = "GetWindowTextLengthW")]
    public static partial int GetWindowTextLength(nint hWnd);

    [LibraryImport(LibraryName, EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtrW(nint hWnd, int nIndex);

    [LibraryImport(LibraryName, EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtrW(nint hWnd, int nIndex, nint dwNewLong);

    [LibraryImport(LibraryName, EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLongW(nint hWnd, int nIndex);

    [LibraryImport(LibraryName, EntryPoint = "SetWindowLongW")]
    private static partial int SetWindowLongW(nint hWnd, int nIndex, int dwNewLong);

    public static nint GetWindowLongPtr(nint hWnd, int nIndex)
        => nint.Size == 8 ? GetWindowLongPtrW(hWnd, nIndex) : (nint)GetWindowLongW(hWnd, nIndex);

    public static nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong)
        => nint.Size == 8 ? SetWindowLongPtrW(hWnd, nIndex, dwNewLong) : (nint)SetWindowLongW(hWnd, nIndex, (int)dwNewLong);

    [LibraryImport(LibraryName)]
    public static partial nint GetSystemMenu(nint hWnd, [MarshalAs(UnmanagedType.Bool)] bool bRevert);

    [LibraryImport(LibraryName)]
    public static partial int EnableMenuItem(nint hMenu, uint uIDEnableItem, uint uEnable);

    #endregion

    #region Layered Windows

    [LibraryImport(LibraryName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetLayeredWindowAttributes(nint hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [LibraryImport(LibraryName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UpdateLayeredWindow(
        nint hwnd,
        nint hdcDst,
        ref POINT pptDst,
        ref SIZE psize,
        nint hdcSrc,
        ref POINT pptSrc,
        uint crKey,
        ref BLENDFUNCTION pblend,
        uint dwFlags);

    #endregion

    #region Window Position and Size

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool MoveWindow(nint hWnd, int x, int y, int nWidth, int nHeight, [MarshalAs(UnmanagedType.Bool)] bool bRepaint);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(nint hWnd, out RECT lpRect);

    [LibraryImport(LibraryName)]
    public static partial nint MonitorFromWindow(nint hWnd, uint dwFlags);

    [LibraryImport(LibraryName)]
    public static partial nint MonitorFromPoint(POINT pt, uint dwFlags);

    [LibraryImport(LibraryName, EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfo(nint hMonitor, ref MONITORINFO lpmi);

    [LibraryImport(LibraryName, EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfoEx(nint hMonitor, ref MONITORINFOEX lpmi);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetClientRect(nint hWnd, out RECT lpRect);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ClientToScreen(nint hWnd, ref POINT lpPoint);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ScreenToClient(nint hWnd, ref POINT lpPoint);

    [LibraryImport(LibraryName)]
    public static partial nint GetAncestor(nint hWnd, uint gaFlags);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AdjustWindowRectEx(ref RECT lpRect, uint dwStyle, [MarshalAs(UnmanagedType.Bool)] bool bMenu, uint dwExStyle);

    [LibraryImport(LibraryName, EntryPoint = "AdjustWindowRectExForDpi")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AdjustWindowRectExForDpi(ref RECT lpRect, uint dwStyle, [MarshalAs(UnmanagedType.Bool)] bool bMenu, uint dwExStyle, uint dpi);

    #endregion

    #region Message Loop

    [LibraryImport(LibraryName, EntryPoint = "GetMessageW")]
    public static partial int GetMessage(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [LibraryImport(LibraryName, EntryPoint = "MsgWaitForMultipleObjectsEx")]
    public static unsafe partial uint MsgWaitForMultipleObjectsEx(uint nCount, nint* pHandles, uint dwMilliseconds, uint dwWakeMask, uint dwFlags);

    public static unsafe bool PeekMessage(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg)
    {
        fixed (MSG* message = &lpMsg)
        {
            return FrameFunctions.Peek(message, hWnd, wMsgFilterMin, wMsgFilterMax, wRemoveMsg) != 0;
        }
    }

    public static unsafe bool TranslateMessage(ref MSG lpMsg)
    {
        fixed (MSG* message = &lpMsg)
        {
            return FrameFunctions.Translate(message) != 0;
        }
    }

    public static unsafe nint DispatchMessage(ref MSG lpMsg)
    {
        fixed (MSG* message = &lpMsg)
        {
            return FrameFunctions.Dispatch(message);
        }
    }

    [LibraryImport(LibraryName, EntryPoint = "SendMessageW")]
    public static partial nint SendMessage(nint hWnd, uint Msg, nint wParam, nint lParam);

    public static unsafe bool PostMessage(nint hWnd, uint Msg, nint wParam, nint lParam)
        => FrameFunctions.Post(hWnd, Msg, wParam, lParam) != 0;

    [LibraryImport(LibraryName)]
    public static partial void PostQuitMessage(int nExitCode);

    [LibraryImport(LibraryName, EntryPoint = "DefWindowProcW")]
    public static partial nint DefWindowProc(nint hWnd, uint uMsg, nint wParam, nint lParam);

    #endregion

    #region Painting

    [LibraryImport(LibraryName)]
    public static partial nint BeginPaint(nint hWnd, out PAINTSTRUCT lpPaint);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EndPaint(nint hWnd, ref PAINTSTRUCT lpPaint);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool InvalidateRect(nint hWnd, nint lpRect, [MarshalAs(UnmanagedType.Bool)] bool bErase);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool InvalidateRect(nint hWnd, ref RECT lpRect, [MarshalAs(UnmanagedType.Bool)] bool bErase);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ValidateRect(nint hWnd, nint lpRect);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RedrawWindow(nint hWnd, nint lprcUpdate, nint hrgnUpdate, uint flags);

    public static unsafe nint GetDC(nint hWnd) => FrameFunctions.GetDC(hWnd);

    public static unsafe int ReleaseDC(nint hWnd, nint hDC) => FrameFunctions.ReleaseDC(hWnd, hDC);

    #endregion

    #region Focus and Capture

    [LibraryImport(LibraryName)]
    public static partial nint SetFocus(nint hWnd);

    [LibraryImport(LibraryName)]
    public static partial nint GetFocus();

    [LibraryImport(LibraryName)]
    public static partial nint GetForegroundWindow();

    [LibraryImport(LibraryName)]
    public static partial nint SetCapture(nint hWnd);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReleaseCapture();

    [LibraryImport(LibraryName)]
    public static partial nint GetCapture();

    #endregion

    #region Icon

    [LibraryImport(LibraryName, EntryPoint = "LoadIconW")]
    public static partial nint LoadIcon(nint hInstance, nint lpIconName);

    #endregion

    #region Cursor

    [LibraryImport(LibraryName, EntryPoint = "LoadCursorW")]
    public static partial nint LoadCursor(nint hInstance, nint lpCursorName);

    [LibraryImport(LibraryName)]
    public static partial nint SetCursor(nint hCursor);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out POINT lpPoint);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetCursorPos(int x, int y);

    #endregion

    #region Icons

    [LibraryImport(LibraryName)]
    public static partial nint CreateIconIndirect(ref ICONINFO piconinfo);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(nint hIcon);

    #endregion

    #region DPI

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetProcessDpiAwarenessContext(nint dpiContext);

    [LibraryImport(LibraryName)]
    public static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport(LibraryName)]
    public static partial uint GetDpiForSystem();

    [LibraryImport(LibraryName)]
    public static partial int GetSystemMetricsForDpi(int nIndex, uint dpi);

    #endregion

    #region Timer

    [LibraryImport(LibraryName)]
    public static partial nuint SetTimer(nint hWnd, nuint nIDEvent, uint uElapse, nint lpTimerFunc);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool KillTimer(nint hWnd, nuint uIDEvent);

    #endregion

    #region Caret

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CreateCaret(nint hWnd, nint hBitmap, int nWidth, int nHeight);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyCaret();

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowCaret(nint hWnd);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool HideCaret(nint hWnd);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetCaretPos(int x, int y);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCaretPos(out POINT lpPoint);

    #endregion

    #region Keyboard

    [LibraryImport(LibraryName)]
    public static partial short GetKeyState(int nVirtKey);

    [LibraryImport(LibraryName)]
    public static partial short GetAsyncKeyState(int vKey);

    [LibraryImport(LibraryName)]
    public static partial nint GetKeyboardLayout(uint idThread);

    [LibraryImport(LibraryName, EntryPoint = "MapVirtualKeyExW")]
    public static partial uint MapVirtualKeyEx(uint uCode, uint uMapType, nint dwhkl);

    [LibraryImport(LibraryName)]
    public static unsafe partial int ToUnicodeEx(uint wVirtKey, uint wScanCode, byte* lpKeyState, char* pwszBuff, int cchBuff, uint wFlags, nint dwhkl);

    #endregion

    #region Clipboard

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool OpenClipboard(nint hWndNewOwner);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseClipboard();

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EmptyClipboard();

    [LibraryImport(LibraryName)]
    public static partial nint SetClipboardData(uint uFormat, nint hMem);

    [LibraryImport(LibraryName)]
    public static partial nint GetClipboardData(uint uFormat);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsClipboardFormatAvailable(uint format);

    [LibraryImport(LibraryName, EntryPoint = "GetClipboardFormatNameW")]
    public static unsafe partial int GetClipboardFormatName(uint format, char* lpszFormatName, int cchMaxCount);

    [LibraryImport(LibraryName, EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterClipboardFormat(string lpszFormat);

    #endregion

    #region System Metrics

    [LibraryImport(LibraryName)]
    public static partial int GetSystemMetrics(int nIndex);

    #endregion

    #region Mouse

    [LibraryImport(LibraryName)]
    public static partial uint GetDoubleClickTime();

    [LibraryImport(LibraryName)]
    public static partial int GetMessageTime();

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool TrackMouseEvent(ref TRACKMOUSEEVENT lpEventTrack);

    [LibraryImport(LibraryName)]
    public static partial nint GetMessageExtraInfo();

    #endregion

    #region Pointer

    [LibraryImport(LibraryName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetPointerType(uint pointerId, out uint pointerType);

    [LibraryImport(LibraryName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetPointerInfo(uint pointerId, out POINTER_INFO pointerInfo);

    [LibraryImport(LibraryName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool GetPointerInfoHistory(uint pointerId, ref uint entriesCount, POINTER_INFO* pointerInfo);

    [LibraryImport(LibraryName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool SetWindowFeedbackSetting(nint hwnd, int feedback, uint flags, uint size, void* configuration);

    #endregion

    #region Window hierarchy

    [LibraryImport(LibraryName)]
    public static partial nint GetParent(nint hWnd);

    [LibraryImport(LibraryName)]
    public static partial nint SetParent(nint hWndChild, nint hWndNewParent);

    [LibraryImport(LibraryName)]
    public static partial nint GetWindow(nint hWnd, uint uCmd);

    [LibraryImport(LibraryName)]
    public static partial nint WindowFromPoint(POINT point);

    [LibraryImport(LibraryName)]
    public static partial nint ChildWindowFromPoint(nint hWndParent, POINT point);

    #endregion

    #region Hit Testing

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PtInRect(ref RECT lprc, POINT pt);

    #endregion

    #region Dialogs

    [LibraryImport(LibraryName, EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int MessageBox(nint hWnd, string lpText, string lpCaption, uint uType);

    #endregion

    #region System Parameters

    [LibraryImport(LibraryName, EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SystemParametersInfo(uint uiAction, uint uiParam, nint pvParam, uint fWinIni);

    public const uint SPI_GETNONCLIENTMETRICS = 0x0029;

    #endregion
}
