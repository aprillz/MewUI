// Build with the Windows SDK, from this directory.
// fxc /T vs_4_0 /E Vertex /O3 /Qstrip_reflect /Fo RoundedMesh.vs.dxbc RoundedMesh.hlsl
// fxc /T ps_4_0 /E Pixel /O3 /Qstrip_reflect /Fo RoundedMesh.ps.dxbc RoundedMesh.hlsl

// Direct2D supplies the scene-to-output transform in b0. The instance block in
// b1 is shared by all triangles in this draw, in the original painter's order.
cbuffer Mapping : register(b0)
{
    float2x1 sceneToOutputX;
    float2x1 sceneToOutputY;
};

struct Shape
{
    float4 box;    // Centre and half extents, in device pixels
    float4 edge;   // Outer radius and stroke width
    float4 ink;    // Premultiplied RGBA
};

cbuffer Batch : register(b1)
{
    float4 bounds; // Size and top-left of the integer output box
    Shape shapes[64];
};

struct Varyings
{
    float4 position : SV_POSITION;
    float2 delta : TEXCOORD0;
    nointerpolation float3 radii : TEXCOORD1;
    nointerpolation float4 ink : COLOR0;
};

Varyings Vertex(uint4 grid : LATTICE)
{
    Shape s = shapes[grid.z];
    float2 axis = float2(grid.w & 1, (grid.w >> 1) & 1) * 2 - 1;
    float radius = s.edge.x;
    float stroke = s.edge.y;

    // Directions are stored in hundredths of a radius. The outer tangents
    // and inner chords bound the analytic arc, including its half-pixel fringe.
    float inner = stroke > 0 ? radius - stroke - 0.5 : 0;
    float extent = (grid.w & 4) ? radius + 0.5 : inner;
    float2 delta = float2(grid.xy) * 0.01 * extent;
    float2 offset = axis * (s.box.zw - radius + delta);
    if ((grid.w & 16) && stroke > 0)
        offset = 0;

    float2 p = (s.box.xy - bounds.zw) + offset;
    Varyings o;
    o.position = float4(p.x * sceneToOutputX[0] + sceneToOutputX[1],
                        p.y * sceneToOutputY[0] + sceneToOutputY[1], 0, 1);
    o.delta = delta;
    o.radii = float3(radius, stroke > 0 ? radius - stroke : -1, grid.w & 24);
    o.ink = s.ink;
    return o;
}

float4 Pixel(Varyings input) : SV_TARGET
{
    // Across a side at most one component varies. Both are zero in the centre.
    float distance;
    [branch] if (input.radii.z == 0)
        distance = length(input.delta);
    else
        distance = input.delta.x + input.delta.y;
    float2 coverage = saturate(input.radii.xy + (0.5 - distance));
    return input.ink * (coverage.x - coverage.y);
}
