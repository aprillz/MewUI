using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Aprillz.MewVG.Interop;

using Aprillz.MewUI.Native;
using Aprillz.MewUI.Rendering.Filters;

namespace Aprillz.MewUI.Rendering.MewVG;

/// <summary>
/// Runs the Metal fragment function of a <see cref="ShaderFilter"/> program over its inputs into a target the size of
/// the first. The pass supplies the vertex function, whose output carries <c>mew_position</c> in output pixels from the
/// top-left as <c>[[user(mew_position)]]</c>; the fragment function reads input i at <c>texture(i)</c> with the
/// sampler at <c>sampler(0)</c>, and the constant block at <c>buffer(0)</c>.
/// </summary>
internal static unsafe partial class MetalShaderFilterPass
{
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial void SendDrawPrimitives(nint receiver, nint selector, nuint primitiveType, nuint vertexStart, nuint vertexCount);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial void SendSetBytes(nint receiver, nint selector, void* bytes, nuint length, nuint index);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial void SendSetObjectAtIndex(nint receiver, nint selector, nint value, nuint index);

    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dispatch_data_create")]
    private static partial nint DispatchDataCreate(void* buffer, nuint size, nint queue, nint destructor);

    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dispatch_release")]
    private static partial void DispatchRelease(nint dispatchObject);

    private static readonly ShaderModuleFormat[] _acceptedFormats = [ShaderModuleFormat.MetalLibrary, ShaderModuleFormat.MetalSource];

