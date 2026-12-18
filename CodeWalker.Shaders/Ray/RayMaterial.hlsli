//GTA materials for rays: RayMaterial (RayMaterials.cs, RayMaterials.Stride = 96 bytes) and its evaluation at a hit.
//Texture fields are indices into Tex2D[]. Textures are viewed as UNORM: colour ones (diffuse, terrain layers, tint palette)
//are linearised here. GTA's baked vertex colour is never used as colour or light: only as terrain layer weights and the
//tint palette coordinate.
#ifndef RAY_MATERIAL_HLSLI
#define RAY_MATERIAL_HLSLI

#include "RayCommon.hlsli"

#define RAY_ALPHA_OPAQUE 0
#define RAY_ALPHA_CUTOUT 1
#define RAY_ALPHA_STOCHASTIC 2
#define RAY_ALPHA_GLASS 3
#define RAY_ALPHA_WATER 4

#define RAY_MAT_TERRAIN 1
#define RAY_MAT_TINT_COLOUR1 2
#define RAY_MAT_TINT 4
#define RAY_MAT_HAS_NORMAL 8
#define RAY_MAT_HAS_SPEC 16
#define RAY_MAT_HAS_DIFFUSE2 32
#define RAY_MAT_TERRAIN_MASK_ONLY 64
#define RAY_MAT_TERRAIN_MASK_BLEND 128
#define RAY_MAT_HAS_DETAIL 256
#define RAY_MAT_HAS_TERRAIN_BUMP 512

#define RAY_MATERIAL_STRIDE 128

struct RayMaterial
{
    uint Diffuse, Diffuse2, Normal, Spec, Detail, TerrainLayer0, TerrainLayer1, TerrainLayer2, TerrainLayer3, TintPalette;
    float Bumpiness, SpecIntensity, Roughness, Metallic, Emissive, AlphaCutoff;
    uint AlphaMode, Flags;
    float SpecFalloff;
    float3 SpecMask;
    uint Lookup;
    float DetailIntensity;
    uint TerrainBump0, TerrainBump1, TerrainBump2, TerrainBump3;
    float2 DetailScale;
};

RayMaterial RayLoadMaterial(ByteAddressBuffer b, uint index)
{
    uint a = index * RAY_MATERIAL_STRIDE;
    uint4 r0 = b.Load4(a), r1 = b.Load4(a + 16), r2 = b.Load4(a + 32), r3 = b.Load4(a + 48), r4 = b.Load4(a + 64), r5 = b.Load4(a + 80);
    uint4 r6 = b.Load4(a + 96), r7 = b.Load4(a + 112);
    RayMaterial m;
    m.Diffuse = r0.x; m.Diffuse2 = r0.y; m.Normal = r0.z; m.Spec = r0.w;
    m.Detail = r1.x; m.TerrainLayer0 = r1.y; m.TerrainLayer1 = r1.z; m.TerrainLayer2 = r1.w;
    m.TerrainLayer3 = r2.x; m.TintPalette = r2.y; m.Bumpiness = asfloat(r2.z); m.SpecIntensity = asfloat(r2.w);
    m.Roughness = asfloat(r3.x); m.Metallic = asfloat(r3.y); m.Emissive = asfloat(r3.z); m.AlphaCutoff = asfloat(r3.w);
    m.AlphaMode = r4.x; m.Flags = r4.y; m.SpecFalloff = asfloat(r4.z); m.SpecMask = asfloat(uint3(r4.w, r5.x, r5.y));
    m.Lookup = r5.z; m.DetailIntensity = asfloat(r5.w);
    m.TerrainBump0 = r6.x; m.TerrainBump1 = r6.y; m.TerrainBump2 = r6.z; m.TerrainBump3 = r6.w;
    m.DetailScale = asfloat(r7.xy);
    return m;
}

//What the integrator knows at a hit: interpolated, in world space (normal facing the ray is the caller's job).
struct RayHitAttribs
{
    float3 Normal;
    float3 Tangent;
    float3 Bitangent;
    float2 UV0;
    float2 UV1;
    float4 Colour0;
    float4 Colour1;
    float TintV;  //tint palette row of the entity: (TintPaletteIndex + 0.5) / palette height
    float Lod;    //ray-cone mip base: a texture's mip = Lod + ½·log2(width·height) (RayLodBase)
};

