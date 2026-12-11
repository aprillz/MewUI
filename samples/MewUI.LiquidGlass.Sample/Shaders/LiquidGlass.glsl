#version 140

// Port of the liquid glass shader in OverShifted/LiquidGlass (MIT, Copyright (c) 2026 Sepehr Kalanaki), the
// LiquidGlass() function of assets/shaders/BatchRenderer2D.glsl. The element's box stands for the original quad,
// and input 0, the BlurFilter in front of this shader, stands for the original blur pass. Input 1 is the backdrop
// before the blur. Same algorithm as LiquidGlass.hlsl and LiquidGlass.metal.
//
// mew_constants[0]: output size in pixels, pixels per DIP, input count
// mew_constants[1]: the element's box in output pixels (left, top, right, bottom)
// mew_constants[3], [5]: where input 0 and input 1 start in output pixels, and their size
// mew_constants[4], [6]: input pixel position to texture coordinate (scale x, scale y, offset x, offset y)
// mew_constants[11]: superellipse power, a, b, c
// mew_constants[12]: d, f(x) power, noise, glow weight
// mew_constants[13]: glow bias, glow edge 0, glow edge 1

in vec2 mew_position;
out vec4 mew_color;

uniform sampler2D mew_input0;
uniform sampler2D mew_input1;
uniform vec4 mew_constants[14];

const float M_E = 2.718281828459045;

vec2 inputCoordinate(vec2 position, vec4 placement, vec4 transform)
{
    vec2 inputPixel = clamp(position - placement.xy, vec2(0.5), placement.zw - vec2(0.5));
    return inputPixel * transform.xy + transform.zw;
}

vec4 sampleBlurred(vec2 position)
{
    return texture(mew_input0, inputCoordinate(position, mew_constants[3], mew_constants[4]));
}

vec4 sampleOriginal(vec2 position)
{
    return texture(mew_input1, inputCoordinate(position, mew_constants[5], mew_constants[6]));
}

float sdSuperellipse(vec2 p, float n, float r)
{
    vec2 pAbs = abs(p);
    float numerator = pow(pAbs.x, n) + pow(pAbs.y, n) - pow(r, n);
    float denominator = n * sqrt(pow(pAbs.x, 2.0 * n - 2.0) + pow(pAbs.y, 2.0 * n - 2.0)) + 0.00001;
    return numerator / denominator;
}

float refraction(float x, float a, float b, float c, float d)
{
    return 1.0 - b * pow(c * M_E, -d * x - a);
}

float rand(vec2 co)
{
    return fract(sin(dot(co, vec2(12.9898, 78.233))) * 43758.5453);
}

float edgePixels(vec2 p, float n, vec2 halfSize)
{
    // The superellipse's implicit value over its gradient in screen pixels: how far the edge is, in pixels.
    vec2 pAbs = abs(p);
    float implicitValue = pow(pAbs.x, n) + pow(pAbs.y, n) - 1.0;
    vec2 gradient = n * vec2(pow(pAbs.x, n - 1.0), pow(pAbs.y, n - 1.0)) / halfSize;
    return implicitValue / max(length(gradient), 1e-6);
}

float ramp(float edge0, float edge1, float x)
{
    // The original passes edge0 > edge1; written out so every shading language gives the same falling ramp.
    float span = edge1 - edge0;
    float t = span == 0.0 ? step(edge0, x) : clamp((x - edge0) / span, 0.0, 1.0);
    return t * t * (3.0 - 2.0 * t);
}

void main()
{
    vec4 box = mew_constants[1];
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
    vec2 center = (box.xy + box.zw) * 0.5;
    vec2 halfSize = (box.zw - box.xy) * 0.5;
    vec2 p = (mew_position - center) / halfSize * vec2(1.0, -1.0);

    // Outside the shape the backdrop passes through unchanged, where the original discards; a backdrop over a target
    // with alpha erases its box first, so passing the pixels through puts back what it erased.
    vec4 original = sampleOriginal(mew_position);
    float coverage = clamp(0.5 - edgePixels(p, power, halfSize), 0.0, 1.0);
    if (coverage <= 0.0)
    {
        mew_color = original;
        return;
    }

    float dist = max(-sdSuperellipse(p, power, 1.0), 0.0);
    vec2 sampleP = p * pow(refraction(dist, a, b, c, d), refractionPower);
    vec4 color = sampleBlurred(center + sampleP * vec2(1.0, -1.0) * halfSize);

    vec4 noise = vec4(vec3(rand(mew_position * 1e-3) - 0.5), 0.0);
    color += noise * noiseAmount;

    float glow = sin(atan(p.y, p.x) - 0.5);
    float mul = glow * glowWeight * ramp(glowEdge0, glowEdge1, dist) + 1.0 + glowBias;

    // Premultiplied, so the color stays within its alpha, as the original's 8-bit target clamps it.
    vec4 glass = vec4(clamp(color.rgb * mul, vec3(0.0), vec3(color.a)), color.a);
    // The pixels the edge crosses mix the glass with the backdrop by how much of them the shape covers.
    mew_color = mix(original, glass, coverage);
}