    // Row 0 of a filter texture is its top row, so the quad's top edge is uv.y = 0.
    private const string VERTEX_SOURCE = @"
#include <metal_stdlib>
using namespace metal;

struct MewFilterVertexOut {
    float4 position [[position]];
    float2 mew_position [[user(mew_position)]];
};

vertex MewFilterVertexOut mew_filter_vertex(uint vid [[vertex_id]], constant float2& size [[buffer(0)]]) {
    float2 uv = float2(float(vid & 1u), float(vid >> 1u));
    MewFilterVertexOut out;
    out.position = float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0);
    out.mew_position = uv * size;
    return out;
}
";

    // Metal caps bytes passed inline to an encoder at 4 KB.
    private const int MAX_INLINE_BYTES = 4096;

    private const ulong MTL_SAMPLER_MIN_MAG_FILTER_LINEAR = 1;
    private const ulong MTL_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE = 0;

    private sealed class ProgramEntry
    {
        public nint Device;
        public nint Pipeline;
        public bool Failed;
    }

    private static readonly object _lock = new();
    private static readonly ConditionalWeakTable<ShaderFilterProgram, ProgramEntry> _programs = new();
    private static nint _vertexDevice;
    private static nint _vertexFunction;
    private static nint _sampler;

    private static readonly nint _clsRenderPipelineDescriptor = ObjCRuntime.GetClass("MTLRenderPipelineDescriptor");
    private static readonly nint _clsRenderPassDescriptor = ObjCRuntime.GetClass("MTLRenderPassDescriptor");
    private static readonly nint _clsSamplerDescriptor = ObjCRuntime.GetClass("MTLSamplerDescriptor");

    private static readonly nint _selNewLibraryWithSource = ObjCRuntime.RegisterSelector("newLibraryWithSource:options:error:");
    private static readonly nint _selNewLibraryWithData = ObjCRuntime.RegisterSelector("newLibraryWithData:error:");
    private static readonly nint _selNewFunctionWithName = ObjCRuntime.RegisterSelector("newFunctionWithName:");
    private static readonly nint _selNewRenderPipelineState = ObjCRuntime.RegisterSelector("newRenderPipelineStateWithDescriptor:error:");
    private static readonly nint _selNewSamplerState = ObjCRuntime.RegisterSelector("newSamplerStateWithDescriptor:");
    private static readonly nint _selSetMinFilter = ObjCRuntime.RegisterSelector("setMinFilter:");
    private static readonly nint _selSetMagFilter = ObjCRuntime.RegisterSelector("setMagFilter:");
    private static readonly nint _selSetSAddressMode = ObjCRuntime.RegisterSelector("setSAddressMode:");
    private static readonly nint _selSetTAddressMode = ObjCRuntime.RegisterSelector("setTAddressMode:");
    private static readonly nint _selSetVertexFunction = ObjCRuntime.RegisterSelector("setVertexFunction:");
    private static readonly nint _selSetFragmentFunction = ObjCRuntime.RegisterSelector("setFragmentFunction:");
    private static readonly nint _selColorAttachments = ObjCRuntime.RegisterSelector("colorAttachments");
    private static readonly nint _selObjectAtIndexedSubscript = ObjCRuntime.RegisterSelector("objectAtIndexedSubscript:");
    private static readonly nint _selSetPixelFormat = ObjCRuntime.RegisterSelector("setPixelFormat:");
    private static readonly nint _selRenderPassDescriptor = ObjCRuntime.RegisterSelector("renderPassDescriptor");
    private static readonly nint _selSetTexture = ObjCRuntime.RegisterSelector("setTexture:");
    private static readonly nint _selSetLoadAction = ObjCRuntime.RegisterSelector("setLoadAction:");
    private static readonly nint _selSetStoreAction = ObjCRuntime.RegisterSelector("setStoreAction:");
    private static readonly nint _selSetClearColor = ObjCRuntime.RegisterSelector("setClearColor:");
    private static readonly nint _selRenderCommandEncoder = ObjCRuntime.RegisterSelector("renderCommandEncoderWithDescriptor:");
    private static readonly nint _selSetRenderPipelineState = ObjCRuntime.RegisterSelector("setRenderPipelineState:");
    private static readonly nint _selSetVertexBytes = ObjCRuntime.RegisterSelector("setVertexBytes:length:atIndex:");
    private static readonly nint _selSetFragmentBytes = ObjCRuntime.RegisterSelector("setFragmentBytes:length:atIndex:");
    private static readonly nint _selSetFragmentTexture = ObjCRuntime.RegisterSelector("setFragmentTexture:atIndex:");
    private static readonly nint _selSetFragmentSamplerState = ObjCRuntime.RegisterSelector("setFragmentSamplerState:atIndex:");
    private static readonly nint _selDrawPrimitives = ObjCRuntime.RegisterSelector("drawPrimitives:vertexStart:vertexCount:");
    private static readonly nint _selEndEncoding = ObjCRuntime.RegisterSelector("endEncoding");
    private static readonly nint _selLocalizedDescription = ObjCRuntime.RegisterSelector("localizedDescription");
    private static readonly nint _selUtf8String = ObjCRuntime.RegisterSelector("UTF8String");

    /// <summary>
    /// Encodes <paramref name="filter"/> from <paramref name="sources"/>, one per input, into <paramref name="dest"/>;
    /// false when the program has no Metal module or the device rejects it.
    /// </summary>
    public static bool TryEncode(nint device, nint commandBuffer, ShaderFilter filter, IImageFilterContext context,
        FilterResult[] inputs, MewVGMetalPixelRenderSurface[] sources, MewVGMetalPixelRenderSurface dest)
    {
        if (device == 0 || commandBuffer == 0 || dest.ColorTexture == 0)
        {
            return false;
        }

        int count = filter.ConstantCount;
        if (count * sizeof(float) > MAX_INLINE_BYTES)
        {
            return false;
        }

        nint pipeline;
        nint sampler;
        lock (_lock)
        {
            pipeline = GetPipeline(device, filter.Program);
            sampler = _sampler;
        }

        if (pipeline == 0 || sampler == 0)
        {
            return false;
        }

        Span<float> constants = stackalloc float[count];
        filter.WriteConstants(constants, context, inputs, ShaderTextureCoordinates.TopDown);

        using var pool = new AutoreleasePool();

        nint passDescriptor = ObjCRuntime.SendMessage(_clsRenderPassDescriptor, _selRenderPassDescriptor);
        if (passDescriptor == 0) return false;

        nint attachment = ObjCRuntime.SendMessage(
            ObjCRuntime.SendMessage(passDescriptor, _selColorAttachments), _selObjectAtIndexedSubscript, 0UL);
        if (attachment == 0) return false;

        ObjCRuntime.SendMessage(attachment, _selSetTexture, dest.ColorTexture);
        ObjCRuntime.SendMessageNoReturn(attachment, _selSetLoadAction, MetalExt.MTLLoadActionClear);
        ObjCRuntime.SendMessageNoReturn(attachment, _selSetStoreAction, MetalExt.MTLStoreActionStore);
        ObjCRuntime.SendMessageNoReturn(attachment, _selSetClearColor, new MTLClearColor(0, 0, 0, 0));

        nint encoder = ObjCRuntime.SendMessage(commandBuffer, _selRenderCommandEncoder, passDescriptor);
        if (encoder == 0) return false;

        ObjCRuntime.SendMessage(encoder, _selSetRenderPipelineState, pipeline);
        var targetSize = new TargetSize { Width = dest.PixelWidth, Height = dest.PixelHeight };
        SendSetBytes(encoder, _selSetVertexBytes, &targetSize, (nuint)sizeof(TargetSize), 0);
        for (int index = 0; index < sources.Length; index++)
        {
            SendSetObjectAtIndex(encoder, _selSetFragmentTexture, sources[index].ColorTexture, (nuint)index);
        }
        SendSetObjectAtIndex(encoder, _selSetFragmentSamplerState, sampler, 0);
        fixed (float* pConstants = constants)
        {
            SendSetBytes(encoder, _selSetFragmentBytes, pConstants, (nuint)(count * sizeof(float)), 0);
        }
        SendDrawPrimitives(encoder, _selDrawPrimitives, (nuint)MetalExt.MTLPrimitiveTypeTriangleStrip, 0, 4);
        ObjCRuntime.SendMessageNoReturn(encoder, _selEndEncoding);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TargetSize
    {
        public float Width, Height;
    }

    private static nint GetPipeline(nint device, ShaderFilterProgram program)
    {
        if (!EnsureDeviceState(device))
        {
            return 0;
        }

        if (_programs.TryGetValue(program, out var entry))
        {
            if (entry.Device == device)
            {
                return entry.Failed ? 0 : entry.Pipeline;
            }

            if (entry.Pipeline != 0)
            {
                ObjCRuntime.Release(entry.Pipeline);
            }

            entry.Pipeline = 0;
            entry.Failed = false;
        }
        else
        {
            entry = new ProgramEntry();
            _programs.Add(program, entry);
        }

        entry.Device = device;
        var module = program.FindModule(_acceptedFormats);
        entry.Pipeline = module == null ? 0 : BuildPipeline(device, module.Value);
        entry.Failed = entry.Pipeline == 0;
        return entry.Pipeline;
    }

    private static bool EnsureDeviceState(nint device)
    {
        if (_vertexDevice == device && _vertexFunction != 0 && _sampler != 0)
        {
            return true;
        }

        if (_vertexFunction != 0)
        {
            ObjCRuntime.Release(_vertexFunction);
            _vertexFunction = 0;
        }
        if (_sampler != 0)
        {
            ObjCRuntime.Release(_sampler);
            _sampler = 0;
        }

        using var pool = new AutoreleasePool();
        _vertexDevice = device;
        nint source = ObjCRuntime.CreateNSString(VERTEX_SOURCE);
        nint error = 0;
        nint library = ObjCRuntime.SendMessage(device, _selNewLibraryWithSource, source, 0, (nint)(&error));
        ObjCRuntime.Release(source);
        if (library == 0)
        {
            System.Diagnostics.Debug.WriteLine($"[ShaderFilter] vertex stage failed to compile: {Describe(error)}");
            return false;
        }

        _vertexFunction = GetFunction(library, "mew_filter_vertex");
        ObjCRuntime.Release(library);

        nint samplerDescriptor = ObjCRuntime.New(_clsSamplerDescriptor);
        if (samplerDescriptor != 0)
        {
            ObjCRuntime.SendMessageNoReturn(samplerDescriptor, _selSetMinFilter, MTL_SAMPLER_MIN_MAG_FILTER_LINEAR);
            ObjCRuntime.SendMessageNoReturn(samplerDescriptor, _selSetMagFilter, MTL_SAMPLER_MIN_MAG_FILTER_LINEAR);
            ObjCRuntime.SendMessageNoReturn(samplerDescriptor, _selSetSAddressMode, MTL_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE);
            ObjCRuntime.SendMessageNoReturn(samplerDescriptor, _selSetTAddressMode, MTL_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE);
            _sampler = ObjCRuntime.SendMessage(device, _selNewSamplerState, samplerDescriptor);
            ObjCRuntime.Release(samplerDescriptor);
        }

        return _vertexFunction != 0 && _sampler != 0;
    }

    private static nint BuildPipeline(nint device, ShaderModuleDescriptor module)
    {
        string name = module.DebugName ?? "shader filter";
        using var pool = new AutoreleasePool();
        nint library = LoadLibrary(device, module, name);
        if (library == 0)
        {
            return 0;
        }

        nint fragmentFunction = GetFunction(library, module.EntryPoint);
        ObjCRuntime.Release(library);
        if (fragmentFunction == 0)
        {
            System.Diagnostics.Debug.WriteLine($"[ShaderFilter] {name} has no function named {module.EntryPoint}.");
            return 0;
        }

        nint descriptor = ObjCRuntime.New(_clsRenderPipelineDescriptor);
        if (descriptor == 0)
        {
            ObjCRuntime.Release(fragmentFunction);
            return 0;
        }

        try
        {
            ObjCRuntime.SendMessage(descriptor, _selSetVertexFunction, _vertexFunction);
            ObjCRuntime.SendMessage(descriptor, _selSetFragmentFunction, fragmentFunction);
            nint attachment = ObjCRuntime.SendMessage(
                ObjCRuntime.SendMessage(descriptor, _selColorAttachments), _selObjectAtIndexedSubscript, 0UL);
            if (attachment == 0)
            {
                return 0;
            }

            ObjCRuntime.SendMessageNoReturn(attachment, _selSetPixelFormat, MetalExt.MTLPixelFormatBGRA8Unorm);
            nint error = 0;
            nint pipeline = ObjCRuntime.SendMessage(device, _selNewRenderPipelineState, descriptor, (nint)(&error));
            if (pipeline == 0)
            {
                System.Diagnostics.Debug.WriteLine($"[ShaderFilter] {name} failed to link: {Describe(error)}");
            }

            return pipeline;
        }
        finally
        {
            ObjCRuntime.Release(descriptor);
            ObjCRuntime.Release(fragmentFunction);
        }
    }

    private static nint LoadLibrary(nint device, ShaderModuleDescriptor module, string name)
    {
        nint error = 0;
        nint library;
        if (module.Format == ShaderModuleFormat.MetalSource)
        {
            nint source = ObjCRuntime.CreateNSString(System.Text.Encoding.UTF8.GetString(module.Data.Span));
            library = ObjCRuntime.SendMessage(device, _selNewLibraryWithSource, source, 0, (nint)(&error));
            ObjCRuntime.Release(source);
        }
        else
        {
            // The default destructor makes the dispatch data copy the bytes.
            nint data;
            fixed (byte* pData = module.Data.Span)
            {
                data = DispatchDataCreate(pData, (nuint)module.Data.Length, 0, 0);
            }

            if (data == 0)
            {
                return 0;
            }

            library = ObjCRuntime.SendMessage(device, _selNewLibraryWithData, data, (nint)(&error));
            DispatchRelease(data);
        }

        if (library == 0)
        {
            System.Diagnostics.Debug.WriteLine($"[ShaderFilter] {name} failed to load: {Describe(error)}");
        }

        return library;
    }

    private static nint GetFunction(nint library, string name)
    {
        nint nsName = ObjCRuntime.CreateNSString(name);
        try
        {
            return ObjCRuntime.SendMessage(library, _selNewFunctionWithName, nsName);
        }
        finally
        {
            ObjCRuntime.Release(nsName);
        }
    }

    private static string Describe(nint error)
    {
        if (error == 0)
        {
            return "no details";
        }

        nint description = ObjCRuntime.SendMessage(error, _selLocalizedDescription);
        nint utf8 = description == 0 ? 0 : ObjCRuntime.SendMessage(description, _selUtf8String);
        return utf8 == 0 ? "no details" : Marshal.PtrToStringUTF8(utf8) ?? "no details";
    }
}