struct RaySurface
{
    float3 Albedo;     //linear
    float Opacity;
    float3 Normal;     //shading normal, with bump
    float Roughness;
    float3 Emission;   //linear radiance scale (albedo × Emissive)
    float Metallic;
    float Specular;    //0..1 weight of the dielectric specular lobe
};

float3 RaySrgbToLinear(float3 c)
{
    c = saturate(c);
    return select(c <= 0.04045, c / 12.92, pow((c + 0.055) / 1.055, 2.4));
}

//specularFalloffMult is a Blinn-Phong exponent n: GGX alpha = sqrt(2/(n+2)), roughness = sqrt(alpha) (RayMaterials twin)
float RayRoughnessFromFalloff(float falloff)
{
    if (!(falloff > 1.0)) return 1.0;
    return clamp(sqrt(sqrt(2.0 / (falloff + 2.0))), 0.05, 1.0);
}

//ray cones (Akenine-Möller et al. 2019): ½·log2(uv area / world area) + log2(cone width / |cos|), without the texture's size
float RayLodBase(float3 p0, float3 p1, float3 p2, float2 t0, float2 t1, float2 t2, float coneWidth, float cosTheta)
{
    float pa = length(cross(p1 - p0, p2 - p0));
    float ta = abs((t1.x - t0.x) * (t2.y - t0.y) - (t2.x - t0.x) * (t1.y - t0.y));
    if (!(pa > 1e-12) || !(ta > 1e-14) || !(coneWidth > 0)) return -100;
    return 0.5 * log2(ta / pa) + log2(coneWidth / max(abs(cosTheta), 0.05));
}

float4 RayTex(uint index, float2 uv, float lodBase)
{
    Texture2D<float4> t = Tex2D[NonUniformResourceIndex(index)];
    uint w, h, m;
    t.GetDimensions(0, w, h, m);
    return t.SampleLevel(SampWrap, uv, max(lodBase + 0.5 * log2(float(w) * float(h)), 0));
}

//The diffuse texture's alpha after the 2nd layer (decals); enough for alpha tests in any-hit / candidate loops.
float RayMaterialOpacity(RayMaterial m, float2 uv0, float2 uv1, float lod)
{
    if ((m.AlphaMode == RAY_ALPHA_OPAQUE) || ((m.Flags & RAY_MAT_TERRAIN) != 0)) return 1.0;
    float a = RayTex(m.Diffuse, uv0, lod).a;
    if ((m.Flags & RAY_MAT_HAS_DIFFUSE2) != 0)
    {
        float a2 = RayTex(m.Diffuse2, uv1, lod).a;
        a = a2 + (1 - a2) * a;
    }
    return a;
}

