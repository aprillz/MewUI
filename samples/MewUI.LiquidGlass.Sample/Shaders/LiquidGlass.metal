// Port of the liquid glass shader in OverShifted/LiquidGlass (MIT, Copyright (c) 2026 Sepehr Kalanaki), the
// LiquidGlass() function of assets/shaders/BatchRenderer2D.glsl. The element's box stands for the original quad,
// and input 0, the BlurFilter in front of this shader, stands for the original blur pass. Input 1 is the backdrop
// before the blur. Same algorithm as LiquidGlass.glsl and LiquidGlass.hlsl.
//
// mew_constants[0]: output size in pixels, pixels per DIP, input count
// mew_constants[1]: the element's box in output pixels (left, top, right, bottom)
// mew_constants[3], [5]: where input 0 and input 1 start in output pixels, and their size
// mew_constants[4], [6]: input pixel position to texture coordinate (scale x, scale y, offset x, offset y)
// mew_constants[11]: superellipse power, a, b, c
// mew_constants[12]: d, f(x) power, noise, glow weight
// mew_constants[13]: glow bias, glow edge 0, glow edge 1

#include <metal_stdlib>
using namespace metal;

struct MewFilterIn
{
    float4 position [[position]];
    float2 mew_position [[user(mew_position)]];
};

constant float M_E_VALUE = 2.718281828459045;

static float4 sampleInput(texture2d<float> input, sampler inputSampler, float4 placement, float4 transform, float2 position)
{
    float2 inputPixel = clamp(position - placement.xy, float2(0.5), placement.zw - float2(0.5));
    return input.sample(inputSampler, inputPixel * transform.xy + transform.zw);
}

static float sdSuperellipse(float2 p, float n, float r)
{
    float2 pAbs = abs(p);
    float numerator = pow(pAbs.x, n) + pow(pAbs.y, n) - pow(r, n);
    float denominator = n * sqrt(pow(pAbs.x, 2.0 * n - 2.0) + pow(pAbs.y, 2.0 * n - 2.0)) + 0.00001;
    return numerator / denominator;
}

static float refraction(float x, float a, float b, float c, float d)
{
    return 1.0 - b * pow(c * M_E_VALUE, -d * x - a);
}

static float rand(float2 co)
{
    return fract(sin(dot(co, float2(12.9898, 78.233))) * 43758.5453);
}

static float edgePixels(float2 p, float n, float2 halfSize)
{
    // The superellipse's implicit value over its gradient in screen pixels: how far the edge is, in pixels.
    float2 pAbs = abs(p);
    float implicitValue = pow(pAbs.x, n) + pow(pAbs.y, n) - 1.0;
    float2 gradient = n * float2(pow(pAbs.x, n - 1.0), pow(pAbs.y, n - 1.0)) / halfSize;
    return implicitValue / max(length(gradient), 1e-6);
}

static float ramp(float edge0, float edge1, float x)
{
    // The original passes edge0 > edge1; written out so every shading language gives the same falling ramp.
    float span = edge1 - edge0;
    float t = span == 0.0 ? step(edge0, x) : clamp((x - edge0) / span, 0.0, 1.0);
    return t * t * (3.0 - 2.0 * t);
}

fragment float4 liquid_glass(MewFilterIn in [[stage_in]],
                             texture2d<float> mew_input0 [[texture(0)]],
                             texture2d<float> mew_input1 [[texture(1)]],
                             sampler mew_sampler [[sampler(0)]],
                             constant float4* mew_constants [[buffer(0)]])
{
    float4 box = mew_constants[1];
    float power = mew_constants[11].x;
    float a = mew_constants[11].y;
    float b = mew_constants[11].z;
    float c = mew_constants[11].w;
    float d = mew_constants[12].x;
    float refractionPower = mew_constants[12].y;
    float noiseAmount = mew_constants[12].z;
    float glowWeight = mew_constants[12].w;
    float glowBias = mew_constants[13].x;
    float glowEdge0 = mew_constants[13].y;
    float glowEdge1 = mew_constants[13].z;

    // The original quad's coordinates run from -1 to 1 with y up.
    float2 center = (box.xy + box.zw) * 0.5;
    float2 halfSize = (box.zw - box.xy) * 0.5;
    float2 p = (in.mew_position - center) / halfSize * float2(1.0, -1.0);

    // Outside the shape the backdrop passes through unchanged, where the original discards; a backdrop over a target
    // with alpha erases its box first, so passing the pixels through puts back what it erased.
    float4 original = sampleInput(mew_input1, mew_sampler, mew_constants[5], mew_constants[6], in.mew_position);
    float coverage = clamp(0.5 - edgePixels(p, power, halfSize), 0.0, 1.0);
    if (coverage <= 0.0)
    {
        return original;
    }

    float dist = max(-sdSuperellipse(p, power, 1.0), 0.0);
    float2 sampleP = p * pow(refraction(dist, a, b, c, d), refractionPower);
    float4 color = sampleInput(mew_input0, mew_sampler, mew_constants[3], mew_constants[4],
                               center + sampleP * float2(1.0, -1.0) * halfSize);

    float4 noise = float4(float3(rand(in.mew_position * 1e-3) - 0.5), 0.0);
    color += noise * noiseAmount;

    float glow = sin(atan2(p.y, p.x) - 0.5);
    float mul = glow * glowWeight * ramp(glowEdge0, glowEdge1, dist) + 1.0 + glowBias;

    // Premultiplied, so the color stays within its alpha, as the original's 8-bit target clamps it.
    float4 glass = float4(clamp(color.rgb * mul, float3(0.0), float3(color.a)), color.a);
    // The pixels the edge crosses mix the glass with the backdrop by how much of them the shape covers.
    return mix(original, glass, coverage);
}
