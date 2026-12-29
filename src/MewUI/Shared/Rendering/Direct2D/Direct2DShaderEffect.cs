using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Aprillz.MewUI.Native.Com;
using Aprillz.MewUI.Native.Direct2D;
using Aprillz.MewUI.Rendering.Filters;

namespace Aprillz.MewUI.Rendering.Direct2D;

/// <summary>
/// A custom Direct2D effect for a <see cref="ShaderFilter"/> or a built-in source with no input image.
/// Its single blob property carries the pixel shader id followed by the constant block.
/// </summary>
/// <remarks>
/// The effect implementation and its draw transform are COM objects built here with hand-written vtables, so they
/// work without runtime COM interop. Each input count is its own effect class, since an effect declares its inputs when
/// it registers. The shader reads input i at <c>ti</c> and <c>si</c> and the constant block at <c>b0</c>; its input signature is that
/// of the Direct2D simple-effect vertex shader (<c>SV_POSITION</c>, <c>SCENE_POSITION</c>, then <c>TEXCOORDi</c> per input), and
/// <c>SCENE_POSITION.xy</c> is the output pixel position.
/// </remarks>
internal static unsafe partial class Direct2DShaderEffect
{
    // The class id of the effect with N inputs ends in N.
    private const string CLASS_ID_PREFIX = "6e3f0b8a-52c4-4b1d-9d7e-2a8f61c4b5d";

    private static readonly ShaderModuleFormat[] _acceptedFormats = [ShaderModuleFormat.HlslBytecode];

    private const string PROPERTY_XML_HEAD =
        "<?xml version='1.0'?>" +
        "<Effect>" +
        "<Property name='DisplayName' type='string' value='MewUI Shader Filter'/>" +
        "<Property name='Author' type='string' value='MewUI'/>" +
        "<Property name='Category' type='string' value='Filter'/>" +
        "<Property name='Description' type='string' value='Runs an application pixel shader over its inputs.'/>";

    private const string PROPERTY_XML_TAIL =
        "<Property name='Data' type='blob'><Property name='DisplayName' type='string' value='Data'/></Property>" +
        "</Effect>";

    // Index of the blob property: custom properties are numbered from 0.
    private const uint DATA_PROPERTY_INDEX = 0;

    private const int GUID_SIZE = 16;

    private const int S_OK = 0;
    private const int E_NOINTERFACE = unchecked((int)0x80004002);
    private const int E_NOTIMPL = unchecked((int)0x80004001);
    private const int E_FAIL = unchecked((int)0x80004005);
    private const int E_INVALIDARG = unchecked((int)0x80070057);

    // D2D1_FILTER_MIN_MAG_MIP_LINEAR.
    private const uint FILTER_LINEAR = 0x15;

    private static readonly Guid _iidUnknown = new("00000000-0000-0000-c000-000000000046");
    private static readonly Guid _iidEffectImpl = new("a248fd3f-3e6c-4e63-9f03-7f68ecc91db9");
    private static readonly Guid _iidTransformNode = new("b2efe1e7-729f-4102-949f-505fa21bf666");
    private static readonly Guid _iidTransform = new("ef1a287d-342a-4f76-8fdb-da0d6ea9f92b");
    private static readonly Guid _iidDrawTransform = new("36bfdcb6-9739-435d-a30d-a653beff6a6f");

    private static readonly object _lock = new();
    private static readonly HashSet<(nint Factory, int Inputs)> _registered = new();
    internal static readonly Guid RoundedRectShaderId = new("c5aa2bb0-18b8-4b2f-9af7-4090aeb190a9");
    private static readonly ConditionalWeakTable<ShaderFilterProgram, ProgramEntry> _programs = new();
    private static readonly Dictionary<Guid, byte[]> _bytecodes = new();
    private static readonly Dictionary<(nint Device, Guid Shader), bool> _validated = new();

    private static void** _effectVtable;
    private static void** _transformVtable;
    private static nint _dataPropertyName;

