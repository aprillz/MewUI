// Build from this directory with the Windows SDK, shipping the bytecode also supports cross-builds.
// fxc /T ps_4_0 /E main /O3 /Qstrip_reflect /Fo RoundedRectangle.dxbc RoundedRectangle.hlsl
cbuffer RoundedRectangle : register(b0)
{
    float2 outputSize; // Pixel bounds for the Direct2D source transform.
    float2 center;
    float2 halfSize;
    float radius;
    float stroke;      // Zero for a fill, otherwise the full device-pixel width.
    float4 color;      // Premultiplied, including drawing opacity.
};

float4 main(float4 position : SV_POSITION, float4 scene : SCENE_POSITION) : SV_TARGET
{
    float2 p = abs(scene.xy - center) - halfSize;
    float2 q = p + radius;
    float distance = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
    float coverage = saturate(0.5 - distance);
    if (stroke > 0.0)
        coverage -= saturate(0.5 - distance - stroke);
    return color * coverage;
}
