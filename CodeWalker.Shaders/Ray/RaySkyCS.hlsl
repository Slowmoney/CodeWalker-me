//Bakes the sky map and its importance table (RaySkyMap.cs).
//RC: Index0 = sky map UAV (RWTex2D), Index1 = CDF raw UAV, Index2 = star texture (Tex2D) or 0xFFFFFFFF, Width/Height = map size,
//Extra[0] = sun dir, turbidity; Extra[1] = moon dir, cloudiness; Extra[2].x = moon ratio × phase function, .y = star scale (cd/m²),
//.z != 0: a uniform sky of radiance Extra[3].xyz instead (tests).
//Pass 0 (one thread per texel): radiance → map, luminance × sinθ → CDF[texel] (weights).
//Pass 1 (one thread per row): the row's weights → its normalised CDF; the row sum → CDF[W·H + row].
//Pass 2 (one thread): row sums → the marginal CDF; the luminance integral over the sphere → CDF[W·H + H].
#include "RayCommon.hlsli"
#include "RaySky.hlsli"
#include "RayMaterial.hlsli"

[RootSignature(RAY_RS)]
[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= RC.Count) return;
    uint W = RC.Width, H = RC.Height;
    RWByteAddressBuffer cdf = RWRaw[RC.Index1];
    if (RC.Pass == 0)
    {
        uint x = id.x % W, y = id.x / W;
        float2 uv = float2((x + 0.5) / W, (y + 0.5) / H);
        float3 dir = RaySkyMapDirection(uv);
        float3 sun = asfloat(RC.Extra[0].xyz), moon = asfloat(RC.Extra[1].xyz);
        float T = asfloat(RC.Extra[0].w), c = asfloat(RC.Extra[1].w);
        float3 L = RaySkyRadiance(dir, sun, T, c) + RaySkyScattered(dir, moon, T, c) * asfloat(RC.Extra[2].x);
        if ((RC.Index2 != 0xFFFFFFFF) && (dir.z > 0))
        {
            //stars: the skydome star texture tiled over the upper hemisphere (its own mapping is the dome mesh's)
            float2 suv = float2(uv.x * 4, uv.y * 4);
            float3 st = RaySrgbToLinear(Tex2D[RC.Index2].SampleLevel(SampWrap, suv, 0).rgb);
            L += st * asfloat(RC.Extra[2].y) * (1 - saturate(c)) * saturate(dir.z * 5);
        }
        if (RC.Extra[2].z != 0) L = asfloat(RC.Extra[3].xyz); //uniform sky (tests)
        RWTex2D[RC.Index0][uint2(x, y)] = float4(L, 1);
        cdf.Store(id.x * 4, asuint(RayLuminance(L) * sin(uv.y * RAY_PI) + 1e-12));
        return;
    }
    if (RC.Pass == 1)
    {
        uint y = id.x, row = y * W;
        float sum = 0;
        for (uint x = 0; x < W; x++)
        {
            sum += asfloat(cdf.Load((row + x) * 4));
            cdf.Store((row + x) * 4, asuint(sum));
        }
        float inv = (sum > 0) ? 1.0 / sum : 0;
        for (uint x2 = 0; x2 < W; x2++)
        {
            float v = (sum > 0) ? asfloat(cdf.Load((row + x2) * 4)) * inv : (x2 + 1.0) / W;
            cdf.Store((row + x2) * 4, asuint(v));
        }
        cdf.Store((W * H + y) * 4, asuint(sum));
        return;
    }
    //Pass 2
    float total = 0;
    for (uint y = 0; y < H; y++) total += asfloat(cdf.Load((W * H + y) * 4));
    float run = 0;
    for (uint y2 = 0; y2 < H; y2++)
    {
        run += asfloat(cdf.Load((W * H + y2) * 4));
        cdf.Store((W * H + y2) * 4, asuint((total > 0) ? run / total : (y2 + 1.0) / H));
    }
    //Σ L sinθ ΔφΔθ = ∫ L dω
    cdf.Store((W * H + H) * 4, asuint(total * (2 * RAY_PI / W) * (RAY_PI / H)));
}
