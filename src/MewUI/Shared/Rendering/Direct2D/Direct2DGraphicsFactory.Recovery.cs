using Aprillz.MewUI.Native;
using Aprillz.MewUI.Native.Com;
using Aprillz.MewUI.Native.Direct2D;

namespace Aprillz.MewUI.Rendering.Direct2D;

// Leaves the stand-in used while no hardware device could be made after a loss: a software device, or the DIB
// surfaces drawn into without any device. Only a frame looks whether it can, so nothing runs while nothing is drawn.
public sealed unsafe partial class Direct2DGraphicsFactory
{
    // The driver can be restarting without the adapters changing, so a few attempts are made without that signal.
    private const int STAND_IN_ATTEMPTS = 5;
    private const int STAND_IN_ATTEMPT_INTERVAL_MS = 1000;

    // All of these are written under _gpuDeviceInitLock.
    private bool _hadHardwareDevice;
    private volatile bool _usesStandInDevice;
    private nint _adapterWatch;
    private int _standInAttemptsLeft;
    private long _nextStandInAttempt;

    /// <summary>
    /// Drops the stand-in when a hardware device can be made again, and returns whether it did. The next use then
    /// makes that device.
    /// </summary>
    internal bool TryLeaveStandInDevice()
    {
        if (!_usesStandInDevice)
        {
            return false;
        }

        int deviceGeneration;
        lock (_gpuDeviceInitLock)
        {
            if (!IsHardwareAttemptDueLocked())
            {
                return false;
            }

            deviceGeneration = _gpuDeviceGeneration;
        }

        return CanCreateHardwareDevice() && DiscardGpuDevice(deviceGeneration, "hardware device available again");
    }

    private bool IsHardwareAttemptDueLocked()
    {
        if (!_usesStandInDevice || _gpuDeviceState is not (GpuDeviceState.Ready or GpuDeviceState.Unavailable))
        {
            return false;
        }

        long now = Environment.TickCount64;
        if (_adapterWatch != 0 && !Dxgi.IsCurrent(_adapterWatch))
        {
            // An adapter is announced before it can be used, so the attempts start over.
            WatchAdaptersLocked();
            _standInAttemptsLeft = STAND_IN_ATTEMPTS;
        }
        else if (_standInAttemptsLeft == 0 || now < _nextStandInAttempt)
        {
            return false;
        }

        _standInAttemptsLeft--;
        _nextStandInAttempt = now + STAND_IN_ATTEMPT_INTERVAL_MS;
        return true;
    }

    /// <summary>Starts looking for a change of the display adapters from now on.</summary>
    private void WatchAdaptersLocked()
    {
        ReleaseAdapterWatchLocked();
        if (Dxgi.CreateFactory2OrFallback(out nint factory) >= 0)
        {
            _adapterWatch = factory;
        }
    }

    private void ReleaseAdapterWatchLocked()
    {
        if (_adapterWatch != 0)
        {
            ComHelpers.Release(_adapterWatch);
            _adapterWatch = 0;
        }
    }

    private void UseStandInDeviceLocked()
    {
        _usesStandInDevice = true;
        _standInAttemptsLeft = STAND_IN_ATTEMPTS;
        _nextStandInAttempt = Environment.TickCount64 + STAND_IN_ATTEMPT_INTERVAL_MS;
    }

    private void ForgetStandInDeviceLocked()
    {
        _usesStandInDevice = false;
        ReleaseAdapterWatchLocked();
    }

    /// <summary>Makes a hardware device chain and lets it go again, which leaves the one in use alone.</summary>
    private bool CanCreateHardwareDevice()
    {
        nint factory;
        lock (_gpuDeviceInitLock)
        {
            if (_gpuDeviceState == GpuDeviceState.Disposed || _d2dFactory == 0 || !_hasFactory1)
            {
                return false;
            }

            factory = _d2dFactory;
            ComHelpers.AddRef(factory);
        }

        nint device = 0;
        nint context = 0;
        nint dxgiDevice = 0;
        nint d2dDevice = 0;
        try
        {
            return CreateD3D11Device(D3D_DRIVER_TYPE.HARDWARE, out device, out context) >= 0 && device != 0 &&
                TryCreateD2DDeviceChainFromD3D11Device(factory, device, out dxgiDevice, out d2dDevice);
        }
        finally
        {
            if (d2dDevice != 0) ComHelpers.Release(d2dDevice);
            if (dxgiDevice != 0) ComHelpers.Release(dxgiDevice);
            if (context != 0) ComHelpers.Release(context);
            if (device != 0) ComHelpers.Release(device);
            ComHelpers.Release(factory);
        }
    }
}