    private sealed class ProgramEntry
    {
        public Guid ShaderId;
        public bool HasModule;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComObject
    {
        public void** Vtable;
        public int RefCount;
        public nint State;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectL
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InputDescription
    {
        public uint Filter;
        public uint LevelOfDetailCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyBinding
    {
        public nint PropertyName;
        public void* SetFunction;
        public void* GetFunction;
    }

    private sealed class EffectState(int inputCount)
    {
        public readonly int InputCount = inputCount;
        public nint EffectContext;
        public nint DrawInfo;
        public ComObject* Transform;
        public Guid ShaderId;
        public byte[] Constants = [];
        public int ConstantSize;
        public nint VertexBuffer;
        public readonly RectL[] InputRects = new RectL[ShaderFilterProgram.MAX_INPUT_COUNT];
        public bool HasInputRects;
    }

    /// <summary>Gets the class id of the effect that takes <paramref name="inputCount"/> inputs.</summary>
    internal static Guid ClassIdFor(int inputCount) => new(CLASS_ID_PREFIX + inputCount.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// Returns the shader id of <paramref name="program"/> once its module has run on the device of
    /// <paramref name="dc"/>; false when the program has no HLSL bytecode module or Direct2D rejects it.
    /// </summary>
    internal static bool TryPrepare(nint factory1, nint dc, ShaderFilterProgram program, out Guid shaderId)
    {
        shaderId = Guid.Empty;
        if (factory1 == 0 || dc == 0)
        {
            return false;
        }

        lock (_lock)
        {
            if (!EnsureRegistered(factory1, program.InputCount))
            {
                return false;
            }

            if (!_programs.TryGetValue(program, out var entry))
            {
                entry = new ProgramEntry();
                var module = program.FindModule(_acceptedFormats);
                if (module != null && !module.Value.Data.IsEmpty)
                {
                    entry.ShaderId = Guid.NewGuid();
                    entry.HasModule = true;
                    _bytecodes[entry.ShaderId] = module.Value.Data.ToArray();
                }

                _programs.Add(program, entry);
            }

            if (!entry.HasModule)
            {
                return false;
            }

            shaderId = entry.ShaderId;
        }

        // A shader that fails inside the frame's draw would fail the whole frame, so it is first tried on its own context.
        return Validate(dc, shaderId, program);
    }

    /// <summary>Builds the value of the effect's blob property: the shader id, then the constant block.</summary>
    internal static byte[] BuildData(Guid shaderId, ReadOnlySpan<float> constants)
    {
        var data = new byte[GUID_SIZE + (constants.Length * sizeof(float))];
        shaderId.TryWriteBytes(data);
        MemoryMarshal.AsBytes(constants).CopyTo(data.AsSpan(GUID_SIZE));
        return data;
    }

    /// <summary>Sets the blob property of an effect created from <see cref="ClassIdFor"/>.</summary>
    internal static int SetData(nint effect, byte[] data)
        => D2D1VTable.SetEffectValue(effect, DATA_PROPERTY_INDEX, D2D1_PROPERTY_TYPE.BLOB, data);

    private static bool Validate(nint dc, Guid shaderId, ShaderFilterProgram program)
    {
        D2D1VTable.GetDevice((ID2D1DeviceContext*)dc, out nint device);
        if (device == 0)
        {
            return false;
        }

        try
        {
            lock (_lock)
            {
                if (_validated.TryGetValue((device, shaderId), out bool known))
                {
                    return known;
                }
            }

            bool works = TryDrawOnce(device, shaderId, program);
            if (!works)
            {
                System.Diagnostics.Debug.WriteLine($"[ShaderFilter] Direct2D could not run shader {shaderId}.");
            }

            lock (_lock)
            {
                _validated[(device, shaderId)] = works;
            }

            return works;
        }
        finally
        {
            ComHelpers.Release(device);
        }
    }

    // A source has no input bitmap. Keep it private to this backend, independent of the
    // public image-filter contract and the lifetime of user-supplied shader programs.
    internal static bool TryPrepareRoundedRectangle(nint factory1, nint dc, bool mesh)
    {
        if (factory1 == 0 || dc == 0)
        {
            return false;
        }

        lock (_lock)
        {
            if (!EnsureRegistered(factory1, 0))
            {
                return false;
            }

            if (mesh)
            {
                if (!LoadBuiltIn(RoundedMeshId, "Aprillz.MewUI.Direct2D.RoundedMesh.ps.dxbc") ||
                    !LoadBuiltIn(_meshVertexId, "Aprillz.MewUI.Direct2D.RoundedMesh.vs.dxbc"))
                {
                    return false;
                }
            }
            else if (!LoadBuiltIn(RoundedRectShaderId, "Aprillz.MewUI.Direct2D.RoundedRectangle.dxbc"))
            {
                return false;
            }
        }

        // Probe once per render target. A deferred shader error would otherwise lose the frame.
        D2D1VTable.GetDevice((ID2D1DeviceContext*)dc, out var device);
        if (device == 0) return false;
        try
        {
            return TryDrawOnce(device, mesh ? RoundedMeshId : RoundedRectShaderId, null);
        }
        finally
        {
            ComHelpers.Release(device);
        }
    }

    // Called under _lock.
    private static bool LoadBuiltIn(Guid id, string resource)
    {
        if (_bytecodes.ContainsKey(id)) return true;
        using var stream = typeof(Direct2DShaderEffect).Assembly.GetManifestResourceStream(resource);
        if (stream == null) return false;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        _bytecodes.Add(id, bytes);
        return true;
    }

    private static bool TryDrawOnce(nint device, Guid shaderId, ShaderFilterProgram? program)
    {
        if (D2D1VTable.CreateDeviceContext(device, 0, out nint probe) < 0 || probe == 0)
        {
            return false;
        }

        nint target = 0;
        nint source = 0;
        nint effect = 0;
        nint output = 0;
        try
        {
            var dc = (ID2D1DeviceContext*)probe;
            var format = new D2D1_PIXEL_FORMAT(D2D1.DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_ALPHA_MODE.PREMULTIPLIED);
            var size = new D2D1_SIZE_U(1, 1);
            byte[] pixel = [0, 0, 0, 255];
            if (D2D1VTable.CreateBitmap1(dc, size, ReadOnlySpan<byte>.Empty, 4,
                    new D2D1_BITMAP_PROPERTIES1(format, 96f, 96f, D2D1_BITMAP_OPTIONS.TARGET, 0), out target) < 0 || target == 0)
            {
                return false;
            }

            int inputCount = program?.InputCount ?? 0;
            if (inputCount > 0 && (D2D1VTable.CreateBitmap1(dc, size, pixel, 4,
                    new D2D1_BITMAP_PROPERTIES1(format, 96f, 96f, D2D1_BITMAP_OPTIONS.NONE, 0), out source) < 0 || source == 0))
            {
                return false;
            }

            if (D2D1VTable.CreateEffect(dc, ClassIdFor(inputCount), out effect) < 0 || effect == 0)
            {
                return false;
            }

            for (int index = 0; index < inputCount; index++)
            {
                D2D1VTable.SetEffectInput(effect, (uint)index, source);
            }

            float[] constants = shaderId == RoundedMeshId
                ? [1, 1, 0, 0, .5f, .5f, .5f, .5f, .5f, 0, 0, 0, 1, 1, 1, 1]
                : program == null
                    ? [1, 1, .5f, .5f, .5f, .5f, .5f, 0, 1, 1, 1, 1]
                    : new float[ShaderFilter.ConstantCountFor(program.ParameterCount)];
            if (SetData(effect, BuildData(shaderId, constants)) < 0)
            {
                return false;
            }

            D2D1VTable.GetEffectOutput(effect, out output);
            if (output == 0)
            {
                return false;
            }

            D2D1VTable.SetTarget(dc, target);
            D2D1VTable.BeginDraw((ID2D1RenderTarget*)dc);
            D2D1VTable.DrawImage(dc, output, D2D1_INTERPOLATION_MODE.LINEAR, D2D1_COMPOSITE_MODE.SOURCE_COPY);
            int hr = D2D1VTable.EndDraw((ID2D1RenderTarget*)dc);
            D2D1VTable.SetTarget(dc, 0);
            return hr >= 0;
        }
        finally
        {
            if (output != 0) ComHelpers.Release(output);
            if (effect != 0) ComHelpers.Release(effect);
            if (source != 0) ComHelpers.Release(source);
            if (target != 0) ComHelpers.Release(target);
            ComHelpers.Release(probe);
        }
    }

    internal static void ForgetFactory(nint factory)
    {
        lock (_lock)
        {
            for (int i = 0; i <= ShaderFilterProgram.MAX_INPUT_COUNT; i++)
            {
                _registered.Remove((factory, i));
            }
        }
    }

    private static bool EnsureRegistered(nint factory1, int inputCount)
    {
        if (_registered.Contains((factory1, inputCount)))
        {
            return true;
        }

        EnsureVtables();
        var binding = new PropertyBinding
        {
            PropertyName = _dataPropertyName,
            SetFunction = (delegate* unmanaged[Stdcall]<nint, byte*, uint, int>)&SetDataProperty,
            GetFunction = (delegate* unmanaged[Stdcall]<nint, byte*, uint, uint*, int>)&GetDataProperty,
        };

        delegate* unmanaged[Stdcall]<nint*, int>[] factories =
            [&CreateEffectImpl0, &CreateEffectImpl1, &CreateEffectImpl2, &CreateEffectImpl3, &CreateEffectImpl4];

        var inputs = new System.Text.StringBuilder("<Inputs>");
        for (int index = 0; index < inputCount; index++)
        {
            inputs.Append("<Input name='Source").Append(index).Append("'/>");
        }
        inputs.Append("</Inputs>");

        int hr;
        Guid classId = ClassIdFor(inputCount);
        fixed (char* xml = PROPERTY_XML_HEAD + inputs + PROPERTY_XML_TAIL)
        {
            var vtable = *(void***)factory1;
            // ID2D1Factory1::RegisterEffectFromString.
            var register = (delegate* unmanaged[Stdcall]<nint, Guid*, char*, PropertyBinding*, uint, delegate* unmanaged[Stdcall]<nint*, int>, int>)vtable[23];
            hr = register(factory1, &classId, xml, &binding, 1, factories[inputCount]);
        }

        if (hr < 0)
        {
            System.Diagnostics.Debug.WriteLine($"[ShaderFilter] RegisterEffectFromString failed: 0x{hr:X8}");
            return false;
        }

        _registered.Add((factory1, inputCount));
        return true;
    }

    private static void EnsureVtables()
    {
        if (_effectVtable != null)
        {
            return;
        }

        _dataPropertyName = Marshal.StringToHGlobalUni("Data");

        var effect = (void**)NativeMemory.Alloc((nuint)(6 * sizeof(void*)));
        effect[0] = (delegate* unmanaged[Stdcall]<ComObject*, Guid*, void**, int>)&EffectQueryInterface;
        effect[1] = (delegate* unmanaged[Stdcall]<ComObject*, uint>)&AddRef;
        effect[2] = (delegate* unmanaged[Stdcall]<ComObject*, uint>)&EffectRelease;
        effect[3] = (delegate* unmanaged[Stdcall]<ComObject*, nint, nint, int>)&Initialize;
        effect[4] = (delegate* unmanaged[Stdcall]<ComObject*, uint, int>)&PrepareForRender;
        effect[5] = (delegate* unmanaged[Stdcall]<ComObject*, nint, int>)&SetGraph;

        var transform = (void**)NativeMemory.Alloc((nuint)(8 * sizeof(void*)));
        transform[0] = (delegate* unmanaged[Stdcall]<ComObject*, Guid*, void**, int>)&TransformQueryInterface;
        transform[1] = (delegate* unmanaged[Stdcall]<ComObject*, uint>)&AddRef;
        transform[2] = (delegate* unmanaged[Stdcall]<ComObject*, uint>)&TransformRelease;
        transform[3] = (delegate* unmanaged[Stdcall]<ComObject*, uint>)&GetInputCount;
        transform[4] = (delegate* unmanaged[Stdcall]<ComObject*, RectL*, RectL*, uint, int>)&MapOutputRectToInputRects;
        transform[5] = (delegate* unmanaged[Stdcall]<ComObject*, RectL*, RectL*, uint, RectL*, RectL*, int>)&MapInputRectsToOutputRect;
        transform[6] = (delegate* unmanaged[Stdcall]<ComObject*, uint, RectL, RectL*, int>)&MapInvalidRect;
        transform[7] = (delegate* unmanaged[Stdcall]<ComObject*, nint, int>)&SetDrawInfo;

        _transformVtable = transform;
        _effectVtable = effect;
    }

    private static ComObject* CreateObject(void** vtable, EffectState state)
    {
        var obj = (ComObject*)NativeMemory.Alloc((nuint)sizeof(ComObject));
        obj->Vtable = vtable;
        obj->RefCount = 1;
        obj->State = GCHandle.ToIntPtr(GCHandle.Alloc(state));
        return obj;
    }

    private static EffectState StateOf(void* obj) => (EffectState)GCHandle.FromIntPtr(((ComObject*)obj)->State).Target!;

    private static void FreeObject(ComObject* obj)
    {
        GCHandle.FromIntPtr(obj->State).Free();
        NativeMemory.Free(obj);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateEffectImpl0(nint* effectImpl) => CreateEffectImpl(effectImpl, 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateEffectImpl1(nint* effectImpl) => CreateEffectImpl(effectImpl, 1);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateEffectImpl2(nint* effectImpl) => CreateEffectImpl(effectImpl, 2);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateEffectImpl3(nint* effectImpl) => CreateEffectImpl(effectImpl, 3);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateEffectImpl4(nint* effectImpl) => CreateEffectImpl(effectImpl, 4);

    private static int CreateEffectImpl(nint* effectImpl, int inputCount)
    {
        if (effectImpl == null)
        {
            return E_INVALIDARG;
        }

        *effectImpl = (nint)CreateObject(_effectVtable, new EffectState(inputCount));
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EffectQueryInterface(ComObject* self, Guid* iid, void** result)
    {
        if (*iid == _iidUnknown || *iid == _iidEffectImpl)
        {
            Interlocked.Increment(ref self->RefCount);
            *result = self;
            return S_OK;
        }

        *result = null;
        return E_NOINTERFACE;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int TransformQueryInterface(ComObject* self, Guid* iid, void** result)
    {
        if (*iid == _iidUnknown || *iid == _iidTransformNode || *iid == _iidTransform || *iid == _iidDrawTransform)
        {
            Interlocked.Increment(ref self->RefCount);
            *result = self;
            return S_OK;
        }

        *result = null;
        return E_NOINTERFACE;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(ComObject* self) => (uint)Interlocked.Increment(ref self->RefCount);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint EffectRelease(ComObject* self)
    {
        int count = Interlocked.Decrement(ref self->RefCount);
        if (count == 0)
        {
            var state = StateOf(self);
            if (state.VertexBuffer != 0)
            {
                ComHelpers.Release(state.VertexBuffer);
                state.VertexBuffer = 0;
            }
            if (state.EffectContext != 0)
            {
                ComHelpers.Release(state.EffectContext);
                state.EffectContext = 0;
            }
            if (state.Transform != null)
            {
                ComHelpers.Release((nint)state.Transform);
                state.Transform = null;
            }
            FreeObject(self);
        }

        return (uint)count;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint TransformRelease(ComObject* self)
    {
        int count = Interlocked.Decrement(ref self->RefCount);
        if (count == 0)
        {
            var state = StateOf(self);
            if (state.DrawInfo != 0)
            {
                ComHelpers.Release(state.DrawInfo);
                state.DrawInfo = 0;
            }
            FreeObject(self);
        }

        return (uint)count;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Initialize(ComObject* self, nint effectContext, nint transformGraph)
    {
        var state = StateOf(self);
        ComHelpers.AddRef(effectContext);
        state.EffectContext = effectContext;
        state.Transform = CreateObject(_transformVtable, state);

        // ID2D1TransformGraph::SetSingleTransformNode.
        var vtable = *(void***)transformGraph;
        var setSingle = (delegate* unmanaged[Stdcall]<nint, nint, int>)vtable[4];
        return setSingle(transformGraph, (nint)state.Transform);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int PrepareForRender(ComObject* self, uint changeType)
    {
        var state = StateOf(self);
        if (state.DrawInfo == 0 || state.EffectContext == 0 || state.ShaderId == Guid.Empty)
        {
            return E_FAIL;
        }

        byte[]? bytecode;
        lock (_lock)
        {
            _bytecodes.TryGetValue(state.ShaderId, out bytecode);
        }

        if (bytecode == null)
        {
            return E_FAIL;
        }

        Guid shaderId = state.ShaderId;
        var context = *(void***)state.EffectContext;
        // ID2D1EffectContext::IsShaderLoaded and LoadPixelShader.
        var isLoaded = (delegate* unmanaged[Stdcall]<nint, Guid*, int>)context[14];
        if (isLoaded(state.EffectContext, &shaderId) == 0)
        {
            var load = (delegate* unmanaged[Stdcall]<nint, Guid*, byte*, uint, int>)context[11];
            int loadResult;
            fixed (byte* pBytecode = bytecode)
            {
                loadResult = load(state.EffectContext, &shaderId, pBytecode, (uint)bytecode.Length);
            }

            if (loadResult < 0)
            {
                return loadResult;
            }
        }

        var drawInfo = *(void***)state.DrawInfo;
        // ID2D1DrawInfo::SetPixelShader and SetPixelShaderConstantBuffer.
        var setShader = (delegate* unmanaged[Stdcall]<nint, Guid*, uint, int>)drawInfo[10];
        int hr = setShader(state.DrawInfo, &shaderId, 0);
        if (hr < 0)
        {
            return hr;
        }

        if (shaderId == RoundedMeshId)
        {
            return PrepareRoundedMesh(state);
        }

        var setConstants = (delegate* unmanaged[Stdcall]<nint, byte*, uint, int>)drawInfo[7];
        fixed (byte* pConstants = state.Constants)
        {
            return setConstants(state.DrawInfo, pConstants, (uint)state.ConstantSize);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetGraph(ComObject* self, nint transformGraph) => E_NOTIMPL;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint GetInputCount(ComObject* self) => (uint)StateOf(self).InputCount;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int MapOutputRectToInputRects(ComObject* self, RectL* outputRect, RectL* inputRects, uint inputRectsCount)
    {
        var state = StateOf(self);
        if (inputRectsCount != state.InputCount)
        {
            return E_INVALIDARG;
        }

        // The shader may read any input pixel, so every output asks for every input whole.
        for (int index = 0; index < state.InputCount; index++)
        {
            inputRects[index] = state.HasInputRects ? state.InputRects[index] : *outputRect;
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int MapInputRectsToOutputRect(ComObject* self, RectL* inputRects, RectL* inputOpaqueSubRects,
        uint inputRectCount, RectL* outputRect, RectL* outputOpaqueSubRect)
    {
        var state = StateOf(self);
        if (inputRectCount != state.InputCount)
        {
            return E_INVALIDARG;
        }

        if (inputRectCount == 0)
        {
            // A generated shape has no input bounds. The first two constants are its
            // pixel dimensions, rounded out to contain fractional edge coverage.
            *outputRect = default;
            *outputOpaqueSubRect = default;
            if (state.ConstantSize >= 2 * sizeof(float))
            {
                var size = MemoryMarshal.Cast<byte, float>(state.Constants);
                outputRect->Right = (int)size[0];
                outputRect->Bottom = (int)size[1];
            }
            return S_OK;
        }

        for (int index = 0; index < state.InputCount; index++)
        {
            state.InputRects[index] = inputRects[index];
        }
        state.HasInputRects = true;
        // The output takes the first input's place, as the constant block describes it.
        *outputRect = inputRects[0];
        *outputOpaqueSubRect = default;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int MapInvalidRect(ComObject* self, uint inputIndex, RectL invalidInputRect, RectL* invalidOutputRect)
    {
        var state = StateOf(self);
        *invalidOutputRect = state.HasInputRects ? state.InputRects[0] : invalidInputRect;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetDrawInfo(ComObject* self, nint drawInfo)
    {
        var state = StateOf(self);
        ComHelpers.AddRef(drawInfo);
        if (state.DrawInfo != 0)
        {
            ComHelpers.Release(state.DrawInfo);
        }
        state.DrawInfo = drawInfo;

        // ID2D1RenderInfo::SetInputDescription: sample every input with linear filtering.
        var vtable = *(void***)drawInfo;
        var setInput = (delegate* unmanaged[Stdcall]<nint, uint, InputDescription, int>)vtable[3];
        for (int index = 0; index < state.InputCount; index++)
        {
            int hr = setInput(drawInfo, (uint)index, new InputDescription { Filter = FILTER_LINEAR, LevelOfDetailCount = 0 });
            if (hr < 0)
            {
                return hr;
            }
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetDataProperty(nint effect, byte* data, uint dataSize)
    {
        if (data == null || dataSize < GUID_SIZE)
        {
            return E_INVALIDARG;
        }

        var state = StateOf((void*)effect);
        state.ShaderId = new Guid(new ReadOnlySpan<byte>(data, GUID_SIZE));
        int size = (int)dataSize - GUID_SIZE;
        state.ConstantSize = size;
        if (state.Constants.Length < size)
        {
            int capacity = state.ShaderId == RoundedMeshId ? Math.Max(16 + MaxRoundedShapes * 48, size) : size;
            state.Constants = new byte[capacity];
        }
        new ReadOnlySpan<byte>(data + GUID_SIZE, size).CopyTo(state.Constants);
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetDataProperty(nint effect, byte* data, uint dataSize, uint* actualSize)
    {
        var state = StateOf((void*)effect);
        uint total = (uint)(GUID_SIZE + state.ConstantSize);
        if (actualSize != null)
        {
            *actualSize = total;
        }

        if (data == null)
        {
            return S_OK;
        }

        if (dataSize < total)
        {
            return E_INVALIDARG;
        }

        state.ShaderId.TryWriteBytes(new Span<byte>(data, GUID_SIZE));
        state.Constants.AsSpan(0, state.ConstantSize).CopyTo(new Span<byte>(data + GUID_SIZE, state.ConstantSize));
        return S_OK;
    }
}
