//Exposure and tonemap of the accumulation (RayIntegrator.cs).
//Pass 0 (16×16 groups): each group's Σ log2(luminance) and pixel count → RWRaw[F.ExposureUav] at 16 + group·8.
//Pass 1 (one group of 256): the image's log-average luminance → EV100 = log2(L·100/12.5) + ExposureComp (or ManualEV when
//         it is > −100) → float at RWRaw[F.ExposureUav] offset 0 (offset 4: the average luminance). RC.Count = groups of pass 0.
//Pass 2 (16×16): accum / passes × 1/(1.2·2^EV) → ACES (Hill fit) → sRGB → RWTex2D[F.OutputUav].
#include "RayCommon.hlsli"
#include "RaySky.hlsli"

#include "RayFrame.hlsli"

groupshared float gsSum[256];
groupshared float gsCount[256];

float3 RayAcesFit(float3 v)
{
    static const float3x3 inMat = { 0.59719, 0.35458, 0.04823, 0.07600, 0.90834, 0.01566, 0.02840, 0.13383, 0.83777 };
    static const float3x3 outMat = { 1.60475, -0.53108, -0.07367, -0.10208, 1.10813, -0.00605, -0.00327, -0.07276, 1.07602 };
    v = mul(inMat, v);
    float3 a = v * (v + 0.0245786) - 0.000090537;
    float3 b = v * (0.983729 * v + 0.4329510) + 0.238081;
    return saturate(mul(outMat, a / b));
}

float3 RayLinearToSrgb(float3 c)
{
    c = saturate(c);
    return select(c <= 0.0031308, c * 12.92, 1.055 * pow(c, 1.0 / 2.4) - 0.055);
}

[RootSignature(RAY_RS)]
[numthreads(16, 16, 1)]
void main(uint3 id : SV_DispatchThreadID, uint3 gid : SV_GroupID, uint gi : SV_GroupIndex)
{
    RWByteAddressBuffer ex = RWRaw[F.ExposureUav];
    RWTexture2D<float4> acc = RWTex2D[F.AccumUav];
    if (RC.Pass == 0)
    {
        float s = 0, c = 0;
        if ((id.x < F.Width) && (id.y < F.Height))
        {
            float4 a = acc[id.xy];
            if (a.w > 0)
            {
                s = log2(max(RayLuminance(a.rgb / a.w), 1e-4));
                c = 1;
            }
        }
        gsSum[gi] = s; gsCount[gi] = c;
        GroupMemoryBarrierWithGroupSync();
        for (uint k = 128; k > 0; k >>= 1)
        {
            if (gi < k) { gsSum[gi] += gsSum[gi + k]; gsCount[gi] += gsCount[gi + k]; }
            GroupMemoryBarrierWithGroupSync();
        }
        if (gi == 0)
        {
            uint groupsX = (F.Width + 15) / 16;
            uint g = gid.y * groupsX + gid.x;
            ex.Store2(16 + g * 8, asuint(float2(gsSum[0], gsCount[0])));
        }
        return;
    }
    if (RC.Pass == 1)
    {
        float s = 0, c = 0;
        for (uint g = gi; g < RC.Count; g += 256)
        {
            float2 v = asfloat(ex.Load2(16 + g * 8));
            s += v.x; c += v.y;
        }
        gsSum[gi] = s; gsCount[gi] = c;
        GroupMemoryBarrierWithGroupSync();
        for (uint k = 128; k > 0; k >>= 1)
        {
            if (gi < k) { gsSum[gi] += gsSum[gi + k]; gsCount[gi] += gsCount[gi + k]; }
            GroupMemoryBarrierWithGroupSync();
        }
        if (gi == 0)
        {
            float avg = (gsCount[0] > 0) ? exp2(gsSum[0] / gsCount[0]) : 1;
            float la = max(avg, 1e-4);
            float ev = log2(la * 100.0 / 12.5) + clamp(-log2(la) * 0.5, 0, 2.5); //RayIntegrator.AutoExposureEV (night bias)
            ev = max(ev, F.MinEV) + F.ExposureComp; //in sunlight never past the sun's own exposure (RayIntegrator.SunMinEV)
            if (F.ManualEV > -100) ev = F.ManualEV;
            ex.Store2(0, asuint(float2(ev, avg)));
        }
        return;
    }
    if ((id.x >= F.Width) || (id.y >= F.Height)) return;
    float ev = asfloat(ex.Load(0));
    float4 a = acc[id.xy];
    float3 L = (a.w > 0) ? a.rgb / a.w : 0;
    float3 x = L / (1.2 * exp2(ev));
    RWTex2D[F.OutputUav][id.xy] = float4(RayLinearToSrgb(RayAcesFit(x)), 1);
}