RaySurface RayEvalMaterial(RayMaterial m, RayHitAttribs h)
{
    RaySurface s;
    float4 c;
    float2 tnxy = 0; //terrain: the layers' blended normal map, in [-1, 1]
    if ((m.Flags & RAY_MAT_TERRAIN) != 0)
    {
        //terrain_cb_*: 4 layers blended as CodeWalker's TerrainPS: weights from the 2nd vertex colour, the lookup mask (on UV1)
        //for *_cm*, or the mask and the colour mixed by the 1st colour's alpha
        float4 w = h.Colour1;
        if ((m.Flags & (RAY_MAT_TERRAIN_MASK_ONLY | RAY_MAT_TERRAIN_MASK_BLEND)) != 0)
        {
            float4 mk = RayTex(m.Lookup, h.UV1, h.Lod);
            w = ((m.Flags & RAY_MAT_TERRAIN_MASK_ONLY) != 0) ? mk : lerp(mk, h.Colour1, h.Colour0.a);
        }
        if ((m.Flags & RAY_MAT_HAS_TERRAIN_BUMP) != 0)
        {
            float2 b1 = RayTex(m.TerrainBump0, h.UV0, h.Lod).xy, b2 = RayTex(m.TerrainBump1, h.UV0, h.Lod).xy;
            float2 b3 = RayTex(m.TerrainBump2, h.UV0, h.Lod).xy, b4 = RayTex(m.TerrainBump3, h.UV0, h.Lod).xy;
            tnxy = lerp(lerp(b1, b2, w.b), lerp(b3, b4, w.b), w.g) * 2 - 1;
        }
        float4 c1 = RayTex(m.TerrainLayer0, h.UV0, h.Lod), c2 = RayTex(m.TerrainLayer1, h.UV0, h.Lod);
        float4 c3 = RayTex(m.TerrainLayer2, h.UV0, h.Lod), c4 = RayTex(m.TerrainLayer3, h.UV0, h.Lod);
        float4 t1 = lerp(c1, c2, w.b);
        float4 t2 = lerp(c3, c4, w.b);
        c = lerp(t1, t2, w.g);
        c.a = 1;
    }
    else
    {
        c = RayTex(m.Diffuse, h.UV0, h.Lod);
        if ((m.Flags & RAY_MAT_HAS_DIFFUSE2) != 0)
        {
            float4 c2 = RayTex(m.Diffuse2, h.UV1, h.Lod);
            c = c2.a * c2 + (1 - c2.a) * c;
        }
    }
    float3 albedo = RaySrgbToLinear(c.rgb);
    if ((m.Flags & RAY_MAT_TINT) != 0)
    {
        //the vertex byte is the palette column, texel-exact as the raster's point lookup: a filtered u = b/255 would bleed
        //the next column, and GTA palettes end their used columns with magenta "unused" texels
        float tb = ((m.Flags & RAY_MAT_TINT_COLOUR1) != 0) ? h.Colour1.b : h.Colour0.b;
        Texture2D<float4> pal = Tex2D[NonUniformResourceIndex(m.TintPalette)];
        uint pw, ph;
        pal.GetDimensions(pw, ph);
        uint col = min((uint)(saturate(tb) * pw), pw - 1); //point sample at u = b, any palette width
        uint row = min((uint)(saturate(h.TintV) * ph), ph - 1);
        albedo *= RaySrgbToLinear(pal.Load(int3(col, row, 0)).rgb);
    }
    s.Albedo = albedo;
    s.Opacity = (m.AlphaMode == RAY_ALPHA_OPAQUE) ? 1.0 : c.a;

    float3 n = normalize(h.Normal);
    bool terrainBump = ((m.Flags & (RAY_MAT_TERRAIN | RAY_MAT_HAS_TERRAIN_BUMP)) == (RAY_MAT_TERRAIN | RAY_MAT_HAS_TERRAIN_BUMP));
    if (((m.Flags & RAY_MAT_HAS_NORMAL) != 0) || terrainBump)
    {
        //CodeWalker's NormalMap(): xy from the map, scaled by bumpiness, z rebuilt
        float2 nxy = terrainBump ? tnxy : RayTex(m.Normal, h.UV0, h.Lod).xy * 2 - 1;
        if ((m.Flags & RAY_MAT_HAS_DETAIL) != 0)
        {
            //BasicPS's detail normals: two scales of the detail map, × detailSettings.y × the spec map's alpha
            float2 duv = h.UV0 * m.DetailScale;
            float dlod = h.Lod + 0.5 * log2(max(m.DetailScale.x * m.DetailScale.y, 1e-6));
            float2 d = (RayTex(m.Detail, duv, dlod).xy - 0.5) + (RayTex(m.Detail, duv * 3.17, dlod + log2(3.17)).xy - 0.5);
            float sw = ((m.Flags & RAY_MAT_HAS_SPEC) != 0) ? RayTex(m.Spec, h.UV0, h.Lod).w : 0.1;
            nxy += 2 * d * m.DetailIntensity * sw;
        }
        float2 bxy = nxy * max(m.Bumpiness, 0.001);
        float bz = sqrt(abs(1 - dot(nxy, nxy)));
        float3 bn = h.Tangent * bxy.x + h.Bitangent * bxy.y + n * bz;
        float l = dot(bn, bn);
        if (l > 1e-12) n = bn * rsqrt(l);
    }
    s.Normal = n;

    s.Roughness = m.Roughness;
    s.Specular = saturate(m.SpecIntensity);
    if ((m.Flags & RAY_MAT_HAS_SPEC) != 0)
    {
        float4 sv = RayTex(m.Spec, h.UV0, h.Lod);
        s.Specular = saturate(dot(sv.xyz, m.SpecMask) * m.SpecIntensity);
        s.Roughness = RayRoughnessFromFalloff(sv.w * m.SpecFalloff);
    }
    s.Metallic = m.Metallic;
    s.Emission = albedo * m.Emissive;
    return s;
}

#endif
