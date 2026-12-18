//Glow of the HDR image before exposure (RayIntegrator.cs). All images are R32G32B32A32_Float UAVs (RWTex2D), read with Load.
//RC.Index0 = source, RC.Index1 = destination, RC.Width/Height = destination size, RC.Extra[0].xy = source size.
//Pass 0: accumulation (rgb / passes, luminance capped at RAY_BLOOM_CAP × the exposure's 1.2·2^EV) → level 0, half size.
//Pass 1: level i → level i+1, half size. Downsampling is a separable [1 3 3 1]/8 kernel at stride 2: each source texel
//        gives half its weight to each of two outputs per axis, so the mean is kept (edges aside).
//Pass 2: level i (in place) = lerp(level i, tent(level i+1), RAY_BLOOM_WIDE): wide levels carry most of the glow.
//Pass 3: composite = lerp(accumulation rgb / passes, tent(level 0), F.Bloom) (RC.Index0 = level 0, Count = levels; with
//        no levels the image is copied). The tent (bilinear 2× upsample) also keeps the mean.
#include "RayCommon.hlsli"
#include "RaySky.hlsli"
#include "RayFrame.hlsli"

#define RAY_BLOOM_CAP 50.0
#define RAY_BLOOM_WIDE 0.85

float3 RayBloomLoad(RWTexture2D<float4> t, int2 p, int2 size)
{
    return t[clamp(p, 0, size - 1)].rgb;
}

//the accumulation's radiance, capped so a sun disc or a firefly does not paint the whole frame
float3 RayBloomSource(RWTexture2D<float4> acc, int2 p, int2 size, float cap)
{
    float4 a = acc[clamp(p, 0, size - 1)];
    float3 c = (a.w > 0) ? a.rgb / a.w : 0;
    float l = RayLuminance(c);
    return (l > cap) ? c * (cap / l) : c;
}

//bilinear sample of a half-size level at the centre of a full-size texel
float3 RayBloomTent(RWTexture2D<float4> t, int2 p, int2 dstSize, int2 srcSize)
{
    float2 f = (p + 0.5) * (float2)srcSize / (float2)dstSize - 0.5;
    int2 i = (int2)floor(f);
    float2 w = f - i;
    float3 a = RayBloomLoad(t, i, srcSize), b = RayBloomLoad(t, i + int2(1, 0), srcSize);
    float3 c = RayBloomLoad(t, i + int2(0, 1), srcSize), d = RayBloomLoad(t, i + int2(1, 1), srcSize);
    return lerp(lerp(a, b, w.x), lerp(c, d, w.x), w.y);
}

[RootSignature(RAY_RS)]
[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    int2 dstSize = int2(RC.Width, RC.Height);
    if ((id.x >= RC.Width) || (id.y >= RC.Height)) return;
    int2 p = (int2)id.xy;
    int2 srcSize = (int2)RC.Extra[0].xy;
    RWTexture2D<float4> dst = RWTex2D[NonUniformResourceIndex(RC.Index1)];
    RWTexture2D<float4> src = RWTex2D[NonUniformResourceIndex(RC.Index0)];
    if (RC.Pass <= 1)
    {
        float cap = RAY_BLOOM_CAP * 1.2 * exp2(asfloat(RWRaw[NonUniformResourceIndex(F.ExposureUav)].Load(0)));
        static const float k[4] = { 0.125, 0.375, 0.375, 0.125 };
        float3 s = 0;
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                int2 q = p * 2 + int2(x - 1, y - 1);
                float3 v = (RC.Pass == 0) ? RayBloomSource(src, q, srcSize, cap) : RayBloomLoad(src, q, srcSize);
                s += v * (k[x] * k[y]);
            }
        }
        dst[p] = float4(s, 1);
        return;
    }
    if (RC.Pass == 2)
    {
        float3 here = dst[p].rgb;
        dst[p] = float4(lerp(here, RayBloomTent(src, p, dstSize, srcSize), RAY_BLOOM_WIDE), 1);
        return;
    }
    RWTexture2D<float4> acc = RWTex2D[NonUniformResourceIndex(F.AccumUav)];
    float4 a = acc[p];
    float3 c = (a.w > 0) ? a.rgb / a.w : 0;
    if ((RC.Count > 0) && (F.Bloom > 0)) c = lerp(c, RayBloomTent(src, p, dstSize, srcSize), F.Bloom);
    dst[p] = float4(c, 1);
}
