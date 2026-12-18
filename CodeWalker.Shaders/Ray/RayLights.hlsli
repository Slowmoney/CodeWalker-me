#ifndef RAY_LIGHTS_HLSLI
#define RAY_LIGHTS_HLSLI
//Lamps: the buffer (RayLights.cs RayGpuLight, 80 bytes) and a uniform grid listing the lamps that reach each cell.
//One lamp per shading point by RIS over RAY_LIGHT_CANDIDATES picked uniformly from the point's cell.

#define RAY_LIGHT_CANDIDATES 8

struct RayLight
{
    float3 Position; float Radius;
    float3 Direction; float CosInner;
    float3 Intensity; float CosOuter;
    float3 TangentX; float CapsuleHalf;
    float Falloff; uint Type;
};

RayLight RayLoadLight(ByteAddressBuffer b, uint i)
{
    uint a = i * 80;
    RayLight l;
    float4 v0 = asfloat(b.Load4(a)), v1 = asfloat(b.Load4(a + 16)), v2 = asfloat(b.Load4(a + 32)), v3 = asfloat(b.Load4(a + 48));
    uint2 v4 = b.Load2(a + 64);
    l.Position = v0.xyz; l.Radius = v0.w;
    l.Direction = v1.xyz; l.CosInner = v1.w;
    l.Intensity = v2.xyz; l.CosOuter = v2.w;
    l.TangentX = v3.xyz; l.CapsuleHalf = v3.w;
    l.Falloff = asfloat(v4.x); l.Type = v4.y;
    return l;
}

//RayLights.Attenuation
float RayLightAttenuation(float d, float falloff)
{
    if (d >= falloff) return 0;
    float r = max(0.05, 0.02 * falloff);
    float x = d / falloff;
    float x4 = x * x * x * x;
    float win = max(1 - x4, 0);
    return win * win / max(d * d, r * r);
}

//RayLights.Cone (fromLamp: unit vector lamp → point)
float RayLightCone(RayLight l, float3 fromLamp)
{
    if (l.Type != 2) return 1;
    return saturate((dot(fromLamp, l.Direction) - l.CosOuter) / max(l.CosInner - l.CosOuter, 1e-4));
}

//The cell's lamp list: first index into the list area and the count (0 outside the grid).
uint2 RayLightCell(ByteAddressBuffer g, float3 p, out uint listBase)
{
    float4 h0 = asfloat(g.Load4(0));
    uint4 h1 = g.Load4(16);
    listBase = 0;
    if (h1.w == 0) return 0;
    int3 c = int3(floor((p - h0.xyz) / h0.w));
    if (any(c < 0) || any(c >= int3(h1.xyz))) return 0;
    uint ci = (uint(c.z) * h1.y + uint(c.y)) * h1.x + uint(c.x);
    uint2 o = g.Load2(32 + ci * 4);
    listBase = 8 + h1.w + 1;
    return uint2(o.x, o.y - o.x);
}

//The lamp's unshadowed target at p (normal n), for RIS: luminance × attenuation × cone × cosine, at the lamp's centre.
float RayLightTarget(RayLight l, float3 p, float3 n)
{
    float3 v = p - l.Position;
    float d = length(v);
    if (d <= 1e-6) return 0;
    float3 dir = v / d;
    float cosS = max(-dot(dir, n), 0);
    if (l.Type == 4) cosS = max(cosS, 0.25); //a capsule's other points may face the surface better
    return RayLuminance(l.Intensity) * RayLightAttenuation(d, l.Falloff) * RayLightCone(l, dir) * cosS;
}

//A point on the lamp (soft shadows): uniform in its ball; for a capsule, along the axis at half the radius.
float3 RayLightPoint(RayLight l, float3 u)
{
    float3 c = l.Position;
    if (l.Type == 4) c += l.Direction * (l.CapsuleHalf * (u.z * 2 - 1));
    float z = u.x * 2 - 1, phi = 2 * RAY_PI * u.y;
    float s = sqrt(max(1 - z * z, 0));
    float rr = (l.Type == 4) ? l.Radius * 0.5 : l.Radius * pow(u.z, 1.0 / 3.0);
    return c + float3(s * cos(phi), s * sin(phi), z) * rr;
}

//RIS: picks a lamp of p's cell; W is the estimator weight (0: nothing to sample).
bool RayPickLight(ByteAddressBuffer lights, ByteAddressBuffer grid, float3 p, float3 n, inout RayRng rng, out RayLight pick, out float W)
{
    pick = (RayLight)0;
    W = 0;
    uint listBase;
    uint2 cell = RayLightCell(grid, p, listBase);
    if (cell.y == 0) return false;
    float wsum = 0, wpick = 0;
    uint m = min(cell.y, (uint)RAY_LIGHT_CANDIDATES);
    for (uint i = 0; i < m; i++)
    {
        uint k = (cell.y <= RAY_LIGHT_CANDIDATES) ? i : min(uint(RayRand(rng) * cell.y), cell.y - 1);
        uint li = grid.Load((listBase + cell.x + k) * 4);
        RayLight l = RayLoadLight(lights, li);
        float t = RayLightTarget(l, p, n);
        //candidate pdf: uniform 1/count (or, with every lamp of the cell taken once, weight t itself)
        float w = (cell.y <= RAY_LIGHT_CANDIDATES) ? t : t * cell.y;
        wsum += w;
        if ((w > 0) && (RayRand(rng) * wsum <= w)) { pick = l; wpick = t; }
    }
    if ((wsum <= 0) || (wpick <= 0)) return false;
    W = (cell.y <= RAY_LIGHT_CANDIDATES) ? wsum / wpick : (wsum / m) / wpick;
    return true;
}

#endif
