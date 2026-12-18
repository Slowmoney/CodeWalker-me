// The game look's final pass: GTA V's postfx composite (postfx.fxc PS_Composite, see GameLookParams.cs for the steps)
// with the parameters from the timecycle. Keep in step with GameLookReference.cs (the tests compare the two).

struct VS_Output
{
    float4 Pos : SV_POSITION;
    float2 Tex : TEXCOORD0;
};

Texture2D<float4> tex : register(t0);            //scene, linear HDR, unexposed
StructuredBuffer<float> lum : register(t1);      //(not used: the exposure comes in Misc.z)
Texture2D<float4> bloom : register(t2);          //bloom, exposed

SamplerState PointSampler : register(s0);
SamplerState LinearSampler : register(s1);

cbuffer GameLookVars : register(b1)
{
    float4 Filmic0;             //A, B, white scale
    float4 Filmic1;             //C*B, D*E, D*F, E/F
    float4 BloomParams;         //x threshold, y intensity, z threshold width, w Post FX quality
    float4 VignettingParams;    //x 1 - intensity, y radius, z 1 + contrast
    float4 VignettingColor;
    float4 ColorCorrectHighLum;
    float4 ColorShiftLowLum;
    float4 GradTop;
    float4 GradMiddle;
    float4 GradBottom;
    float4 GradMidpoints;       //y middle
    float4 NoiseParams;         //x amount, y size, z time
    float4 Misc;                //x desaturate, y gamma, z exposure EV, w flags (2 gradient, 4 noise)
    float4 ExposureParams;
};

float3 Filmic(float3 x)
{
    float A = Filmic0.x;
    float B = Filmic0.y;
    float3 num = x * (A * x + Filmic1.x) + Filmic1.y;
    float3 den = x * (A * x + B) + Filmic1.z;
    return saturate((num / den - Filmic1.w) * Filmic0.z);
}

float3 Gradient(float y)
{
    float m = clamp(GradMidpoints.y, 0.001, 0.999);
    if (y < m) return lerp(GradTop.rgb, GradMiddle.rgb, y / m);
    return lerp(GradMiddle.rgb, GradBottom.rgb, (y - m) / (1.0 - m));
}

float Hash(float2 p)
{
    return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
}

float4 main(VS_Output input) : SV_TARGET
{
    float2 uv = input.Tex;
    uint flags = (uint)Misc.w;
    float exposure = exp2(Misc.z);

    float3 c = tex.Sample(PointSampler, uv).rgb;
    float3 b = bloom.Sample(LinearSampler, uv).rgb;
    c += b * (1.0 / exposure) * BloomParams.y * 0.25;

    float2 d = uv - 0.5;
    float vg = saturate(saturate(pow(abs(1.0 - dot(d, d)), VignettingParams.y) + VignettingParams.x) * VignettingParams.z);
    c *= lerp(VignettingColor.rgb, 1.0, vg);

    if (flags & 2) c *= Gradient(uv.y);

    c = min(c, 65504.0) * exposure;
    c = max(c, 0.0);

    c = Filmic(c);

    float l = dot(c, float3(0.2125, 0.7154, 0.0721));
    c = lerp(l.xxx, c, Misc.x);

    float3 tint = lerp(ColorShiftLowLum.rgb, ColorCorrectHighLum.rgb, saturate(l / ColorShiftLowLum.w));
    float w = 1.0 - ColorCorrectHighLum.w;
    float k = saturate((l - w) / max(1.0 - w, 0.01));
    c = saturate(lerp(c * tint, c, k));

    c = pow(abs(c), Misc.y);

    if (flags & 4)
    {
        float2 p = floor(uv * NoiseParams.y * float2(1600.0, 900.0)) + NoiseParams.z;
        c = saturate(c + (Hash(p) - 0.5) * NoiseParams.x);
    }

    return float4(min(c, 1.0), 1.0);
}
