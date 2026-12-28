using System.Runtime.InteropServices;
using Aprillz.MewUI.Native;

namespace Aprillz.MewUI.Rendering.MewVG;

/// <summary>Lets the window context draw directly into a swap chain back buffer on its owning thread.</summary>
internal sealed unsafe partial class WglSwapChain : IDisposable
{
    private const uint D3D_DRIVER_TYPE_HARDWARE = 1;
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    private const uint D3D11_SDK_VERSION = 7;
    private const uint DXGI_FORMAT_B8G8R8A8_UNORM = 87;
    private static readonly Guid _textureId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    private nint _device;
    private nint _chain;
    private nint _texture;
    private nint _interop;
    private nint _registration;
    private uint _buffer;
    private uint _framebuffer;
    private bool _locked;
    private bool _disposed;

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(nint adapter, uint driverType, nint software,
        uint flags, nint levels, uint levelCount, uint version, out nint device, nint level, nint context);

    internal static bool IsSupported(nint hdc)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return false;
        }

        // The original interop extension alone does not guarantee support for these textures.
        nint address = OpenGL32.wglGetProcAddress("wglGetExtensionsStringARB");
        if (address is 0 or 1 or 2 or 3 or -1)
        {
            return false;
        }

        var getExtensions = (delegate* unmanaged[Stdcall]<nint, nint>)address;
        string? extensions = Marshal.PtrToStringAnsi(getExtensions(hdc));
        return extensions?.Split(' ').Contains("WGL_NV_DX_interop2") == true && WglDxInterop.TryLoad();
    }

    internal WglSwapChain(nint hwnd, int width, int height)
    {
        try
        {
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, D3D_DRIVER_TYPE_HARDWARE, 0,
                D3D11_CREATE_DEVICE_BGRA_SUPPORT, 0, 0, D3D11_SDK_VERSION, out _device, 0, 0));
            _interop = WglDxInterop.OpenDevice(_device);
            if (_interop == 0)
            {
                throw new InvalidOperationException("The graphics device cannot be shared with this context.");
            }

            Marshal.ThrowExceptionForHR(Dxgi.CreateFactory2OrFallback(out var factory));
            try
            {
                var description = new DXGI_SWAP_CHAIN_DESC1((uint)width, (uint)height, DXGI_FORMAT_B8G8R8A8_UNORM,
                    0, new DXGI_SAMPLE_DESC(1, 0), Dxgi.DXGI_USAGE_RENDER_TARGET_OUTPUT, 2, DXGI_SCALING.STRETCH,
                    DXGI_SWAP_EFFECT.FLIP_DISCARD, DXGI_ALPHA_MODE.IGNORE, 0);
                Marshal.ThrowExceptionForHR(Dxgi.CreateSwapChainForHwnd(factory, _device, hwnd, description, out _chain));
                Dxgi.MakeWindowAssociation(factory, hwnd, Dxgi.DXGI_MWA_NO_ALT_ENTER);
            }
            finally
            {
                Marshal.Release(factory);
            }

            Marshal.ThrowExceptionForHR(Dxgi.GetBuffer(_chain, 0, _textureId, out _texture));
            uint buffer;
            OpenGLExt.GenRenderbuffers(1, &buffer);
            _buffer = buffer;
            _registration = WglDxInterop.RegisterObject(_interop, _texture, _buffer,
                OpenGLExt.GL_RENDERBUFFER, WglDxInterop.WGL_ACCESS_READ_WRITE_NV);
            if (_registration == 0)
            {
                throw new InvalidOperationException("Could not register the swap chain back buffer.");
            }

            uint framebuffer;
            OpenGLExt.GenFramebuffers(1, &framebuffer);
            _framebuffer = framebuffer;
            Acquire();
            OpenGLExt.FramebufferRenderbuffer(OpenGLExt.GL_FRAMEBUFFER, OpenGLExt.GL_COLOR_ATTACHMENT0,
                OpenGLExt.GL_RENDERBUFFER, _buffer);
            if (OpenGLExt.CheckFramebufferStatus(OpenGLExt.GL_FRAMEBUFFER) != OpenGLExt.GL_FRAMEBUFFER_COMPLETE)
            {
                throw new InvalidOperationException("Incomplete swap chain framebuffer.");
            }

            Release();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Acquire()
    {
        if (WglDxInterop.LockObject(_interop, _registration) == 0)
        {
            throw new InvalidOperationException("Could not acquire the swap chain back buffer.");
        }

        _locked = true;
        Bind();
    }

    internal void Bind() => OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, _framebuffer);

    internal void Release()
    {
        if (!_locked)
        {
            return;
        }

        OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, 0);
        if (WglDxInterop.UnlockObject(_interop, _registration) == 0)
        {
            throw new InvalidOperationException("Could not release the swap chain back buffer.");
        }

        _locked = false;
    }

    internal void Present()
    {
        Release();
        // The host paces submissions. Waiting another refresh here stalls the next interop lock.
        Marshal.ThrowExceptionForHR(Dxgi.Present(_chain, 0, 0));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_locked)
        {
            WglDxInterop.UnlockObject(_interop, _registration);
            _locked = false;
        }

        uint framebuffer = _framebuffer;
        uint buffer = _buffer;
        if (framebuffer != 0) OpenGLExt.DeleteFramebuffers(1, &framebuffer);
        if (_registration != 0) WglDxInterop.UnregisterObject(_interop, _registration);
        if (buffer != 0) OpenGLExt.DeleteRenderbuffers(1, &buffer);
        if (_interop != 0) WglDxInterop.CloseDevice(_interop);
        if (_texture != 0) Marshal.Release(_texture);
        if (_chain != 0) Marshal.Release(_chain);
        if (_device != 0) Marshal.Release(_device);
    }
}
