using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Aprillz.MewUI.LiquidGlass.Sample;

/// <summary>Compiles HLSL to bytecode with the system's D3DCompiler, which ships with Windows 10 and later.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class HlslCompiler
{
    // D3DCOMPILE_OPTIMIZATION_LEVEL3.
    private const uint OPTIMIZATION_LEVEL3 = 1u << 15;

    [LibraryImport("d3dcompiler_47.dll", EntryPoint = "D3DCompile")]
    private static partial int D3DCompile(
        void* sourceData, nuint sourceDataSize, byte* sourceName, void* defines, void* include,
        byte* entryPoint, byte* target, uint flags1, uint flags2, nint* code, nint* errorMessages);

    /// <summary>Compiles <paramref name="source"/>; returns null and sets <paramref name="error"/> when it does not compile.</summary>
    public static byte[]? TryCompile(string source, string entryPoint, string target, out string? error)
    {
        error = null;
        byte[] sourceBytes = Encoding.UTF8.GetBytes(source);
        byte[] entryBytes = Encoding.ASCII.GetBytes(entryPoint + "\0");
        byte[] targetBytes = Encoding.ASCII.GetBytes(target + "\0");
        nint code = 0;
        nint errors = 0;
        int hr;
        try
        {
            fixed (byte* pSource = sourceBytes)
            fixed (byte* pEntry = entryBytes)
            fixed (byte* pTarget = targetBytes)
            {
                hr = D3DCompile(pSource, (nuint)sourceBytes.Length, null, null, null, pEntry, pTarget,
                    OPTIMIZATION_LEVEL3, 0, &code, &errors);
            }
        }
        catch (DllNotFoundException)
        {
            error = "d3dcompiler_47.dll is not available.";
            return null;
        }

        try
        {
            if (hr < 0 || code == 0)
            {
                error = errors != 0 ? ReadText(errors) : $"D3DCompile failed: 0x{hr:X8}";
                return null;
            }

            return ReadBytes(code);
        }
        finally
        {
            Release(code);
            Release(errors);
        }
    }

    // ID3DBlob: GetBufferPointer (3), GetBufferSize (4).
    private static byte[] ReadBytes(nint blob)
    {
        var vtable = *(void***)blob;
        var pointer = ((delegate* unmanaged[Stdcall]<nint, void*>)vtable[3])(blob);
        var size = ((delegate* unmanaged[Stdcall]<nint, nuint>)vtable[4])(blob);
        return new ReadOnlySpan<byte>(pointer, (int)size).ToArray();
    }

    private static string ReadText(nint blob) => Encoding.UTF8.GetString(ReadBytes(blob)).TrimEnd('\0');

    private static void Release(nint unknown)
    {
        if (unknown != 0)
        {
            var vtable = *(void***)unknown;
            ((delegate* unmanaged[Stdcall]<nint, uint>)vtable[2])(unknown);
        }
    }
}
