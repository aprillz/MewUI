using System.Numerics;
using System.Runtime.InteropServices;

namespace Aprillz.MewUI.Rendering.Direct2D;

internal static unsafe partial class Direct2DShaderEffect
{
    // Must match the array length in RoundedMesh.hlsl.
    internal const int MaxRoundedShapes = 64;
    internal static readonly Guid RoundedMeshId = new("fda8ba6b-30a1-490c-891f-ade71d41e270");
    private static readonly Guid _meshVertexId = new("8e19da41-88c1-4106-b1ca-5770cc710a97");
    private static readonly Guid _meshBufferId = new("aab65aab-46d5-4054-b671-14bb4d820fb0");

    // ID2D1DrawInfo accepts triangle lists, not an index buffer. Each static
    // vertex packs (direction X, direction Y, instance, flags) into four bytes.
    private const int VerticesPerShape = (4 * 3 + 4 + 1) * 6;
    private const int VerticesPerFill = 9 * 6;
    private const int FillStart = MaxRoundedShapes * VerticesPerShape;

    private static void WritePatch(Span<uint> vertices, uint slot)
    {
        // Two low bits select the arc centre (right, bottom). Higher bits
        // select the outer radius, a straight side or the fill centre.
        const uint outer = 4, side = 8, centre = 16;
        const uint tl = 0, tr = 1, bl = 2, br = 3;
        int next = 0;
        uint Vertex(uint flags, uint dx, uint dy)
            => dx | (dy << 8) | (slot << 16) | (flags << 24);

        void Quad(Span<uint> output, uint a, uint b, uint c, uint d, bool flip = false)
        {
            if (flip) (b, c) = (c, b);
            output[next++] = a;
            output[next++] = b;
            output[next++] = c;
            output[next++] = c;
            output[next++] = b;
            output[next++] = d;
        }

        // Bound the outer arc with tangents at 0, 45 and 90 degrees.
        // Round sqrt(2) - 1 up to .42, and cos(30 degrees) down to .86
        // for the inner chords. The shader still evaluates the exact circle.
        for (uint q = tl; q <= br; q++)
        {
            uint o = q | outer;
            bool flip = q == tr || q == bl;
            // A solid corner has no hole to skip. Cover it with one quad.
            if (vertices.Length == VerticesPerFill)
            {
                Quad(vertices, Vertex(o, 100, 0), Vertex(o, 0, 0),
                    Vertex(o, 100, 100), Vertex(o, 0, 100), flip);
                continue;
            }
            uint x = Vertex(o, 100, 0), ix = Vertex(q, 100, 0);
            uint a = Vertex(o, 100, 42), ia = Vertex(q, 86, 50);
            uint b = Vertex(o, 42, 100), ib = Vertex(q, 50, 86);
            uint y = Vertex(o, 0, 100), iy = Vertex(q, 0, 100);
            Quad(vertices, x, ix, a, ia, flip);
            Quad(vertices, a, ia, b, ib, flip);
            Quad(vertices, b, ib, y, iy, flip);
        }

        void Side(Span<uint> output, uint start, uint end, uint dx, uint dy)
        {
            Quad(output, Vertex(start | side | outer, dx, dy), Vertex(start | side, dx, dy),
                Vertex(end | side | outer, dx, dy), Vertex(end | side, dx, dy));
        }

        Side(vertices, tl, tr, 0, 100);
        Side(vertices, tr, br, 100, 0);
        Side(vertices, br, bl, 0, 100);
        Side(vertices, bl, tl, 100, 0);
        Quad(vertices, Vertex(centre | tl, 0, 0), Vertex(centre | bl, 0, 0),
            Vertex(centre | tr, 0, 0), Vertex(centre | br, 0, 0));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VertexBufferProperties
    {
        public uint InputCount, Usage;
        public byte* Data;
        public uint ByteWidth;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CustomVertexBufferProperties
    {
        public byte* Signature;
        public uint SignatureSize;
        public InputElement* Elements;
        public uint ElementCount, Stride;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InputElement
    {
        public byte* Name;
        public uint Index, Format, Slot, Offset;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VertexRange
    {
        public uint Start, Count;
    }

    private static int CreatePatchBuffer(nint context, byte[] bytecode, out nint buffer)
    {
        var table = *(void***)context;
        Guid id = _meshBufferId;
        var find = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)table[18];
        nint result = 0;
        if (find(context, &id, &result) >= 0 && result != 0)
        {
            buffer = result;
            return S_OK;
        }

        // Two triangles per cell. Keep the full list immutable across frames.
        Span<uint> vertices = stackalloc uint[FillStart + MaxRoundedShapes * VerticesPerFill];
        for (uint slot = 0; slot < MaxRoundedShapes; slot++)
        {
            WritePatch(vertices.Slice((int)slot * VerticesPerShape, VerticesPerShape), slot);
            WritePatch(vertices.Slice(FillStart + (int)slot * VerticesPerFill, VerticesPerFill), slot);
        }

        fixed (uint* data = vertices)
        fixed (byte* signature = bytecode)
        fixed (byte* name = "LATTICE"u8)
        {
            var properties = new VertexBufferProperties
            {
                InputCount = 1, Data = (byte*)data, ByteWidth = (uint)vertices.Length * sizeof(uint)
            };
            var element = new InputElement { Name = name, Format = 30 }; // DXGI_FORMAT_R8G8B8A8_UINT
            var layout = new CustomVertexBufferProperties
            {
                Signature = signature, SignatureSize = (uint)bytecode.Length,
                Elements = &element, ElementCount = 1, Stride = sizeof(uint)
            };
            var create = (delegate* unmanaged[Stdcall]<nint, VertexBufferProperties*, Guid*, CustomVertexBufferProperties*, nint*, int>)table[17];
            int hr = create(context, &properties, &id, &layout, &result);
            buffer = result;
            return hr;
        }
    }

    private static int PrepareRoundedMesh(EffectState state)
    {
        var context = *(void***)state.EffectContext;
        var info = *(void***)state.DrawInfo;
        int count = (state.ConstantSize - 16) / 48;
        if (count < 1 || count > MaxRoundedShapes || state.ConstantSize != 16 + count * 48)
        {
            return E_INVALIDARG;
        }

        Guid id = _meshVertexId;
        if (state.VertexBuffer == 0)
        {
            byte[] code;
            lock (_lock)
            {
                if (!_bytecodes.TryGetValue(id, out var module)) return E_FAIL;
                code = module;
            }
            var loaded = (delegate* unmanaged[Stdcall]<nint, Guid*, int>)context[14];
            if (loaded(state.EffectContext, &id) == 0)
            {
                var load = (delegate* unmanaged[Stdcall]<nint, Guid*, byte*, uint, int>)context[12];
                fixed (byte* bytes = code)
                {
                    int hr = load(state.EffectContext, &id, bytes, (uint)code.Length);
                    if (hr < 0) return hr;
                }
            }

            int created = CreatePatchBuffer(state.EffectContext, code, out state.VertexBuffer);
            if (created < 0) return created;
            if (state.VertexBuffer == 0) return E_FAIL;
        }

        // The first shape's edge.z selects the compact all-fill range.
        bool fillsOnly = MemoryMarshal.Cast<byte, Vector4>(state.Constants.AsSpan())[2].Z != 0;
        var range = fillsOnly
            ? new VertexRange { Start = FillStart, Count = (uint)count * VerticesPerFill }
            : new VertexRange { Count = (uint)count * VerticesPerShape };
        var setVertices = (delegate* unmanaged[Stdcall]<nint, nint, uint, void*, VertexRange*, Guid*, int>)info[11];
        // Use source-over in command order. The union can have gaps, so Direct2D
        // must be allowed to clear it before the triangles are rasterized.
        int setup = setVertices(state.DrawInfo, state.VertexBuffer, 0, null, &range, &id);
        if (setup < 0) return setup;

        var setConstants = (delegate* unmanaged[Stdcall]<nint, byte*, uint, int>)info[9];
        fixed (byte* bytes = state.Constants)
        {
            return setConstants(state.DrawInfo, bytes, (uint)state.ConstantSize);
        }
    }
}
