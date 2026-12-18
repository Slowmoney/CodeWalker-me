//Test for RayTextures / RayMaterial.hlsli.
//RC.Pass 0: texels of Tex2D[RC.Index0] at mip RC.Index2 (Load, no filtering), RC.Count of them, row width RC.Width,
//           as float4 into RWRaw[RC.Index1].
//RC.Pass 1: RayEvalMaterial of material 0 in Raw[RC.Index0] with fixed hit attributes (normal +Z, uv 0.5, lod 0);
//           out RWRaw[RC.Index1]: albedo.rgb, opacity, normal.xyz, roughness, emission.rgb, metallic, specular, 0, 0, 0.
#include "RayMaterial.hlsli"

[RootSignature(RAY_RS)]
[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= RC.Count) return;
    RWByteAddressBuffer o = RWRaw[RC.Index1];
    if (RC.Pass == 0)
    {
        uint x = id.x % RC.Width, y = id.x / RC.Width;
        float4 t = Tex2D[RC.Index0].Load(int3(x, y, RC.Index2));
        o.Store4(id.x * 16, asuint(t));
        return;
    }
    RayMaterial m = RayLoadMaterial(Raw[RC.Index0], id.x);
    RayHitAttribs h;
    h.Normal = float3(0, 0, 1);
    h.Tangent = float3(1, 0, 0);
    h.Bitangent = float3(0, 1, 0);
    h.UV0 = 0.5;
    h.UV1 = 0.5;
    h.Colour0 = float4(1, 1, 254 / 255.0, 1); //b: tint palette column 254 (RayTintPaletteTexel)
    h.Colour1 = 0;
    h.TintV = 0.5;
    h.Lod = 0;
    RaySurface s = RayEvalMaterial(m, h);
    uint a = id.x * 64;
    o.Store4(a, asuint(float4(s.Albedo, s.Opacity)));
    o.Store4(a + 16, asuint(float4(s.Normal, s.Roughness)));
    o.Store4(a + 32, asuint(float4(s.Emission, s.Metallic)));
    o.Store4(a + 48, asuint(float4(s.Specular, 0, 0, 0)));
}
