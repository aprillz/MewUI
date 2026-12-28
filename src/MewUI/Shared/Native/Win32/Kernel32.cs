using System.Runtime.InteropServices;

namespace Aprillz.MewUI.Native;

internal static partial class Kernel32
{
    private const string LibraryName = "kernel32.dll";

    #region Module

    [LibraryImport(LibraryName, EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint GetModuleHandle(string? lpModuleName);

    [LibraryImport(LibraryName, EntryPoint = "LoadLibraryW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint LoadLibrary(string lpLibFileName);

    [LibraryImport(LibraryName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FreeLibrary(nint hLibModule);

    [LibraryImport(LibraryName, EntryPoint = "GetProcAddress", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint GetProcAddress(nint hModule, string lpProcName);

    #endregion

    #region Memory

    [LibraryImport(LibraryName)]
    public static partial nint GlobalAlloc(uint uFlags, nuint dwBytes);

    [LibraryImport(LibraryName)]
    public static partial nint GlobalLock(nint hMem);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GlobalUnlock(nint hMem);

    [LibraryImport(LibraryName)]
    public static partial nint GlobalFree(nint hMem);

    [LibraryImport(LibraryName)]
    public static partial nuint GlobalSize(nint hMem);

    [LibraryImport(LibraryName)]
    public static partial nint LocalAlloc(uint uFlags, nuint uBytes);

    [LibraryImport(LibraryName)]
    public static partial nint LocalFree(nint hMem);

    #endregion

    #region Error

    [LibraryImport(LibraryName)]
    public static partial uint GetLastError();

    [LibraryImport(LibraryName)]
    public static partial void SetLastError(uint dwErrCode);

    #endregion

    #region Process and Thread

    [LibraryImport(LibraryName)]
    public static partial uint GetCurrentThreadId();

    [LibraryImport(LibraryName)]
    public static partial uint GetCurrentProcessId();

    [LibraryImport(LibraryName)]
    public static partial nint GetCurrentProcess();

    [LibraryImport(LibraryName)]
    public static partial nint GetCurrentThread();

    #endregion

    #region Synchronization

    [LibraryImport(LibraryName, EntryPoint = "CreateEventW", SetLastError = true)]
    public static partial nint CreateEvent(nint lpEventAttributes, [MarshalAs(UnmanagedType.Bool)] bool bManualReset, [MarshalAs(UnmanagedType.Bool)] bool bInitialState, nint lpName);

    // This signal is also sent from frame completion callbacks on the dispatcher.
    private static unsafe class Signal
    {
        internal static readonly delegate* unmanaged<nint, int> Set =
            (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(
                NativeLibrary.Load(LibraryName, typeof(Kernel32).Assembly, DllImportSearchPath.System32), nameof(SetEvent));
    }

    public static unsafe bool SetEvent(nint hEvent)
    {
        var set = Signal.Set;
        Marshal.SetLastSystemError(0);
        int result = set(hEvent);
        Marshal.SetLastPInvokeError(Marshal.GetLastSystemError());
        return result != 0;
    }

    [LibraryImport(LibraryName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ResetEvent(nint hEvent);

    [LibraryImport(LibraryName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint hObject);

    // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION needs Windows 10 1803; older systems fail the call and the
    // caller falls back to a millisecond wait timeout.
    public const uint CREATE_WAITABLE_TIMER_MANUAL_RESET = 0x00000001;
    public const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x00000002;
    public const uint TIMER_ALL_ACCESS = 0x001F0003;

    [LibraryImport(LibraryName, EntryPoint = "CreateWaitableTimerExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWaitableTimerEx(nint lpTimerAttributes, string? lpTimerName, uint dwFlags, uint dwDesiredAccess);

    [LibraryImport(LibraryName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWaitableTimer(nint hTimer, in long lpDueTime, int lPeriod, nint pfnCompletionRoutine, nint lpArgToCompletionRoutine, [MarshalAs(UnmanagedType.Bool)] bool fResume);

    [LibraryImport(LibraryName, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CancelWaitableTimer(nint hTimer);

    #endregion

    #region Console

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AllocConsole();

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FreeConsole();

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AttachConsole(uint dwProcessId);

    #endregion

    #region High Resolution Timer

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool QueryPerformanceCounter(out long lpPerformanceCount);

    [LibraryImport(LibraryName)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool QueryPerformanceFrequency(out long lpFrequency);

    #endregion
}
